using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Tests;

/// <summary>The <c>gltf</c> importer's behaviours: what a model cooks into, read back through <see cref="MeshFile"/>.</summary>
// Serial: holds an allocation test (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class GltfImportTests
{
    // A GLB cooks into one mesh, with node transforms applied, and its embedded image into a texture, stored. The
    // material keeps its factors and names its texture by the texture's Asset name.
    [Fact]
    public void Import_TexturedGlb_CooksTransformedMeshMaterialAndEmbeddedImage()
    {
        var assets = GltfModels.Import("props/tri.glb", GltfModels.Glb(GltfModels.Triangle(), GltfModels.TriangleBin()));

        Assert.Equal(["props/tri.image0.ktx2", "props/tri.mesh"], assets.Select(a => a.Name.Value).Order(StringComparer.Ordinal));
        var image = assets.Single(a => a.Name.Value == "props/tri.image0.ktx2");
        Assert.Equal(("Bc7Srgb, 1 x 1, 1 levels", PackCompression.Stored), (image.Info, image.Compression));
        var (file, header) = GltfModels.Mesh(assets);
        Assert.Equal((3, 3, 1, 1), (header.VertexCount, header.IndexCount, header.SubmeshCount, header.MeshletCount));
        Assert.Equal(new Vector3(10, 0, 0), header.BoundsMin);
        Assert.Equal(new Vector3(11, 1, 0), header.BoundsMax);
        var vertices = MeshFile.Vertices(file, header).ToArray();
        Assert.All(vertices, v => Assert.Equal(new Vector3(0, 0, 1), v.Normal));
        Assert.Contains(vertices, v => v.Position == new Vector3(11, 0, 0) && v.TexCoord0 == new Vector2(1, 0));
        var material = Assert.Single(MeshFile.Materials(file, header).ToArray());
        Assert.Equal(new Vector4(1, 0.5f, 0.25f, 1), material.BaseColor);
        Assert.Equal(new Vector4(1, 1, 1, 1), material.Emissive);
        Assert.Equal((0f, 1f), (material.Metallic, material.Roughness));
        var texture = MeshFile.Textures(file, header)[material.BaseColorTexture.Texture];
        Assert.Equal("props/tri.image0.ktx2", Encoding.ASCII.GetString(MeshFile.TextureName(file, header, texture)));
        Assert.Equal(-1, material.NormalTexture.Texture);
    }

    // The material slot that uses an embedded image decides how it cooks, whatever else would: base colour and
    // emissive are sRGB colour, a normal map BC5, metallic-roughness and occlusion linear data.
    [Theory]
    [InlineData("materials[0].emissiveTexture={\"index\":0}", "Bc7Srgb")]
    [InlineData("materials[0].pbrMetallicRoughness.baseColorTexture=null;materials[0].normalTexture={\"index\":0}", "Bc5Unorm")]
    [InlineData("materials[0].pbrMetallicRoughness.baseColorTexture=null;materials[0].occlusionTexture={\"index\":0}", "Bc7Unorm")]
    [InlineData("materials[0].pbrMetallicRoughness.baseColorTexture=null;materials[0].pbrMetallicRoughness.metallicRoughnessTexture={\"index\":0}", "Bc7Unorm")]
    [InlineData("materials[0].pbrMetallicRoughness.baseColorTexture=null", "Bc7Srgb")] // a texture no material uses still cooks, as colour
    public void Import_EmbeddedImage_CooksAsTheSlotThatUsesIt(string changes, string format)
    {
        var json = GltfModels.Triangle();
        Change(json, changes);

        var assets = GltfModels.Import("props/tri.glb", GltfModels.Glb(json, GltfModels.TriangleBin()));

        Assert.StartsWith(format + ",", assets.Single(a => a.Name.Value == "props/tri.image0.ktx2").Info, StringComparison.Ordinal);
    }

    // A model that breaks the spec, needs what the importer lacks, or could read out of bounds is refused with a
    // reason, never with another exception: the glTF-Validator's errors that guard memory and meaning
    // (docs/research/gltf-import.md). Each change is "path=json" on the triangle; ';' separates several.
    [Theory]
    [InlineData("asset.version=\"1.0\"", "only glTF 2.x")]
    [InlineData("extensionsUsed=[\"KHR_draco_mesh_compression\"];extensionsRequired=[\"KHR_draco_mesh_compression\"]", "Draco")]
    [InlineData("extensionsUsed=[\"KHR_lights_punctual\"];extensionsRequired=[\"KHR_lights_punctual\"]", "'KHR_lights_punctual', which is not supported")]
    [InlineData("extensionsRequired=[\"KHR_texture_transform\"]", "extensionsUsed does not list")]
    [InlineData("buffers[0].byteLength=0", "at least 1")]
    [InlineData("buffers[0].byteLength=4096", "its data holds 176 bytes")]
    [InlineData("buffers[0].uri=\"data:application/octet-stream;base64,@@@@\"", "not valid base64")]
    [InlineData("buffers[0].uri=\"https://example.com/a.bin\"", "not a relative URI")]
    [InlineData("buffers[0].uri=\"../../a.bin\"", "leaves the source folder")]
    [InlineData("buffers[0].uri=\"Model.bin\"", "not an Asset name")]
    [InlineData("buffers[0].uri=\"model.bin\"", "not in the source folder")]
    [InlineData("bufferViews[0].byteOffset=9223372036854775800", "lies outside buffers[0]")] // offset + length wraps
    [InlineData("bufferViews[0].byteLength=200", "lies outside buffers[0]")]
    [InlineData("bufferViews[0].byteStride=6", "byteStride is 6")]
    [InlineData("bufferViews[0].byteStride=256", "byteStride is 256")]
    [InlineData("bufferViews[0].buffer=7", "bufferViews[0].buffer is 7")]
    [InlineData("accessors[0].byteOffset=2", "not aligned")]
    [InlineData("accessors[0].count=4", "runs past the end")]
    [InlineData("accessors[0].count=2147483647", "count is 2147483647")]
    [InlineData("accessors[0].componentType=5124", "componentType 5124")]
    [InlineData("accessors[0].type=\"VEC5\"", "type 'VEC5'")]
    [InlineData("accessors[0].bufferView=99", "bufferView is 99")]
    [InlineData("accessors[0].normalized=true", "normalized")]
    [InlineData("bufferViews[0].byteStride=8", "less than its 12-byte elements")]
    [InlineData("accessors[2].sparse={\"count\":4,\"indices\":{\"bufferView\":3,\"componentType\":5123},\"values\":{\"bufferView\":2}}", "sparse.count is 4")]
    [InlineData("accessors[2].sparse={\"count\":2,\"indices\":{\"bufferView\":3,\"componentType\":5126},\"values\":{\"bufferView\":2}}", "componentType 5126")]
    [InlineData("accessors[2].sparse={\"count\":3,\"indices\":{\"bufferView\":3,\"componentType\":5123},\"values\":{\"bufferView\":3}}", "runs past its view")]
    [InlineData("accessors[2].sparse={\"count\":2,\"indices\":{\"bufferView\":2,\"componentType\":5123},\"values\":{\"bufferView\":2}}", "increase strictly")] // indices 0, 0
    [InlineData("accessors[2].sparse={\"count\":1,\"indices\":{\"bufferView\":0,\"componentType\":5125,\"byteOffset\":12},\"values\":{\"bufferView\":2}}", "stay below 3")] // 1.0f as an index
    [InlineData("accessors[3].type=\"VEC3\";accessors[3].count=1", "indices must be an unnormalized SCALAR")]
    [InlineData("meshes[0].primitives[0].indices=0", "indices must be an unnormalized SCALAR")]
    [InlineData("meshes[0].primitives[0].attributes={\"POSITION\":0,\"NORMAL\":1};accessors[1].count=2", "different counts")]
    [InlineData("meshes[0].primitives[0].material=3", "material is 3")]
    [InlineData("nodes[0].children=[0]", "two parents or is its own child")]
    [InlineData("nodes=[{\"children\":[1]},{\"children\":[0]},{\"mesh\":0}];scenes[0].nodes=[2]", "in a loop")]
    [InlineData("nodes=[{\"children\":[1]},{\"mesh\":0}];scenes[0].nodes=[1]", "not a root")]
    [InlineData("nodes[0].matrix=[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1]", "both a matrix and")]
    [InlineData("nodes[0].translation=[1,2]", "wrong length")]
    [InlineData("nodes[0].mesh=4", "mesh is 4")]
    [InlineData("nodes[0].scale=[1e30,1,1]", "position past")] // finite, but its bounds overflow float
    [InlineData("scene=3", "scene is 3")]
    [InlineData("materials[0].alphaMode=\"FADE\"", "unknown alphaMode")]
    [InlineData("materials[0].pbrMetallicRoughness.baseColorTexture.index=5", "texture index is 5")]
    [InlineData("textures[0].source=null", "no source image")]
    [InlineData("images[0].mimeType=null", "needs a mimeType")]
    // A few hundred bytes of JSON asking for 200,000 zero vertices: welded to one vertex, every triangle repeats it and is
    // dropped before meshoptimizer, which spent minutes on such a fan. With more zeros than a model may hold without
    // data, it is refused before anything is allocated.
    [InlineData("meshes[0].primitives[0].attributes={\"POSITION\":0};accessors[0].bufferView=null;accessors[0].count=200000;accessors[3].bufferView=null;accessors[3].count=600000", "no triangles to cook")]
    [InlineData("meshes[0].primitives[0].attributes={\"POSITION\":0};accessors[0].bufferView=null;accessors[0].count=16777215;accessors[3].bufferView=null;accessors[3].count=16777215", "without a bufferView")]
    [InlineData("materials[0].pbrMetallicRoughness.baseColorFactor=null", "wrong length")] // a literal null overwrites the default
    [InlineData("materials[0].emissiveFactor=null", "wrong length")]
    [InlineData("materials[0].alphaMode=null", "unknown alphaMode")]
    [InlineData("extensionsUsed=[\"KHR_texture_transform\"];materials[0].pbrMetallicRoughness.baseColorTexture.extensions={\"KHR_texture_transform\":{\"offset\":null}}", "transform of the wrong shape")]
    [InlineData("extensionsUsed=[\"KHR_texture_transform\"];materials[0].pbrMetallicRoughness.baseColorTexture.extensions={\"KHR_texture_transform\":{\"scale\":null}}", "transform of the wrong shape")]
    [InlineData("textures[0].sampler=0;samplers=[{\"magFilter\":1}]", "not a glTF value")]
    [InlineData("meshes[0].primitives[0].mode=1", "points or lines")]
    [InlineData("meshes[0].primitives[0].attributes={\"NORMAL\":1}", "no POSITION")]
    [InlineData("accessors[1].componentType=5121;accessors[1].normalized=true", "NORMAL accessor is VEC3 of component type 5121")]
    [InlineData("accessors[0].componentType=5122", "POSITION accessor is VEC3 of component type 5122")] // quantized without KHR_mesh_quantization
    [InlineData("accessors[3].bufferView=1;accessors[3].componentType=5125", "has index 1065353216")] // the normals' 1.0f as an index
    [InlineData("meshes[0].primitives[0].indices=null;accessors[0].count=2;accessors[1].count=2;accessors[2].count=2", "not a whole number of triangles")]
    [InlineData("materials[0].pbrMetallicRoughness.baseColorTexture.texCoord=2", "TEXCOORD_2")]
    [InlineData("materials[0].normalTexture={\"index\":0}", "images[0] is colour for materials[0].pbrMetallicRoughness.baseColorTexture and a normal map for materials[0].normalTexture")]
    [InlineData("bufferViews[4].byteLength=20", "images[0] can't be cooked")] // a cut-off PNG
    public void Import_DamagedOrUnsupportedModel_IsRefusedWithAReason(string changes, string reason)
    {
        var json = GltfModels.Triangle();
        Change(json, changes);

        var model = GltfModels.Glb(json, GltfModels.TriangleBin());
        var exception = Assert.Throws<InvalidDataException>(() => GltfModels.Import("props/tri.glb", model));

        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    // Front faces stay counter-clockwise and match their normals whatever the source does: a mirroring node flips the
    // winding, a primitive without normals gets flat ones, and strips and fans become the same triangle.
    [Theory]
    [InlineData("")]
    [InlineData("nodes[0].scale=[-1,1,1]")]
    [InlineData("nodes[0].rotation=[0,1,0,0]")] // half a turn about Y: faces -Z
    [InlineData("meshes[0].primitives[0].attributes={\"POSITION\":0,\"TEXCOORD_0\":2}")]
    [InlineData("meshes[0].primitives[0].mode=5")]
    [InlineData("meshes[0].primitives[0].mode=6")]
    public void Import_AnyNodeOrPrimitiveKind_TrianglesFaceTheirNormals(string change)
    {
        var json = GltfModels.Triangle();
        if (change.Length > 0)
        {
            var equals = change.IndexOf('=', StringComparison.Ordinal);
            GltfModels.Set(json, change[..equals], change[(equals + 1)..]);
        }

        var (file, header) = GltfModels.Mesh(GltfModels.Import("props/tri.glb", GltfModels.Glb(json, GltfModels.TriangleBin())));

        var vertices = MeshFile.Vertices(file, header);
        var indices = MeshFile.Indices(file, header);
        Assert.Equal(3, indices.Length);
        var a = vertices[(int)indices[0]];
        var b = vertices[(int)indices[1]];
        var c = vertices[(int)indices[2]];
        var face = Vector3.Normalize(Vector3.Cross(b.Position - a.Position, c.Position - a.Position));
        foreach (var vertex in (MeshFileVertex[])[a, b, c])
        {
            Assert.True(Vector3.Dot(face, vertex.Normal) > 0.999f, $"face {face}, normal {vertex.Normal}");
        }
    }

    // A fan around one vertex keeps every triangle, but no cooked vertex serves more than 256 corners: the shared vertex
    // is copied, which keeps meshoptimizer's work linear (it is quadratic in a vertex's triangle count).
    [Fact]
    public void Import_FanAroundOneVertex_KeepsEveryTriangleWithBoundedSharing()
    {
        const int Ring = 3000;
        var positions = new float[(Ring + 1) * 3]; // the centre, then the ring
        for (var i = 1; i <= Ring; i++)
        {
            positions[3 * i] = MathF.Cos(i * MathF.Tau / Ring);
            positions[(3 * i) + 1] = MathF.Sin(i * MathF.Tau / Ring);
        }

        var bin = MemoryMarshal.AsBytes(positions.AsSpan()).ToArray();
        var json = GltfModels.Triangle();
        GltfModels.Set(json, "meshes[0].primitives", "[{\"attributes\":{\"POSITION\":0},\"mode\":6}]");
        GltfModels.Set(json, "materials", "null");
        GltfModels.Set(json, "textures", "null");
        GltfModels.Set(json, "images", "null");
        GltfModels.Set(json, "buffers", $"[{{\"byteLength\":{bin.Length}}}]");
        GltfModels.Set(json, "bufferViews", $"[{{\"buffer\":0,\"byteLength\":{bin.Length}}}]");
        GltfModels.Set(json, "accessors", $"[{{\"bufferView\":0,\"componentType\":5126,\"count\":{Ring + 1},\"type\":\"VEC3\"}}]");

        var (file, header) = GltfModels.Mesh(GltfModels.Import("props/fan.glb", GltfModels.Glb(json, bin)));

        var indices = MeshFile.Indices(file, header);
        Assert.Equal((Ring - 1) * 3, indices.Length);
        var uses = new int[header.VertexCount];
        foreach (var index in indices)
        {
            uses[index]++;
        }

        Assert.InRange(uses.Max(), 1, 256);
    }

    // Meshopt-compressed views, EXT_meshopt_compression or its successor KHR_meshopt_compression, decode with
    // meshoptimizer to the bytes they replace, so the cooked mesh is the uncompressed model's. The compressed views read
    // a fallback buffer that has no data, as gltfpack writes them.
    [Theory]
    [InlineData("EXT_meshopt_compression")]
    [InlineData("KHR_meshopt_compression")]
    public void Import_MeshoptCompressedViews_CookTheSameMeshAsUncompressed(string extension)
    {
        var plain = GltfModels.Import("props/tri.glb", GltfModels.Glb(GltfModels.Triangle(), GltfModels.TriangleBin()));
        var (json, bin) = GltfModels.MeshoptTriangle(extension);

        var compressed = GltfModels.Import("props/tri.glb", GltfModels.Glb(json, bin));

        Assert.Equal(GltfModels.Mesh(plain).File, GltfModels.Mesh(compressed).File);
    }

    // KHR_texture_basisu's KTX2 image is the one a material names, transcoded to BC7; the PNG fallback is not cooked.
    // A KTX2 image keeps its own format, so using it as two kinds (here base colour and normal map) is no conflict.
    [Fact]
    public void Import_TextureWithBasisu_CooksAndNamesTheKtx2Image()
    {
        var json = GltfModels.Triangle();
        var bin = GltfModels.TriangleBin().ToList();
        bin.AddRange(new byte[(4 - (bin.Count % 4)) % 4]);
        var at = bin.Count;
        bin.AddRange(TextureImporterTests.Uastc([.. Enumerable.Repeat((byte)200, 4 * 4 * 4)], 4, 4));
        GltfModels.Set(json, "extensionsUsed", "[\"KHR_texture_basisu\"]");
        GltfModels.Set(json, "textures[0].extensions", "{\"KHR_texture_basisu\":{\"source\":1}}");
        GltfModels.Set(json, "materials[0].normalTexture", "{\"index\":0}");
        GltfModels.Set(json, "images", "[{\"bufferView\":4,\"mimeType\":\"image/png\"},{\"bufferView\":5,\"mimeType\":\"image/ktx2\"}]");
        json["bufferViews"]!.AsArray().Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = at, ["byteLength"] = bin.Count - at });
        GltfModels.Set(json, "buffers[0].byteLength", $"{bin.Count}");

        var assets = GltfModels.Import("props/tri.glb", GltfModels.Glb(json, bin.ToArray()));

        Assert.Equal(["props/tri.image1.ktx2", "props/tri.mesh"], assets.Select(a => a.Name.Value).Order(StringComparer.Ordinal));
        Assert.StartsWith("Bc7Srgb, 4 x 4", assets[0].Name.Value == "props/tri.mesh" ? assets[1].Info : assets[0].Info, StringComparison.Ordinal);
        var (file, header) = GltfModels.Mesh(assets);
        var texture = MeshFile.Textures(file, header)[MeshFile.Materials(file, header)[0].BaseColorTexture.Texture];
        Assert.Equal("props/tri.image1.ktx2", Encoding.ASCII.GetString(MeshFile.TextureName(file, header, texture)));
    }

    // Reading a 10 MB GLB and its accessors into the caller's arrays allocates only the JSON model, not the binary
    // chunk again: views and accessors read the file's memory where it lies.
    [Fact]
    public void Read_TenMegabyteGlb_AllocatesOnlyItsOutputBuffers()
    {
        const int vertices = 280_000;
        var bin = new byte[(vertices * 24) + (vertices * 12)];
        var json = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse($$"""
            {
              "asset": { "version": "2.0" },
              "buffers": [ { "byteLength": {{bin.Length}} } ],
              "bufferViews": [
                { "buffer": 0, "byteLength": {{vertices * 24}}, "byteStride": 24 },
                { "buffer": 0, "byteOffset": {{vertices * 24}}, "byteLength": {{vertices * 12}} }
              ],
              "accessors": [
                { "bufferView": 0, "componentType": 5126, "count": {{vertices}}, "type": "VEC3" },
                { "bufferView": 0, "byteOffset": 12, "componentType": 5126, "count": {{vertices}}, "type": "VEC3" },
                { "bufferView": 1, "componentType": 5125, "count": {{vertices * 3}}, "type": "SCALAR" }
              ],
              "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0, "NORMAL": 1 }, "indices": 2 } ] } ]
            }
            """)!;
        var glb = GltfModels.Glb(json, bin);
        Assert.True(glb.Length > 10_000_000, $"{glb.Length} bytes");
        var positions = new float[vertices * 3];
        var normals = new float[vertices * 3];
        var indices = new uint[vertices * 3];
        void Read()
        {
            var document = Gltf.GltfDocument.Read(glb, _ => throw new InvalidDataException("no external buffers"));
            document.ReadFloats(0, positions);
            document.ReadFloats(1, normals);
            document.ReadIndices(2, indices);
        }

        Read();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Read();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 16 * 1024, $"Reading allocated {allocated} bytes.");
    }

    // Applies "path=json" changes to a model; ';' separates several.
    private static void Change(JsonNode json, string changes)
    {
        foreach (var change in Regex.Split(changes, @";(?=[a-zA-Z]+[\[.=])"))
        {
            var equals = change.IndexOf('=', StringComparison.Ordinal);
            GltfModels.Set(json, change[..equals], change[(equals + 1)..]);
        }
    }
}
