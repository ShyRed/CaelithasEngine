using System.Buffers;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Streaming;

// A texture's blocks as they stream: the level index, the tail, and every level in one run, null where all is tail. Immutable, so a worker
// packs them and the main thread makes the texture.
internal sealed record PackedLevels(Ktx2Header Header, Ktx2Level[] Index, byte[] Tail, byte[]? All);

// Loads cooked KTX2 textures on a Streaming worker: the header, the level index and the tail levels, decoded. The rest
// streams later through the reader it keeps. Hands each new texture to GpuStreaming, which uploads its tail.
internal sealed class TextureLoader(GpuStreaming streaming, Texture fallback) : IAssetLoader<Texture>
{
    public Texture Fallback => fallback;

    public Texture Load(AssetName name, ReadOnlySpan<byte> bytes) => Load(name, AssetReader.FromMemory(bytes.ToArray()));

    public Texture Load(AssetName name, AssetReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        Span<byte> start = stackalloc byte[Ktx2File.MaxIndexLength];
        start = start[..(int)Math.Min(reader.Length, Ktx2File.MaxIndexLength)];
        reader.Read(0, start);
        Span<Ktx2Level> levels = stackalloc Ktx2Level[Ktx2File.MaxLevels];
        levels.Clear();
        if (!Ktx2File.TryReadHeader(start, reader.Length, out var header, levels, out var problem))
        {
            throw new InvalidDataException(problem);
        }

        // The tail decodes here, so the texture is never without its lowest levels.
        var tailLevel = Texture.TailOf(header.Width, header.Height, header.Levels);
        long tailBytes = 0;
        for (var level = tailLevel; level < header.Levels; level++)
        {
            tailBytes += header.LevelLength(level);
        }

        var tail = new byte[tailBytes];
        var offset = 0;
        for (var level = tailLevel; level < header.Levels; level++)
        {
            var stored = ArrayPool<byte>.Shared.Rent((int)levels[level].Length);
            try
            {
                var bytes = stored.AsSpan(0, (int)levels[level].Length);
                reader.Read(levels[level].Offset, bytes);
                var length = (int)header.LevelLength(level);
                if (!Ktx2File.TryDecodeLevel(header, levels[level], bytes, tail.AsSpan(offset, length), out problem))
                {
                    throw new InvalidDataException($"Level {level}: {problem}");
                }

                offset += length;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(stored);
            }
        }

        var loaded = new Texture(name, header, levels, tail, tailLevel > 0 ? reader : null);
        streaming.Arrive(loaded);
        return loaded;
    }

    // A texture made in code from its blocks, level 0 first, full chain or not: it streams like a cooked one, its
    // levels above the tail read from memory.
    public static Texture FromLevels(AssetName name, Ktx2Format format, int width, int height, IReadOnlyList<byte[]> levels) =>
        FromPacked(name, Pack(format, width, height, levels));

    // The half of FromLevels that copies the blocks, for a worker that made them: it touches nothing else.
    public static PackedLevels Pack(Ktx2Format format, int width, int height, IReadOnlyList<byte[]> levels)
    {
        if (levels.Count is < 1 or > Ktx2File.MaxLevels)
        {
            throw new ArgumentException($"A texture has 1 to {Ktx2File.MaxLevels} levels, not {levels.Count}.", nameof(levels));
        }

        var header = new Ktx2Header(format, width, height, 1, false, 1, levels.Count, Ktx2Supercompression.None);
        var index = new Ktx2Level[levels.Count];
        long offset = 0;
        for (var level = 0; level < levels.Count; level++)
        {
            var length = header.LevelLength(level);
            if (levels[level].Length != length)
            {
                throw new ArgumentException($"Level {level} of a {width} x {height} {format} texture holds {length} bytes, not {levels[level].Length}.", nameof(levels));
            }

            index[level] = new Ktx2Level(offset, length, length);
            offset += length;
        }

        var all = new byte[offset];
        for (var level = 0; level < levels.Count; level++)
        {
            levels[level].CopyTo(all, index[level].Offset);
        }

        var tailLevel = Texture.TailOf(width, height, levels.Count);
        var tail = all.AsSpan((int)index[tailLevel].Offset).ToArray();
        return new PackedLevels(header, index, tail, tailLevel > 0 ? all : null);
    }

    // On the main thread, and copies nothing but the level index.
    public static Texture FromPacked(AssetName name, PackedLevels packed) =>
        new(name, packed.Header, packed.Index, packed.Tail, packed.All is { } all ? AssetReader.FromMemory(all) : null);

    // A magenta and black checker, 8 x 8 texels of BC1 in 2 x 2 blocks, all of it tail.
    public static Texture Checker()
    {
        var header = new Ktx2Header(Ktx2Format.Bc1RgbaUnorm, 8, 8, 1, false, 1, 1, Ktx2Supercompression.None);
        var blocks = new byte[32];

        // A BC1 block: two RGB565 endpoints, then 2-bit indices. Index 0 everywhere picks the first endpoint.
        ReadOnlySpan<ushort> colours = [0xF81F, 0x0000, 0x0000, 0xF81F];
        for (var i = 0; i < 4; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(blocks.AsSpan(i * 8), colours[i]);
        }

        return new Texture(AssetName.Parse("engine/fallback.ktx2"), header, [new Ktx2Level(0, 32, 32)], blocks, null);
    }
}

