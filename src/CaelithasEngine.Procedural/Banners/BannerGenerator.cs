using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Banners;

/// <summary>A banner's mesh and the bones it swings by, from a <see cref="BannerGenerator"/>.</summary>
/// <param name="Mesh">The cloth: one side of one material, which has to be double-sided. Its vertex colour is the cloth's, linear.</param>
/// <param name="Skeleton">Bone 0 is what it is fixed to; the others hang in Strips.</param>
/// <param name="Names">What the bones are called.</param>
/// <param name="Strips">The bones that hang one on another, side by side: the linked Chains of a Chain Plan.</param>
public sealed record BannerBundle(MeshBundle Mesh, Skeleton Skeleton, BoneNames Names, ImmutableArray<BannerStrip> Strips);

/// <summary>Bones of a banner that hang one on another, from its fixed edge to its free one.</summary>
/// <param name="Bones">Their names.</param>
/// <param name="Tip">From the last one's joint to where it ends.</param>
public readonly record struct BannerStrip(ImmutableArray<string> Bones, Vector3 Tip);

/// <summary>The Generator of banners, flags and pennants (docs/design/swinging-chains.md, "Banners").</summary>
/// <remarks>
/// A <see cref="Sheet"/> of cloth for every stretch between two <see cref="BannerBand"/>s, edge to edge, so their borders are sharp at every
/// Detail Level. Each vertex hangs on the two Strips beside it.
/// </remarks>
/// <example>
/// <code>
/// BannerBundle banner = new BannerGenerator().Generate(recipe, context);
/// Mesh mesh = renderer.CreateMesh(banner.Mesh, [cloth]);
/// var plan = new ChainPlan { Chains = [.. banner.Strips.Select(strip => new Chain(strip.Bones, strip.Tip))], IsLinked = true, Joint = wool };
/// </code>
/// </example>
[Deterministic]
public sealed class BannerGenerator : Generator<BannerRecipe, BannerBundle>
{
    // What six bands and four points take; one band and two points take about 1,300, 340, 110 and 30.
    private static readonly DetailBudgets Budgets = new(1_800, 700, 260, 220);

    // Rows from the fixed edge to the free one; columns for each half of a point, or across a straight hem.
    private static ReadOnlySpan<int> Rows => [28, 14, 7, 4];

    private static ReadOnlySpan<int> Columns => [24, 12, 8, 2];

    private static ReadOnlySpan<float> Switches => [0.25f, 0.1f, 0.03f, 0];

    /// <inheritdoc/>
    public override string Id => "banner";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public override BannerBundle Generate(in BannerRecipe recipe, in GenContext context)
    {
        recipe.Validate();
        var (skeleton, names, strips) = Hung(recipe);
        var levels = new DetailLevel[MeshBundle.LevelCount];
        for (var level = 0; level < levels.Length; level++)
        {
            context.ThrowIfCancelled();
            levels[level] = Drawn(recipe, level, context.Scratch);
        }

        var area = recipe.Width * (1 + recipe.Taper) * 0.5 * recipe.Length * (1 - (recipe.Tails > 0 ? recipe.TailLength * 0.5 : 0));
        var middle = Place(recipe, 0.5f, 0.5f, 0);
        return new BannerBundle(MeshBundle.Create(levels, Budgets, new PhysicsDescription((float)(area * recipe.Weight), middle), joints: skeleton.Joints), skeleton, names, strips);
    }

