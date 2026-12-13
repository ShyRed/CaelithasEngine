using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CaelithasEngine.Core.Assets;

/// <summary>A vertex of a cooked mesh: 64 bytes, every attribute at full precision.</summary>
/// <param name="Position">The position, in metres, in the mesh's own axes (glTF's: +Y up, front faces +Z).</param>
/// <param name="Normal">The unit normal.</param>
/// <param name="Tangent">The unit tangent in xyz and the bitangent's sign (+1 or −1) in w; all zero without one.</param>
/// <param name="TexCoord0">The first texture coordinate set, (0, 0) at the image's top-left.</param>
/// <param name="TexCoord1">The second set, zero if the source has none.</param>
/// <param name="Color">The vertex colour, linear RGBA8 (R in the low byte); opaque white if the source has none.</param>
/// <param name="Reserved">Zero; pads the vertex to 64 bytes.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshFileVertex(
    Vector3 Position, Vector3 Normal, Vector4 Tangent, Vector2 TexCoord0, Vector2 TexCoord1, uint Color, uint Reserved);

/// <summary>One draw of a cooked mesh: a range of its triangles with one material, and their meshlets.</summary>
/// <param name="FirstIndex">The first index, into <see cref="MeshFile.Indices"/>.</param>
/// <param name="IndexCount">Three per triangle.</param>
/// <param name="FirstMeshlet">The first meshlet, into <see cref="MeshFile.Meshlets"/>.</param>
/// <param name="MeshletCount">Its meshlets, which hold exactly its triangles.</param>
/// <param name="Material">Into <see cref="MeshFile.Materials"/>, or <see cref="NoMaterial"/> for the default material.</param>
/// <param name="Reserved0">Zero.</param>
/// <param name="Reserved1">Zero.</param>
/// <param name="Reserved2">Zero.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshFileSubmesh(
    uint FirstIndex, uint IndexCount, uint FirstMeshlet, uint MeshletCount, uint Material, uint Reserved0, uint Reserved1, uint Reserved2)
{
    /// <summary>The <see cref="Material"/> of a submesh drawn with the default material: white, rough, not metallic.</summary>
    public const uint NoMaterial = uint.MaxValue;
}

/// <summary>
/// A meshlet: up to <see cref="MeshFile.MaxMeshletVertices"/> vertices and <see cref="MeshFile.MaxMeshletTriangles"/>
/// triangles, with bounds for culling a cluster at a time. Built for mesh shaders and cluster culling to come.
/// </summary>
/// <param name="VertexOffset">Its first entry in <see cref="MeshFile.MeshletVertices"/>.</param>
/// <param name="TriangleOffset">Its first byte in <see cref="MeshFile.MeshletTriangles"/>: three local vertex numbers a triangle.</param>
/// <param name="VertexCount">Its vertices.</param>
/// <param name="TriangleCount">Its triangles.</param>
/// <param name="Sphere">Its bounding sphere: centre in xyz, radius in w.</param>
/// <param name="ConeApex">The apex of its normal cone in xyz; w is zero.</param>
/// <param name="Cone">The normal cone's axis in xyz and cutoff in w: the meshlet faces away when <c>dot(normalize(apex − eye), axis) ≥ cutoff</c>.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshFileMeshlet(
    uint VertexOffset, uint TriangleOffset, uint VertexCount, uint TriangleCount, Vector4 Sphere, Vector4 ConeApex, Vector4 Cone);

/// <summary>How a material's alpha is used, as glTF's <c>alphaMode</c>.</summary>
public enum MeshFileAlphaMode : uint
{
    /// <summary>Alpha is ignored.</summary>
    Opaque = 0,

    /// <summary>A pixel is drawn when its alpha is at least the cutoff, otherwise discarded.</summary>
    Mask = 1,

    /// <summary>Alpha blends over what is behind.</summary>
    Blend = 2,
}

/// <summary>A texture a material samples: an image and how it reads.</summary>
/// <param name="NameOffset">The image's Asset name: its first byte in <see cref="MeshFile.Strings"/>.</param>
/// <param name="NameLength">The name's length in bytes, UTF-8.</param>
/// <param name="MagFilter">glTF's <c>magFilter</c>, 0 if the source leaves it to the renderer.</param>
/// <param name="MinFilter">glTF's <c>minFilter</c>, 0 if the source leaves it to the renderer.</param>
/// <param name="WrapS">glTF's <c>wrapS</c>: 33071 clamp, 33648 mirrored repeat, 10497 repeat.</param>
/// <param name="WrapT">glTF's <c>wrapT</c>.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshFileTexture(uint NameOffset, uint NameLength, ushort MagFilter, ushort MinFilter, ushort WrapS, ushort WrapT);