// Loads cooked meshes on a Streaming worker into the layout Views draw: packed vertices, then 32-bit indices, with each
// Submesh's run and the glTF materials, which the main thread turns into Materials once the mesh arrives. Hands each
// new mesh to GpuStreaming, which uploads it.
internal sealed class MeshLoader(GpuStreaming streaming, Mesh fallback) : IAssetLoader<Mesh>
{
    public Mesh Fallback => fallback;

    public Mesh Load(AssetName name, ReadOnlySpan<byte> bytes) => Load(name, AssetReader.FromMemory(bytes.ToArray()));

    public Mesh Load(AssetName name, AssetReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var file = new byte[reader.Length];
        reader.Read(0, file);
        if (!MeshFile.TryRead(file, out var header, out var problem))
        {
            throw new InvalidDataException(problem);
        }

        var data = new byte[((long)header.VertexCount * PackedVertex.Bytes) + ((long)header.IndexCount * sizeof(uint))];
        Convert(file, header, data);
        // A float step more, so rounding in the cull never leaves a vertex outside.
        var sphere = new float4(header.Sphere.X, header.Sphere.Y, header.Sphere.Z, MathF.BitIncrement(header.Sphere.W));
        var (submeshes, materials) = ReadMaterials(file, header);
        var mesh = new Mesh(name, reader, header.VertexCount, header.IndexCount, sphere, data, submeshes, materials);
        streaming.Arrive(mesh);
        return mesh;
    }

    // The fallback: a cube one unit across, centred on its origin, four vertices per face so each face has its normal,
    // and texture coordinates from 0 to 1 across each face.
    public static MeshVertex[] CubeVertices()
    {
        var vertices = new MeshVertex[24];
        ReadOnlySpan<float3> normals = [new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)];
        for (var face = 0; face < 6; face++)
        {
            var n = normals[face];

            // Two axes across the face, with u x v = n, so the corners run counter-clockwise seen from outside.
            var u = n.Y != 0 ? new float3(n.Y, 0, 0) : new float3(-n.Z, 0, n.X);
            var v = Cross(n, u);
            for (var corner = 0; corner < 4; corner++)
            {
                var a = corner is 1 or 2 ? 0.5f : -0.5f;
                var b = corner >= 2 ? 0.5f : -0.5f;
                vertices[(face * 4) + corner] = new MeshVertex((n * 0.5f) + (u * a) + (v * b), n, new float4(u, 1), new float2(a + 0.5f, b + 0.5f));
            }
        }

        return vertices;
    }

    public static uint[] CubeIndices()
    {
        var indices = new uint[36];
        for (var face = 0u; face < 6; face++)
        {
            var first = face * 4;
            ReadOnlySpan<uint> quad = [first, first + 1, first + 2, first, first + 2, first + 3];
            quad.CopyTo(indices.AsSpan((int)face * 6));
        }

        return indices;
    }

    private static float3 Cross(float3 a, float3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    // The vertices packed for the GPU, then the indices, into destination.
    public static void Convert(ReadOnlySpan<byte> file, in MeshFileHeader header, Span<byte> destination)
    {
        var vertices = MemoryMarshal.Cast<byte, PackedVertex>(destination[..(header.VertexCount * PackedVertex.Bytes)]);
        var source = MeshFile.Vertices(file, header);
        for (var i = 0; i < source.Length; i++)
        {
            var v = source[i];
            vertices[i] = new PackedVertex(
                new float3(v.Position.X, v.Position.Y, v.Position.Z), new float3(v.Normal.X, v.Normal.Y, v.Normal.Z),
                new float4(v.Tangent.X, v.Tangent.Y, v.Tangent.Z, v.Tangent.W), new float2(v.TexCoord0.X, v.TexCoord0.Y), v.Color);
        }

        MemoryMarshal.AsBytes(MeshFile.Indices(file, header)).CopyTo(destination[(header.VertexCount * PackedVertex.Bytes)..]);
    }

    // Each Submesh's run of indices, and the materials and texture names they use; none when every Submesh has the
    // default material.
    private static ((int First, int Count)[] Submeshes, CookedMaterials? Materials) ReadMaterials(ReadOnlySpan<byte> file, in MeshFileHeader header)
    {
        var source = MeshFile.Submeshes(file, header);
        var submeshes = new (int First, int Count)[source.Length];
        var used = new int[source.Length];
        var any = false;
        for (var i = 0; i < source.Length; i++)
        {
            submeshes[i] = ((int)source[i].FirstIndex, (int)source[i].IndexCount);
            used[i] = source[i].Material == MeshFileSubmesh.NoMaterial || source[i].Material >= header.MaterialCount ? -1 : (int)source[i].Material;
            any |= used[i] >= 0;
        }

        if (!any)
        {
            return (submeshes, null);
        }

        var textures = MeshFile.Textures(file, header);
        var names = new string[textures.Length];
        for (var i = 0; i < textures.Length; i++)
        {
            names[i] = System.Text.Encoding.UTF8.GetString(MeshFile.TextureName(file, header, textures[i]));
        }

        return (submeshes, new CookedMaterials(MeshFile.Materials(file, header).ToArray(), used, names));
    }
}
