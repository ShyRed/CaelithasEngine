using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Terrain;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What a region's stage reads besides its parameters. All of it is named by the solve's key.</summary>
/// <param name="Grid">The cells to give values for: the region with its margin (<see cref="BakeRegions.SolveGrid"/>).
/// A place past a cube corner has no cell.</param>
/// <param name="Region">The region's number.</param>
/// <param name="Coarse">The body's whole coarse map, with every layer.</param>
/// <param name="Shape">What the coarse map gives to all ground.</param>
/// <param name="Wear">What the coarse map says of erosion; null for a map made without it.</param>
/// <param name="Before">The layers the stages before this one made on the same cells.</param>
internal sealed record RegionStageInput(BodyGrid Grid, int Region, BodyMap Coarse, MapShape Shape, CoarseWear? Wear, BodyMap Before);

/// <summary>How far a stage moves heights at most, in metres.</summary>
/// <param name="Near">How much the change differs at most between cells up to <see cref="Cells"/> apart, along either
/// axis.</param>
/// <param name="Most">How large it is at most, up or down.</param>
internal readonly record struct ChangeLimit(double Near, double Most)
{
    /// <summary>As far apart as the cells one read uses, and a triangle's.</summary>
    public const int Cells = 4;

    public static ChangeLimit operator +(ChangeLimit a, ChangeLimit b) => new(a.Near + b.Near, a.Most + b.Most);

    /// <summary>What still holds where several solves are mixed, or one with none beside it. Over four rows a solve's share
    /// changes by up to 0.19 along each axis, and that moves the mean by as much of what the solves differ by.</summary>
    public ChangeLimit Mixed => new(Near + (0.375 * 2 * Most), Most);
}

/// <summary>One step of a Bake Region's solve. Derive from <see cref="RegionStage{TParameters}"/>.</summary>
internal abstract class RegionStage
{
    private protected RegionStage()
    {
    }

    /// <summary>A short, stable name.</summary>
    public abstract string Id { get; }

    /// <summary>Bump it whenever the output for some input changes: every solve is then made anew.</summary>
    public abstract int Version { get; }

    internal abstract RegionStageWork For(BodyInput body);
}

/// <summary>One step of a Bake Region's solve: reads the coarse map and the layers so far, and gives new ones.</summary>
/// <remarks>
/// <para>
/// It never sees another region's solve or finished ground, so the order of visits can't matter (ADR 0032). Neighbours'
/// solves are mixed afterwards, and where they agree to the bit nothing is mixed: a river's, a lake's and the sea's level
/// come from the coarse map in every solve.
/// </para>
/// <para>
/// A stage that throws, or gives a height that isn't finite, doesn't leave a hole: the whole solve is then the first
/// stage's. Both follow from the same inputs, so every machine gets the same ground.
/// </para>
/// <para>
/// <b>A solve keeps only how much its height differs from the first stage's,</b> which is coarse ground at these cells: exact
/// ground is coarse ground and that change on top. The Level Error is one for the body and known before anything is solved,
/// so a stage that moves heights says by how much at most (<see cref="Limit"/>), and a solve that goes beyond counts as
/// failed.
/// </para>
/// </remarks>
/// <typeparam name="TParameters">What it reads of the body, as for a <see cref="BodyStage{TParameters}"/>.</typeparam>
internal abstract class RegionStage<TParameters> : RegionStage
    where TParameters : struct, IRecipe
{
    /// <summary>Picks the parameters: what this returns is what the key holds and all that <see cref="Run"/> gets.</summary>
    protected abstract TParameters Read(BodyInput body);

    /// <summary>How far it moves heights at most for these parameters. The Level Error of all the body's exact ground grows
    /// with it, so be as tight as the stage can promise.</summary>
    protected abstract ChangeLimit Limit(TParameters parameters);

    /// <summary>Makes the new layers, on Generation threads. Long parts go through <see cref="GenContext.For"/>.</summary>
    protected abstract BodyMap Run(TParameters parameters, RegionStageInput input, GenContext context);

    internal sealed override RegionStageWork For(BodyInput body) => new Work(this, Read(body));

    private sealed class Work(RegionStage<TParameters> stage, TParameters parameters) : RegionStageWork(stage)
    {
        public override ChangeLimit Limit { get; } = stage.Limit(parameters);

        public override void Write(ref RecipeWriter writer) => parameters.Write(ref writer);

        public override BodyMap Run(RegionStageInput input, GenContext context) => stage.Run(parameters, input, context);
    }
}

