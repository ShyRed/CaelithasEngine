using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Cook;
using CaelithasEngine.Cook.Clips;
using CaelithasEngine.Cook.Gltf;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Fuzz;

/// <summary>A parser fed bytes AFL++ chose. Any exception it lets escape is a crash AFL records.</summary>
internal delegate void FuzzTarget(ReadOnlySpan<byte> input);

/// <summary>
/// The fuzz targets, by the name the nightly job passes. Each runs a parser exactly as the engine does on bytes from
/// disk: a parser reports damage as a result (false, a problem string), so every exception is a bug. The glTF importer
/// is the exception: it refuses a damaged model with <see cref="InvalidDataException"/>, which is not a crash.
/// </summary>
internal static class FuzzTargets
{
    // Decoding a level allocates its uncompressed length; bigger claims are checked but not decoded.
    private const long MaxDecodedLevel = 4 << 20;

    // A model may decode this much and cook this many vertices; a damaged count must not allocate gigabytes.
    private const long MaxDecodedModelBytes = 16 << 20;
    private const int MaxModelElements = 1 << 16;

    private static readonly AssetName ModelName = AssetName.Parse("fuzz/model.gltf");

    // The gltf-accessors target's model: a sparse, textured triangle whose buffer, accessors.bin, is the input.
    private static readonly byte[] AccessorModel = ReadResource("gltf-accessors.gltf");

    public static IEnumerable<string> Names => ["pack", "ktx2", "ogg", "mesh", "glb", "gltf", "gltf-accessors", "bvh"];

    public static bool TryGet(string name, [NotNullWhen(true)] out FuzzTarget? target)
    {
        target = name switch
        {
            "pack" => PackTableOfContents,
            "ktx2" => Ktx2Header,
            "ogg" => OggPages,
            "mesh" => CookedMesh,
            "glb" or "gltf" => GltfModel, // one parser, two seed sets: GLB chunks, and JSON
            "gltf-accessors" => GltfAccessors,
            "bvh" => Recording,
            _ => null,
        };
        return target is not null;
    }

    /// <summary>A whole Pack file: the header, then the Zstandard table of contents it points at.</summary>
    public static void PackTableOfContents(ReadOnlySpan<byte> input)
    {
        if (input.Length < PackFormat.HeaderLength
            || !PackFormat.TryReadHeader(input[..PackFormat.HeaderLength], input.Length, out var layout, out _))
        {
            return;
        }

        PackFormat.TryReadIndex(layout, input.Slice((int)layout.TocOffset, layout.TocStoredLength), out _, out _, out _);
    }

    /// <summary>A whole KTX2 file: the header and level index, then every level decoded on its own.</summary>
    public static void Ktx2Header(ReadOnlySpan<byte> input)
    {
        Span<Ktx2Level> levels = stackalloc Ktx2Level[Ktx2File.MaxLevels];
        if (!Ktx2File.TryReadHeader(input[..Math.Min(input.Length, Ktx2File.MaxIndexLength)], input.Length, out var header, levels, out _))
        {
            return;
        }

        for (var i = 0; i < header.Levels; i++)
        {
            var level = levels[i];
            if (level.UncompressedLength <= MaxDecodedLevel)
            {
                Ktx2File.TryDecodeLevel(header, level, input.Slice((int)level.Offset, (int)level.Length), new byte[level.UncompressedLength], out _);
            }
        }
    }

    /// <summary>A whole cooked mesh, then every section a loader reads, which must lie inside the input.</summary>
    public static void CookedMesh(ReadOnlySpan<byte> input)
    {
        if (!MeshFile.TryRead(input, out var header, out _))
        {
            return;
        }

        _ = MeshFile.Vertices(input, header);
        _ = MeshFile.Indices(input, header);
        _ = MeshFile.Submeshes(input, header);
        _ = MeshFile.Meshlets(input, header);
        _ = MeshFile.MeshletVertices(input, header);
        _ = MeshFile.MeshletTriangles(input, header);
        _ = MeshFile.Materials(input, header);
        foreach (var texture in MeshFile.Textures(input, header))
        {
            _ = MeshFile.TextureName(input, header, texture);
        }
    }

    /// <summary>A whole glTF model, GLB or JSON, imported and cooked: its only buffers are embedded.</summary>
    public static void GltfModel(ReadOnlySpan<byte> input) => ImportModel(input.ToArray(), null);

    /// <summary>The bytes of a fixed model's buffer: its accessors, sparse ones included, read and cooked.</summary>
    public static void GltfAccessors(ReadOnlySpan<byte> input) => ImportModel(AccessorModel, input.ToArray());

    /// <summary>A whole recording, read and cooked into a clip of its best stride.</summary>
    public static void Recording(ReadOnlySpan<byte> input)
    {
        var name = AssetName.Parse("fuzz/walk.bvh");
        try
        {
            new ClipImporter().Import(
                new ImportSource(AssetName.Parse("fuzz/moves.clips"), "{ \"source\": \"walk.bvh\", \"clips\": { \"walk\": { \"stride\": true } } }"u8.ToArray(), "clips")
                {
                    Dependencies = new Dictionary<AssetName, ReadOnlyMemory<byte>> { [name] = input.ToArray() },
                },
                new ImportOutput());
        }
        catch (InvalidDataException)
        {
            // Refused: what a damaged recording must do.
        }
    }

    private static void ImportModel(byte[] model, byte[]? buffer)
    {
        try
        {
            GltfImporter.Import(
                ModelName,
                model,
                uri => uri == "accessors.bin" && buffer is not null ? buffer : throw new InvalidDataException($"No buffer '{uri}'."),
                uri => GltfImporter.Resolve(ModelName, uri),
                new ImportOutput(),
                MaxDecodedModelBytes,
                MaxModelElements,
                static (_, bytes, _) => bytes.ToArray()); // the reader is the target; stb_image and the encoders are not ours
        }
        catch (InvalidDataException)
        {
            // Refused: what a damaged model must do.
        }
    }

    private static byte[] ReadResource(string name)
    {
        using var stream = typeof(FuzzTargets).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The harness lacks its resource '{name}'.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
    /// <summary>A whole Ogg Vorbis file: every page and the identification header, as Cook checks a sound.</summary>
    public static void OggPages(ReadOnlySpan<byte> input) => OggVorbisFile.TryReadInfo(input, out _, out _);
}