/// <summary>One texture slot of a material: which texture, which coordinate set, and its <c>KHR_texture_transform</c>.</summary>
/// <param name="Texture">Into <see cref="MeshFile.Textures"/>, or −1 for none.</param>
/// <param name="TexCoord">The texture coordinate set, 0 or 1.</param>
/// <param name="Offset">Added to the coordinates after rotation and scale.</param>
/// <param name="Rotation">Radians, counter-clockwise in UV space.</param>
/// <param name="Scale">Multiplies the coordinates first.</param>
/// <param name="Reserved">Zero.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshFileTextureSlot(int Texture, uint TexCoord, Vector2 Offset, float Rotation, Vector2 Scale, uint Reserved)
{
    /// <summary>No texture: the factors alone.</summary>
    public static MeshFileTextureSlot None => new(-1, 0, Vector2.Zero, 0, Vector2.One, 0);
}

/// <summary>
/// A cooked material: glTF 2.0 metallic-roughness with emissive strength and texture transforms, as surface data
/// apart from the Shading Preset that lights it (docs/design/rendering.md, "Materials").
/// </summary>
/// <param name="BaseColor">Linear RGBA factor, multiplied with the base colour texture.</param>
/// <param name="Emissive">Linear emitted colour factor in xyz; w is <c>KHR_materials_emissive_strength</c> (1 without it).</param>
/// <param name="Metallic">Metalness factor, multiplied with the metallic-roughness texture's B channel.</param>
/// <param name="Roughness">Roughness factor, multiplied with its G channel.</param>
/// <param name="NormalScale">Scales the normal texture's X and Y.</param>
/// <param name="OcclusionStrength">How much the occlusion texture's R channel darkens, 0 to 1.</param>
/// <param name="AlphaCutoff">The cutoff for <see cref="MeshFileAlphaMode.Mask"/>.</param>
/// <param name="AlphaMode">How alpha is used.</param>
/// <param name="DoubleSided">1 if back faces are drawn and lit with flipped normals, else 0.</param>
/// <param name="Reserved">Zero.</param>
/// <param name="BaseColorTexture">sRGB colour and linear alpha.</param>
/// <param name="MetallicRoughnessTexture">Linear: roughness in G, metalness in B.</param>
/// <param name="NormalTexture">Linear tangent-space normal.</param>
/// <param name="OcclusionTexture">Linear occlusion in R.</param>
/// <param name="EmissiveTexture">sRGB emitted colour.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct MeshFileMaterial(
    Vector4 BaseColor,
    Vector4 Emissive,
    float Metallic,
    float Roughness,
    float NormalScale,
    float OcclusionStrength,
    float AlphaCutoff,
    MeshFileAlphaMode AlphaMode,
    uint DoubleSided,
    uint Reserved,
    MeshFileTextureSlot BaseColorTexture,
    MeshFileTextureSlot MetallicRoughnessTexture,
    MeshFileTextureSlot NormalTexture,
    MeshFileTextureSlot OcclusionTexture,
    MeshFileTextureSlot EmissiveTexture);

/// <summary>What a cooked mesh file holds: its counts and bounds, read by <see cref="MeshFile.TryRead"/>.</summary>
/// <param name="VertexCount">Vertices.</param>
/// <param name="IndexCount">Indices, three per triangle.</param>
/// <param name="SubmeshCount">Submeshes, at least one.</param>
/// <param name="MeshletCount">Meshlets.</param>
/// <param name="MeshletVertexCount">Entries in <see cref="MeshFile.MeshletVertices"/>.</param>
/// <param name="MeshletTriangleBytes">Bytes in <see cref="MeshFile.MeshletTriangles"/>, a multiple of 4.</param>
/// <param name="MaterialCount">Materials.</param>
/// <param name="TextureCount">Textures.</param>
/// <param name="StringBytes">Bytes in <see cref="MeshFile.Strings"/>.</param>
/// <param name="BoundsMin">The least corner of the axis-aligned box around every vertex.</param>
/// <param name="BoundsMax">The greatest corner.</param>
/// <param name="Sphere">A sphere around every vertex: centre in xyz, radius in w.</param>
public readonly record struct MeshFileHeader(
    int VertexCount,
    int IndexCount,
    int SubmeshCount,
    int MeshletCount,
    int MeshletVertexCount,
    int MeshletTriangleBytes,
    int MaterialCount,
    int TextureCount,
    int StringBytes,
    Vector3 BoundsMin,
    Vector3 BoundsMax,
    Vector4 Sphere);

