using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What a stage may take its parameters from: the whole body, asked for once, before anything runs.</summary>
/// <param name="Recipe">What the body is made from.</param>
internal readonly record struct BodyInput(BodyRecipe Recipe)
{
    /// <summary>What the Recipe leaves open of mass, air and sea, derived.</summary>
    public BodyNature Nature { get; } = BodyNature.Of(Recipe);
}

/// <summary>What a stage's run reads besides its parameters: the maps made before it.</summary>
/// <remarks>Everything in it is part of the stage's key, so a stage can't read what its key lacks.</remarks>
internal sealed class BodyStageInput
{
    private readonly BodyMap? _coarser;
    private readonly BodyStage _stage;

    internal BodyStageInput(BodyStage stage, BodyGrid grid, BodyMap? before, BodyMap? coarser)
    {
        _stage = stage;
        Grid = grid;
        Before = before ?? new BodyMap(grid);
        _coarser = coarser;
    }

    /// <summary>The cells to give values for.</summary>
    public BodyGrid Grid { get; }

    /// <summary>The layers the stages before this one made on the same cells; without layers for the first stage.</summary>
    public BodyMap Before { get; }

    /// <summary>The finished map of the coarser tier, or null at the coarsest.</summary>
    /// <exception cref="InvalidOperationException">The stage doesn't say that it reads it.</exception>
    public BodyMap? Coarser => _stage.ReadsCoarser
        ? _coarser
        : throw new InvalidOperationException($"Stage '{_stage.Id}' reads the coarser map, but its key doesn't hold it: override ReadsCoarser with true.");
}

/// <summary>One step of the Bake. Derive from <see cref="BodyStage{TParameters}"/>.</summary>
internal abstract class BodyStage
{
    private protected BodyStage()
    {
    }

    /// <summary>A short, stable name, as <see cref="Generator{TRecipe, TOutput}.Id"/>.</summary>
    public abstract string Id { get; }

    /// <summary>Bump it whenever the output for some input changes: this stage and all after it are then made anew.</summary>
    public abstract int Version { get; }

    /// <summary>Whether it reads <see cref="BodyStageInput.Coarser"/>. Its key then holds the coarser tier's, so any change
    /// there makes this stage anew too.</summary>
    public virtual bool ReadsCoarser => false;

    /// <summary>The stage with the parameters it takes from this body.</summary>
    internal abstract BodyStageWork For(BodyInput body);
}

/// <summary>One step of the Bake: reads the layers made so far and gives new ones.</summary>
/// <remarks>
/// <para>
/// A stage's key holds its <see cref="BodyStage.Id"/>, its <see cref="BodyStage.Version"/>, the parameters that
/// <see cref="Read"/> picks, the grid's size and the key of the stage before it. So a stage keeps its cache entry when a
/// parameter changes that neither it nor one before it reads. What it takes from elsewhere, such as a field of the stage
/// object, isn't in the key: don't.
/// </para>
/// <para>
/// Only new layers go into the output. One with an earlier layer's name takes its place for the stages after.
/// Output is Gameplay Output: the same bits on every machine and any number of threads.
/// </para>
/// </remarks>
/// <typeparam name="TParameters">What it reads of the body: a <c>readonly record struct</c> whose
/// <see cref="IRecipe.Write"/> writes every field.</typeparam>
/// <example>
/// <code>
/// [Deterministic]
/// internal sealed class DuneStage : BodyStage&lt;DuneParameters&gt;
/// {
///     public override string Id => "body-dunes";
///     public override int Version => 1;
///
///     protected override DuneParameters Read(BodyInput body) => new(body.Recipe.Seed.Derive("dunes"));
///
///     protected override BodyMap Run(DuneParameters dunes, BodyStageInput input, GenContext context)
///     {
///         var height = input.Before.Layer&lt;float&gt;("height");
///         var sand = new float[input.Grid.Count];
///         context.For(sand.Length, 2048, (from, to) => { /* cells from..to */ });
///         return new BodyMap(input.Grid, [new BodyLayer&lt;float&gt;("sand", sand)]);
///     }
/// }
/// </code>
/// </example>
internal abstract class BodyStage<TParameters> : BodyStage
    where TParameters : struct, IRecipe
{
    /// <summary>Picks the parameters: what this returns is what the key holds and all that <see cref="Run"/> gets.</summary>
    protected abstract TParameters Read(BodyInput body);

    /// <summary>Makes the new layers, on a Generation thread. Long parts go through <see cref="GenContext.For"/>, or call
    /// <see cref="GenContext.PausePoint"/> at least twice a second.</summary>
    protected abstract BodyMap Run(TParameters parameters, BodyStageInput input, GenContext context);

    internal sealed override BodyStageWork For(BodyInput body) => new Work(this, Read(body));

    private sealed class Work(BodyStage<TParameters> stage, TParameters parameters) : BodyStageWork
    {
        public override void Write(ref RecipeWriter writer) => parameters.Write(ref writer);

        public override BodyMap Run(BodyStageInput input, GenContext context) => stage.Run(parameters, input, context);
    }
}

/// <summary>A stage and its parameters for one body.</summary>
internal abstract class BodyStageWork
{
    public abstract void Write(ref RecipeWriter writer);

    public abstract BodyMap Run(BodyStageInput input, GenContext context);
}

/// <summary>A stage's Recipe: its parameters and the keys of what it reads. It carries the maps read as well; they aren't
/// written, as their keys name them exactly.</summary>
internal readonly struct BodyStageRecipe : IRecipe
{
    public required BodyStageWork Work { get; init; }

    public required int Size { get; init; }

    /// <summary>The key of the stage before, on the same cells; 0 for the first.</summary>
    public required UInt128 BeforeKey { get; init; }

    /// <summary>The key of the coarser tier's last stage; 0 when it isn't read or there is none.</summary>
    public required UInt128 CoarserKey { get; init; }

    public BodyMap? Before { get; init; }

    public BodyMap? Coarser { get; init; }

    // The parameters last: they carry no end mark.
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Size);
        writer.Write(BeforeKey);
        writer.Write(CoarserKey);
        Work.Write(ref writer);
    }
}

/// <summary>Runs one stage as a Generator, which gives it the cache, priorities, cancelling and shared runs.</summary>
[Deterministic]
internal sealed class BodyStageGenerator(BodyStage stage) : Generator<BodyStageRecipe, BodyMap>
{
    public override string Id => stage.Id;

    public override int Version => stage.Version;

    public override AssetCacheSection CacheSection => AssetCacheSection.Bodies;

    public override BodyMap Generate(in BodyStageRecipe recipe, in GenContext context)
    {
        var grid = recipe.Before?.Grid ?? BodyGrid.Whole(recipe.Size);
        var made = recipe.Work.Run(new BodyStageInput(stage, grid, recipe.Before, recipe.Coarser), context);
        return made is not null && made.Grid.Equals(grid)
            ? made
            : throw new InvalidOperationException($"Stage '{Id}' gave {(made is null ? "no map" : $"a map of {made.Grid}")}, but its input covers {grid}: give one value for each cell of input.Grid.");
    }
}
