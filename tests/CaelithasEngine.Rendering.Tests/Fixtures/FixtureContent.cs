using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Rendering.Tests.Fixtures;

// Frozen content for renderer goldens (docs/design/testing-and-ci.md, "Screenshot goldens"): meshes and maps a Generator
// made once, kept under Fixtures/ with their Provenance (README.md), so a Generator's look can change without moving a
// golden that tests the renderer. Flat materials stand in for generated maps where a test needs only a colour.
internal static class FixtureContent
{
    // The broadleaf tree's bark and the grass's blades and petals, linear: near the generated maps' average colours.
    public static readonly float4 Bark = new(0.10f, 0.075f, 0.055f, 1);
    public static readonly float4 Blade = new(0.07f, 0.15f, 0.017f, 1);
    public static readonly float4 Petals = new(0.70f, 0.46f, 0.018f, 1);

    // The tree's Impostor, written out rather than ImpostorRequest.For's defaults, so a new default moves no golden.
    private static readonly ImpostorRequest TreeImpostor = new(
        ImpostorLayout.HemiOctahedral, 12, 2048, ImpostorChannels.AlbedoCoverage | ImpostorChannels.NormalDepth, Vector3.Zero);

    // A broadleaf tree with wind words: Level 0 and Level 3, with the switch heights they were made with. Levels 1 and 2
    // are Level 3 again, as a bush's are: no golden draws them, and the renderer uploads a repeated level once.
    public static MeshBundle Tree()
    {
        var level0 = DetailLevel.FromMeshFile(Read("tree-level-0.mesh"), switchScreenHeight: 0.5f);
        var level3 = DetailLevel.FromMeshFile(Read("tree-level-3.mesh"), switchScreenHeight: 0.09259259f);
        var budgets = new DetailBudgets(level0.Triangles, level3.Triangles, level3.Triangles, level3.Triangles);
        return MeshBundle.Create([level0, level3, level3, level3], budgets, PhysicsDescription.None, TreeImpostor);
    }

    // The bundle with a small Impostor, 4 x 4 views in a 256-texel atlas, for a test that needs a baked Impostor but not its
    // look: lavapipe takes 21 to 35 s to bake a tree's 12 x 12 views at 2048 texels (#369).
    public static MeshBundle WithSmallImpostor(MeshBundle bundle)
    {
        var any = new DetailBudgets(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
        return MeshBundle.Create(bundle.Levels, any, bundle.Physics, bundle.Impostor!.Value with { Views = 4, AtlasSize = 256 }, bundle.Caster);
    }

    // A grass clump, "meadow" or "flowers", all four levels: blades on slot 0, and the flowers' petals on slot 1.
    public static MeshBundle Grass(string name)
    {
        float[] switches = [0.12f, 0.06f, 0.025f, 0];
        var levels = new DetailLevel[MeshBundle.LevelCount];
        for (var l = 0; l < levels.Length; l++)
        {
            levels[l] = DetailLevel.FromMeshFile(Read($"{name}-level-{l}.mesh"), switchScreenHeight: switches[l]);
        }

        var budgets = new DetailBudgets(levels[0].Triangles, levels[1].Triangles, levels[2].Triangles, levels[3].Triangles);
        return MeshBundle.Create(levels, budgets, PhysicsDescription.None);
    }

    // One frozen map, such as "twig-albedo", its blocks as the Generator encoded them.
    public static CompressedTexture Map(string name)
    {
        var file = Read(name + ".ktx2");
        Span<Ktx2Level> levels = stackalloc Ktx2Level[Ktx2File.MaxLevels];
        if (!Ktx2File.TryReadHeader(file.AsSpan(0, Math.Min(file.Length, Ktx2File.MaxIndexLength)), file.Length, out var header, levels, out var problem))
        {
            throw new InvalidDataException($"Fixture {name}.ktx2: {problem}");
        }

        var blocks = new byte[header.Levels][];
        for (var l = 0; l < blocks.Length; l++)
        {
            var level = levels[l];
            blocks[l] = new byte[level.UncompressedLength];
            if (!Ktx2File.TryDecodeLevel(header, level, file.AsSpan((int)level.Offset, (int)level.Length), blocks[l], out problem))
            {
                throw new InvalidDataException($"Fixture {name}.ktx2, level {l}: {problem}");
            }
        }

        return new CompressedTexture(header.Format, header.Width, header.Height, blocks);
    }

    // A material's four frozen maps, such as "rock": albedo, normal, height and occlusion-roughness-metallic.
    public static MaterialTextures Maps(string name)
    {
        var albedo = Map(name + "-albedo");
        return new MaterialTextures(albedo.Width, albedo, Map(name + "-normal"), Map(name + "-height"), Map(name + "-orm"));
    }

    private static byte[] Read(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
}