/// <summary>The parts of a cooked mesh, to write with <see cref="MeshFile.Write"/>.</summary>
/// <param name="Vertices">Every vertex.</param>
/// <param name="Indices">Three per triangle, each naming a vertex.</param>
/// <param name="Submeshes">At least one; their index and meshlet ranges in order, without gaps.</param>
/// <param name="Meshlets">Every submesh's meshlets.</param>
/// <param name="MeshletVertices">Vertex numbers of the whole mesh, a meshlet's run at a time.</param>
/// <param name="MeshletTriangles">Three local vertex numbers per triangle, a meshlet's run at a time; padded to 4 bytes.</param>
/// <param name="Materials">The materials submeshes name.</param>
/// <param name="Textures">The textures materials name.</param>
/// <param name="Strings">UTF-8 text textures point into: Asset names.</param>
/// <param name="BoundsMin">The least corner around every vertex.</param>
/// <param name="BoundsMax">The greatest corner.</param>
/// <param name="Sphere">A sphere around every vertex.</param>
public readonly ref struct MeshFileContent(
    ReadOnlySpan<MeshFileVertex> Vertices,
    ReadOnlySpan<uint> Indices,
    ReadOnlySpan<MeshFileSubmesh> Submeshes,
    ReadOnlySpan<MeshFileMeshlet> Meshlets,
    ReadOnlySpan<uint> MeshletVertices,
    ReadOnlySpan<byte> MeshletTriangles,
    ReadOnlySpan<MeshFileMaterial> Materials,
    ReadOnlySpan<MeshFileTexture> Textures,
    ReadOnlySpan<byte> Strings,
    Vector3 BoundsMin,
    Vector3 BoundsMax,
    Vector4 Sphere)
{
    /// <summary>Every vertex.</summary>
    public ReadOnlySpan<MeshFileVertex> Vertices { get; } = Vertices;

    /// <summary>Three per triangle.</summary>
    public ReadOnlySpan<uint> Indices { get; } = Indices;

    /// <summary>The draws.</summary>
    public ReadOnlySpan<MeshFileSubmesh> Submeshes { get; } = Submeshes;

    /// <summary>The meshlets.</summary>
    public ReadOnlySpan<MeshFileMeshlet> Meshlets { get; } = Meshlets;

    /// <summary>The meshlets' vertex numbers.</summary>
    public ReadOnlySpan<uint> MeshletVertices { get; } = MeshletVertices;

    /// <summary>The meshlets' triangles.</summary>
    public ReadOnlySpan<byte> MeshletTriangles { get; } = MeshletTriangles;

    /// <summary>The materials.</summary>
    public ReadOnlySpan<MeshFileMaterial> Materials { get; } = Materials;

    /// <summary>The textures.</summary>
    public ReadOnlySpan<MeshFileTexture> Textures { get; } = Textures;

    /// <summary>The names textures point into.</summary>
    public ReadOnlySpan<byte> Strings { get; } = Strings;

    /// <summary>The least corner.</summary>
    public Vector3 BoundsMin { get; } = BoundsMin;

    /// <summary>The greatest corner.</summary>
    public Vector3 BoundsMax { get; } = BoundsMax;

    /// <summary>The bounding sphere.</summary>
    public Vector4 Sphere { get; } = Sphere;
}

/// <summary>Reads and writes cooked meshes: what <c>Cook</c>'s glTF importer makes of a model, ready to upload.</summary>
/// <remarks>
/// <para>
/// Layout (little-endian): a <see cref="HeaderLength"/>-byte header with the counts and bounds, then the sections in a
/// fixed order, each starting on a 16-byte boundary: vertices, indices (32-bit), submeshes, meshlets, meshlet vertices,
/// meshlet triangles, materials, textures and strings. Offsets follow from the counts, so the file's length is exact.
/// </para>
/// <para>
/// <see cref="TryRead"/> checks the whole file: every index names a vertex, every range lies inside its section, every
/// material and texture reference resolves and every texture name is an Asset name. It allocates nothing, and a damaged
/// or foreign file gives a reason instead of an exception, because a content error falls back in a running game. The
/// section accessors then view the file's bytes without copying.
/// </para>
/// </remarks>
public static class MeshFile
{
    /// <summary>The header's length in bytes.</summary>
    public const int HeaderLength = 96;

