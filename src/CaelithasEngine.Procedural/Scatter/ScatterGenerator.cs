using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>Makes a <see cref="SurfaceScatter"/> from a <see cref="ScatterRecipe"/>.</summary>
/// <remarks>
/// <para>
/// Generating is cheap: it checks the Recipe and fixes each layer's lattice. The level is the coarsest whose mean Node
/// side is at most <see cref="SurfaceScatter.MaxNodeSide"/> (level 17, 76 m, on an Earth-sized body). A layer's cells
/// are as large as they can be while its spacing stays within two of its smallest cells, so a candidate's neighbours
/// lie within two cells along each axis. A layer whose instances a later layer keeps clear of is also placed in a halo
/// around the Node, wide enough for that clearance and for the later layer's own halo; the halo and its neighbours must
/// fit in the Nodes around, which bounds a clearance to about a Node's side. GPU layers (<see cref="ScatterLayer.Gpu"/>)
/// come last and get no halo, since nothing keeps clear of them.
/// </para>
/// <para>
/// The instances <see cref="SurfaceScatter.Place"/> writes are this Generator's output for its golden tests: a change
/// to any instance bumps <see cref="Version"/>.
/// </para>
/// </remarks>
[Deterministic]
public sealed class ScatterGenerator : Generator<ScatterRecipe, SurfaceScatter>
{
    /// <summary>The most layers in one Recipe.</summary>
    public const int MaxLayers = 8;

    /// <summary>The most variants in one layer.</summary>
    public const int MaxVariants = 64;

    /// <summary>The smallest spacing, in metres.</summary>
    public const double MinSpacing = 0.05;

    /// <summary>The largest <see cref="ScatterLightContext.Radius"/>, in the layer's spacings: it bounds the instances
    /// counted around each one.</summary>
    public const int MaxContextSpacings = 64;

    /// <summary>The largest <see cref="ScatterLightContext.Lopsidedness"/>: past the most instances a radius can hold,
    /// |S|² never reaches it times Σ|o|², so a larger one would only mean "never Edge".</summary>
    public const double MaxLopsidedness = 65_536;

    /// <summary>The steepest <see cref="ScatterLayer.MaxSlope"/>, in degrees, of a layer with
    /// <see cref="ScatterLayer.Footprints"/>: past it an instance sinks by more than 1.7 times its base's radius.</summary>
    public const double MaxFootprintSlope = 60;

    /// <summary>The largest <see cref="ScatterBelow.Reach"/>, in metres.</summary>
    public const double MaxBelowReach = UphillGround.MaxReach;

    /// <inheritdoc/>
    public override string Id => "scatter";

