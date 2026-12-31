using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>The Generator of cloaks (docs/design/cloaks.md). All of its output is for looks.</summary>
/// <remarks>
/// It measures the wearer in what they have on and lays cloth over that: smooth over the shoulders, where it moves with the body, and free from
/// there on strips of bones, which the Animation package swings (<c>ChainPlan.Of</c>). The wearer's own mesh and bones stay as they are.
/// </remarks>
[Deterministic]
public sealed class CloakGenerator : Generator<CloakRecipe, CloakBundle>
{
    /// <summary>The material slot of the cloth.</summary>
    public const uint Cloth = 0;

    /// <summary>The material slot of the brooch.</summary>
    public const uint Clasp = 1;

    private static readonly DetailBudgets Budgets = new(7_000, 2_400, 800, 260);

    private static ReadOnlySpan<int> Rows => [32, 20, 12, 8];

    private static ReadOnlySpan<int> Columns => [100, 54, 28, 12];

    private static ReadOnlySpan<int> Rim => [16, 12, 8, 5];

    // The third has three columns a fold, which leaves little of one: so late that it isn't drawn at Low, which switches four times as early, as far as a camera stands behind its player.
    private static ReadOnlySpan<float> Switches => [0.35f, 0.04f, 0.02f, 0];

    /// <inheritdoc/>
    public override string Id => "cloak";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    public override int LookRevision => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public override CloakBundle Generate(in CloakRecipe recipe, in GenContext context)
    {
        recipe.Cloak.Validate();
        var human = new HumanGenerator().Generate(recipe.Wearer.Human, context);
        var worn = new HumanMeshGenerator().Generate(recipe.Wearer, context).Levels[0];
        var form = new GarmentForm([.. worn.Vertices.ToArray().Select(static vertex => vertex.Position)], [.. worn.Weights], human.Names, human.Skeleton.Joints);
        return Make(recipe.Cloak, form, human.Skeleton, recipe.Wearer.Human.Seed.Derive("cloak"), context);
    }

    [VisualOutput]
    private static CloakBundle Make(Cloak cloak, GarmentForm form, Skeleton wearer, Seed seed, in GenContext context)
    {
        var drape = new CloakDrape(cloak, form, seed);
        var (bones, names) = (wearer.Bones.ToBuilder(), form.Names.All.ToBuilder());
        var strips = ImmutableArray.CreateBuilder<CloakStrip>();
        var chest = form.Names.IndexOf(HumanoidBones.UpperChest);
        for (var strip = 0; strip < cloak.Strips.Length; strip++)
        {
            var own = ImmutableArray.CreateBuilder<string>();
            for (var i = 0; i < cloak.Bones; i++)
            {
                bones.Add(new Bone(i == 0 ? chest : bones.Count - 1, drape.Joint(strip, i)));
                own.Add($"cloak{strip}.{i}");
            }

            names.AddRange(own);
            strips.Add(new CloakStrip(own.ToImmutable(), drape.Joint(strip, cloak.Bones) - bones[^1].Position));
        }

        var skeleton = new Skeleton(bones.ToImmutable(), wearer.Legs, wearer.Head);
        var levels = new DetailLevel[MeshBundle.LevelCount];

        // The wearer's mesh has taken most of the call's own scratch, and keeps it to the call's end.
        var scratch = new GenScratch(8 << 20);
        for (var level = 0; level < levels.Length; level++)
        {
            context.ThrowIfCancelled();
            scratch.Reset();
            var mesh = MeshDraft.Take(scratch, 2 * Budgets.Of(0), 3 * Budgets.Of(0));
            var spots = new SheetSpot[2 * Budgets.Of(0)];
            mesh.StartPart(Cloth);

            // A coarse level's quads cut across the folds. Normals from inside those would look away from who sees them, and mirror the sky as pale lines.
            var sheet = new Sheet { Rows = Rows[level], Columns = Columns[level], Part = static _ => (0, 1), Keep = [CloakDrape.Roll, CloakDrape.Free], HasQuadNormals = level > 0 };
            var first = mesh.Lay(sheet, drape.At, spots);
            for (var v = first; v < mesh.VertexCount; v++)
            {
                var (along, around) = (spots[v - first].Along, spots[v - first].Around);
                mesh.Vertices[v] = mesh.Vertices[v] with { Color = Rgba(cloak.Colour * drape.Light(along, around)), TexCoord0 = drape.Cut(along, around) / HumanMeshGenerator.TileMetres };
                mesh.Weigh(v, drape.Weigh(along, around));
            }

            // A low dome over the place where both edges meet.
            mesh.StartPart(Clasp);
            var dome = new Sheet { Rows = Math.Max(4 - level, 2), Columns = Rim[level] };
            first = mesh.Lay(dome, drape.Brooch, spots);
            var held = drape.Weigh(CloakDrape.Roll, 0);
            for (var v = first; v < mesh.VertexCount; v++)
            {
                mesh.Vertices[v] = mesh.Vertices[v] with { Color = Rgba(cloak.Clasp) };
                mesh.Weigh(v, held);
            }

            mesh.Tangents();
            levels[level] = mesh.ToDetailLevel(0.02f / sheet.Rows, Switches[level]);
        }

        return new CloakBundle(MeshBundle.Create(levels, Budgets, PhysicsDescription.None, joints: skeleton.Joints), skeleton, new BoneNames(names.ToImmutable()), strips.ToImmutable(), drape.Body());
    }

    [VisualOutput]
    private static uint Rgba(Vector3 colour)
    {
        var c = Vector3.Clamp(colour, Vector3.Zero, Vector3.One) * 255;
        return (uint)MathF.Round(c.X) | ((uint)MathF.Round(c.Y) << 8) | ((uint)MathF.Round(c.Z) << 16) | 0xFF00_0000u;
    }
}