    /// <summary>The format version this reader and writer use.</summary>
    public const uint Version = 1;

    /// <summary>The most vertices a meshlet has.</summary>
    public const int MaxMeshletVertices = 64;

    /// <summary>The most triangles a meshlet has.</summary>
    public const int MaxMeshletTriangles = 124;

    /// <summary>The most vertices or indices a cooked mesh holds: 16 Mi.</summary>
    public const int MaxElements = 1 << 24;

    private const uint Magic = 0x48534D43; // "CMSH"
    private const int Alignment = 16;

    /// <summary>Writes a cooked mesh.</summary>
    /// <exception cref="ArgumentException">The content breaks a rule <see cref="TryRead"/> checks; the message says which.</exception>
    public static byte[] Write(in MeshFileContent content)
    {
        var header = new MeshFileHeader(
            content.Vertices.Length,
            content.Indices.Length,
            content.Submeshes.Length,
            content.Meshlets.Length,
            content.MeshletVertices.Length,
            content.MeshletTriangles.Length,
            content.Materials.Length,
            content.Textures.Length,
            content.Strings.Length,
            content.BoundsMin,
            content.BoundsMax,
            content.Sphere);
        if (!TryLayout(header, out var layout, out var problem))
        {
            throw new ArgumentException(problem, nameof(content));
        }

        var file = new byte[layout.Length];
        var span = file.AsSpan();
        WriteHeader(span, header);
        MemoryMarshal.AsBytes(content.Vertices).CopyTo(span[(int)layout.Vertices..]);
        MemoryMarshal.AsBytes(content.Indices).CopyTo(span[(int)layout.Indices..]);
        MemoryMarshal.AsBytes(content.Submeshes).CopyTo(span[(int)layout.Submeshes..]);
        MemoryMarshal.AsBytes(content.Meshlets).CopyTo(span[(int)layout.Meshlets..]);
        MemoryMarshal.AsBytes(content.MeshletVertices).CopyTo(span[(int)layout.MeshletVertices..]);
        content.MeshletTriangles.CopyTo(span[(int)layout.MeshletTriangles..]);
        MemoryMarshal.AsBytes(content.Materials).CopyTo(span[(int)layout.Materials..]);
        MemoryMarshal.AsBytes(content.Textures).CopyTo(span[(int)layout.Textures..]);
        content.Strings.CopyTo(span[(int)layout.Strings..]);
        if (!TryRead(file, out _, out problem))
        {
            throw new ArgumentException(problem, nameof(content));
        }

        return file;
    }

    /// <summary>Reads and checks a whole cooked mesh file.</summary>
    /// <param name="file">The file's bytes.</param>
    /// <param name="header">Its counts and bounds.</param>
    /// <param name="problem">Why it was refused.</param>
    /// <returns>Whether the file is a valid cooked mesh of this <see cref="Version"/>.</returns>
    public static bool TryRead(ReadOnlySpan<byte> file, out MeshFileHeader header, [NotNullWhen(false)] out string? problem)
    {
        header = default;
        if (file.Length < HeaderLength || BinaryPrimitives.ReadUInt32LittleEndian(file) != Magic)
        {
            problem = "Not a cooked mesh: the magic is missing.";
            return false;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(file[4..]) != Version)
        {
            problem = $"A cooked mesh of version {BinaryPrimitives.ReadUInt32LittleEndian(file[4..])}; this reader takes version {Version}. Cook the source again.";
            return false;
        }

        var read = ReadHeader(file);
        if (!TryLayout(read, out var layout, out problem))
        {
            return false;
        }

        if (layout.Length != file.Length)
        {
            problem = $"The file is {file.Length} bytes long, but its counts make {layout.Length}.";
            return false;
        }

        if (!AllZero(file[44..48]) || !AllZero(file[(HeaderLength - 8)..HeaderLength]) || !PaddingIsZero(file, read, layout))
        {
            problem = "Reserved or padding bytes are not zero.";
            return false;
        }

        if (!CheckSections(file, read, layout, out problem))
        {
            return false;
        }

        header = read;
        return true;
    }