    /// <inheritdoc/>
    public override int Version => 4;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The radius is outside <see cref="TerrainGenerator.MinRadius"/> to
    /// <see cref="TerrainGenerator.MaxRadius"/>; there are no layers or more than <see cref="MaxLayers"/>; a layer's
    /// name is empty or repeated, or a value is outside its documented range; or a layer's cells, halo or clearance do
    /// not fit a Node.</exception>
    public override SurfaceScatter Generate(in ScatterRecipe recipe, in GenContext context)
    {
        var radius = recipe.Radius;
        if (!(radius >= TerrainGenerator.MinRadius && radius <= TerrainGenerator.MaxRadius))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), radius, $"Expected a radius from {TerrainGenerator.MinRadius} to {TerrainGenerator.MaxRadius} m.");
        }

        var layers = recipe.Layers;
        if (layers.IsDefaultOrEmpty || layers.Length > MaxLayers)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), layers.IsDefault ? 0 : layers.Length, $"Expected 1 to {MaxLayers} layers.");
        }

        for (var i = 0; i < layers.Length; i++)
        {
            Check(layers[i], i);
            if (i > 0 && layers[i - 1].Gpu && !layers[i].Gpu)
            {
                throw new ArgumentOutOfRangeException(nameof(recipe), layers[i].Name, $"Layer '{layers[i].Name}' is placed on the CPU after a GPU layer; GPU layers come after every CPU layer.");
            }

            for (var j = 0; j < i; j++)
            {
                if (string.Equals(layers[i].Name, layers[j].Name, StringComparison.Ordinal))
                {
                    throw new ArgumentOutOfRangeException(nameof(recipe), layers[i].Name, "Expected unique layer names: a name picks the layer's Seed.");
                }
            }
        }

        context.ThrowIfCancelled();
        return Plan(recipe, 0);
    }

    /// <summary>
    /// Fixes each layer's lattice and halo for a checked Recipe. A <paramref name="margin"/> above 0 widens every CPU
    /// layer's halo to cover at least that many metres past the Node's edges, where <see cref="SurfaceScatter.Place"/>
    /// then also writes <see cref="ScatterChunk.Around"/>; it changes no instance of the Node itself.
    /// </summary>
    internal static SurfaceScatter Plan(in ScatterRecipe recipe, double margin)
    {
        var radius = recipe.Radius;
        var layers = recipe.Layers;
        var level = SurfaceScatter.LevelFor(radius);

        // Metres per unit of s at the lattice's smallest stretch anywhere around a Node, as SurfaceScatter bounds it.
        var scale = 1.0 / (1L << level);
        var metres = (CubeLattice.MinStretch - (CubeLattice.StretchSlope * 1.5 * scale)) * radius * scale;
        var cells = new int[layers.Length];
        for (var i = 0; i < layers.Length; i++)
        {
            var count = Math.Floor(SurfaceScatter.Reach * metres / layers[i].Spacing);
            if (count < 1 || ((long)count << level) > 1L << 29)
            {
                throw new ArgumentOutOfRangeException(nameof(recipe), layers[i].Spacing, $"Layer '{layers[i].Name}': its spacing gives {count} cells per {metres:0.#} m Node; expected 1 up to 2^29 per face.");
            }

            cells[i] = (int)count;
        }

        // Halos, last layer first: an earlier layer's instances are needed within the clearance of every later layer's
        // window, plus the cell the point falls in and one more for the scan's rounding. Nothing keeps clear of a GPU
        // layer, so it has none.
        var halo = new int[layers.Length];
        for (var i = 0; i < layers.Length && margin > 0; i++)
        {
            // The margin in cells, plus the cell an instance's point falls in.
            // Compared in double first: a huge margin would wrap the cast.
            var needed = Math.Ceiling(margin / (metres / cells[i])) + 1;
            if (!layers[i].Gpu && needed + SurfaceScatter.Reach > cells[i])
            {
                throw new ArgumentOutOfRangeException(nameof(margin), margin, $"Layer '{layers[i].Name}': a margin of {margin} m needs {needed} cells around a Node of {cells[i]}; keep the margin below about a Node's side.");
            }

            halo[i] = layers[i].Gpu ? 0 : (int)needed;
        }

        // A layer with a Light Context counts its own instances within the context's radius of each of the Node's, so
        // its halo reaches that far, plus the cell an instance's point falls in.
        for (var i = 0; i < layers.Length; i++)
        {
            if (layers[i].Context is { } light)
            {
                var needed = (int)Math.Ceiling(light.Radius / (metres / cells[i])) + 1;
                if (needed + SurfaceScatter.Reach > cells[i])
                {
                    throw new ArgumentOutOfRangeException(nameof(recipe), light.Radius, $"Layer '{layers[i].Name}': a Light Context radius of {light.Radius} m needs {needed} cells around a Node of {cells[i]}; keep the radius below about a Node's side.");
                }

                halo[i] = Math.Max(halo[i], needed);
            }
        }

        for (var i = layers.Length - 2; i >= 0; i--)
        {
            for (var j = i + 1; j < layers.Length && !layers[i].Gpu; j++)
            {
                if (layers[j].Clearance > 0)
                {
                    var clearance = Math.Ceiling(layers[j].Clearance / (metres / cells[i]));
                    var needed = (int)(Math.Ceiling((double)halo[j] * cells[i] / cells[j]) + clearance + 2);
                    halo[i] = Math.Max(halo[i], needed);
                }
            }
        }

        var plans = new SurfaceScatter.LayerPlan[layers.Length];
        var gap = new double[layers.Length];
        var cpuLayers = 0;
        for (var i = 0; i < layers.Length; i++)
        {
            var layer = layers[i];
            if (halo[i] + SurfaceScatter.Reach > cells[i])
            {
                throw new ArgumentOutOfRangeException(nameof(recipe), layer.Name, $"Layer '{layer.Name}': later layers' clearance and a margin of {margin} m need {halo[i]} cells around a Node of {cells[i]}; keep clearances and the margin below about a Node's side.");
            }

            // The corner square covers the spacing and every clearance this layer takes part in.
            var clearance = layer.Clearance;
            for (var j = i + 1; j < layers.Length && !layer.Gpu; j++)
            {
                clearance = Math.Max(clearance, layers[j].Clearance);
            }

            var corner = SurfaceScatter.Reach + 1 + (int)Math.Ceiling(clearance / (metres / cells[i]));
            var slope = layer.MaxSlope >= 90 ? float.PositiveInfinity : (float)Tan(layer.MaxSlope * (Math.PI / 180));
            var least = layer.MinSlope >= 90 ? float.PositiveInfinity : (float)Tan(layer.MinSlope * (Math.PI / 180));
            // How far from a cube corner's hidden face edge a halo cell may be decided wrongly: its own corner square,
            // or the clearance from an earlier layer's such cell, whichever reaches further.
            gap[i] = corner * (metres / cells[i]);
            for (var e = 0; e < i && layer.Clearance > 0; e++)
            {
                gap[i] = Math.Max(gap[i], gap[e] + layer.Clearance);
            }

            plans[i] = new SurfaceScatter.LayerPlan(layer, recipe.Seed.Derive(layer.Name), cells[i], level, halo[i], corner, slope * slope, least * least)
            {
                ClumpKey = NoiseKey.From(recipe.Seed.Derive("clumps")),
                BelowCosine = layer.Below is { } below ? DetMath.Cos(below.Steeper * (Math.PI / 180)) : 0,
                BelowRings = layer.Below is { } cliff ? UphillGround.Rings(radius, level, cliff.Reach) : 0,
                Gap = (int)Math.Ceiling(gap[i] / (metres / cells[i])) + 1,
            };
            cpuLayers += layer.Gpu ? 0 : 1;
        }

        return new SurfaceScatter(recipe, level, plans, cpuLayers, margin);
    }

    private static double Tan(double angle) => DetMath.Sin(angle) / DetMath.Cos(angle);

    private static void Check(ScatterLayer layer, int index)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (string.IsNullOrEmpty(layer.Name))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), index, "Expected a named layer: the name picks its Seed.");
        }

        if (!(layer.Spacing >= MinSpacing && double.IsFinite(layer.Spacing)))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), layer.Spacing, $"Layer '{layer.Name}': expected a finite spacing from {MinSpacing} m.");
        }

        if (!(layer.Density >= 0 && layer.Density <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), layer.Density, $"Layer '{layer.Name}': expected a density from 0 to 1.");
        }

        if (layer.PerSquareMetre is { } count && !(count >= 0 && count * Math.PI * layer.Spacing * layer.Spacing <= 0.9))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), count, $"Layer '{layer.Name}': expected from 0 to {0.9 / (Math.PI * layer.Spacing * layer.Spacing)} instances a square metre, all that thinning by its spacing can keep.");
        }

        if (!(layer.MaxSlope >= 0 && layer.MaxSlope <= 90))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), layer.MaxSlope, $"Layer '{layer.Name}': expected a slope from 0 to 90 degrees.");
        }

        if (!(layer.MinSlope >= 0 && layer.MinSlope <= layer.MaxSlope) || (layer.Gpu && layer.MinSlope > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), layer.MinSlope, $"Layer '{layer.Name}': expected a least slope from 0 to the largest, and 0 on a GPU layer.");
        }

        if (layer.Clumps is { } clumps && (layer.Gpu || !(clumps.Size >= 1 && double.IsFinite(clumps.Size) && clumps.Between >= 0 && clumps.Between <= 1)))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), clumps, $"Layer '{layer.Name}': clumps need a CPU layer, a finite size from 1 m and a share between them from 0 to 1.");
        }

        if (layer.Below is { } below && (layer.Gpu || !(below.Steeper > 0 && below.Steeper < 90 && below.Reach >= 1 && below.Reach <= MaxBelowReach)))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), below, $"Layer '{layer.Name}': lying below steeper ground needs a CPU layer, a slope above 0 and below 90 degrees and a reach from 1 to {MaxBelowReach} m.");
        }

        if (!(layer.MinAltitude <= layer.MaxAltitude))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), (layer.MinAltitude, layer.MaxAltitude), $"Layer '{layer.Name}': expected the lowest altitude at or below the highest.");
        }

        if (!(layer.Clearance >= 0 && double.IsFinite(layer.Clearance)) || (index == 0 && layer.Clearance > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), layer.Clearance, $"Layer '{layer.Name}': expected a finite clearance from 0, and 0 on the first layer, which has no earlier one.");
        }

        var weights = layer.Weights;
        var total = 0L;
        if (!weights.IsDefault)
        {
            foreach (var weight in weights)
            {
                total += weight < 0 ? int.MinValue : weight;
            }
        }

        if (weights.IsDefault || weights.Length is 0 or > MaxVariants || total < 1 || total > 65_536)
        {
            throw new ArgumentOutOfRangeException(nameof(layer), total, $"Layer '{layer.Name}': expected 1 to {MaxVariants} weights from 0, summing to 1 to 65,536.");
        }

        if (!(layer.MinScale > 0 && layer.MinScale <= layer.MaxScale && float.IsFinite(layer.MaxScale) && layer.MaxScale <= 65_504))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), (layer.MinScale, layer.MaxScale), $"Layer '{layer.Name}': expected scales from above 0 up to 65,504, the smallest first.");
        }

        if (!(layer.Sink >= 0 && double.IsFinite(layer.Sink)) || (layer.Gpu && layer.Sink > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(layer), layer.Sink, $"Layer '{layer.Name}': expected a finite sink from 0, and 0 on a GPU layer.");
        }

        if (!layer.Footprints.IsDefaultOrEmpty)
        {
            // Around a Node, instances are placed without their Light Context, so their variant and its footprint could differ.
            if (layer.Gpu || layer.Context is not null || layer.Footprints.Length != weights.Length || !(layer.MaxSlope <= MaxFootprintSlope))
            {
                throw new ArgumentOutOfRangeException(nameof(layer), layer.Footprints.Length, $"Layer '{layer.Name}': footprints need a CPU layer without a Light Context, one footprint for each of its {weights.Length} variants and a MaxSlope of at most {MaxFootprintSlope} degrees.");
            }

            foreach (var footprint in layer.Footprints)
            {
                if (!(footprint >= 0 && double.IsFinite(footprint)))
                {
                    throw new ArgumentOutOfRangeException(nameof(layer), footprint, $"Layer '{layer.Name}': expected finite footprints from 0.");
                }
            }
        }

        if (!layer.Lean.IsDefaultOrEmpty)
        {
            // As for footprints: a lean goes by the variant.
            if (layer.Gpu || layer.Context is not null || layer.Lean.Length != weights.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(layer), layer.Lean.Length, $"Layer '{layer.Name}': leaning needs a CPU layer without a Light Context and one share for each of its {weights.Length} variants.");
            }

            foreach (var lean in layer.Lean)
            {
                if (!(lean >= 0 && lean <= 1))
                {
                    throw new ArgumentOutOfRangeException(nameof(layer), lean, $"Layer '{layer.Name}': expected leans from 0, upright, to 1, square to the ground.");
                }
            }
        }

        if (layer.Context is { } light)
        {
            if (layer.Gpu)
            {
                throw new ArgumentOutOfRangeException(nameof(layer), layer.Name, $"Layer '{layer.Name}': a Light Context needs a CPU layer; the GPU Scatter keeps no instances to count.");
            }

            if (!(light.Radius > 0 && light.Radius <= MaxContextSpacings * layer.Spacing))
            {
                throw new ArgumentOutOfRangeException(nameof(layer), light.Radius, $"Layer '{layer.Name}': expected a Light Context radius above 0 and at most {MaxContextSpacings} spacings, {MaxContextSpacings * layer.Spacing} m.");
            }

            if (light.OpenBelow < 0 || !(light.Lopsidedness > 0 && light.Lopsidedness <= MaxLopsidedness))
            {
                throw new ArgumentOutOfRangeException(nameof(layer), (light.OpenBelow, light.Lopsidedness), $"Layer '{layer.Name}': expected a Light Context's OpenBelow from 0 and a Lopsidedness above 0 and at most {MaxLopsidedness}.");
            }

            foreach (var context in (ReadOnlySpan<LightContext>)[LightContext.Open, LightContext.Edge, LightContext.Interior])
            {
                var set = light.WeightsFor(context);
                var sum = 0L;
                if (!set.IsDefault)
                {
                    foreach (var weight in set)
                    {
                        sum += weight < 0 ? int.MinValue : weight;
                    }
                }

                if (set.IsDefault || set.Length != weights.Length || sum < 1 || sum > 65_536)
                {
                    throw new ArgumentOutOfRangeException(nameof(layer), context, $"Layer '{layer.Name}': expected the Light Context's {context} weights as {weights.Length} weights from 0, one per variant, summing to 1 to 65,536.");
                }
            }
        }
    }
}
