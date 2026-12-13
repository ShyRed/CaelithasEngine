using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Brutal.MeshOptimizer;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Gltf;

/// <summary>
/// A glTF 2.0 model, <c>.gltf</c> or <c>.glb</c>, read and checked so that nothing read through it can go out of
/// bounds: every index resolves, every buffer view lies in its buffer and every accessor in its view.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Read"/> takes the core spec plus <c>KHR_mesh_quantization</c>, <c>KHR_texture_transform</c>,
/// <c>KHR_materials_emissive_strength</c>, <c>KHR_texture_basisu</c> and meshopt compression (<c>EXT_meshopt_compression</c>
/// and its successor <c>KHR_meshopt_compression</c>), which it decodes with meshoptimizer. It refuses Draco and any
/// other extension a model requires. The checks are the glTF-Validator's errors that guard memory and meaning
/// (docs/research/gltf-import.md, section 5); data-quality warnings, such as non-unit normals, are left to the importer.
/// </para>
/// <para>
/// It never copies the GLB's binary chunk or an external buffer: views and accessors read the caller's memory. It
/// allocates the JSON model, decoded data URIs and decoded meshopt views, and nothing per vertex. Hostile input gives an
/// <see cref="InvalidDataException"/> that says what is wrong, and nothing else; the nightly fuzz job holds it to that.
/// </para>
/// </remarks>
internal sealed class GltfDocument
{
    /// <summary>The most elements an accessor may have: 64 Mi.</summary>
    public const int MaxAccessorCount = 1 << 26;

    /// <summary>
    /// The most elements all accessors without a bufferView may hold together: 2^20. Such an accessor is zeros (plus its
    /// sparse values), so it costs a model no bytes; this keeps what a few bytes of JSON can make Cook allocate small.
    /// </summary>
    public const int MaxElementsWithoutData = 1 << 20;

    /// <summary>The most bytes <see cref="Read"/> decodes from data URIs and meshopt views together by default: 1 GiB.</summary>
    public const long DefaultMaxDecodedBytes = 1L << 30;

    private const uint GlbMagic = 0x46546C67; // "glTF"
    private const uint JsonChunk = 0x4E4F534A; // "JSON"
    private const uint BinChunk = 0x004E4942; // "BIN\0"

    private static readonly string[] Supported =
    [
        "KHR_mesh_quantization", "KHR_texture_transform", "KHR_materials_emissive_strength", "KHR_texture_basisu",
        "EXT_meshopt_compression", "KHR_meshopt_compression",
    ];

    private readonly ReadOnlyMemory<byte>[] _views;
    private readonly int[] _parents;
    private readonly long _maxDecoded;
    private long _decoded;

    private GltfDocument(GltfRoot root, ReadOnlyMemory<byte>[] views, int[] parents, long maxDecoded)
    {
        _maxDecoded = maxDecoded;
        Root = root;
        _views = views;
        _parents = parents;
    }

    /// <summary>The JSON model. Every index in it is checked; read data only through the document's methods.</summary>
    public GltfRoot Root { get; }

    /// <summary>Whether the model declares <c>KHR_mesh_quantization</c>, which allows integer attributes.</summary>
    public bool IsQuantized => Root.ExtensionsUsed?.Contains("KHR_mesh_quantization") == true;

    /// <summary>Reads and checks a model.</summary>
    /// <param name="file">The <c>.gltf</c> or <c>.glb</c> file's bytes; a GLB is told apart by its magic.</param>
    /// <param name="externalBuffer">
    /// Returns the bytes of a buffer the model names by a relative URI, as it is written in the JSON (percent-decoded).
    /// It throws <see cref="InvalidDataException"/> when there is no such file.
    /// </param>
    /// <param name="maxDecodedBytes">The most bytes to decode from data URIs and meshopt views: a model that claims more is refused.</param>
    /// <exception cref="InvalidDataException">The model is damaged, breaks the spec or needs an unsupported extension.</exception>
    public static GltfDocument Read(ReadOnlyMemory<byte> file, Func<string, ReadOnlyMemory<byte>> externalBuffer, long maxDecodedBytes = DefaultMaxDecodedBytes)
    {
        ArgumentNullException.ThrowIfNull(externalBuffer);
        var root = ReadRoot(file, out var bin);
        CheckAssetAndExtensions(root);
        var document = new GltfDocument(root, new ReadOnlyMemory<byte>[Length(root.BufferViews)], new int[Length(root.Nodes)], maxDecodedBytes);
        var buffers = document.ReadBuffers(bin, externalBuffer);
        document.ReadViews(buffers);
        document.CheckAccessors();
        document.CheckMeshes();
        document.CheckNodesAndScenes();
        document.CheckMaterialsAndTextures();
        return document;
    }