    /// <summary>The vertices of a file <see cref="TryRead"/> accepted.</summary>
    public static ReadOnlySpan<MeshFileVertex> Vertices(ReadOnlySpan<byte> file, in MeshFileHeader header) =>
        Section<MeshFileVertex>(file, Layout(header).Vertices, header.VertexCount);

    /// <summary>The indices, three per triangle.</summary>
    public static ReadOnlySpan<uint> Indices(ReadOnlySpan<byte> file, in MeshFileHeader header) =>
        Section<uint>(file, Layout(header).Indices, header.IndexCount);

    /// <summary>The submeshes.</summary>
    public static ReadOnlySpan<MeshFileSubmesh> Submeshes(ReadOnlySpan<byte> file, in MeshFileHeader header) =>
        Section<MeshFileSubmesh>(file, Layout(header).Submeshes, header.SubmeshCount);

    /// <summary>The meshlets.</summary>
    public static ReadOnlySpan<MeshFileMeshlet> Meshlets(ReadOnlySpan<byte> file, in MeshFileHeader header) =>
        Section<MeshFileMeshlet>(file, Layout(header).Meshlets, header.MeshletCount);

    /// <summary>The meshlets' vertex numbers, which name vertices of the whole mesh.</summary>
    public static ReadOnlySpan<uint> MeshletVertices(ReadOnlySpan<byte> file, in MeshFileHeader header) =>
        Section<uint>(file, Layout(header).MeshletVertices, header.MeshletVertexCount);

    /// <summary>The meshlets' triangles: three local vertex numbers each.</summary>
    public static ReadOnlySpan<byte> MeshletTriangles(ReadOnlySpan<byte> file, in MeshFileHeader header) =>
        file.Slice((int)Layout(header).MeshletTriangles, header.MeshletTriangleBytes);

    /// <summary>The materials.</summary>
    public static ReadOnlySpan<MeshFileMaterial> Materials(ReadOnlySpan<byte> file, in MeshFileHeader header) =>
        Section<MeshFileMaterial>(file, Layout(header).Materials, header.MaterialCount);

    /// <summary>The textures.</summary>
    public static ReadOnlySpan<MeshFileTexture> Textures(ReadOnlySpan<byte> file, in MeshFileHeader header) =>
        Section<MeshFileTexture>(file, Layout(header).Textures, header.TextureCount);

    /// <summary>The UTF-8 text textures name.</summary>
    public static ReadOnlySpan<byte> Strings(ReadOnlySpan<byte> file, in MeshFileHeader header) =>
        file.Slice((int)Layout(header).Strings, header.StringBytes);

    /// <summary>The Asset name of a texture's image, as UTF-8.</summary>
    public static ReadOnlySpan<byte> TextureName(ReadOnlySpan<byte> file, in MeshFileHeader header, in MeshFileTexture texture) =>
        Strings(file, header).Slice((int)texture.NameOffset, (int)texture.NameLength);

    private static ReadOnlySpan<T> Section<T>(ReadOnlySpan<byte> file, long offset, int count)
        where T : unmanaged =>
        MemoryMarshal.Cast<byte, T>(file.Slice((int)offset, count * Unsafe.SizeOf<T>()));

    private static MeshFileHeader ReadHeader(ReadOnlySpan<byte> file)
    {
        static int Count(ReadOnlySpan<byte> file, int at) => (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(file[at..]), int.MaxValue);
        static float Single(ReadOnlySpan<byte> file, int at) => BinaryPrimitives.ReadSingleLittleEndian(file[at..]);
        return new MeshFileHeader(
            Count(file, 8),
            Count(file, 12),
            Count(file, 16),
            Count(file, 20),
            Count(file, 24),
            Count(file, 28),
            Count(file, 32),
            Count(file, 36),
            Count(file, 40),
            new Vector3(Single(file, 48), Single(file, 52), Single(file, 56)),
            new Vector3(Single(file, 60), Single(file, 64), Single(file, 68)),
            new Vector4(Single(file, 72), Single(file, 76), Single(file, 80), Single(file, 84)));
    }