/// <summary>A stage and its parameters for one body.</summary>
internal abstract class RegionStageWork(RegionStage stage)
{
    public RegionStage Stage => stage;

    public abstract ChangeLimit Limit { get; }

    public abstract void Write(ref RecipeWriter writer);

    public abstract BodyMap Run(RegionStageInput input, GenContext context);
}

/// <summary>Reads nothing of the body but its maps.</summary>
internal readonly record struct NoParameters : IRecipe
{
    public void Write(ref RecipeWriter writer)
    {
    }
}

/// <summary>A solve's first stage: coarse ground at each fine cell, with the noise the
/// finer cells can hold. What the later stages make of it is the solve's change.</summary>
/// <remarks>Every solve gives the same height for the same cell.</remarks>
[Deterministic]
internal sealed class RegionHeightStage : RegionStage<NoParameters>
{
    /// <summary>How many of the noise's first octaves the cells hold: those with lattice cells of two fine cells and more,
    /// one for each halving from the coarse map's.</summary>
    public const int Held = 2;

    public override string Id => "region-height";

    public override int Version => 1;

    protected override NoParameters Read(BodyInput body) => default;

    // Changes count from here.
    protected override ChangeLimit Limit(NoParameters parameters) => default;

    protected override BodyMap Run(NoParameters parameters, RegionStageInput input, GenContext context)
    {
        var (grid, shape) = (input.Grid, input.Shape);
        var (broad, fine) = shape.Noise(0, Held);
        var height = new float[grid.Count];
        context.For(height.Length, 1024, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                if (grid.BodyCell(cell) >= 0)
                {
                    height[cell] = FineGround.At(shape, grid.Direction(cell), broad, fine);
                }
            }
        });
        return new BodyMap(grid, [new BodyLayer<float>(HeightStage.Layer, height)]);
    }
}

/// <summary>One region's solve: the chain's stages with their parameters, the region, and the key of the coarse map. It
/// carries the maps read as well; they aren't written, as the keys name them exactly.</summary>
internal readonly struct RegionSolveRecipe : IRecipe
{
    public required BodyGround Ground { get; init; }

    public required int Region { get; init; }

    public void Write(ref RecipeWriter writer)
    {
        writer.Write(BodyRegions.Version);
        writer.Write(Region);
        Ground.Write(ref writer);
    }
}

/// <summary>Runs a region's stages one after another as one Generator, which gives them the cache, priorities, cancelling and
/// shared runs.</summary>
/// <remarks>Its output is <see cref="Layer"/>, the last stage's height less the first's, and what a region's rivers are made from
/// (<see cref="RegionRivers.Ways"/>, <see cref="RegionRivers.Flow"/>). Plain ground, also that of a stage that failed, has none.</remarks>
[Deterministic]
internal sealed partial class RegionSolveGenerator(ILogger logger) : Generator<RegionSolveRecipe, BodyMap>
{
    /// <summary>The layer of a solve: metres on top of coarse ground.</summary>
    public const string Layer = "change";

    public override string Id => "body-region";

    // What changes a solve is in the key: BodyRegions.Version and each stage's own.
    public override int Version => 1;

    public override AssetCacheSection CacheSection => AssetCacheSection.Bodies;

    public override BodyMap Generate(in RegionSolveRecipe recipe, in GenContext context)
    {
        var (ground, region) = (recipe.Ground, recipe.Region);
        var grid = ground.Cut.SolveGrid(region);
        var shape = ground.Shape ?? throw new InvalidOperationException("A region is solved once its body's shape is there.");
        var first = Run(ground.Stages[0], new RegionStageInput(grid, region, ground.Coarse, shape, ground.Wear, new BodyMap(grid)), context);
        var map = first;
        var change = new float[grid.Count];
        var limit = ground.Stages[0].Limit;
        for (var k = 1; k < ground.Stages.Length; k++)
        {
            var stage = ground.Stages[k];
            limit += stage.Limit;
            if (TryRun(stage, new RegionStageInput(grid, region, ground.Coarse, shape, ground.Wear, map), first, limit, change, context) is not { } next)
            {
                Array.Clear(change);
                map = first;
                break;
            }

            map = next;
        }

        var (ways, flow) = Drained(map);
        return new BodyMap(grid, [new BodyLayer<float>(Layer, change), ways, flow]);
    }

