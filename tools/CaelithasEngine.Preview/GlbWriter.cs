using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Preview.Generators;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Preview;

/// <summary>
/// Writes a <see cref="MeshBundle"/> as one GLB for review in any glTF viewer (docs/research/preview-tool.md, section 4).
/// </summary>
/// <remarks>
/// <para>
/// Core glTF 2.0 only: a node and mesh per Detail Level, named <c>lod0</c> to <c>lod3</c>, set side by side along +X
/// with the switch height, error and triangles in the node's <c>extras</c>. One primitive per Submesh with float
/// <c>POSITION</c> (with bounds), <c>NORMAL</c>, <c>TEXCOORD_0</c> and normalised byte <c>COLOR_0</c>, and 16- or
/// 32-bit indices. No compression or quantisation: Cook does that for shipping.
/// </para>
/// <para>
/// A material embeds its albedo, normal and occlusion-roughness-metallic maps as stored, uncompressed PNGs, so the
/// file's bytes depend only on the mesh and maps and the whole file can be hashed.
/// </para>
/// </remarks>
internal static class GlbWriter
{
    private const uint Magic = 0x46546C67;       // "glTF"
    private const uint JsonChunk = 0x4E4F534A;   // "JSON"
    private const uint BinChunk = 0x004E4942;    // "BIN\0"
    private const int ArrayBuffer = 34962;
    private const int ElementArrayBuffer = 34963;
    private const int Float = 5126;
    private const int UnsignedByte = 5121;
    private const int UnsignedShort = 5123;
    private const int UnsignedInt = 5125;