    /// <summary>
    /// The relative URIs of the buffers <see cref="Read"/> will ask for, percent-decoded: what the model's import depends
    /// on besides its own bytes. Reads only the container and the JSON.
    /// </summary>
    /// <exception cref="InvalidDataException">The container or JSON is damaged.</exception>
    public static IReadOnlyList<string> ExternalBuffers(ReadOnlyMemory<byte> file)
    {
        var root = ReadRoot(file, out _);
        var uris = new List<string>();
        foreach (var buffer in root.Buffers ?? [])
        {
            if (buffer?.Uri is { } uri && !uri.StartsWith("data:", StringComparison.Ordinal) && !IsFallback(buffer))
            {
                uris.Add(Uri.UnescapeDataString(uri));
            }
        }

        return uris;
    }

    /// <summary>Reads only the container and the JSON, checking nothing else: for what a model names before it is read.</summary>
    /// <exception cref="InvalidDataException">The container or JSON is damaged.</exception>
    public static GltfRoot ReadJson(ReadOnlyMemory<byte> file) => ReadRoot(file, out _);

    /// <summary>The scene to show: <c>scene</c>, else the first; null if the model has none.</summary>
    public GltfScene? DefaultScene => Root.Scenes is { Length: > 0 } scenes ? scenes[Root.Scene ?? 0] : null;

    /// <summary>The node's parent, or −1 for a root.</summary>
    public int Parent(int node) => _parents[node];

    /// <summary>An accessor's element count.</summary>
    public int Count(int accessor) => Root.Accessors![accessor].Count;

    /// <summary>The components of an accessor's elements: 1 for SCALAR, 3 for VEC3, 16 for MAT4.</summary>
    public int Components(int accessor) => ComponentsOf(Root.Accessors![accessor].Type!);