    private static void WriteHeader(Span<byte> file, in MeshFileHeader header)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(file, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(file[4..], Version);
        BinaryPrimitives.WriteInt32LittleEndian(file[8..], header.VertexCount);
        BinaryPrimitives.WriteInt32LittleEndian(file[12..], header.IndexCount);
        BinaryPrimitives.WriteInt32LittleEndian(file[16..], header.SubmeshCount);
        BinaryPrimitives.WriteInt32LittleEndian(file[20..], header.MeshletCount);
        BinaryPrimitives.WriteInt32LittleEndian(file[24..], header.MeshletVertexCount);
        BinaryPrimitives.WriteInt32LittleEndian(file[28..], header.MeshletTriangleBytes);
        BinaryPrimitives.WriteInt32LittleEndian(file[32..], header.MaterialCount);
        BinaryPrimitives.WriteInt32LittleEndian(file[36..], header.TextureCount);
        BinaryPrimitives.WriteInt32LittleEndian(file[40..], header.StringBytes);
        Span<float> bounds = [
            header.BoundsMin.X, header.BoundsMin.Y, header.BoundsMin.Z,
            header.BoundsMax.X, header.BoundsMax.Y, header.BoundsMax.Z,
            header.Sphere.X, header.Sphere.Y, header.Sphere.Z, header.Sphere.W];
        for (var i = 0; i < bounds.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(file[(48 + (4 * i))..], bounds[i]);
        }
    }

    private static SectionLayout Layout(in MeshFileHeader header)
    {
        TryLayout(header, out var layout, out _);
        return layout;
    }

    private static bool TryLayout(in MeshFileHeader header, out SectionLayout layout, [NotNullWhen(false)] out string? problem)
    {
        layout = default;
        problem = header switch
        {
            { VertexCount: <= 0 or > MaxElements } => $"Its vertex count {header.VertexCount} is not 1 to {MaxElements}.",
            _ when header.IndexCount is <= 0 or > MaxElements || header.IndexCount % 3 != 0 => $"Its index count {header.IndexCount} is not a whole number of triangles up to {MaxElements}.",
            { SubmeshCount: <= 0 } => "It has no submeshes.",
            { SubmeshCount: > MaxElements } or { MeshletCount: > MaxElements } or { MeshletVertexCount: > MaxElements } => "It has too many submeshes or meshlets.",
            _ when header.MeshletTriangleBytes > MaxElements * 3 || header.MeshletTriangleBytes % 4 != 0 => $"Its meshlet triangles take {header.MeshletTriangleBytes} bytes, not a multiple of 4 within bounds.",
            { MaterialCount: > MaxElements } or { TextureCount: > MaxElements } or { StringBytes: > MaxElements } => "It has too many materials, textures or name bytes.",
            _ => null,
        };
        if (problem is not null)
        {
            return false;
        }

        long at = HeaderLength;
        long Next(long count, int size)
        {
            var start = Align(at);
            at = start + (count * size);
            return start;
        }

        layout = new SectionLayout
        {
            Vertices = Next(header.VertexCount, Unsafe.SizeOf<MeshFileVertex>()),
            Indices = Next(header.IndexCount, sizeof(uint)),
            Submeshes = Next(header.SubmeshCount, Unsafe.SizeOf<MeshFileSubmesh>()),
            Meshlets = Next(header.MeshletCount, Unsafe.SizeOf<MeshFileMeshlet>()),
            MeshletVertices = Next(header.MeshletVertexCount, sizeof(uint)),
            MeshletTriangles = Next(header.MeshletTriangleBytes, 1),
            Materials = Next(header.MaterialCount, Unsafe.SizeOf<MeshFileMaterial>()),
            Textures = Next(header.TextureCount, Unsafe.SizeOf<MeshFileTexture>()),
            Strings = Next(header.StringBytes, 1),
        };
        layout = layout with { Length = at };
        if (at > int.MaxValue)
        {
            problem = "Its sections add up to more than 2 GiB.";
            return false;
        }

        return true;
    }

    private static long Align(long offset) => (offset + Alignment - 1) & ~(long)(Alignment - 1);

