using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Analysis;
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
/// <param name="Before">The layers the stages before this one made on the same cells.</param>
internal sealed record RegionStageInput(BodyGrid Grid, int Region, BodyMap Coarse, MapShape Shape, BodyMap Before);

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
/// <b>Heights far from the first stage's</b> need a limit of their own: the Level Error is one for the body and worked out
/// from the coarse map alone (<see cref="MapShape.LevelErrors"/>). A stage that moves heights, such as erosion, has to say
/// by how much at most within <see cref="BakeRegions.FinishedRows"/> cells, and be held to it, and the Level Error adds
/// that.
/// </para>
/// </remarks>
/// <typeparam name="TParameters">What it reads of the body, as for a <see cref="BodyStage{TParameters}"/>.</typeparam>
internal abstract class RegionStage<TParameters> : RegionStage
    where TParameters : struct, IRecipe
{
    /// <summary>Picks the parameters: what this returns is what the key holds and all that <see cref="Run"/> gets.</summary>
    protected abstract TParameters Read(BodyInput body);

    /// <summary>Makes the new layers, on Generation threads. Long parts go through <see cref="GenContext.For"/>.</summary>
    protected abstract BodyMap Run(TParameters parameters, RegionStageInput input, GenContext context);

    internal sealed override RegionStageWork For(BodyInput body) => new Work(this, Read(body));

    private sealed class Work(RegionStage<TParameters> stage, TParameters parameters) : RegionStageWork(stage)
    {
        public override void Write(ref RecipeWriter writer) => parameters.Write(ref writer);

        public override BodyMap Run(RegionStageInput input, GenContext context) => stage.Run(parameters, input, context);
    }
}

/// <summary>A stage and its parameters for one body.</summary>
internal abstract class RegionStageWork(RegionStage stage)
{
    public RegionStage Stage => stage;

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

/// <summary>A solve's first stage, and all of it until erosion comes: the coarse ground at each fine cell, with the noise the
/// finer cells can hold.</summary>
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
                    var direction = grid.Direction(cell);
                    height[cell] = (float)(shape.Map.Sample(direction) + (shape.Strength.Sample(direction) * (broad.Sample(direction) + fine.Sample(direction))));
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
[Deterministic]
internal sealed partial class RegionSolveGenerator(ILogger logger) : Generator<RegionSolveRecipe, BodyMap>
{
    public override string Id => "body-region";

    // What changes a solve is in the key: BodyRegions.Version and each stage's own.
    public override int Version => 1;

    public override BodyMap Generate(in RegionSolveRecipe recipe, in GenContext context)
    {
        var (ground, region) = (recipe.Ground, recipe.Region);
        var grid = ground.Cut.SolveGrid(region);
        var shape = ground.Shape ?? throw new InvalidOperationException("A region is solved once its body's shape is there.");
        var first = Run(ground.Stages[0], new RegionStageInput(grid, region, ground.Coarse, shape, new BodyMap(grid)), context);
        var map = first;
        for (var k = 1; k < ground.Stages.Length; k++)
        {
            var stage = ground.Stages[k];
            if (TryRun(stage, new RegionStageInput(grid, region, ground.Coarse, shape, map), context) is not { } next)
            {
                return first;
            }

            map = next;
        }

        return map;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A broken stage must not leave a hole that somebody waits for: the plain ground takes its place, on every machine alike.")]
    private BodyMap? TryRun(RegionStageWork stage, RegionStageInput input, in GenContext context)
    {
        try
        {
            return Run(stage, input, context);
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
        {
            // Memory runs out on one machine and not on another, so plain ground would differ: then there is none.
            LogStageFailed(logger, e, stage.Stage.Id, input.Region);
            return null;
        }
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