    private static (Skeleton Skeleton, BoneNames Names, ImmutableArray<BannerStrip> Strips) Hung(in BannerRecipe recipe)
    {
        var bones = ImmutableArray.CreateBuilder<Bone>();
        var names = ImmutableArray.CreateBuilder<string>();
        var strips = ImmutableArray.CreateBuilder<BannerStrip>();
        bones.Add(new Bone(-1, Vector3.Zero));
        names.Add("beam");
        for (var strip = 0; strip < recipe.Strips; strip++)
        {
            var across = strip / (recipe.Strips - 1f);
            var own = ImmutableArray.CreateBuilder<string>();
            for (var i = 0; i < recipe.Bones; i++)
            {
                bones.Add(new Bone(i == 0 ? 0 : bones.Count - 1, Place(recipe, i / (float)recipe.Bones, across, 0)));
                own.Add($"strip{strip}.{i}");
            }

            names.AddRange(own);
            strips.Add(new BannerStrip(own.ToImmutable(), Place(recipe, 1, across, 0) - bones[^1].Position));
        }

        return (new Skeleton(bones.ToImmutable(), []), new BoneNames(names.ToImmutable()), strips.ToImmutable());
    }

    // A place on the cloth, from 0 to 1 away from the fixed edge and across it, and so far out of its plane.
    private static Vector3 Place(in BannerRecipe recipe, float along, float across, float out_)
    {
        var side = (across - 0.5f) * (float)recipe.Width * (1 + (along * ((float)recipe.Taper - 1)));
        var away = along * (float)recipe.Length;
        return recipe.Edge == BannerEdge.Top ? new Vector3(side, -away, out_) : new Vector3(away, -side, out_);
    }