    public static byte[] Write(MeshBundle mesh, MaterialBundle? material)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var bin = new MemoryStream();
        var views = new List<(int Offset, int Length, int? Target)>();
        var json = new MemoryStream();
        using (var writer = new Utf8JsonWriter(json))
        {
            var accessors = new List<Action<Utf8JsonWriter>>();
            writer.WriteStartObject();
            writer.WriteStartObject("asset"u8);
            writer.WriteString("version"u8, "2.0"u8);
            writer.WriteString("generator"u8, "CaelithasEngine.Preview"u8);
            writer.WriteEndObject();
            writer.WriteNumber("scene"u8, 0);
            writer.WriteStartArray("scenes"u8);
            writer.WriteStartObject();
            writer.WriteStartArray("nodes"u8);
            for (var i = 0; i < mesh.Levels.Length; i++)
            {
                writer.WriteNumberValue(i);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndArray();

            var spacing = (mesh.BoundsMax.X - mesh.BoundsMin.X) * 1.25f;
            writer.WriteStartArray("nodes"u8);
            for (var i = 0; i < mesh.Levels.Length; i++)
            {
                var level = mesh.Levels[i];
                writer.WriteStartObject();
                writer.WriteString("name"u8, string.Create(CultureInfo.InvariantCulture, $"lod{i}"));
                writer.WriteNumber("mesh"u8, i);
                writer.WriteStartArray("translation"u8);
                writer.WriteNumberValue(spacing * i);
                writer.WriteNumberValue(0);
                writer.WriteNumberValue(0);
                writer.WriteEndArray();
                writer.WriteStartObject("extras"u8);
                writer.WriteNumber("switchScreenHeight"u8, level.SwitchScreenHeight);
                writer.WriteNumber("error"u8, level.Error);
                writer.WriteNumber("triangles"u8, level.Triangles);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("meshes"u8);
            for (var i = 0; i < mesh.Levels.Length; i++)
            {
                WriteMesh(writer, mesh.Levels[i], material is not null, bin, views, accessors);
            }

            writer.WriteEndArray();

            if (material is not null)
            {
                WriteMaterial(writer, material, bin, views);
            }

            writer.WriteStartArray("accessors"u8);
            foreach (var accessor in accessors)
            {
                accessor(writer);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("bufferViews"u8);
            foreach (var (offset, length, target) in views)
            {
                writer.WriteStartObject();
                writer.WriteNumber("buffer"u8, 0);
                writer.WriteNumber("byteOffset"u8, offset);
                writer.WriteNumber("byteLength"u8, length);
                if (target is { } t)
                {
                    writer.WriteNumber("target"u8, t);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("buffers"u8);
            writer.WriteStartObject();
            writer.WriteNumber("byteLength"u8, bin.Length);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Container(json.ToArray(), bin.ToArray());
    }

    private static void WriteMesh(Utf8JsonWriter writer, DetailLevel level, bool hasMaterial, MemoryStream bin, List<(int, int, int?)> views, List<Action<Utf8JsonWriter>> accessors)
    {
        var vertices = level.Vertices;
        var count = vertices.Length;
        var positions = new float[count * 3];
        var normals = new float[count * 3];
        var uvs = new float[count * 2];
        var colours = new uint[count];
        var coloured = false;
        float[] min = [float.MaxValue, float.MaxValue, float.MaxValue], max = [float.MinValue, float.MinValue, float.MinValue];
        for (var i = 0; i < count; i++)
        {
            var v = vertices[i];
            positions[i * 3] = v.Position.X;
            positions[(i * 3) + 1] = v.Position.Y;
            positions[(i * 3) + 2] = v.Position.Z;
            normals[i * 3] = v.Normal.X;
            normals[(i * 3) + 1] = v.Normal.Y;
            normals[(i * 3) + 2] = v.Normal.Z;
            uvs[i * 2] = v.TexCoord0.X;
            uvs[(i * 2) + 1] = v.TexCoord0.Y;
            // A vertex with alpha 0 has no colour: opaque white leaves the base colour as it is (MeshFileVertex.Color).
            colours[i] = (v.Color >> 24) == 0 ? uint.MaxValue : v.Color;
            coloured |= (v.Color >> 24) != 0;
            for (var c = 0; c < 3; c++)
            {
                min[c] = Math.Min(min[c], positions[(i * 3) + c]);
                max[c] = Math.Max(max[c], positions[(i * 3) + c]);
            }
        }

        var position = Accessor(accessors, View(bin, views, MemoryMarshal.AsBytes<float>(positions), ArrayBuffer), Float, count, "VEC3", false, min, max);
        var normal = Accessor(accessors, View(bin, views, MemoryMarshal.AsBytes<float>(normals), ArrayBuffer), Float, count, "VEC3", false);
        var uv = Accessor(accessors, View(bin, views, MemoryMarshal.AsBytes<float>(uvs), ArrayBuffer), Float, count, "VEC2", false);
        // Alpha 0 on every vertex means "no colour", as in Turntable: glTF multiplies COLOR_0 into the base colour,
        // so writing it would turn the mesh black, or cut it away under MASK.
        var colour = coloured ? Accessor(accessors, View(bin, views, MemoryMarshal.AsBytes<uint>(colours), ArrayBuffer), UnsignedByte, count, "VEC4", true) : -1;

        writer.WriteStartObject();
        writer.WriteStartArray("primitives"u8);
        var indices = level.Indices;
        var wide = count > ushort.MaxValue;
        foreach (var submesh in level.Submeshes)
        {
            var range = indices.Slice((int)submesh.FirstIndex, (int)submesh.IndexCount);
            int view;
            if (wide)
            {
                view = View(bin, views, MemoryMarshal.AsBytes(range), ElementArrayBuffer);
            }
            else
            {
                var narrow = new ushort[range.Length];
                for (var i = 0; i < range.Length; i++)
                {
                    narrow[i] = (ushort)range[i];
                }

                view = View(bin, views, MemoryMarshal.AsBytes<ushort>(narrow), ElementArrayBuffer);
            }

            var index = Accessor(accessors, view, wide ? UnsignedInt : UnsignedShort, range.Length, "SCALAR", false);
            writer.WriteStartObject();
            writer.WriteStartObject("attributes"u8);
            writer.WriteNumber("POSITION"u8, position);
            writer.WriteNumber("NORMAL"u8, normal);
            writer.WriteNumber("TEXCOORD_0"u8, uv);
            if (colour >= 0)
            {
                writer.WriteNumber("COLOR_0"u8, colour);
            }

            writer.WriteEndObject();
            writer.WriteNumber("indices"u8, index);
            if (hasMaterial)
            {
                writer.WriteNumber("material"u8, 0);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteMaterial(Utf8JsonWriter writer, MaterialBundle maps, MemoryStream bin, List<(int, int, int?)> views)
    {
        var size = maps.Size;
        var albedo = new RgbaImage(size, size);
        var normal = new RgbaImage(size, size);
        var orm = new RgbaImage(size, size);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var texel = (y * size) + x;
                albedo.Set(x, y, MaterialPreview.Albedo(maps, texel));
                normal.Set(x, y, MaterialPreview.Normal(maps, texel));
                orm.Set(x, y, MaterialPreview.Orm(maps, texel));
            }
        }

        int[] images = [.. new[] { albedo, normal, orm }.Select(image => View(bin, views, PngFiles.Encode(image, PngCompression.None), null))];

        writer.WriteStartArray("materials"u8);
        writer.WriteStartObject();
        writer.WriteStartObject("pbrMetallicRoughness"u8);
        WriteTexture(writer, "baseColorTexture"u8, 0);
        WriteTexture(writer, "metallicRoughnessTexture"u8, 2);
        writer.WriteEndObject();
        WriteTexture(writer, "normalTexture"u8, 1);
        WriteTexture(writer, "occlusionTexture"u8, 2);
        if (maps.HasAlpha)
        {
            writer.WriteString("alphaMode"u8, "MASK"u8);
            writer.WriteNumber("alphaCutoff"u8, 0.5);
            writer.WriteBoolean("doubleSided"u8, true);
        }

        writer.WriteEndObject();
        writer.WriteEndArray();

        writer.WriteStartArray("samplers"u8);
        writer.WriteStartObject();
        writer.WriteNumber("magFilter"u8, 9729);  // LINEAR
        writer.WriteNumber("minFilter"u8, 9987);  // LINEAR_MIPMAP_LINEAR
        writer.WriteNumber("wrapS"u8, 10497);     // REPEAT: the maps tile
        writer.WriteNumber("wrapT"u8, 10497);
        writer.WriteEndObject();
        writer.WriteEndArray();

        writer.WriteStartArray("textures"u8);
        for (var i = 0; i < images.Length; i++)
        {
            writer.WriteStartObject();
            writer.WriteNumber("sampler"u8, 0);
            writer.WriteNumber("source"u8, i);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        writer.WriteStartArray("images"u8);
        foreach (var view in images)
        {
            writer.WriteStartObject();
            writer.WriteNumber("bufferView"u8, view);
            writer.WriteString("mimeType"u8, "image/png"u8);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteTexture(Utf8JsonWriter writer, ReadOnlySpan<byte> name, int texture)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("index"u8, texture);
        writer.WriteEndObject();
    }

    // Appends bytes at a 4-byte boundary, as accessors of 4-byte components need.
    private static int View(MemoryStream bin, List<(int, int, int?)> views, ReadOnlySpan<byte> bytes, int? target)
    {
        while (bin.Length % 4 != 0)
        {
            bin.WriteByte(0);
        }

        views.Add(((int)bin.Length, bytes.Length, target));
        bin.Write(bytes);
        return views.Count - 1;
    }

    private static int Accessor(List<Action<Utf8JsonWriter>> accessors, int view, int componentType, int count, string type, bool normalised, float[]? min = null, float[]? max = null)
    {
        accessors.Add(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("bufferView"u8, view);
            writer.WriteNumber("componentType"u8, componentType);
            if (normalised)
            {
                writer.WriteBoolean("normalized"u8, true);
            }

            writer.WriteNumber("count"u8, count);
            writer.WriteString("type"u8, type);
            if (min is not null && max is not null)
            {
                writer.WriteStartArray("min"u8);
                foreach (var value in min)
                {
                    writer.WriteNumberValue(value);
                }

                writer.WriteEndArray();
                writer.WriteStartArray("max"u8);
                foreach (var value in max)
                {
                    writer.WriteNumberValue(value);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        });
        return accessors.Count - 1;
    }

    // The GLB container (glTF 2.0, section 4.4): a 12-byte header, the JSON chunk padded with spaces, the BIN chunk
    // padded with zeros, each to 4 bytes.
    private static byte[] Container(byte[] json, byte[] bin)
    {
        var jsonLength = (json.Length + 3) & ~3;
        var binLength = (bin.Length + 3) & ~3;
        var file = new byte[12 + 8 + jsonLength + 8 + binLength];
        var span = file.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], (uint)file.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], (uint)jsonLength);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], JsonChunk);
        json.CopyTo(span[20..]);
        span.Slice(20 + json.Length, jsonLength - json.Length).Fill((byte)' ');
        var binStart = 20 + jsonLength;
        BinaryPrimitives.WriteUInt32LittleEndian(span[binStart..], (uint)binLength);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(binStart + 4)..], BinChunk);
        bin.CopyTo(span[(binStart + 8)..]);
        return file;
    }
}