    // The 0 to 15 bytes before each section's start, after the previous section's end, are zero.
    private static bool PaddingIsZero(ReadOnlySpan<byte> file, in MeshFileHeader header, in SectionLayout layout)
    {
        ReadOnlySpan<long> starts = [
            layout.Vertices, layout.Indices, layout.Submeshes, layout.Meshlets, layout.MeshletVertices,
            layout.MeshletTriangles, layout.Materials, layout.Textures, layout.Strings, layout.Length];
        ReadOnlySpan<long> lengths = [
            (long)header.VertexCount * Unsafe.SizeOf<MeshFileVertex>(),
            (long)header.IndexCount * sizeof(uint),
            (long)header.SubmeshCount * Unsafe.SizeOf<MeshFileSubmesh>(),
            (long)header.MeshletCount * Unsafe.SizeOf<MeshFileMeshlet>(),
            (long)header.MeshletVertexCount * sizeof(uint),
            header.MeshletTriangleBytes,
            (long)header.MaterialCount * Unsafe.SizeOf<MeshFileMaterial>(),
            (long)header.TextureCount * Unsafe.SizeOf<MeshFileTexture>(),
            header.StringBytes];
        for (var i = 0; i < lengths.Length; i++)
        {
            if (!AllZero(file[(int)(starts[i] + lengths[i])..(int)starts[i + 1]]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AllZero(ReadOnlySpan<byte> bytes) => !bytes.ContainsAnyExcept((byte)0);

    private static bool CheckSections(ReadOnlySpan<byte> file, in MeshFileHeader header, in SectionLayout layout, [NotNullWhen(false)] out string? problem)
    {
        if (!float.IsFinite(header.BoundsMin.X) || !float.IsFinite(header.BoundsMin.Y) || !float.IsFinite(header.BoundsMin.Z)
            || !float.IsFinite(header.BoundsMax.X) || !float.IsFinite(header.BoundsMax.Y) || !float.IsFinite(header.BoundsMax.Z)
            || !float.IsFinite(header.Sphere.X) || !float.IsFinite(header.Sphere.Y) || !float.IsFinite(header.Sphere.Z)
            || !float.IsFinite(header.Sphere.W) || header.Sphere.W < 0)
        {
            problem = "Its bounds are not finite.";
            return false;
        }

        var vertexCount = (uint)header.VertexCount;
        var indices = Section<uint>(file, layout.Indices, header.IndexCount);
        foreach (var index in indices)
        {
            if (index >= vertexCount)
            {
                problem = $"An index names vertex {index} of {vertexCount}.";
                return false;
            }
        }

        var meshletVertices = Section<uint>(file, layout.MeshletVertices, header.MeshletVertexCount);
        foreach (var index in meshletVertices)
        {
            if (index >= vertexCount)
            {
                problem = $"A meshlet names vertex {index} of {vertexCount}.";
                return false;
            }
        }

        var triangles = file.Slice((int)layout.MeshletTriangles, header.MeshletTriangleBytes);
        foreach (var meshlet in Section<MeshFileMeshlet>(file, layout.Meshlets, header.MeshletCount))
        {
            if (meshlet.VertexCount is 0 or > MaxMeshletVertices || meshlet.TriangleCount is 0 or > MaxMeshletTriangles
                || (ulong)meshlet.VertexOffset + meshlet.VertexCount > (ulong)meshletVertices.Length
                || (ulong)meshlet.TriangleOffset + (meshlet.TriangleCount * 3ul) > (ulong)triangles.Length)
            {
                problem = "A meshlet's vertices or triangles lie outside their sections or past its limits.";
                return false;
            }

            foreach (var local in triangles.Slice((int)meshlet.TriangleOffset, (int)meshlet.TriangleCount * 3))
            {
                if (local >= meshlet.VertexCount)
                {
                    problem = $"A meshlet triangle names local vertex {local} of {meshlet.VertexCount}.";
                    return false;
                }
            }
        }

        // 64-bit sums: a count near uint.MaxValue must not wrap back into range.
        ulong nextIndex = 0, nextMeshlet = 0;
        foreach (var submesh in Section<MeshFileSubmesh>(file, layout.Submeshes, header.SubmeshCount))
        {
            if (submesh.FirstIndex != nextIndex || submesh.IndexCount == 0 || submesh.IndexCount % 3 != 0
                || submesh.FirstMeshlet != nextMeshlet
                || (submesh.Material != MeshFileSubmesh.NoMaterial && submesh.Material >= (uint)header.MaterialCount)
                || (submesh.Reserved0 | submesh.Reserved1 | submesh.Reserved2) != 0)
            {
                problem = "A submesh leaves a gap, overlaps another or names a missing material.";
                return false;
            }

            nextIndex += submesh.IndexCount;
            nextMeshlet += submesh.MeshletCount;
            if (nextIndex > (ulong)header.IndexCount || nextMeshlet > (ulong)header.MeshletCount)
            {
                problem = "A submesh runs past the indices or meshlets.";
                return false;
            }
        }

        if (nextIndex != (ulong)header.IndexCount || nextMeshlet != (ulong)header.MeshletCount)
        {
            problem = "The submeshes do not cover every index and meshlet.";
            return false;
        }

        var textureCount = header.TextureCount;
        foreach (var material in Section<MeshFileMaterial>(file, layout.Materials, header.MaterialCount))
        {
            if (!IsSlot(material.BaseColorTexture, textureCount) || !IsSlot(material.MetallicRoughnessTexture, textureCount)
                || !IsSlot(material.NormalTexture, textureCount) || !IsSlot(material.OcclusionTexture, textureCount)
                || !IsSlot(material.EmissiveTexture, textureCount) || material.AlphaMode > MeshFileAlphaMode.Blend || material.DoubleSided > 1
                || material.Reserved != 0 || !IsFinite(material))
            {
                problem = "A material names a missing texture, has an unknown alpha mode, a value that is not finite, or reserved bytes set.";
                return false;
            }
        }

        var strings = file.Slice((int)layout.Strings, header.StringBytes);
        foreach (var texture in Section<MeshFileTexture>(file, layout.Textures, header.TextureCount))
        {
            if ((ulong)texture.NameOffset + texture.NameLength > (ulong)strings.Length || texture.NameLength is 0 or > AssetName.MaxLength)
            {
                problem = "A texture's name lies outside the strings.";
                return false;
            }

            if (!IsValidSampler(texture.MagFilter, texture.MinFilter, texture.WrapS, texture.WrapT))
            {
                problem = "A texture has a filter or wrap mode glTF does not define.";
                return false;
            }

            var bytes = strings.Slice((int)texture.NameOffset, (int)texture.NameLength);
            if (!AssetName.IsValid(bytes))
            {
                problem = "A texture's name is not an Asset name.";
                return false;
            }
        }

        problem = null;
        return true;
    }

    /// <summary>
    /// Whether filter and wrap values are glTF's: a magnification filter of 0 (unset), 9728 or 9729; a minification
    /// filter of 0, 9728, 9729 or 9984 to 9987; wrap modes 33071, 33648 or 10497.
    /// </summary>
    /// <param name="magFilter">The magnification filter.</param>
    /// <param name="minFilter">The minification filter.</param>
    /// <param name="wrapS">The wrap mode across.</param>
    /// <param name="wrapT">The wrap mode down.</param>
    /// <returns>Whether all four are defined values.</returns>
    public static bool IsValidSampler(int magFilter, int minFilter, int wrapS, int wrapT) =>
        magFilter is 0 or 9728 or 9729
        && minFilter is 0 or 9728 or 9729 or (>= 9984 and <= 9987)
        && IsWrap(wrapS) && IsWrap(wrapT);

    private static bool IsWrap(int wrap) => wrap is 33071 or 33648 or 10497;

    private static bool IsSlot(in MeshFileTextureSlot slot, int textureCount) =>
        slot.Texture >= -1 && slot.Texture < textureCount && slot.TexCoord <= 1 && slot.Reserved == 0
        && float.IsFinite(slot.Offset.X) && float.IsFinite(slot.Offset.Y) && float.IsFinite(slot.Rotation)
        && float.IsFinite(slot.Scale.X) && float.IsFinite(slot.Scale.Y);

    private static bool IsFinite(in MeshFileMaterial material) =>
        float.IsFinite(material.BaseColor.X) && float.IsFinite(material.BaseColor.Y) && float.IsFinite(material.BaseColor.Z)
        && float.IsFinite(material.BaseColor.W) && float.IsFinite(material.Emissive.X) && float.IsFinite(material.Emissive.Y)
        && float.IsFinite(material.Emissive.Z) && float.IsFinite(material.Emissive.W) && float.IsFinite(material.Metallic)
        && float.IsFinite(material.Roughness) && float.IsFinite(material.NormalScale) && float.IsFinite(material.OcclusionStrength)
        && float.IsFinite(material.AlphaCutoff);

    private readonly record struct SectionLayout
    {
        public long Vertices { get; init; }

        public long Indices { get; init; }

        public long Submeshes { get; init; }

        public long Meshlets { get; init; }

        public long MeshletVertices { get; init; }

        public long MeshletTriangles { get; init; }

        public long Materials { get; init; }

        public long Textures { get; init; }

        public long Strings { get; init; }

        public long Length { get; init; }
    }
}
