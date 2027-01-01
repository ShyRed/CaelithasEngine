using System.Collections.Immutable;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// One kind of Scatter, such as trees, bushes or rocks: how far apart its instances stand, how many there are, where
/// they may grow, and its variants.
/// </summary>
/// <param name="Name">Picks the layer's Seed (<see cref="Seed.Derive(ReadOnlySpan{char})"/>), so renaming it moves every
/// instance; unique within a Recipe.</param>
/// <param name="Spacing">The least distance in metres between two of its instances, measured on the reference sphere,
/// from 0.05 m up.</param>
/// <example>
/// <code>
/// var trees = new ScatterLayer("trees", Spacing: 3) { MaxSlope = 35, MinAltitude = 2, Weights = [5, 3, 2] };
/// var rocks = new ScatterLayer("rocks", Spacing: 2) { Density = 0.1, Clearance = 1.5, MaxScale = 2 };
/// </code>
/// </example>
public sealed record ScatterLayer(string Name, double Spacing)
{
    /// <summary>How many candidates a square metre are kept before the spacing thins them, as a share of the most there can be
    /// everywhere on the body, from 0 to 1.</summary>
    /// <remarks>The same number a square metre anywhere. Spacing caps the result: at 1, at most about 1 / (π · Spacing²) instances
    /// per square metre survive.</remarks>
    public double Density { get; init; } = 1;

    /// <summary>How many instances a square metre there are, in place of <see cref="Density"/>; null, the default, for that. The
    /// thinning by the spacing is made up for, so it holds anywhere on the body, before clearances and where clumps and
    /// <see cref="Below"/> leave all.</summary>
    /// <remarks>At most 0.9 / (π · Spacing²): thinning can't keep more.</remarks>
    public double? PerSquareMetre { get; init; }

    /// <summary>The steepest ground in degrees, from 0 to 90, measured on the Surface Chunk's triangles.</summary>
    public double MaxSlope { get; init; } = 90;

    /// <summary>The least steep ground in degrees, from 0 to <see cref="MaxSlope"/>, such as for blocks that lie where rock shows.
    /// CPU layers only.</summary>
    public double MinSlope { get; init; }

    /// <summary>The lowest ground in metres above the Surface's radius.</summary>
    public double MinAltitude { get; init; } = double.NegativeInfinity;

    /// <summary>The highest ground in metres above the Surface's radius.</summary>
    public double MaxAltitude { get; init; } = double.PositiveInfinity;

    /// <summary>The least distance in metres from every instance of an earlier layer, such as a rock from a trunk.</summary>
    public double Clearance { get; init; }

    /// <summary>The relative share of each variant, such as a species; 1 to 64 weights, each from 0, summing to at
    /// least 1 and at most 65,536.</summary>
    public ImmutableArray<int> Weights { get; init; } = [1];

    /// <summary>The smallest uniform scale.</summary>
    public float MinScale { get; init; } = 1;

    /// <summary>The largest uniform scale.</summary>
    public float MaxScale { get; init; } = 1;

    /// <summary>How deep every instance sits below the ground, in metres at scale 1, from 0. CPU layers only.</summary>
    public double Sink { get; init; }

    /// <summary>
    /// The radius in metres, at scale 1, of the base each variant stands on, one per <see cref="Weights"/> entry from 0;
    /// empty for none. On a slope an instance sinks by its radius times the slope's tangent, on top of
    /// <see cref="Sink"/>, so the downhill side of its base stays in the ground.
    /// </summary>
    /// <remarks>The base's radius, not the widest one: a round rock's flanks curve clear of the ground, and its widest
    /// radius would bury it. Needs a <see cref="MaxSlope"/> of at most
    /// <see cref="ScatterGenerator.MaxFootprintSlope"/>, which then holds exactly for each instance's own triangle;
    /// later layers keep their <see cref="Clearance"/> of one left out for it too.
    /// CPU layers without a <see cref="Context"/> only.</remarks>
    public ImmutableArray<double> Footprints { get; init; } = [];

    /// <summary>
    /// How much each variant leans with the ground it stands on, one share per <see cref="Weights"/> entry from 0, upright as
    /// trees grow, to 1, square to the slope as a slab lies; empty, the default, for upright. It is drawn and collided with so
    /// (<see cref="ScatterChunk.TurnOf"/>).
    /// </summary>
    /// <remarks>A leaning instance sinks along its own axis, and <see cref="Footprints"/> count only the slope that is left
    /// between that axis and the ground: none at 1. CPU layers without a <see cref="Context"/> only.</remarks>
    public ImmutableArray<double> Lean { get; init; } = [];

