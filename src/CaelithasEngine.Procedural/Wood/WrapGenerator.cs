using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>The Generator of wound cloth: a <see cref="WrapRecipe"/> as a <see cref="MeshBundle"/> with one capsule and a mass (docs/design/wood.md).</summary>
/// <remarks>
/// One closed surface of one material, such as <see cref="WoodMaterials.Cloth"/>: the strip runs around it like a screw's thread, each
/// turn over the last. The vertex colour is what the material is multiplied by, linear: darker in the folds, brown and black where it burnt.
/// </remarks>
/// <example>
/// <code>
/// Mesh head = renderer.CreateMesh(new WrapGenerator().Generate(new WrapRecipe(Seed.From(3)) { Burnt = 0.9 }, context), [cloth]);
/// </code>
/// </example>
[Deterministic]
public sealed class WrapGenerator : Generator<WrapRecipe, MeshBundle>
{
    /// <summary>Wound cloth with the air in it, in kilograms per cubic metre.</summary>
    public const double Density = 300;

    private static readonly DetailBudgets Budgets = new(2_800, 800, 200, 60);

    // The share of a strip's width over which its edge rises from the turn below.
    private const float Rise = 0.3f;

    private static ReadOnlySpan<int> Rings => [62, 24, 9, 5];

    private static ReadOnlySpan<int> Around => [22, 16, 10, 6];

    private static ReadOnlySpan<float> Switches => [0.06f, 0.02f, 0.008f, 0];

    /// <inheritdoc/>
    public override string Id => "wrap";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public override MeshBundle Generate(in WrapRecipe recipe, in GenContext context)
    {
        recipe.Validate();
        var radius = recipe.Thickness / 2;
        var half = (float)((recipe.Length / 2) - radius);
        var physics = new PhysicsDescription(
            (float)(Math.PI * radius * radius * recipe.Length * Density), Vector3.Zero, capsules: [new CapsuleCollider(new Vector3(-half, 0, 0), new Vector3(half, 0, 0), (float)radius)]);
        var levels = new DetailLevel[MeshBundle.LevelCount];
        for (var level = 0; level < levels.Length; level++)
        {
            context.ThrowIfCancelled();
            levels[level] = Drawn(recipe, level, context.Scratch);
        }

        return MeshBundle.Create(levels, Budgets, physics);
    }

    [VisualOutput]
    private static DetailLevel Drawn(in WrapRecipe recipe, int level, GenScratch scratch)
    {
        var (rings, sides) = (Rings[level], Around[level]);
        var mesh = MeshDraft.Take(scratch, 4 * Budgets.Of(0), 3 * Budgets.Of(0));
        var noise = NoiseKey.From(recipe.Seed.At(1));
        var (length, radius, strip, lumps) = ((float)recipe.Length, 0.5f * (float)recipe.Thickness, (float)recipe.Strip, (float)recipe.Lumps);
        var repeats = MathF.Max(1, MathF.Round(2 * MathF.PI * radius / WoodMaterials.ClothMetres));
        for (var ring = 0; ring <= rings; ring++)
        {
            // Closer together at the ends, which are round.
            var even = ring / (float)rings;
            var along = ring == rings ? 1 : (0.5f * even) + (0.25f * (1 - MathF.Cos(MathF.PI * even)));
            var isEnd = ring == 0 || ring == rings;
            var from = MathF.Abs((2 * along) - 1);
            var round = isEnd ? 0 : MathF.Pow(1 - MathF.Pow(from, 3.2f), 0.45f) * (1 - ((float)recipe.Taper * along));
            for (var side = 0; side <= sides; side++)
            {
                var (sin, cos) = MathF.SinCos(2 * MathF.PI * (side % sides) / sides);
                var x = (along - 0.5f) * length;
                var lump = Noise(cos * 0.8f, sin * 0.8f, x / (1.5f * radius));
                var crease = Noise((cos * 1.1f) + 7, sin * 1.1f, x / (0.16f * radius));

                // Which turn of the strip lies here, and how far across it: its edge stands up, and it slopes down under the next turn.
                var turn = (x / strip) + ((side % sides) / (float)sides) + (1.1f * lumps * Noise((cos * 1.6f) + 3, sin * 1.6f, x / (2.5f * strip)));
                var across = turn - MathF.Floor(turn);
                var edge = across < Rise ? across / Rise : 1 - ((across - Rise) / (1 - Rise));
                var out_ = radius * round * (1 + (0.42f * lumps * lump) + (0.05f * lumps * crease) + ((0.1f + (0.1f * lumps)) * (edge - 0.5f)));
                mesh.AddVertex(new MeshFileVertex
                {
                    Position = new Vector3(x, out_ * cos, out_ * sin),
                    TexCoord0 = new Vector2(repeats * side / sides, x / WoodMaterials.ClothMetres),
                    Color = Tone(recipe, along, (0.25f + (0.75f * edge)) * (0.85f + (0.3f * crease)), Noise((cos * 1.7f) + 13, sin * 1.7f, x / (0.7f * radius))),
                });
            }
        }

        for (var ring = 0; ring < rings; ring++)
        {
            for (var side = 0; side < sides; side++)
            {
                var (a, b) = ((ring * (sides + 1)) + side, ((ring + 1) * (sides + 1)) + side);

                // An end's ring is one point.
                if (ring > 0)
                {
                    mesh.AddTriangle(a, a + 1, b);
                }

                if (ring < rings - 1)
                {
                    mesh.AddTriangle(a + 1, b + 1, b);
                }
            }
        }

        mesh.Normals();
        mesh.Tangents();
        return mesh.ToDetailLevel(radius * (1 - MathF.Cos(MathF.PI / sides)), Switches[level] * MathF.Min(length / (2 * radius), 24));

        float Noise(float x, float y, float z) => FloatNoise.Gradient(noise, new float3(x, y, z), out _);
    }

    // Cloth, then scorched, then black, ragged between them; and darker in its folds.
    [VisualOutput]
    private static uint Tone(in WrapRecipe recipe, float along, float light, float ragged)
    {
        const float Edge = 0.25f;
        var burnt = Math.Clamp((((float)recipe.Burnt * (1 + (3 * Edge))) - (1 - along) - Edge) / Edge, -1, 2) + (0.7f * ragged);
        burnt = recipe.Burnt == 0 ? 0 : Math.Clamp(burnt, 0, 1);
        var colour = Vector3.Lerp(Vector3.One, new Vector3(0.42f, 0.29f, 0.18f), Math.Min(2 * burnt, 1));
        colour = Vector3.Lerp(colour, new Vector3(0.05f, 0.045f, 0.042f), Math.Max((2 * burnt) - 1, 0)) * Math.Clamp(light, 0.2f, 1) * 255;
        return (uint)MathF.Round(colour.X) | ((uint)MathF.Round(colour.Y) << 8) | ((uint)MathF.Round(colour.Z) << 16) | 0xFF00_0000u;
    }
}