    /// <summary>
    /// Reads an accessor as floats, <see cref="Components"/> per element, with sparse substitution: normalized integers
    /// map to −1 or 0 to 1 by the spec's formulas, other integers convert as they are.
    /// </summary>
    /// <exception cref="ArgumentException">The destination is not <c>Count × Components</c> long, or the accessor is a matrix.</exception>
    public void ReadFloats(int accessor, Span<float> destination)
    {
        var a = Root.Accessors![accessor];
        var components = ComponentsOf(a.Type!);
        if (destination.Length != a.Count * components || a.Type!.StartsWith("MAT", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Accessor {accessor} has {a.Count} × {components} components; the destination holds {destination.Length}.", nameof(destination));
        }

        if (a.BufferView is { } view)
        {
            var data = _views[view].Span;
            var size = ComponentSize(a.ComponentType);
            var stride = Root.BufferViews![view].ByteStride ?? (size * components);
            var offset = (int)(a.ByteOffset ?? 0);
            for (var i = 0; i < a.Count; i++)
            {
                var element = data.Slice(offset + (i * stride), size * components);
                for (var c = 0; c < components; c++)
                {
                    destination[(i * components) + c] = Component(element[(c * size)..], a.ComponentType, a.Normalized);
                }
            }
        }
        else
        {
            destination.Clear();
        }

        if (a.Sparse is { } sparse)
        {
            var values = _views[sparse.Values!.BufferView!.Value].Span[(int)sparse.Values.ByteOffset..];
            var size = ComponentSize(a.ComponentType);
            for (var i = 0; i < sparse.Count; i++)
            {
                var index = SparseIndex(sparse, i);
                for (var c = 0; c < components; c++)
                {
                    destination[(index * components) + c] = Component(values[(((i * components) + c) * size)..], a.ComponentType, a.Normalized);
                }
            }
        }
    }

    /// <summary>Reads an index accessor (SCALAR, unsigned) as 32-bit indices.</summary>
    /// <exception cref="ArgumentException">The destination is not <see cref="Count"/> long.</exception>
    public void ReadIndices(int accessor, Span<uint> destination)
    {
        var a = Root.Accessors![accessor];
        if (destination.Length != a.Count)
        {
            throw new ArgumentException($"Accessor {accessor} has {a.Count} indices; the destination holds {destination.Length}.", nameof(destination));
        }

        var size = ComponentSize(a.ComponentType);
        if (a.BufferView is { } view)
        {
            var data = _views[view].Span[(int)(a.ByteOffset ?? 0)..];
            for (var i = 0; i < a.Count; i++)
            {
                destination[i] = Unsigned(data[(i * size)..], a.ComponentType);
            }
        }
        else
        {
            destination.Clear();
        }

        if (a.Sparse is { } sparse)
        {
            var values = _views[sparse.Values!.BufferView!.Value].Span[(int)sparse.Values.ByteOffset..];
            for (var i = 0; i < sparse.Count; i++)
            {
                destination[SparseIndex(sparse, i)] = Unsigned(values[(i * size)..], a.ComponentType);
            }
        }
    }

    /// <summary>The bytes of an image stored in the model (a buffer view or a data URI); empty for an external file.</summary>
    public ReadOnlyMemory<byte> ImageBytes(int image)
    {
        var i = Root.Images![image];
        if (i.BufferView is { } view)
        {
            return _views[view];
        }

        return i.Uri is { } uri && uri.StartsWith("data:", StringComparison.Ordinal) ? DecodeDataUri(uri, $"image {image}") : ReadOnlyMemory<byte>.Empty;
    }

    private static int Length<T>(T[]? items) => items?.Length ?? 0;

    private static GltfRoot ReadRoot(ReadOnlyMemory<byte> file, out ReadOnlyMemory<byte>? bin)
    {
        ReadOnlyMemory<byte> json;
        bin = null;
        if (file.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(file.Span) == GlbMagic)
        {
            (json, bin) = ReadGlb(file);
        }
        else
        {
            json = file.Span.StartsWith("\uFEFF"u8) ? file[3..] : file;
        }

        try
        {
            return JsonSerializer.Deserialize(json.Span, GltfJsonContext.Default.GltfRoot)
                ?? throw new InvalidDataException("The JSON is null, not a glTF object.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Not valid glTF JSON: {exception.Message}", exception);
        }
    }

    private static bool IsFallback(GltfBuffer buffer) =>
        buffer.Extensions is { } extensions && (extensions.ExtMeshopt?.Fallback == true || extensions.KhrMeshopt?.Fallback == true);

    private static (ReadOnlyMemory<byte> Json, ReadOnlyMemory<byte>? Bin) ReadGlb(ReadOnlyMemory<byte> file)
    {
        var bytes = file.Span;
        if (bytes.Length < 20)
        {
            throw new InvalidDataException($"A GLB is at least 20 bytes: a 12-byte header and a JSON chunk; this one is {bytes.Length}.");
        }

        var version = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        if (version != 2)
        {
            throw new InvalidDataException($"GLB version {version}; only glTF 2.0 (version 2) is supported.");
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]);
        if (length != bytes.Length)
        {
            throw new InvalidDataException($"The GLB header says {length} bytes, but the file has {bytes.Length}.");
        }

        ReadOnlyMemory<byte>? json = null, bin = null;
        var at = 12;
        var chunk = 0;
        while (at < bytes.Length)
        {
            if (bytes.Length - at < 8)
            {
                throw new InvalidDataException($"GLB chunk {chunk} at byte {at} has no room for its 8-byte header.");
            }

            var chunkLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);
            var type = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 4)..]);
            if (chunkLength % 4 != 0)
            {
                throw new InvalidDataException($"GLB chunk {chunk} is {chunkLength} bytes long, not a multiple of 4.");
            }

            if (chunkLength > (uint)(bytes.Length - at - 8))
            {
                throw new InvalidDataException($"GLB chunk {chunk} claims {chunkLength} bytes, past the end of the file.");
            }

            var data = file.Slice(at + 8, (int)chunkLength);
            if (chunk == 0)
            {
                if (type != JsonChunk)
                {
                    throw new InvalidDataException("The first GLB chunk is not JSON.");
                }

                if (chunkLength == 0)
                {
                    throw new InvalidDataException("The GLB's JSON chunk is empty.");
                }

                json = data;
            }
            else if (type == JsonChunk)
            {
                throw new InvalidDataException("The GLB has a second JSON chunk.");
            }
            else if (type == BinChunk)
            {
                if (chunk != 1)
                {
                    throw new InvalidDataException("The GLB's BIN chunk must be its second chunk, and there may be only one.");
                }

                bin = data;
            }

            // Chunks of other types may follow; the spec says to skip them.
            at += 8 + (int)chunkLength;
            chunk++;
        }

        return (json!.Value, bin);
    }

    private static void CheckAssetAndExtensions(GltfRoot root)
    {
        var version = root.Asset?.Version;
        if (version is null || !version.StartsWith("2.", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"asset.version is '{version}'; only glTF 2.x is supported.");
        }

        if (root.Asset!.MinVersion is { } minVersion && minVersion != "2.0")
        {
            throw new InvalidDataException($"asset.minVersion is '{minVersion}'; this reader knows glTF 2.0.");
        }

        foreach (var required in root.ExtensionsRequired ?? [])
        {
            if (required is null || root.ExtensionsUsed?.Contains(required) != true)
            {
                throw new InvalidDataException($"extensionsRequired names '{required}', which extensionsUsed does not list.");
            }

            if (required == "KHR_draco_mesh_compression")
            {
                throw new InvalidDataException(
                    "The model needs Draco (KHR_draco_mesh_compression), which is not supported. Export it without Draco, or compress it with meshopt (gltfpack -c) instead.");
            }

            if (!Supported.Contains(required))
            {
                throw new InvalidDataException($"The model needs the extension '{required}', which is not supported.");
            }
        }
    }

    private ReadOnlyMemory<byte>?[] ReadBuffers(ReadOnlyMemory<byte>? bin, Func<string, ReadOnlyMemory<byte>> externalBuffer)
    {
        var buffers = Root.Buffers ?? [];
        var data = new ReadOnlyMemory<byte>?[buffers.Length];
        for (var i = 0; i < buffers.Length; i++)
        {
            var buffer = buffers[i] ?? throw new InvalidDataException($"buffers[{i}] is null.");
            if (buffer.ByteLength < 1)
            {
                throw new InvalidDataException($"buffers[{i}].byteLength is {buffer.ByteLength}; it must be at least 1.");
            }

            ReadOnlyMemory<byte> bytes;
            if (IsFallback(buffer))
            {
                // Holds no data the importer needs: every view on it is meshopt-compressed. Not fetched.
                continue;
            }
            else if (buffer.Uri is null)
            {
                bytes = i == 0 && bin is { } chunk
                    ? chunk
                    : throw new InvalidDataException($"buffers[{i}] has no uri and is not the GLB's BIN chunk (only buffers[0] of a GLB with a BIN chunk may be).");
            }
            else if (buffer.Uri.StartsWith("data:", StringComparison.Ordinal))
            {
                bytes = DecodeDataUri(buffer.Uri, $"buffers[{i}]");
            }
            else
            {
                bytes = externalBuffer(Uri.UnescapeDataString(buffer.Uri));
            }

            if (bytes.Length < buffer.ByteLength)
            {
                throw new InvalidDataException($"buffers[{i}].byteLength is {buffer.ByteLength}, but its data holds {bytes.Length} bytes.");
            }

            data[i] = bytes[..(int)buffer.ByteLength];
        }

        return data;
    }

    private ReadOnlyMemory<byte> DecodeDataUri(string uri, string what)
    {
        var comma = uri.IndexOf(',', StringComparison.Ordinal);
        if (comma < 0 || !uri.AsSpan(0, comma).EndsWith(";base64", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"{what} has a data URI that is not base64.");
        }

        var payload = uri.AsSpan(comma + 1);
        var length = (payload.Length / 4 * 3) + 3;
        if ((_decoded += length) > _maxDecoded)
        {
            throw new InvalidDataException($"{what}'s data URI takes the model past {_maxDecoded} decoded bytes.");
        }

        var bytes = new byte[length];
        if (!Convert.TryFromBase64Chars(payload, bytes, out var written))
        {
            throw new InvalidDataException($"{what} has a data URI that is not valid base64.");
        }

        return bytes.AsMemory(0, written);
    }

    private void ReadViews(ReadOnlyMemory<byte>?[] buffers)
    {
        var views = Root.BufferViews ?? [];
        var buffersJson = Root.Buffers ?? [];
        for (var i = 0; i < views.Length; i++)
        {
            var view = views[i] ?? throw new InvalidDataException($"bufferViews[{i}] is null.");
            var buffer = Index(view.Buffer, buffersJson.Length, $"bufferViews[{i}].buffer");
            if (view.ByteOffset < 0 || view.ByteLength < 1 || view.ByteOffset > buffersJson[buffer].ByteLength
                || view.ByteLength > buffersJson[buffer].ByteLength - view.ByteOffset)
            {
                throw new InvalidDataException(
                    $"bufferViews[{i}] (byteOffset {view.ByteOffset}, byteLength {view.ByteLength}) lies outside buffers[{buffer}] ({buffersJson[buffer].ByteLength} bytes).");
            }

            if (view.ByteStride is { } stride && (stride < 4 || stride > 252 || stride % 4 != 0 || stride > view.ByteLength))
            {
                throw new InvalidDataException($"bufferViews[{i}].byteStride is {stride}; it must be a multiple of 4 from 4 to 252, within the view.");
            }

            var meshopt = view.Extensions?.ExtMeshopt ?? view.Extensions?.KhrMeshopt;
            if (meshopt is not null)
            {
                _views[i] = Decode(i, view, meshopt, view.Extensions!.KhrMeshopt is not null && view.Extensions.ExtMeshopt is null, buffers);
            }
            else if (buffers[buffer] is { } data)
            {
                _views[i] = data.Slice((int)view.ByteOffset, (int)view.ByteLength);
            }
            else
            {
                throw new InvalidDataException($"bufferViews[{i}] reads buffers[{buffer}], a meshopt fallback buffer with no data, but is not meshopt-compressed.");
            }
        }
    }

    private unsafe ReadOnlyMemory<byte> Decode(int index, GltfBufferView view, GltfMeshoptView meshopt, bool khr, ReadOnlyMemory<byte>?[] buffers)
    {
        var what = $"bufferViews[{index}]'s meshopt compression";
        var buffer = Index(meshopt.Buffer, buffers.Length, $"{what}: buffer");
        if (buffers[buffer] is not { } source)
        {
            throw new InvalidDataException($"{what} reads buffers[{buffer}], which has no data.");
        }

        if (meshopt.ByteOffset < 0 || meshopt.ByteLength < 0 || meshopt.ByteOffset > source.Length || meshopt.ByteLength > source.Length - meshopt.ByteOffset)
        {
            throw new InvalidDataException($"{what} (byteOffset {meshopt.ByteOffset}, byteLength {meshopt.ByteLength}) lies outside buffers[{buffer}].");
        }

        var stride = meshopt.ByteStride;
        var count = meshopt.Count;
        var (validStride, validFilter) = meshopt.Mode switch
        {
            "ATTRIBUTES" => (stride is > 0 and <= 256 && stride % 4 == 0, meshopt.Filter switch
            {
                "NONE" => true,
                "OCTAHEDRAL" => stride is 4 or 8,
                "QUATERNION" => stride == 8,
                "EXPONENTIAL" => true,
                "COLOR" => khr && stride is 4 or 8,
                _ => false,
            }),
            "TRIANGLES" => (stride is 2 or 4 && count % 3 == 0, meshopt.Filter == "NONE"),
            "INDICES" => (stride is 2 or 4, meshopt.Filter == "NONE"),
            _ => throw new InvalidDataException($"{what} has mode '{meshopt.Mode}'; it must be ATTRIBUTES, TRIANGLES or INDICES."),
        };
        if (!validStride || count < 1)
        {
            throw new InvalidDataException($"{what} has byteStride {stride} and count {count}, which mode {meshopt.Mode} does not allow.");
        }

        if (!validFilter)
        {
            throw new InvalidDataException($"{what} has filter '{meshopt.Filter}', which mode {meshopt.Mode} with byteStride {stride} does not allow.");
        }

        var length = (long)stride * count;
        if (length != view.ByteLength)
        {
            throw new InvalidDataException($"{what} decodes {count} × {stride} bytes, but the view is {view.ByteLength} bytes long.");
        }

        if ((_decoded += length) > _maxDecoded)
        {
            throw new InvalidDataException($"{what} takes the model past {_maxDecoded} decoded bytes.");
        }

        var output = new byte[length];
        var input = source.Slice((int)meshopt.ByteOffset, (int)meshopt.ByteLength);
        int result;
        fixed (byte* to = output)
        fixed (byte* from = input.Span)
        {
            var size = (Brutal.ByteSize64)input.Length;
            result = meshopt.Mode switch
            {
                "ATTRIBUTES" => MeshOptimizer.DecodeVertexBuffer(to, count, (Brutal.ByteSize64)stride, from, size),
                "TRIANGLES" => MeshOptimizer.DecodeIndexBuffer(to, count, (Brutal.ByteSize64)stride, from, size),
                _ => MeshOptimizer.DecodeIndexSequence(to, count, (Brutal.ByteSize64)stride, from, size),
            };
            if (result == 0)
            {
                switch (meshopt.Filter)
                {
                    case "OCTAHEDRAL":
                        MeshOptimizer.DecodeFilterOct(to, count, (Brutal.ByteSize64)stride);
                        break;
                    case "QUATERNION":
                        MeshOptimizer.DecodeFilterQuat(to, count, (Brutal.ByteSize64)stride);
                        break;
                    case "EXPONENTIAL":
                        MeshOptimizer.DecodeFilterExp(to, count, (Brutal.ByteSize64)stride);
                        break;
                    case "COLOR":
                        MeshOptimizer.DecodeFilterColor(to, count, (Brutal.ByteSize64)stride);
                        break;
                }
            }
        }

        if (result != 0)
        {
            throw new InvalidDataException($"{what} does not decode (meshoptimizer error {result}): the data is damaged or of a newer version.");
        }

        return output;
    }

    private void CheckAccessors()
    {
        var accessors = Root.Accessors ?? [];
        var views = Root.BufferViews ?? [];
        var withoutData = 0L;
        for (var i = 0; i < accessors.Length; i++)
        {
            var a = accessors[i] ?? throw new InvalidDataException($"accessors[{i}] is null.");
            var what = $"accessors[{i}]";
            var size = ComponentSize(a.ComponentType);
            if (size == 0)
            {
                throw new InvalidDataException($"{what}.componentType {a.ComponentType} is not one of 5120 to 5123, 5125 or 5126.");
            }

            var components = a.Type is null ? 0 : ComponentsOf(a.Type);
            if (components == 0)
            {
                throw new InvalidDataException($"{what}.type '{a.Type}' is not SCALAR, VEC2 to VEC4 or MAT2 to MAT4.");
            }

            if (a.Count < 1 || a.Count > MaxAccessorCount)
            {
                throw new InvalidDataException($"{what}.count is {a.Count}; it must be 1 to {MaxAccessorCount}.");
            }

            if (a.BufferView is null && (withoutData += a.Count) > MaxElementsWithoutData)
            {
                throw new InvalidDataException(
                    $"The accessors without a bufferView hold more than {MaxElementsWithoutData} elements once {what} is added; give large accessors their data.");
            }

            if (a.Normalized && a.ComponentType is 5125 or 5126)
            {
                throw new InvalidDataException($"{what} is normalized, which only byte and short components may be.");
            }

            var elementSize = ElementSize(a.Type!, size);
            if (a.BufferView is null)
            {
                if (a.ByteOffset is not (null or 0))
                {
                    throw new InvalidDataException($"{what} has a byteOffset but no bufferView.");
                }
            }
            else
            {
                var view = Index(a.BufferView, views.Length, $"{what}.bufferView");
                var offset = a.ByteOffset ?? 0;
                var stride = views[view].ByteStride ?? elementSize;
                if (offset < 0 || offset % size != 0 || views[view].ByteOffset % size != 0)
                {
                    throw new InvalidDataException($"{what} starts at byte {offset} of its view (at {views[view].ByteOffset}), not aligned to its {size}-byte components.");
                }

                if (stride < elementSize || stride % size != 0)
                {
                    throw new InvalidDataException($"{what}'s view has byteStride {stride}, less than its {elementSize}-byte elements or not a multiple of its components.");
                }

                if (offset > _views[view].Length || ((long)stride * (a.Count - 1)) + elementSize > _views[view].Length - offset)
                {
                    throw new InvalidDataException(
                        $"{what} ({a.Count} elements of {elementSize} bytes every {stride}, from byte {offset}) runs past the end of bufferViews[{view}] ({_views[view].Length} bytes).");
                }
            }

            if (a.Sparse is { } sparse)
            {
                CheckSparse(what, a, sparse, size, elementSize);
            }
        }
    }

    private void CheckSparse(string what, GltfAccessor accessor, GltfSparse sparse, int size, int elementSize)
    {
        var views = Root.BufferViews ?? [];
        if (sparse.Count < 1 || sparse.Count > accessor.Count)
        {
            throw new InvalidDataException($"{what}.sparse.count is {sparse.Count}; it must be 1 to the accessor's {accessor.Count}.");
        }

        if (sparse.Indices is not { } indices || sparse.Values is not { } values)
        {
            throw new InvalidDataException($"{what}.sparse needs indices and values.");
        }

        var indexSize = indices.ComponentType switch { 5121 => 1, 5123 => 2, 5125 => 4, _ => 0 };
        if (indexSize == 0)
        {
            throw new InvalidDataException($"{what}.sparse.indices.componentType {indices.ComponentType} is not 5121, 5123 or 5125.");
        }

        var indexView = Index(indices.BufferView, views.Length, $"{what}.sparse.indices.bufferView");
        var valueView = Index(values.BufferView, views.Length, $"{what}.sparse.values.bufferView");
        if (views[indexView].ByteStride is not null || views[valueView].ByteStride is not null)
        {
            throw new InvalidDataException($"{what}.sparse reads a view with a byteStride; sparse data is tightly packed.");
        }

        CheckRange(what + ".sparse.indices", indices.ByteOffset, indexSize, (long)sparse.Count * indexSize, _views[indexView].Length);
        CheckRange(what + ".sparse.values", values.ByteOffset, size, (long)sparse.Count * elementSize, _views[valueView].Length);
        var previous = -1L;
        for (var i = 0; i < sparse.Count; i++)
        {
            long index = SparseIndex(sparse, i);
            if (index <= previous || index >= accessor.Count)
            {
                throw new InvalidDataException($"{what}.sparse index {i} is {index}; indices must increase strictly and stay below {accessor.Count}.");
            }

            previous = index;
        }
    }

    private static void CheckRange(string what, long offset, int alignment, long length, int viewLength)
    {
        if (offset < 0 || offset % alignment != 0 || offset > viewLength || length > viewLength - offset)
        {
            throw new InvalidDataException($"{what} ({length} bytes from byte {offset}) is misaligned or runs past its view ({viewLength} bytes).");
        }
    }

    private int SparseIndex(GltfSparse sparse, int i)
    {
        var indices = sparse.Indices!;
        var data = _views[indices.BufferView!.Value].Span[(int)indices.ByteOffset..];
        return (int)Math.Min(Unsigned(data[(i * ComponentSize(indices.ComponentType))..], indices.ComponentType), int.MaxValue);
    }

    private void CheckMeshes()
    {
        var accessors = Length(Root.Accessors);
        var meshes = Root.Meshes ?? [];
        for (var m = 0; m < meshes.Length; m++)
        {
            var mesh = meshes[m] ?? throw new InvalidDataException($"meshes[{m}] is null.");
            if (mesh.Primitives is not { Length: > 0 } primitives)
            {
                throw new InvalidDataException($"meshes[{m}] has no primitives.");
            }

            for (var p = 0; p < primitives.Length; p++)
            {
                var primitive = primitives[p] ?? throw new InvalidDataException($"meshes[{m}].primitives[{p}] is null.");
                var what = $"meshes[{m}].primitives[{p}]";
                if (primitive.Attributes is not { Count: > 0 } attributes)
                {
                    throw new InvalidDataException($"{what} has no attributes.");
                }

                var count = -1;
                foreach (var (name, accessor) in attributes)
                {
                    Index(accessor, accessors, $"{what}.attributes.{name}");
                    if (count >= 0 && Count(accessor) != count)
                    {
                        throw new InvalidDataException($"{what}'s attributes have different counts ({count} and {Count(accessor)}).");
                    }

                    count = Count(accessor);
                }

                if (primitive.Indices is { } indices)
                {
                    Index(indices, accessors, $"{what}.indices");
                    var a = Root.Accessors![indices];
                    if (a.Type != "SCALAR" || a.ComponentType is not (5121 or 5123 or 5125) || a.Normalized
                        || (a.BufferView is { } view && Root.BufferViews![view].ByteStride is not null))
                    {
                        throw new InvalidDataException($"{what}.indices must be an unnormalized SCALAR of 5121, 5123 or 5125 on a view without byteStride.");
                    }
                }

                if (primitive.Material is { } material)
                {
                    Index(material, Length(Root.Materials), $"{what}.material");
                }

                if (primitive.Mode is < 0 or > 6)
                {
                    throw new InvalidDataException($"{what}.mode is {primitive.Mode}; it must be 0 to 6.");
                }
            }
        }
    }

    private void CheckNodesAndScenes()
    {
        var nodes = Root.Nodes ?? [];
        Array.Fill(_parents, -1);
        for (var n = 0; n < nodes.Length; n++)
        {
            var node = nodes[n] ?? throw new InvalidDataException($"nodes[{n}] is null.");
            if (node.Mesh is { } mesh)
            {
                Index(mesh, Length(Root.Meshes), $"nodes[{n}].mesh");
            }

            if (node.Matrix is not null && (node.Translation ?? node.Rotation ?? node.Scale) is not null)
            {
                throw new InvalidDataException($"nodes[{n}] has both a matrix and translation, rotation or scale.");
            }

            if (!HasLength(node.Matrix, 16) || !HasLength(node.Translation, 3) || !HasLength(node.Rotation, 4) || !HasLength(node.Scale, 3))
            {
                throw new InvalidDataException($"nodes[{n}] has a matrix, translation, rotation or scale of the wrong length, or one that is not finite.");
            }

            foreach (var child in node.Children ?? [])
            {
                Index(child, nodes.Length, $"nodes[{n}].children");
                if (_parents[child] >= 0 || child == n)
                {
                    throw new InvalidDataException($"nodes[{child}] has two parents or is its own child; nodes must form trees.");
                }

                _parents[child] = n;
            }
        }

        // Every node with one parent at most: a loop is then a ring no root reaches. Walk down from the roots, with a
        // stack rather than recursion, and any node not reached is in a loop.
        var reached = new bool[nodes.Length];
        var stack = new Stack<int>();
        for (var n = 0; n < nodes.Length; n++)
        {
            if (_parents[n] < 0)
            {
                stack.Push(n);
            }
        }

        while (stack.TryPop(out var n))
        {
            reached[n] = true;
            foreach (var child in nodes[n].Children ?? [])
            {
                stack.Push(child);
            }
        }

        var unreached = Array.IndexOf(reached, false);
        if (unreached >= 0)
        {
            throw new InvalidDataException($"nodes[{unreached}] is in a loop of children; nodes must form trees.");
        }

        var scenes = Root.Scenes ?? [];
        if (Root.Scene is { } scene)
        {
            Index(scene, scenes.Length, "scene");
        }

        for (var s = 0; s < scenes.Length; s++)
        {
            foreach (var node in (scenes[s] ?? throw new InvalidDataException($"scenes[{s}] is null.")).Nodes ?? [])
            {
                Index(node, nodes.Length, $"scenes[{s}].nodes");
                if (_parents[node] >= 0)
                {
                    throw new InvalidDataException($"scenes[{s}] lists nodes[{node}], which is not a root.");
                }
            }
        }
    }

    // An optional vector: absent (null) or of the length with finite values.
    private static bool HasLength(float[]? values, int length) =>
        values is null || IsVector(values, length);

    // A vector with a spec default: null only when the JSON says null, which the spec does not allow.
    private static bool IsVector([NotNullWhen(true)] float[]? values, int length) =>
        values is not null && values.Length == length && Array.TrueForAll(values, float.IsFinite);

    private void CheckMaterialsAndTextures()
    {
        var textures = Root.Textures ?? [];
        var images = Root.Images ?? [];
        var materials = Root.Materials ?? [];
        for (var m = 0; m < materials.Length; m++)
        {
            var material = materials[m] ?? throw new InvalidDataException($"materials[{m}] is null.");
            var what = $"materials[{m}]";
            var pbr = material.PbrMetallicRoughness;
            CheckTextureInfo(pbr?.BaseColorTexture, textures.Length, what);
            CheckTextureInfo(pbr?.MetallicRoughnessTexture, textures.Length, what);
            CheckTextureInfo(material.NormalTexture, textures.Length, what);
            CheckTextureInfo(material.OcclusionTexture, textures.Length, what);
            CheckTextureInfo(material.EmissiveTexture, textures.Length, what);
            if ((pbr is not null && (!IsVector(pbr.BaseColorFactor, 4) || !float.IsFinite(pbr.MetallicFactor) || !float.IsFinite(pbr.RoughnessFactor)))
                || !IsVector(material.EmissiveFactor, 3)
                || material.AlphaMode is not ("OPAQUE" or "MASK" or "BLEND")
                || !float.IsFinite(material.AlphaCutoff)
                || material.Extensions?.EmissiveStrength is { EmissiveStrength: var strength } && !(strength >= 0 && float.IsFinite(strength)))
            {
                throw new InvalidDataException($"{what} has a factor of the wrong length or not finite, or an unknown alphaMode.");
            }
        }

        for (var t = 0; t < textures.Length; t++)
        {
            var texture = textures[t] ?? throw new InvalidDataException($"textures[{t}] is null.");
            if (texture.Sampler is { } sampler)
            {
                Index(sampler, Length(Root.Samplers), $"textures[{t}].sampler");
            }

            if (texture.Source is { } source)
            {
                Index(source, images.Length, $"textures[{t}].source");
            }

            if (texture.Extensions?.Basisu is { } basisu)
            {
                Index(basisu.Source, images.Length, $"textures[{t}].extensions.KHR_texture_basisu.source");
            }
            else if (texture.Source is null)
            {
                throw new InvalidDataException($"textures[{t}] has no source image.");
            }
        }

        var samplers = Root.Samplers ?? [];
        for (var i = 0; i < samplers.Length; i++)
        {
            var sampler = samplers[i] ?? throw new InvalidDataException($"samplers[{i}] is null.");
            if (!MeshFile.IsValidSampler(sampler.MagFilter, sampler.MinFilter, sampler.WrapS, sampler.WrapT))
            {
                throw new InvalidDataException(
                    $"samplers[{i}] has magFilter {sampler.MagFilter}, minFilter {sampler.MinFilter}, wrapS {sampler.WrapS} and wrapT {sampler.WrapT}; one is not a glTF value.");
            }
        }

        for (var i = 0; i < images.Length; i++)
        {
            var image = images[i] ?? throw new InvalidDataException($"images[{i}] is null.");
            if (image.BufferView is { } view)
            {
                Index(view, _views.Length, $"images[{i}].bufferView");
                if (image.MimeType is null || image.Uri is not null)
                {
                    throw new InvalidDataException($"images[{i}] reads a bufferView, so it needs a mimeType and no uri.");
                }
            }
            else if (image.Uri is null)
            {
                throw new InvalidDataException($"images[{i}] has neither a uri nor a bufferView.");
            }
        }
    }

    private static void CheckTextureInfo(GltfTextureInfo? info, int textures, string what)
    {
        if (info is null)
        {
            return;
        }

        Index(info.Index, textures, $"{what}'s texture index");
        var transform = info.Extensions?.TextureTransform;
        var texCoord = transform?.TexCoord ?? info.TexCoord;
        if (texCoord < 0 || !float.IsFinite(info.Scale) || !float.IsFinite(info.Strength)
            || (transform is not null && (!IsVector(transform.Offset, 2) || !IsVector(transform.Scale, 2) || !float.IsFinite(transform.Rotation))))
        {
            throw new InvalidDataException($"{what} has a texture with a negative texCoord or a transform of the wrong shape.");
        }
    }

    private static int Index(int? index, int count, string what) =>
        index is { } i && i >= 0 && i < count
            ? i
            : throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"{what} is {(index is null ? "missing" : index)}; it must name one of {count}."));

    private static int ComponentSize(int componentType) => componentType switch
    {
        5120 or 5121 => 1,
        5122 or 5123 => 2,
        5125 or 5126 => 4,
        _ => 0,
    };

    private static int ComponentsOf(string type) => type switch
    {
        "SCALAR" => 1,
        "VEC2" => 2,
        "VEC3" => 3,
        "VEC4" or "MAT2" => 4,
        "MAT3" => 9,
        "MAT4" => 16,
        _ => 0,
    };

    // Matrix columns start on 4-byte boundaries, so 1- and 2-byte MAT2 and MAT3 elements carry padding.
    private static int ElementSize(string type, int size) => (type, size) switch
    {
        ("MAT2", 1) => 8,
        ("MAT3", 1) => 12,
        ("MAT3", 2) => 24,
        _ => ComponentsOf(type) * size,
    };

    private static float Component(ReadOnlySpan<byte> data, int componentType, bool normalized) => componentType switch
    {
        5126 => BinaryPrimitives.ReadSingleLittleEndian(data),
        5120 => normalized ? Math.Max((sbyte)data[0] / 127f, -1f) : (sbyte)data[0],
        5121 => normalized ? data[0] / 255f : data[0],
        5122 => normalized ? Math.Max(BinaryPrimitives.ReadInt16LittleEndian(data) / 32767f, -1f) : BinaryPrimitives.ReadInt16LittleEndian(data),
        5123 => normalized ? BinaryPrimitives.ReadUInt16LittleEndian(data) / 65535f : BinaryPrimitives.ReadUInt16LittleEndian(data),
        _ => BinaryPrimitives.ReadUInt32LittleEndian(data),
    };

    private static uint Unsigned(ReadOnlySpan<byte> data, int componentType) => componentType switch
    {
        5121 => data[0],
        5123 => BinaryPrimitives.ReadUInt16LittleEndian(data),
        _ => BinaryPrimitives.ReadUInt32LittleEndian(data),
    };
}
