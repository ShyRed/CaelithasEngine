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
    /// <summary>The share of candidates kept before the spacing thins them, from 0 to 1.</summary>
    /// <remarks>Exact where the lattice's cells are smallest, at the cube's corners; elsewhere each Node keeps fewer
    /// in proportion to its larger cells, so candidates per square metre are the same everywhere. Spacing caps the
    /// result: at 1, about 1 / (π · Spacing²) instances per square metre survive.</remarks>
    public double Density { get; init; } = 1;

    /// <summary>The steepest ground in degrees, from 0 to 90, measured on the Surface Chunk's triangles.</summary>
    public double MaxSlope { get; init; } = 90;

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

    /// <summary>
    /// Whether the renderer's GPU Scatter places it, as visual-only instances such as grass and flowers, instead of
    /// <see cref="SurfaceScatter.Place"/>. GPU layers come after every CPU layer and keep their clearance from the CPU
    /// layers only; nothing keeps clear of them.
    /// </summary>
    public bool Gpu { get; init; }

    /// <summary>Writes every field, in declaration order.</summary>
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
        writer.Write(Gpu);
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