    [VisualOutput]
    private static DetailLevel Drawn(BannerRecipe recipe, int level, GenScratch scratch)
    {
        var mesh = MeshDraft.Take(scratch, 4 * Budgets.Of(0), 3 * Budgets.Of(0));
        var spots = new SheetSpot[Budgets.Of(0) * 2];

        // A column at the end and at the foot of every point.
        var half = Math.Max(2 * recipe.Tails, 1);
        var columns = Math.Max(Columns[level] / half, 1) * half;
        var (tails, tailLength) = (recipe.Tails, recipe.Tails > 0 ? (float)recipe.TailLength : 0);
        var (phase, other) = ((float)recipe.Seed.At(1).ToUnitDouble() * MathF.Tau, (float)recipe.Seed.At(2).ToUnitDouble() * MathF.Tau);
        var (depth, wear, noise) = ((float)(recipe.Folds * recipe.Width), (float)recipe.Wear, NoiseKey.From(recipe.Seed.At(3)));

        // Two or three soft folds that begin at the fixed edge and deepen from there, as far as the cloth is wide; cloth that folds is narrower.
        SheetSurface cloth = (along, around) =>
        {
            var wide = 1 + (along * ((float)recipe.Taper - 1));
            var deep = depth * wide * MathF.Sqrt(Math.Clamp(along, 0, 1)) * Math.Clamp(along * 8, 0, 1);
            var fold = (0.75f * MathF.Sin(First(along, around))) + (0.25f * MathF.Sin(Second(along, around)));
            var narrow = 1 - (20 * deep * deep / (float)(recipe.Width * recipe.Width * wide * wide));
            return Place(recipe, along, 0.5f + ((around - 0.5f) * narrow), deep * fold);
        };

        var bands = recipe.Bands.IsDefault ? [] : recipe.Bands;
        var sheets = (2 * bands.Length) + 1;
        var error = 0f;
        for (var i = 0; i < sheets; i++)
        {
            // Cloth, band, cloth, and so on; a stretch of cloth that has no length is left out.
            var (above, below) = (i > 1 ? bands[(i / 2) - 1] : (BannerBand?)null, i / 2 < bands.Length ? bands[i / 2] : (BannerBand?)null);
            var isBand = i % 2 == 1;
            var start = isBand ? Line(below!.Value.From, below.Value) : i == 0 ? static _ => 0 : Line(above!.Value.To, above.Value);
            var end = isBand ? below!.Value.To == 1 ? Hem : Line(below.Value.To, below.Value) : below is { } next ? Line(next.From, next) : Hem;
            var (from, to) = (isBand ? below!.Value.From : i == 0 ? 0 : above!.Value.To, isBand ? below!.Value.To : below?.From ?? 1);
            if (to - from < 1e-3 && !isBand)
            {
                continue;
            }

            var sheet = new Sheet { Rows = Math.Max((int)MathF.Round(Rows[level] * (float)(to - from)), 1), Columns = columns, Part = static _ => (0, 1), Start = start, End = end };
            var first = mesh.Lay(sheet, cloth, spots);
            var colour = isBand ? below!.Value.Colour : recipe.Colour;
            for (var v = first; v < mesh.VertexCount; v++)
            {
                var vertex = mesh.Vertices[v];

                // In metres from the fixed edge, so that the cloth's pattern goes on from one stretch to the next.
                mesh.Vertices[v] = vertex with { Color = Rgba(colour * Tone(spots[v - first])), TexCoord0 = vertex.TexCoord0 + new Vector2(0, (float)(from * recipe.Length)) };
                mesh.Weigh(v, Hangs(recipe, spots[v - first]));
            }

            error = MathF.Max(error, (float)(recipe.Length * (to - from)) / sheet.Rows * 0.02f);
        }

        mesh.Tangents();
        return mesh.ToDetailLevel(error, Switches[level]);

        float First(float along, float around) => (MathF.Tau * 2.3f * around) + phase + (0.8f * along);

        float Second(float along, float around) => (MathF.Tau * 4.1f * around) + other - (1.7f * along);

        // Darker where a fold is steep, as there its neighbours keep the sky from it on both sides; faded in patches, and soiled along the hem.
        float Tone(SheetSpot spot)
        {
            var steep = (0.58f * MathF.Cos(First(spot.Along, spot.Around))) + (0.42f * MathF.Cos(Second(spot.Along, spot.Around)));
            var deep = Math.Clamp((float)recipe.Folds / 0.055f, 0, 1.5f) * MathF.Sqrt(Math.Clamp(spot.Along, 0, 1));
            var place = new float3(spot.Around * (float)recipe.Width / 0.4f, spot.Along * (float)recipe.Length / 0.6f, 0.5f);
            var faded = FloatNoise.Gradient(noise, place, out _) + (0.5f * FloatNoise.Gradient(noise, place * 2.7f, out _));
            var soiled = Math.Clamp((spot.Along - Hem(spot.Around) + 0.12f) / 0.12f, 0, 1);
            return Math.Clamp((1 - (0.3f * deep * steep * steep)) * (1 + (0.45f * wear * faded)) * (1 - (0.45f * wear * soiled * soiled)), 0.2f, 1.4f);
        }

        float Hem(float across)
        {
            if (tails == 0)
            {
                return 1;
            }

            var at = across * tails;
            return 1 - (tailLength * MathF.Abs((2 * (at - MathF.Floor(at))) - 1));
        }

        static Func<float, float> Line(double at, BannerBand band) => across => (float)at + ((float)band.Wave * MathF.Sin(MathF.Tau * band.Waves * across));
    }

    // On the two Strips it lies between, and there on the two bones whose middles it lies between.
    [VisualOutput]
    private static BoneWeights Hangs(in BannerRecipe recipe, in SheetSpot spot)
    {
        var strip = Math.Clamp(spot.Around, 0, 1) * (recipe.Strips - 1);
        var left = Math.Min((int)strip, recipe.Strips - 2);
        var along = Math.Clamp((spot.Along * recipe.Bones) - 0.5f, 0, recipe.Bones - 1);
        var bone = Math.Min((int)along, recipe.Bones - 2);
        var (across, down) = (strip - left, along - bone);
        var first = 1 + (left * recipe.Bones) + bone;
        return BoneWeights.Of(
            [(first, (1 - across) * (1 - down)), (first + 1, (1 - across) * down), (first + recipe.Bones, across * (1 - down)), (first + recipe.Bones + 1, across * down)]);
    }

    private static uint Rgba(Vector3 colour)
    {
        var c = Vector3.Clamp(colour, Vector3.Zero, Vector3.One) * 255;
        return (uint)MathF.Round(c.X) | ((uint)MathF.Round(c.Y) << 8) | ((uint)MathF.Round(c.Z) << 16) | 0xFF00_0000u;
    }
}
