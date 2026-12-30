using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What <see cref="LakeStage"/> reads besides the maps.</summary>
/// <param name="Routing">The Seed of <see cref="DrainageStage"/>, as the ground is routed again in the same way.</param>
/// <param name="Lapse">Colder by this with each metre of height.</param>
/// <param name="Lakes">What the Recipe asks for.</param>
internal readonly record struct LakeParameters(Seed Routing, double Lapse, Lakes Lakes) : IRecipe
{
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Routing);
        writer.Write(Lapse);
        Lakes.Write(ref writer);
    }
}

/// <summary>How high the water stands in each hollow: layer <c>lake-level</c>, and <c>downstream</c>, <c>drained</c> and <c>lake</c> once more, as they are
/// where some basins don't run over (<see cref="LakeBalance"/>).</summary>
/// <remarks>
/// <para>
/// Left out, or with <see cref="Lakes.Evaporation"/> at 0, every hollow is a lake full to its sill, as <see cref="DrainageStage"/> has it, and there
/// is no new layer. In a dry basin water ends in the lowest cell. There
/// <c>lake</c> holds its bed, as far as <see cref="Lakes.WetTimes"/> as much water reached, and <c>lake-level</c> says how high the water stands
/// today: some of the bed, or all of it, lies above.
/// </para>
/// <para>A cell of this map is larger than most such lakes. So the level is only about right here, and exact on finer ground.</para>
/// </remarks>
[Deterministic]
internal sealed class LakeStage : BodyStage<LakeParameters>
{
    /// <summary>The layer of the water's level in a lake or a dry basin's bed, in metres above the sea; NaN elsewhere.</summary>
    public const string Level = "lake-level";

    /// <summary>Open water loses so many times what wet ground gives to the air by <see cref="RainStage.DryingAt"/>: at the Caspian that gives 0.75 m a
    /// year, and it loses 0.96.</summary>
    public const double OpenWater = 1.3;

    private static readonly (double Cosine, double Sine)[] Phases =
        [.. Enumerable.Range(0, Winds.Seasons).Select(season => season * (2 * Math.PI / Winds.Seasons)).Select(phase => (DetMath.Cos(phase), DetMath.Sin(phase)))];

    public override string Id => "body-lakes";

    public override int Version => 1;

    protected override LakeParameters Read(BodyInput body) => new(body.Recipe.Seed.Derive("routing"), body.Nature.Lapse, new Lakes());

    protected override BodyMap Run(LakeParameters parameters, BodyStageInput input, GenContext context) => Of(parameters, input.Before, context);

    /// <summary>What open water loses to the air over a year, in metres.</summary>
    /// <param name="mean">The year's mean at the water, in °C.</param>
    /// <param name="cosine">With <paramref name="sine"/> the year's swing.</param>
    /// <param name="sine">As <paramref name="cosine"/>.</param>
    public static double LossAt(double mean, double cosine, double sine)
    {
        var sum = 0.0;
        foreach (var (c, s) in Phases)
        {
            sum += RainStage.DryingAt(mean + (cosine * c) + (sine * s));
        }

        return OpenWater * sum / Phases.Length;
    }

    /// <summary>The layers over a map that has all of those before.</summary>
    internal static BodyMap Of(LakeParameters parameters, BodyMap map, GenContext context)
    {
        var grid = map.Grid;
        if (parameters.Lakes.Evaporation == 0)
        {
            return new BodyMap(grid);
        }

        var (level, gives, loses) = (new float[grid.Count], new long[grid.Count], new long[grid.Count]);
        Array.Fill(level, float.NaN);
        if (!Measure(parameters, map, gives, loses, context))
        {
            // No water anywhere, so no lake, and the ways stay as they are.
            var none = new int[grid.Count];
            Array.Fill(none, -1);
            return new BodyMap(grid, [new BodyLayer<int>(DrainageStage.Lake, none), new BodyLayer<float>(Level, level)]);
        }

        var balance = new LakeBalance(grid, parameters.Routing, map.Layer<float>(HeightStage.Layer).Memory, gives, loses, context);
        balance.Solve();
        var lake = balance.Full;
        var surface = balance.Surface.Span;
        for (var cell = 0; cell < lake.Length; cell++)
        {
            level[cell] = lake[cell] < 0 ? float.NaN : surface[cell];
        }

        foreach (var end in balance.Ends)
        {
            FillBasin(balance, end, parameters.Lakes.WetTimes, lake, level);
        }

        // Where nothing closed they are DrainageStage's own, to the bit.
        var layers = new List<BodyLayer> { new BodyLayer<int>(DrainageStage.Lake, lake), new BodyLayer<float>(Level, level) };
        if (balance.Routed > 1)
        {
            var (downstream, drained) = DrainageStage.Ways(grid, balance.Receiver, balance.Drained(DrainageStage.AreasOf(grid, context)), context);
            layers.Add(new BodyLayer<byte>(DrainageStage.Downstream, downstream));
            layers.Add(new BodyLayer<float>(DrainageStage.Drained, drained));
        }

        return new BodyMap(grid, [.. layers]);
    }

    // What each cell gives to rivers, and by how much less under a lake. Whether anything runs off at all.
    private static bool Measure(LakeParameters parameters, BodyMap map, long[] gives, long[] loses, GenContext context)
    {
        var grid = map.Grid;
        var (height, rain, runoff) = (map.Layer<float>(HeightStage.Layer), map.Layer<float>(RainStage.Rain), map.Layer<float>(RainStage.Runoff));
        var (mean, cosine, sine) = (map.Layer<float>(ClimateStage.Temperature), map.Layer<float>(ClimateStage.Cosine), map.Layer<float>(ClimateStage.Sine));
        context.For(grid.Count, 1024, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                var celsius = mean[cell] - (parameters.Lapse * Math.Max(0, height[cell])) - BodyClimate.Freezing;
                var loss = parameters.Lakes.Evaporation * LossAt(celsius, cosine[cell], sine[cell]);
                gives[cell] = Units(runoff[cell]) * grid.Area(cell);

                // Rain on the lake is what it gives; what ran off the land it covers is no more.
                loses[cell] = Units(Math.Max(0, runoff[cell] + loss - rain[cell])) * grid.Area(cell);
            }
        });
        foreach (var amount in gives)
        {
            if (amount > 0)
            {
                return true;
            }
        }

        return false;
    }

    // Past a hundred metres a year no lake has anything left, and more would run out of whole numbers.
    private static long Units(double metres) => (long)(Math.Clamp(metres, 0, 100) * LakeBalance.UnitsPerMetre);

    // One basin: its water where that covers whole cells, and its bed.
    private static void FillBasin(LakeBalance balance, int end, double wetTimes, int[] lake, float[] level)
    {
        if (balance.Water[end] == 0)
        {
            return;
        }

        var (water, bed) = (new List<int>(), new List<int>());
        var (stands, _) = balance.Spread(end, 1, water);
        balance.Spread(end, wetTimes, bed);

        // Full lakes that its water has reached are part of it; those that only its bed would reach stay.
        var cells = water.Concat(bed.Where(cell => lake[cell] < 0)).Append(end).Distinct().ToArray();
        var id = cells.Min();
        foreach (var cell in cells)
        {
            (lake[cell], level[cell]) = (id, (float)stands);
        }
    }
}