    /// <summary>
    /// Whether the renderer's GPU Scatter places it, as visual-only instances such as grass and flowers, instead of
    /// <see cref="SurfaceScatter.Place"/>. GPU layers come after every CPU layer and keep their clearance from the CPU
    /// layers only; nothing keeps clear of them.
    /// </summary>
    public bool Gpu { get; init; }

    /// <summary>
    /// The Light Context each instance takes from the layer's own instances around it, such as a tree at a forest's edge
    /// or inside it; its weights then pick the variant. Null: one set of <see cref="Weights"/> for every instance. CPU
    /// layers only.
    /// </summary>
    public ScatterLightContext? Context { get; init; }

    /// <summary>The clumps its instances gather in, such as stones; null, the default, for even ground. CPU layers only.</summary>
    public ScatterClumps? Clumps { get; init; }

    /// <summary>The steeper ground its instances lie below, such as scree under a cliff; null, the default, for anywhere. CPU
    /// layers only.</summary>
    public ScatterBelow? Below { get; init; }

    /// <summary>Writes every field: first those every layer has, then by name those that are set, so a new one leaves the keys
    /// of layers without it as they were.</summary>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Name);
        writer.Write(Spacing);
        writer.Write(Density);
        writer.Write(MaxSlope);
        writer.Write(MinAltitude);
        writer.Write(MaxAltitude);
        writer.Write(Clearance);
        var weights = Weights.IsDefault ? [] : Weights;
        writer.Write(weights.Length);
        foreach (var weight in weights)
        {
            writer.Write(weight);
        }

        writer.Write(MinScale);
        writer.Write(MaxScale);
        writer.Write(Sink);
        var footprints = Footprints.IsDefault ? [] : Footprints;
        writer.Write(footprints.Length);
        foreach (var footprint in footprints)
        {
            writer.Write(footprint);
        }

        writer.Write(Gpu);
        writer.Write(Context is not null);
        Context?.Write(ref writer);
        if (PerSquareMetre is { } count)
        {
            writer.Write(nameof(PerSquareMetre));
            writer.Write(count);
        }

        if (MinSlope > 0)
        {
            writer.Write(nameof(MinSlope));
            writer.Write(MinSlope);
        }

        if (!Lean.IsDefaultOrEmpty)
        {
            writer.Write(nameof(Lean));
            writer.Write(Lean.Length);
            foreach (var lean in Lean)
            {
                writer.Write(lean);
            }
        }

        if (Clumps is { } clumps)
        {
            writer.Write(nameof(Clumps));
            writer.Write(clumps.Size);
            writer.Write(clumps.Between);
        }

        if (Below is { } below)
        {
            writer.Write(nameof(Below));
            writer.Write(below.Steeper);
            writer.Write(below.Reach);
        }
    }
}

/// <summary>
/// How a Scatter layer's instances gather: <see cref="ScatterLayer.Density"/> holds within the clumps and falls to a share of
/// itself between them, by smooth noise fixed to the ground. Layers with clumps of the same size gather in the same places, such as small stones around blocks.
/// </summary>
/// <param name="Size">About how many metres a clump and the gap beside it span together, from 1. The clumps' edges fray at half of
/// it.</param>
/// <param name="Between">The share of the density left between clumps, from 0 to 1.</param>
public sealed record ScatterClumps(double Size, double Between);

/// <summary>
/// Steeper ground a Scatter layer's instances lie below: <see cref="ScatterLayer.Density"/> holds at its foot and falls evenly to
/// none at the reach. Only ground that lies higher than an instance counts.
/// </summary>
/// <remarks>Read from the ground every 5 m or closer, so a narrower cliff may be missed. An instance that lies on ground as steep
/// itself has it above it too: <see cref="ScatterLayer.MaxSlope"/> keeps instances off.</remarks>
/// <param name="Steeper">How steep that ground is at least, in degrees, above 0 and below 90.</param>
/// <param name="Reach">How far from it instances lie, in metres, from 1 to <see cref="ScatterGenerator.MaxBelowReach"/>.</param>
/// <example>
/// <code>
/// var scree = new ScatterLayer("scree", Spacing: 0.6) { MaxSlope = 40, Below = new ScatterBelow(Steeper: 42, Reach: 60) };
/// </code>
/// </example>
public sealed record ScatterBelow(double Steeper, double Reach);

/// <summary>A layer instance's Light Context, from how its layer's instances stand around it.</summary>
/// <remarks>Any Scatter layer's, such as trees' or shrubs'; a forest maps it to the tree Generator's own
/// <c>TreeLight</c>, the light a tree Recipe grows in.</remarks>
public enum LightContext
{
    /// <summary>Fewer than <see cref="ScatterLightContext.OpenBelow"/> instances stand within the radius.</summary>
    Open,

    /// <summary>The instances within the radius stand to one side: the instance is turned so its +X faces away from them.</summary>
    Edge,

    /// <summary>The instances within the radius stand around it.</summary>
    Interior,
}

