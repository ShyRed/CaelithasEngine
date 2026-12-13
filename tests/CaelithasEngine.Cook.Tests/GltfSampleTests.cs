using System.Numerics;
using System.Security.Cryptography;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Tests;

// Goldens on Khronos glTF-Sample-Assets (Assets/gltf, Provenance in Assets/gltf/provenance.json). They live in Git
// LFS, so they run in CI's lfs-assets job, which has the content, and not in build-test, which has only pointers.
[Trait("Category", "Lfs")]
public sealed class GltfSampleTests
{
    // Each sample cooks to pinned bytes (the first 16 bytes of the cooked mesh's SHA-256), and to what its spec feature
    // means: a change in output fails here and bumps GltfImporter.Version with a new hash, as for Generators (ADR 0006).
    [Theory]
    [InlineData("EmissiveStrengthTest/glTF-Binary/EmissiveStrengthTest.glb", "e31991fc555237c0c16a1d247d18e272")]
    [InlineData("SimpleSparseAccessor/glTF/SimpleSparseAccessor.gltf", "85439e0366b0041ce355bd0d9327bf8e")]
    [InlineData("SimpleSparseAccessor/glTF-Embedded/SimpleSparseAccessor.gltf", "85439e0366b0041ce355bd0d9327bf8e")]
    [InlineData("TextureTransformTest/glTF/TextureTransformTest.gltf", "debba463c163b55e292eb19d29eeb8be")]
    [InlineData("AnimatedMorphCube/glTF-Quantized/AnimatedMorphCube.gltf", "6a315ec2c6cb7272b4ade2b661e7ba49")]
    [InlineData("MeshoptCubeTest/glTF-Meshopt/MeshoptCubeTest.gltf", "e8d22053d46fcb0e32415486d6b6c485")]
    public void Import_Sample_CooksPinnedBytesThatKeepItsFeature(string path, string hash)
    {
        var (file, header) = Cook(path);

        Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(file).AsSpan(0, 16)));
        var materials = MeshFile.Materials(file, header).ToArray();
        switch (path[..path.IndexOf('/', StringComparison.Ordinal)])
        {
            case "EmissiveStrengthTest": // KHR_materials_emissive_strength, materials in file order
                Assert.Equal([4f, 1, 2, 1, 8, 16], materials.Select(m => m.Emissive.W));
                Assert.Equal(new Vector3(0.1f, 0.5f, 0.9f), new Vector3(materials[0].Emissive.X, materials[0].Emissive.Y, materials[0].Emissive.Z));
                break;
            case "SimpleSparseAccessor": // sparse values (1, 2), (3, 3), (5, 4) replace vertices 8, 10 and 12
                Assert.Equal(new Vector3(6, 4, 0), header.BoundsMax);
                break;
            case "TextureTransformTest": // KHR_texture_transform: materials "Rotation" and "All"
                Assert.Equal(0.39269908f, materials[3].BaseColorTexture.Rotation);
                Assert.Equal((new Vector2(-0.2f, -0.1f), 0.3f, new Vector2(1.5f, 1.5f)), (materials[5].BaseColorTexture.Offset, materials[5].BaseColorTexture.Rotation, materials[5].BaseColorTexture.Scale));
                break;
            case "AnimatedMorphCube": // KHR_mesh_quantization: unsigned short positions, dequantized by the node scale
                Assert.True(Vector3.Distance(header.BoundsMin, new Vector3(-1)) < 1e-3f && Vector3.Distance(header.BoundsMax, new Vector3(1)) < 1e-3f, $"{header.BoundsMin} to {header.BoundsMax}");
                break;
            case "MeshoptCubeTest": // KHR_meshopt_compression with every filter, 35 meshes on 35 nodes
                Assert.Equal(35, header.SubmeshCount);
                break;
        }
    }

    // Draco is refused by name, with what to do instead.
    [Fact]
    public void Import_DracoSample_IsRefused()
    {
        var exception = Assert.Throws<InvalidDataException>(() => Cook("Box/glTF-Draco/Box.gltf"));

        Assert.Contains("Draco", exception.Message, StringComparison.Ordinal);
    }

    private static (byte[] File, MeshFileHeader Header) Cook(string path)
    {
        var full = Path.Combine(AppContext.BaseDirectory, "Assets", "gltf", path);
        var folder = Path.GetDirectoryName(full)!;
        var output = new ImportOutput();
        Gltf.GltfImporter.Import(
            AssetName.Parse("samples/model.gltf"),
            File.ReadAllBytes(full),
            uri => File.ReadAllBytes(Path.Combine(folder, uri)),
            uri => Gltf.GltfImages.CookedName(AssetName.Parse($"samples/{uri.ToLowerInvariant()}")),
            output);
        return GltfModels.Mesh(output.Assets);
    }
}
