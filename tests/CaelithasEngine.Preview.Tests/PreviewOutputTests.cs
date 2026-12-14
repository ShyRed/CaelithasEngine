using System.Numerics;
using CaelithasEngine.Cook;
using CaelithasEngine.Cook.Gltf;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Preview.Tests;

/// <summary>What Preview draws and exports: pinned turntable pixels, and GLBs the engine's own glTF reader takes back.</summary>
public sealed class PreviewOutputTests
{
    // The CPU rasteriser is integer after one quantisation, so a turntable's pixels are the same on every OS and the
    // lock file can hash them. A change in the drawing or the stand-in's mesh moves this hash: review the new picture
    // (preview stand-in-rock --recipe rock.json --seed 7 --out rock.png) and pin it.
    [Fact]
    public void Turntable_OfAFixedRecipe_HasPinnedPixels()
    {
        var recipe = new Generators.StandInRockPreview().Parse("""{"subdivisions": 3}"""u8);

        var picture = PreviewCommand.Single(recipe, 7, OutputKind.Png, out var failure);

        Assert.Null(failure);
        Assert.Equal("9d4a2f3b4369c41ffa90d5fb11a9fda7", picture!.Value.Hash);
    }

    // A GLB holds every Detail Level as its own mesh, which our glTF reader reads back to the same positions and
    // indices, and which Cook's importer cooks, with the embedded maps as textures.
    [Fact]
    public void Glb_RoundTrips_ThroughTheEnginesGltfReaderAndImporter()
    {
        var recipe = new Generators.StandInRockPreview().Parse("""{"subdivisions": 3, "material": {"template": "rock", "size": 16}}"""u8);
        var output = recipe.Generate(3, new GenScratch(SeedRunner.ScratchBytes));
        var glb = GlbWriter.Write(output.Mesh!, output.Material);

        var document = GltfDocument.Read(glb, _ => throw new InvalidOperationException("A GLB has no external buffers."));
        var levels = output.Mesh!.Levels;
        Assert.Equal(levels.Length, document.Root.Meshes!.Length);
        for (var i = 0; i < levels.Length; i++)
        {
            var primitive = Assert.Single(document.Root.Meshes[i].Primitives!);
            var positions = new float[document.Count(primitive.Attributes!["POSITION"]) * 3];
            document.ReadFloats(primitive.Attributes["POSITION"], positions);
            var indices = new uint[document.Count(primitive.Indices!.Value)];
            document.ReadIndices(primitive.Indices.Value, indices);
            Assert.Equal(levels[i].Vertices.ToArray().SelectMany(v => new[] { v.Position.X, v.Position.Y, v.Position.Z }), positions);
            Assert.Equal(levels[i].Indices.ToArray(), indices);
        }

        var imported = new ImportOutput();
        new GltfImporter().Import(new ImportSource(AssetName.Parse("preview/rock.glb"), glb), imported);
        var mesh = imported.Assets.Single(a => a.Name.Value.EndsWith(".mesh", StringComparison.Ordinal)).Content;
        Assert.True(MeshFile.TryRead(mesh, out var header, out var problem), problem);
        Assert.Equal(levels.ToArray().Sum(l => l.Indices.Length), header.IndexCount);
        Assert.Equal(3, imported.Assets.Count(a => a.Name.Value.EndsWith(".ktx2", StringComparison.Ordinal)));
    }

    // Colour 0 (alpha 0) means "no colour". glTF multiplies COLOR_0 into the base colour, so a GLB of an uncoloured
    // mesh leaves it out: written as zeros, the mesh would show black, or be cut away under alpha MASK.
    [Fact]
    public void Glb_OfAnUncolouredMesh_HasNoVertexColours()
    {
        var draft = MeshDraft.Take(new GenScratch(1 << 16), 3, 3);
        draft.AddVertex(new MeshFileVertex(Vector3.Zero, Vector3.UnitY, Vector4.Zero, Vector2.Zero, Vector2.Zero, 0, 0));
        draft.AddVertex(new MeshFileVertex(Vector3.UnitX, Vector3.UnitY, Vector4.Zero, Vector2.Zero, Vector2.Zero, 0, 0));
        draft.AddVertex(new MeshFileVertex(Vector3.UnitZ, Vector3.UnitY, Vector4.Zero, Vector2.Zero, Vector2.Zero, 0, 0));
        draft.AddTriangle(0, 2, 1);
        var level = draft.ToDetailLevel();
        var mesh = MeshBundle.Create([level, level, level, level], DetailBudgets.Rock, PhysicsDescription.None);

        var document = GltfDocument.Read(GlbWriter.Write(mesh, null), _ => throw new InvalidOperationException("A GLB has no external buffers."));

        Assert.All(document.Root.Meshes!, m => Assert.DoesNotContain("COLOR_0", m.Primitives!.Single().Attributes!.Keys));
    }
}
