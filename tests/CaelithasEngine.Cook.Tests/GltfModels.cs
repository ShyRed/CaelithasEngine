using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Brutal.MeshOptimizer;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Tests;

/// <summary>Hand-built glTF models for the importer's tests: a textured triangle to damage, and GLB packing.</summary>
internal static class GltfModels
{
    private static readonly int[] Sequence = [0, 1, 2];

    /// <summary>An embedded PNG: one texel, RGBA (255, 128, 64, 255), 70 bytes.</summary>
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4, 0x89, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x44, 0x41, 0x54, 0x78, 0xDA, 0x63, 0xF8, 0xDF, 0xE0, 0xF0, 0x1F, 0x00, 0x07, 0x00, 0x02, 0xBF, 0xF4, 0x89, 0xD5, 0xF2, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82];

    /// <summary>
    /// One triangle in the XY plane facing +Z, indexed with three ushorts, with normals, UVs, a textured material and a
    /// node that moves it by (10, 0, 0). Binary layout: positions 0–35, normals 36–71, UVs 72–95, indices 96–101
    /// (+2 padding), the 70-byte PNG 104–173.
    /// </summary>
    public static JsonObject Triangle() => (JsonObject)JsonNode.Parse("""
        {
          "asset": { "version": "2.0" },
          "scene": 0,
          "scenes": [ { "nodes": [ 0 ] } ],
          "nodes": [ { "mesh": 0, "translation": [ 10, 0, 0 ] } ],
          "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 0 } ] } ],
          "materials": [ {
            "pbrMetallicRoughness": { "baseColorFactor": [ 1, 0.5, 0.25, 1 ], "baseColorTexture": { "index": 0 }, "metallicFactor": 0 },
            "emissiveFactor": [ 1, 1, 1 ]
          } ],
          "textures": [ { "source": 0 } ],
          "images": [ { "bufferView": 4, "mimeType": "image/png" } ],
          "buffers": [ { "byteLength": 174 } ],
          "bufferViews": [
            { "buffer": 0, "byteOffset": 0, "byteLength": 36 },
            { "buffer": 0, "byteOffset": 36, "byteLength": 36 },
            { "buffer": 0, "byteOffset": 72, "byteLength": 24 },
            { "buffer": 0, "byteOffset": 96, "byteLength": 6 },
            { "buffer": 0, "byteOffset": 104, "byteLength": 70 }
          ],
          "accessors": [
            { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
            { "bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC3" },
            { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC2" },
            { "bufferView": 3, "componentType": 5123, "count": 3, "type": "SCALAR" }
          ]
        }
        """u8)!;

    /// <summary>The triangle's binary chunk.</summary>
    public static byte[] TriangleBin()
    {
        var bin = new byte[174];
        var floats = MemoryMarshal.Cast<byte, float>(bin.AsSpan(0, 96));
        float[] values = [0, 0, 0, 1, 0, 0, 0, 1, 0, /* normals */ 0, 0, 1, 0, 0, 1, 0, 0, 1, /* uv */ 0, 0, 1, 0, 0, 1];
        values.CopyTo(floats);
        BinaryPrimitives.WriteUInt16LittleEndian(bin.AsSpan(96), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(bin.AsSpan(98), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bin.AsSpan(100), 2);
        Png.CopyTo(bin, 104);
        return bin;
    }

    /// <summary>
    /// The triangle with its four geometry views compressed by meshoptimizer's encoders (vertex codec version 0, as
    /// <c>EXT_meshopt_compression</c> allows) and moved to a fallback buffer with no data, as gltfpack writes them.
    /// </summary>
    public static unsafe (JsonObject Json, byte[] Bin) MeshoptTriangle(string extension)
    {
        var plain = TriangleBin();
        var json = Triangle();
        var bin = new List<byte>(plain[104..]); // the image stays uncompressed, at 0
        json["bufferViews"]![4]!["byteOffset"] = 0;
        json["images"]![0]!["bufferView"] = 4;
        MeshOptimizer.EncodeVertexVersion(0);
        (int Offset, int Stride, int Count, string Mode)[] views = [(0, 12, 3, "ATTRIBUTES"), (36, 12, 3, "ATTRIBUTES"), (72, 8, 3, "ATTRIBUTES"), (96, 2, 3, "TRIANGLES")];
        for (var v = 0; v < views.Length; v++)
        {
            var (offset, stride, count, mode) = views[v];
            var encoded = new byte[256];
            long length;
            fixed (byte* source = plain)
            fixed (byte* target = encoded)
            {
                if (mode == "TRIANGLES")
                {
                    fixed (int* indices = Sequence)
                    {
                        length = (long)MeshOptimizer.EncodeIndexBuffer(target, (Brutal.ByteSize64)encoded.Length, indices, count);
                    }
                }
                else
                {
                    length = (long)MeshOptimizer.EncodeVertexBuffer(target, (Brutal.ByteSize64)encoded.Length, source + offset, count, (Brutal.ByteSize64)stride);
                }
            }

            while (bin.Count % 4 != 0)
            {
                bin.Add(0);
            }

            var at = bin.Count;
            bin.AddRange(encoded[..(int)length]);
            var view = (JsonObject)json["bufferViews"]![v]!;
            view["buffer"] = 1;
            view["extensions"] = new JsonObject
            {
                [extension] = new JsonObject
                {
                    ["buffer"] = 0, ["byteOffset"] = at, ["byteLength"] = (int)length, ["byteStride"] = stride, ["count"] = count, ["mode"] = mode,
                },
            };
        }

        MeshOptimizer.EncodeVertexVersion(1);
        json["buffers"] = new JsonArray(
            new JsonObject { ["byteLength"] = bin.Count },
            new JsonObject { ["byteLength"] = 104, ["extensions"] = new JsonObject { [extension] = new JsonObject { ["fallback"] = true } } });
        json["extensionsUsed"] = new JsonArray(extension);
        json["extensionsRequired"] = new JsonArray(extension);
        return (json, [.. bin]);
    }

    /// <summary>Packs JSON and a binary chunk into a GLB, padding the JSON with spaces and the binary with zeros.</summary>
    public static byte[] Glb(JsonNode json, ReadOnlySpan<byte> bin)
    {
        var text = Encoding.UTF8.GetBytes(json.ToJsonString());
        var jsonLength = (text.Length + 3) & ~3;
        var binLength = (bin.Length + 3) & ~3;
        var glb = new byte[12 + 8 + jsonLength + (bin.IsEmpty ? 0 : 8 + binLength)];
        BinaryPrimitives.WriteUInt32LittleEndian(glb, 0x46546C67);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(8), (uint)glb.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(12), (uint)jsonLength);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(16), 0x4E4F534A);
        glb.AsSpan(20, jsonLength).Fill((byte)' ');
        text.CopyTo(glb, 20);
        if (!bin.IsEmpty)
        {
            var at = 20 + jsonLength;
            BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(at), (uint)binLength);
            BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(at + 4), 0x004E4942);
            bin.CopyTo(glb.AsSpan(at + 8));
        }

        return glb;
    }

    /// <summary>
    /// Sets a value at a path such as <c>accessors[0].byteOffset</c>, creating objects on the way; the value is JSON, so
    /// <c>null</c> writes a literal null, which a model may not hold where the spec has a default.
    /// </summary>
    public static void Set(JsonNode root, string path, string value)
    {
        var parts = path.Split('.');
        var node = root;
        for (var i = 0; i < parts.Length; i++)
        {
            var (name, index) = Part(parts[i]);
            var last = i == parts.Length - 1;
            if (index is { } at)
            {
                var array = (JsonArray)node[name]!;
                if (last)
                {
                    array[at] = JsonNode.Parse(value);
                    return;
                }

                node = array[at]!;
            }
            else if (last)
            {
                node[name] = JsonNode.Parse(value);
            }
            else
            {
                node = node[name] ??= new JsonObject();
            }
        }
    }

    /// <summary>Imports a source through the <c>gltf</c> importer, with the given dependencies.</summary>
    public static IReadOnlyList<CookedAsset> Import(string name, byte[] content, params (string Name, byte[] Content)[] dependencies)
    {
        var output = new ImportOutput();
        new Gltf.GltfImporter().Import(
            new ImportSource(AssetName.Parse(name), content)
            {
                Dependencies = dependencies.ToDictionary(d => AssetName.Parse(d.Name), d => (ReadOnlyMemory<byte>)d.Content),
            },
            output);
        return output.Assets;
    }

    /// <summary>The cooked mesh an import added, checked by <see cref="MeshFile.TryRead"/>.</summary>
    public static (byte[] File, MeshFileHeader Header) Mesh(IReadOnlyList<CookedAsset> assets)
    {
        var mesh = assets.Single(a => a.Name.Value.EndsWith(".mesh", StringComparison.Ordinal)).Content;
        Assert.True(MeshFile.TryRead(mesh, out var header, out var problem), problem);
        return (mesh, header);
    }

    private static (string Name, int? Index) Part(string part)
    {
        var bracket = part.IndexOf('[', StringComparison.Ordinal);
        return bracket < 0 ? (part, null) : (part[..bracket], int.Parse(part[(bracket + 1)..^1], CultureInfo.InvariantCulture));
    }
}
