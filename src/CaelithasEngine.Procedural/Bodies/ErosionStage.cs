using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What <see cref="ErosionStage"/> reads besides the layers before it.</summary>
/// <param name="Seed">The body's Seed.</param>
/// <param name="Rain">What rain depends on.</param>
/// <param name="Scale">What the body's heights were multiplied by, <see cref="HeightStage.ScaleOf"/>.</param>
internal readonly record struct ErosionParameters(Seed Seed, RainParameters Rain, double Scale) : IRecipe
{
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        Rain.Write(ref writer);
        writer.Write(Scale);

        // It uses the code of two stages that run after it, so their keys aren't in its own.
        writer.Write(new RainStage().Version);
        writer.Write(new DrainageStage().Version);
    }
}

/// <summary>The Bake's rivers at work: layer <c>height</c> once more, with valleys that lead to the sea, layer
/// <c>temperature</c>, which goes with it, and layers <c>goal</c> and <c>hardness</c>.</summary>
/// <remarks>
/// <para>
/// Rivers cut the ground, and the crust pushes it back towards the height its plates gave it. <see cref="Erosion"/> finds
/// where the two balance. So a body without water keeps its ground to the bit, and none grows without limit.
/// </para>
/// <para>
/// The rain that feeds the rivers is worked out here on 64² cells, over the ground before. The finished ground gets its own
/// afterwards, from <see cref="RainStage"/>, and that is what rivers carry.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class ErosionStage : BodyStage<ErosionParameters>
{
    /// <summary>The layer of how well rock withstands rivers: <see cref="Middling"/> in the mean, and with each
    /// <see cref="Doubling"/> more it wears half as fast.</summary>
    public const string Hardness = "hardness";

    /// <summary>The layer of the heights the crust pushes the ground towards: where it would stand without water. Finer
    /// erosion starts from it, as the worn ground has been worn already.</summary>
    public const string Goal = "goal";

    /// <summary>In <see cref="Hardness"/>: neither hard nor soft.</summary>
    public const byte Middling = 128;

    /// <summary>In <see cref="Hardness"/>: twice as hard.</summary>
    public const int Doubling = 64;

    // Rock differs by up to 2 to the power of this, either way, in patches from some 450 km across on a body like Earth down to
    // three cells of the coarse map. Without it valleys lie side by side like the teeth of a comb.
    private const double Contrast = 1.5;
    private const double Patches = 14;

    // On top of that each cell by itself, by up to 2 to the power of this: a river that finds the next cell harder turns, where it
    // would go on along the grid's lines with others beside it. More breaks ridges into dots.
    public const double OfItsOwn = 0.7;

    // How far above the land's mean without mountains crust may rise, and what is low country, in metres before the body's scale.
    private const double Highest = 6_300;
    public const double Low = 100;

    // Degrees below freezing, in the warmest time of year, that slow the wear by e: ice frozen to its bed hardly moves
    // (Koppes et al. 2015).
    private const double Frost = 10;

    // The share of a river's work that a volcano which still grows makes up for.
    private const float Lasting = 0.6f;

    // The rain for the rivers is worked out on so many cells along a face.
    private const int RainSize = 64;

    public override string Id => "body-erosion";

    public override int Version => 4;

    /// <summary>How many times faster than middling rock this one wears.</summary>
    public static double WearOf(double hardness) => DetMath.Exp((Middling - hardness) * (0.693_147_180_559_945_3 / Doubling));

    /// <summary>How many times faster than thawed ground this one wears.</summary>
    /// <param name="warmest">°C in the warmest time of year.</param>
    public static double ThawOf(double warmest) => DetMath.Exp(Math.Min(0, warmest) / Frost);

    protected override ErosionParameters Read(BodyInput body) => new(
        body.Recipe.Seed, RainParameters.Of(body.Recipe, body.Nature), HeightStage.ScaleOf(body));

    protected override BodyMap Run(ErosionParameters parameters, BodyStageInput input, GenContext context)
    {
        var grid = input.Grid;
        var before = input.Before.Layer<float>(HeightStage.Layer).Memory;
        var hardness = Rock(parameters.Seed, grid, context);
        var young = input.Before.Find<byte>(Volcanoes.Young)?.Memory ?? default;
        if (input.Before.Find<int>(SteepVolcanoes.Layer) is { } steep)
        {
            young = WithSteep(young, steep.Memory, context);
        }

        if (!young.IsEmpty)
        {
            Harden(hardness, young, context);
        }

        if (input.Before.Find<byte>(OldRanges.Core) is { } core)
        {
            Harden(hardness, core.Memory, context);
        }

        var (height, temperature) = (new float[grid.Count], new float[grid.Count]);
        before.CopyTo(height);
        var datum = Datum(grid, before.Span, input.Before.Layer<float>(HeightStage.Uplift).Values);
        var erosion = new Erosion(grid, parameters.Seed.Derive("routing"), before, datum + (Highest * parameters.Scale), Low * parameters.Scale, context);
        erosion.Wear(Water(parameters.Rain, input.Before, context), Wearing(parameters.Rain.Lapse, input.Before, hardness, young, context), height);

        // The Climate's mean is the ground's, and that lies lower now. So at height 0 it is colder.
        var shift = parameters.Rain.Lapse * (MeanSurface(grid, height) - MeanSurface(grid, before.Span));
        var warmth = input.Before.Layer<float>(ClimateStage.Temperature).Memory;
        context.For(grid.Count, 4096, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                temperature[cell] = (float)Math.Max(BodyClimate.Least, warmth.Span[cell] + shift);
            }
        });
        return new BodyMap(
            grid,
            [
                new BodyLayer<float>(HeightStage.Layer, height), new BodyLayer<float>(ClimateStage.Temperature, temperature),
                new BodyLayer<float>(Goal, erosion.Goal.ToArray()), new BodyLayer<byte>(Hardness, hardness),
            ]);
    }

    // Where a land's level lies: with hardly any sea all continents stand kilometres above it.
    private static double Datum(BodyGrid grid, ReadOnlySpan<float> height, ReadOnlySpan<float> uplift)
    {
        var (sum, all) = (0.0, 0L);
        for (var cell = 0; cell < height.Length; cell++)
        {
            if (height[cell] >= 0)
            {
                var area = grid.Area(cell);
                sum += Math.Max(0, (double)height[cell] - uplift[cell]) * area;
                all += area;
            }
        }

        return all == 0 ? 0 : sum / all;
    }

    private static byte[] Rock(Seed seed, BodyGrid grid, GenContext context)
    {
        var noise = PlateModel.Fields.Octaves(seed.Derive("hardness"), Patches, 3 * Contrast, 4, grid.Size);
        var (own, hardness) = (seed.Derive("hardness-of-its-own"), new byte[grid.Count]);
        context.For(grid.Count, 2048, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                var doublings = Math.Clamp(noise.Sample(grid.Direction(cell)), -Contrast, Contrast) + (OfItsOwn * ((2 * own.At((ulong)cell).ToUnitDouble()) - 1));
                hardness[cell] = (byte)Math.Clamp(Math.Round(Middling + (Doubling * doublings)), 0, 255);
            }
        });
        return hardness;
    }

    // Towards the hardest there is. Finer erosion reads hardness alone, so a volcano that still grows is as hard as any rock.
    private static void Harden(byte[] hardness, ReadOnlyMemory<byte> much, GenContext context) => context.For(hardness.Length, 4096, (from, to) =>
    {
        for (var cell = from; cell < to; cell++)
        {
            hardness[cell] = (byte)(hardness[cell] + ((255 - hardness[cell]) * much.Span[cell] / 255));
        }
    });

    // Steep volcanoes still grow too. The map has less than their whole height, and rivers that took to it would run over them.
    private static ReadOnlyMemory<byte> WithSteep(ReadOnlyMemory<byte> young, ReadOnlyMemory<int> steep, GenContext context)
    {
        var all = context.Rent<byte>(steep.Length);
        for (var cell = 0; cell < all.Length; cell++)
        {
            all.Span[cell] = steep.Span[cell] != 0 ? (byte)255 : young.IsEmpty ? (byte)0 : young.Span[cell];
        }

        return all;
    }

    // Each cell's runoff, as Erosion counts it.
    private static Memory<long> Water(RainParameters rain, BodyMap map, GenContext context)
    {
        var small = Coarser(map, context);
        var runoff = new BodyField(new BodyMap(small.Grid, new BodyLayer<float>(RainStage.Runoff, RainStage.Over(rain, small, context).Runoff)), RainStage.Runoff);
        var (grid, water) = (map.Grid, context.Rent<long>(map.Grid.Count));
        context.For(grid.Count, 1024, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                water.Span[cell] = (long)(runoff.Sample(grid.Direction(cell), out _) * Erosion.UnitsPerMetre) * grid.Area(cell);
            }
        });
        return water;
    }

    // How many times faster than middling, thawed rock each cell wears.
    private static Memory<float> Wearing(double lapse, BodyMap map, byte[] hardness, ReadOnlyMemory<byte> young, GenContext context)
    {
        var (height, mean) = (map.Layer<float>(HeightStage.Layer).Memory, map.Layer<float>(ClimateStage.Temperature).Memory);
        var (cosine, sine) = (map.Layer<float>(ClimateStage.Cosine).Memory, map.Layer<float>(ClimateStage.Sine).Memory);
        var wear = context.Rent<float>(map.Grid.Count);
        context.For(map.Grid.Count, 2048, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                double c = cosine.Span[cell], s = sine.Span[cell];
                var warmest = mean.Span[cell] - (lapse * Math.Max(0, height.Span[cell])) + Math.Sqrt((c * c) + (s * s)) - BodyClimate.Freezing;
                wear.Span[cell] = (float)(WearOf(hardness[cell]) * ThawOf(warmest));
                if (!young.IsEmpty)
                {
                    // Rivers have only just begun there.
                    wear.Span[cell] *= 1 - (Lasting * (young.Span[cell] / 255f));
                }
            }
        });
        return wear;
    }

    // Heights and temperatures on RainSize cells, with as much sea as before: the wettest blocks of cells, as many as it takes.
    // Were it by halves, narrow seas would be gone, and their rain with them.
    private static BodyMap Coarser(BodyMap map, GenContext context)
    {
        if (map.Grid.Size <= RainSize)
        {
            return map;
        }

        var (grid, small) = (map.Grid, BodyGrid.Whole(RainSize));
        var step = grid.Size / RainSize;
        var height = map.Layer<float>(HeightStage.Layer).Memory;
        var (land, sea, dry) = (new float[small.Count], context.Rent<float>(small.Count), context.Rent<double>(small.Count));
        var (wet, areas) = (context.Rent<long>(small.Count), context.Rent<long>(small.Count));
        context.For(small.Count, 256, (from, to) =>
        {
            for (var block = from; block < to; block++)
            {
                var (above, below, dryArea, wetArea) = (0.0, 0.0, 0L, 0L);
                for (var k = 0; k < step * step; k++)
                {
                    var cell = CellOf(block, k);
                    var (value, area) = ((double)height.Span[cell], grid.Area(cell));
                    (above, below) = (above + (Math.Max(0, value) * area), below + (Math.Min(0, value) * area));
                    (dryArea, wetArea) = value < 0 ? (dryArea, wetArea + area) : (dryArea + area, wetArea);
                }

                (land[block], sea.Span[block]) = ((float)(above / Math.Max(1, dryArea)), (float)(below / Math.Max(1, wetArea)));
                (dry.Span[block], wet.Span[block], areas.Span[block]) = ((double)dryArea / (dryArea + wetArea), wetArea, dryArea + wetArea);
            }
        });

        var (order, left) = (context.Rent<int>(small.Count), 0L);
        for (var block = 0; block < small.Count; block++)
        {
            order.Span[block] = block;
            left += wet.Span[block];
        }

        order.Span.Sort(new WettestFirst(dry));
        foreach (var block in order.Span)
        {
            if (wet.Span[block] == 0 || left < areas.Span[block] / 2)
            {
                break;
            }

            (land[block], left) = (sea.Span[block], left - areas.Span[block]);
        }

        return new BodyMap(small, [new BodyLayer<float>(HeightStage.Layer, land), Means(ClimateStage.Temperature), Means(ClimateStage.Cosine), Means(ClimateStage.Sine)]);

        int CellOf(int block, int k)
        {
            var (face, x, y) = small.Place(block);
            return BodyGrid.Number(face, (x * step) + (k % step), (y * step) + (k / step), grid.Size);
        }

        BodyLayer<float> Means(string name)
        {
            var (fine, means) = (map.Layer<float>(name).Memory, new float[small.Count]);
            context.For(small.Count, 256, (from, to) =>
            {
                for (var block = from; block < to; block++)
                {
                    var sum = 0.0;
                    for (var k = 0; k < step * step; k++)
                    {
                        sum += fine.Span[CellOf(block, k)];
                    }

                    means[block] = (float)(sum / (step * step));
                }
            });
            return new BodyLayer<float>(name, means);
        }
    }

    // The sea's surface counts as 0.
    private static double MeanSurface(BodyGrid grid, ReadOnlySpan<float> height)
    {
        var (sum, all) = (0.0, 0L);
        for (var cell = 0; cell < height.Length; cell++)
        {
            var area = grid.Area(cell);
            sum += Math.Max(0, (double)height[cell]) * area;
            all += area;
        }

        return sum / all;
    }

    // Of equally wet blocks the lower number.
    private readonly struct WettestFirst(ReadOnlyMemory<double> dry) : IComparer<int>
    {
        public int Compare(int x, int y)
        {
            var shares = dry.Span;
            return shares[x] != shares[y] ? shares[x].CompareTo(shares[y]) : x.CompareTo(y);
        }
    }
}