    private static (BodyLayer Ways, BodyLayer Flow) Drained(BodyMap map)
    {
        foreach (var layer in map.Layers)
        {
            if (layer.Name == RegionRivers.Ways)
            {
                return (layer, map.Layer<float>(RegionRivers.Flow));
            }
        }

        var ways = new int[map.Grid.Count];
        Array.Fill(ways, RegionRivers.Ends);
        return (new BodyLayer<int>(RegionRivers.Ways, ways), new BodyLayer<float>(RegionRivers.Flow, new float[ways.Length]));
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A broken stage must not leave a hole that somebody waits for: the plain ground takes its place, on every machine alike.")]
    private BodyMap? TryRun(RegionStageWork stage, RegionStageInput input, BodyMap first, ChangeLimit limit, float[] change, in GenContext context)
    {
        try
        {
            var map = Run(stage, input, context);
            Subtract(input.Grid, map.Layer<float>(HeightStage.Layer).Values, first.Layer<float>(HeightStage.Layer).Values, change);
            Check(stage, input, limit, map.Layer<float>(HeightStage.Layer).Values, change);
            return map;
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
        {
            // Memory runs out on one machine and not on another, so plain ground would differ: then there is none.
            LogStageFailed(logger, e, stage.Stage.Id, input.Region);
            return null;
        }
    }

    private static void Subtract(BodyGrid grid, ReadOnlySpan<float> height, ReadOnlySpan<float> first, float[] change)
    {
        for (var cell = 0; cell < change.Length; cell++)
        {
            change[cell] = grid.BodyCell(cell) < 0 ? 0 : (float)((double)height[cell] - first[cell]);
        }
    }

    // Holds a stage to its Limit. Places past a cube corner aren't read and don't count.
    private static void Check(RegionStageWork stage, RegionStageInput input, ChangeLimit limit, ReadOnlySpan<float> height, float[] change)
    {
        // Heights are floats, so one that keeps to the limit comes out up to half a step of them beyond.
        var highest = 0f;
        foreach (var value in height)
        {
            highest = Math.Max(highest, Math.Abs(value));
        }

        var rounding = (highest + limit.Most) * (1.0 / (1 << 23));
        var side = input.Grid.Side;
        var (low, high) = (new float[change.Length], new float[change.Length]);
        for (var cell = 0; cell < change.Length; cell++)
        {
            (low[cell], high[cell]) = input.Grid.BodyCell(cell) < 0 ? (float.PositiveInfinity, float.NegativeInfinity) : (change[cell], change[cell]);
            if (!(Math.Abs(change[cell]) <= limit.Most + rounding))
            {
                throw Beyond($"{change[cell]:G4} m at cell {cell}, over {limit.Most:G4} m");
            }
        }

        // Each cell's square of five by five: the range along rows first, then over the rows. Later cells still hold their own.
        for (var cell = 0; cell < change.Length; cell++)
        {
            for (var next = cell + 1; next <= cell + ChangeLimit.Cells && next / side == cell / side; next++)
            {
                (low[cell], high[cell]) = (Math.Min(low[cell], low[next]), Math.Max(high[cell], high[next]));
            }
        }

        for (var cell = 0; cell < change.Length; cell++)
        {
            var (least, most) = (low[cell], high[cell]);
            for (var row = 1; row <= ChangeLimit.Cells && cell + (row * side) < change.Length; row++)
            {
                (least, most) = (Math.Min(least, low[cell + (row * side)]), Math.Max(most, high[cell + (row * side)]));
            }

            if (!((double)most - least <= limit.Near + (2 * rounding)))
            {
                throw Beyond($"{(double)most - least:G4} m within {ChangeLimit.Cells} cells of cell {cell}, over {limit.Near:G4} m");
            }
        }

        InvalidOperationException Beyond(string what) => new($"Stage '{stage.Stage.Id}' moved heights of region {input.Region} farther than it said: {what}. The Level Error counts on its Limit.");
    }

    private static BodyMap Run(RegionStageWork stage, RegionStageInput input, in GenContext context)
    {
        context.PausePoint();
        var map = input.Before.Overlay(stage.Run(input, context));
        var height = map.Layer<float>(HeightStage.Layer).Values;
        for (var cell = 0; cell < height.Length; cell++)
        {
            if (!float.IsFinite(height[cell]))
            {
                throw new InvalidOperationException($"Stage '{stage.Stage.Id}' gave a height of {height[cell]} at cell {cell} of region {input.Region}: heights must be finite, also in places without a cell.");
            }
        }

        return map;
    }

    [LoggerMessage(1, LogLevel.Error, "Stage {Stage} failed for Bake Region {Region}: it gets the plain ground of the first stage instead, on every machine")]
    private static partial void LogStageFailed(ILogger logger, Exception exception, string stage, int region);
}