/// <summary>
/// How a Scatter layer gives each instance a <see cref="LightContext"/> from its own layer's instances within
/// <paramref name="Radius"/>, and which variants each context draws (docs/research/nature-forest-context.md).
/// </summary>
/// <remarks>
/// <para>
/// With N instances within the radius at offsets oᵢ and S = Σ oᵢ: <see cref="LightContext.Open"/> when N is below
/// <see cref="OpenBelow"/>; <see cref="LightContext.Edge"/> when |S|² ≥ <see cref="Lopsidedness"/> · Σ |oᵢ|², Rayleigh's
/// test, which instances standing evenly around pass with a chance of about e^−Lopsidedness and a half disc of N passes
/// at about 0.36 N; <see cref="LightContext.Interior"/> otherwise. An Edge instance's turn points its +X away from S,
/// to the open side, as a tree grown at an edge leans (<c>TreeLight.Edge</c>); the others keep their random turn.
/// </para>
/// <para>
/// Counted in the Scatter's fixed point on its lattice, whose cells stretch a little away from a face's centre, so the
/// radius holds in metres at its smallest around each Node. Near a cube corner, where a Node's window misses the Nodes
/// past the corner, an instance may see fewer instances than stand there. Each weights array is the length of the
/// layer's <see cref="ScatterLayer.Weights"/>, from 0 each, summing to 1 to 65,536. The context follows the layer's
/// <see cref="ScatterLayer.Density"/>, so a thinner Quality may give a surviving instance another context, and with it
/// another variant.
/// </para>
/// </remarks>
/// <param name="Radius">The radius in metres, above 0 and at most 64 times the layer's spacing.</param>
/// <example>
/// <code>
/// var trees = new ScatterLayer("trees", 2)
/// {
///     Weights = [1, 1, 1, 1],
///     Context = new ScatterLightContext(15) { Open = [1, 1, 0, 0], Edge = [1, 1, 0, 0], Interior = [0, 0, 1, 1] },
/// };
/// </code>
/// </example>
public sealed record ScatterLightContext(double Radius)
{
    /// <summary>Instances within the radius below which an instance is <see cref="LightContext.Open"/>, from 0: 3 by default.</summary>
    public int OpenBelow { get; init; } = 3;

    /// <summary>Rayleigh's threshold for <see cref="LightContext.Edge"/>, above 0 and at most
    /// <see cref="ScatterGenerator.MaxLopsidedness"/>: 4 by default, about 2% of instances standing evenly among others.</summary>
    public double Lopsidedness { get; init; } = 4;

    /// <summary>The variants' weights for an <see cref="LightContext.Open"/> instance.</summary>
    public ImmutableArray<int> Open { get; init; }

    /// <summary>The variants' weights for an <see cref="LightContext.Edge"/> instance.</summary>
    public ImmutableArray<int> Edge { get; init; }

    /// <summary>The variants' weights for an <see cref="LightContext.Interior"/> instance.</summary>
    public ImmutableArray<int> Interior { get; init; }

    /// <summary>The weights for <paramref name="context"/>.</summary>
    public ImmutableArray<int> WeightsFor(LightContext context) => context switch
    {
        LightContext.Open => Open,
        LightContext.Edge => Edge,
        _ => Interior,
    };

    /// <summary>Writes every field, in declaration order.</summary>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Radius);
        writer.Write(OpenBelow);
        writer.Write(Lopsidedness);
        foreach (var weights in (ReadOnlySpan<ImmutableArray<int>>)[Open, Edge, Interior])
        {
            var list = weights.IsDefault ? [] : weights;
            writer.Write(list.Length);
            foreach (var weight in list)
            {
                writer.Write(weight);
            }
        }
    }
}

/// <summary>The input of a <see cref="ScatterGenerator"/>: its Seed, the Surface's radius and the layers, in order.</summary>
/// <param name="Seed">Picks every layer's Seed by the layer's name.</param>
/// <param name="Radius">The Surface's radius in metres (<c>ISurface.Radius</c>), which sets the Node level and the
/// cells.</param>
/// <param name="Layers">One to eight layers. A layer keeps its <see cref="ScatterLayer.Clearance"/> from every
/// earlier one.</param>
/// <example>
/// <code>
/// var forest = new ScatterRecipe(Seed.From(7), surface.Radius, [trees, bushes, rocks]);
/// SurfaceScatter scatter = new ScatterGenerator().Generate(forest, context);
/// </code>
/// </example>
public readonly record struct ScatterRecipe(Seed Seed, double Radius, ImmutableArray<ScatterLayer> Layers) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Radius);
        var layers = Layers.IsDefault ? [] : Layers;
        writer.Write(layers.Length);
        foreach (var layer in layers)
        {
            layer.Write(ref writer);
        }
    }
}
