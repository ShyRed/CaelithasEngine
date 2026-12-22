using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Leaves;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// The Twig Generator: grows a species' twigs with the Leaf Generator's leaves and bakes them, seen from the front, into
/// the 2 × 2 Leaf Cluster atlas a tree's cards show (docs/design/flora-surfaces.md, "Twigs and the Leaf Cluster atlas").
/// </summary>
/// <remarks>
/// <para>
/// <c>TwigGrowth</c> grows each cell's shoots node by node: leaves by the species' phyllotaxis, with petiole angles,
/// leaf inclination, droop, fold and twist, short shoots and side shoots, or needles spiralling round every shoot.
/// <c>TwigBake</c> then draws them on the CPU orthographically, drops the leaves that hardly show, and writes coverage,
/// albedo, unified normals with each leaf's own a little, relief, occlusion where leaves overlap, roughness, thickness and
/// transmittance through every layer. Cells 0 to 2 hold one twig each and cell 3 a fan, for merged cards.
/// </para>
/// <para>
/// All of it is Visual Output (ADR 0029): nothing in the simulation reads a twig. It still uses only exact arithmetic,
/// so Preview's checked-in previews match on every OS. A 1024² atlas takes 1.3 to 2.3 s on one laptop core, its leaves' own atlas
/// included (<c>Twig.*</c> in the Bench).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var atlas = new TwigGenerator().Generate(TwigSpecies.Birch(Seed.From(3)), context);
/// var coverage = atlas.Twigs[0].Coverage;
/// </code>
/// </example>
[VisualOutput]
public sealed class TwigGenerator : Generator<TwigRecipe, TwigBundle>
{
    /// <summary><see cref="Version"/> as a constant, which a Leaf Cluster material's key carries.</summary>
    internal const int CurrentVersion = 1;

    /// <summary><see cref="LookRevision"/> as a constant, which a Leaf Cluster material's key carries.</summary>
    internal const int CurrentLookRevision = 0;

    /// <inheritdoc/>
    public override string Id => "twig";

    /// <inheritdoc/>
    /// <remarks>Twigs are all Visual Output, so only a change in what the Recipe means bumps it.</remarks>
    public override int Version => CurrentVersion;

    /// <inheritdoc/>
    public override int LookRevision => CurrentLookRevision;

    /// <inheritdoc/>
    public override TwigBundle Generate(in TwigRecipe recipe, in GenContext context)
    {
        Check(recipe);
        return TwigBake.Draw(recipe, context);
    }

    /// <summary>Refuses a Recipe out of range, naming the field.</summary>
    internal static void Check(in TwigRecipe r)
    {
        if (r.Size is < 64 or > 2048 || (r.Size & (r.Size - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(r), r.Size, "Size is the texels along a side, a power of two from 64 to 2048, such as 1024.");
        }

        LeafGenerator.Check(r.Leaves with { Size = 64, Cells = TwigGrowth.LeafCells });
        Range(r.Side, 0.05, 4, nameof(TwigRecipe.Side));
        if (!Enum.IsDefined(r.Arrangement))
        {
            throw new ArgumentOutOfRangeException(nameof(r), r.Arrangement, "Arrangement is Distichous or Spiral.");
        }

        Range(r.Length.Min, 0.3, 1, nameof(TwigRecipe.Length));
        Range(r.Length.Max, r.Length.Min, 1, nameof(TwigRecipe.Length));
        Range(r.Internode.Min, 0.002 * r.Side, r.Side, nameof(TwigRecipe.Internode));
        Range(r.Internode.Max, r.Internode.Min, r.Side, nameof(TwigRecipe.Internode));
        Range(r.SpurShare, 0, 1, nameof(TwigRecipe.SpurShare));
        Range(r.SpurLeaves.Min, 1, 6, nameof(TwigRecipe.SpurLeaves));
        Range(r.SpurLeaves.Max, r.SpurLeaves.Min, 6, nameof(TwigRecipe.SpurLeaves));
        Range(r.SpurLength.Min, 0, 0.1, nameof(TwigRecipe.SpurLength));
        Range(r.SpurLength.Max, r.SpurLength.Min, 0.1, nameof(TwigRecipe.SpurLength));
        Range(r.SideShoots.Min, 0, 16, nameof(TwigRecipe.SideShoots));
        Range(r.SideShoots.Max, r.SideShoots.Min, 16, nameof(TwigRecipe.SideShoots));
        Range(r.SideShootAngle, 0.1, 1.5, nameof(TwigRecipe.SideShootAngle));
        Range(r.SideShootLength.Min, 0.1, 1, nameof(TwigRecipe.SideShootLength));
        Range(r.SideShootLength.Max, r.SideShootLength.Min, 1, nameof(TwigRecipe.SideShootLength));
        Range(r.Orders, 1, 2, nameof(TwigRecipe.Orders));
        Range(r.Zigzag, 0, 0.6, nameof(TwigRecipe.Zigzag));
        Range(r.LeafAngle.Min, 0, 1.5, nameof(TwigRecipe.LeafAngle));
        Range(r.LeafAngle.Max, r.LeafAngle.Min, 1.5, nameof(TwigRecipe.LeafAngle));
        Range(r.Inclination.Min, 0, 1.5, nameof(TwigRecipe.Inclination));
        Range(r.Inclination.Max, r.Inclination.Min, 1.5, nameof(TwigRecipe.Inclination));
        Range(r.Droop, 0, 1.5, nameof(TwigRecipe.Droop));
        Range(r.Fold, 0, 0.8, nameof(TwigRecipe.Fold));
        Range(r.Twist, 0, 1.5, nameof(TwigRecipe.Twist));
        Range(r.TipScale, 0.2, 1, nameof(TwigRecipe.TipScale));
        Range(r.NeedleDensity, 100, 5_000, nameof(TwigRecipe.NeedleDensity));
        Range(r.NeedleAngle, 0.2, 1.5, nameof(TwigRecipe.NeedleAngle));
        Range(r.Flatten, 0, 1, nameof(TwigRecipe.Flatten));
        Range(r.ShootRadius.Base, 0.0002, 0.05, nameof(TwigRecipe.ShootRadius));
        Range(r.ShootRadius.Tip, 0.0002, r.ShootRadius.Base, nameof(TwigRecipe.ShootRadius));
        Colour(r.Shoot, nameof(TwigRecipe.Shoot));
        Colour(r.Wood, nameof(TwigRecipe.Wood));

        Range(r.DropBelow, 0, 1, nameof(TwigRecipe.DropBelow));
        Range(r.Unify, 0, 1, nameof(TwigRecipe.Unify));
        Range(r.Bulge, 0, 1.2, nameof(TwigRecipe.Bulge));
        Range(r.Fan, 2, 6, nameof(TwigRecipe.Fan));
    }

    private static void Colour(double3 colour, string name)
    {
        Range(Math.Min(colour.X, Math.Min(colour.Y, colour.Z)), 0, 1, name);
        Range(Math.Max(colour.X, Math.Max(colour.Y, colour.Z)), 0, 1, name);
    }

    private static void Range(double value, double min, double max, string name)
    {
        if (!(value >= min && value <= max))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be from {min} to {max}.");
        }
    }
}
