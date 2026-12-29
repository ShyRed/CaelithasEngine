using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Where a <see cref="BodyBake"/> stands.</summary>
public enum BodyBakeState
{
    /// <summary>Stages are left; one waits for a thread or runs.</summary>
    Baking,

    /// <summary>All maps are there.</summary>
    Done,

    /// <summary>A stage threw. The logger given to <see cref="BodyBakes"/> heard which and why.</summary>
    Failed,

    /// <summary><see cref="BodyBake.Cancel"/> ended it, or the <see cref="BodyBakes"/> was disposed.</summary>
    Cancelled,

    /// <summary>All maps were there and were let go but for the first shape's heights, as memory ran short and nobody wanted the body
    /// (<see cref="BodyList.Want"/>). It comes back with the same bits.</summary>
    Resting,
}

/// <summary>How one finished stage of a body went, for reports.</summary>
/// <param name="Stage">The stage's id.</param>
/// <param name="Size">Cells along a cube face's edge.</param>
/// <param name="Run">Its times. They differ from run to run.</param>
public readonly record struct BodyStageRun(string Stage, int Size, GenerationRun Run);

/// <summary>One requested body: its maps as they arrive, how far it is, and a way to hurry or stop it. Made by
/// <see cref="BodyBakes.Request"/>.</summary>
/// <remarks>It changes only inside <see cref="BodyBakes.Integrate"/> and through its own members, all on the
/// <see cref="BodyBakes"/>' thread. The maps themselves are immutable, so any thread may read those.</remarks>
public sealed class BodyBake
{
    private readonly BodyBakes _bakes;
    private readonly List<BodyStageRun> _runs;
    private float _priority;
    private bool _hasRested;

    internal BodyBake(BodyBakes bakes, in BodyRecipe recipe, BodyBakeStep[] steps, float priority)
    {
        _bakes = bakes;
        Recipe = recipe;
        Steps = steps;
        _priority = priority;
        _runs = new List<BodyStageRun>(steps.Length);
        Runs = _runs.AsReadOnly();
    }

    /// <summary>What the body is made from: what was asked for, or the nearest there is (<see cref="BodyReport.Made"/>).</summary>
    public BodyRecipe Recipe { get; }

    /// <summary>Names the coarse map, before it is there too: by all it is made from and the version of every stage. Two bodies with one key
    /// have the same ground, so a log that holds it says which body a picture or a measurement was of.</summary>
    public UInt128 Key => Steps[^1].Key;

    /// <summary>The first look, 64 cells along each cube face's edge; null until its last stage is done. While the body is
    /// <see cref="BodyBakeState.Resting"/> it has layer <c>height</c> alone, which is all that is needed to see it.</summary>
    public BodyMap? Shape { get; private set; }

    /// <summary>The coarse map, 256 cells along each cube face's edge; null until its last stage is done, and while the body is
    /// <see cref="BodyBakeState.Resting"/>.</summary>
    public BodyMap? Coarse { get; private set; }

    /// <summary>Whether it still bakes, and if not, why.</summary>
    public BodyBakeState State { get; private set; }

    /// <summary><see cref="Readiness.None"/> until the coarse map is there, then <see cref="Readiness.Visible"/>.</summary>
    public Readiness Readiness => Coarse is null ? Readiness.None : Readiness.Visible;

    /// <summary>The id of the stage it waits for, or that failed; null once done.</summary>
    public string? Stage => StagesDone < Steps.Length ? Steps[StagesDone].Stage.Id : null;

    /// <summary>Stages finished, of <see cref="Stages"/>. Each counts once for either map.</summary>
    public int StagesDone => _runs.Count;

    /// <summary>All stages of both maps.</summary>
    public int Stages => Steps.Length;

    /// <summary>How each finished stage went, in order.</summary>
    public IReadOnlyList<BodyStageRun> Runs { get; }

    /// <summary>Higher runs sooner, among bodies only. A more urgent body takes over at the running stage's next pause
    /// point; the other goes on afterwards, where it was. Only two can be set aside like this: a third takeover waits for
    /// the running stage to end.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Not a finite number.</exception>
    public float Priority
    {
        get => _priority;
        set
        {
            BodyBakes.ThrowIfNotFinite(value);
            _priority = value;
            if (State == BodyBakeState.Baking)
            {
                _bakes.Reprioritise(this);
            }
        }
    }

    internal BodyBakeStep[] Steps { get; }

    /// <summary>What its maps take in memory.</summary>
    internal long Bytes { get; private set; }

    /// <summary>The layers of the tier in work, so far.</summary>
    internal BodyMap? Before { get; private set; }

    /// <summary>The read of its finished stages from the Asset Cache, while that is awaited.</summary>
    internal BodyBakeRead? Read { get; set; }

    /// <summary>Its hold on the run of the next stage, while there is one.</summary>
    internal GenerationRequest? Request { get; set; }

    /// <summary>Stops it: no further stage starts, and a running one ends at its next pause point unless another body needs
    /// it too. Maps already here stay. Finished stages stay in the Asset Cache, so asking for the body again goes on after
    /// them. Does nothing once it ended.</summary>
    public void Cancel()
    {
        if (State == BodyBakeState.Baking)
        {
            _bakes.Cancel(this);
        }
    }

    /// <summary>Takes in the next stage's layers.</summary>
    internal void Land(BodyMap made, in GenerationRun run)
    {
        var step = Steps[StagesDone];
        _runs.Add(new BodyStageRun(step.Stage.Id, step.Recipe.Size, run));
        Before = Before is null ? made : Before.Overlay(made);
        if (step.EndsTier)
        {
            // A resting body has a shape already, of heights alone.
            (Shape, Coarse) = StagesDone <= Steps.Length / 2 ? (Before, null) : (Shape, Before);
            Bytes = Shape!.Bytes + (Coarse?.Bytes ?? 0);
            Before = null;
        }

        if (StagesDone == Steps.Length)
        {
            End(BodyBakeState.Done);
        }
    }

    /// <summary>Lets go of all but the shape's heights: it stands where it was before the first stage.</summary>
    internal void Rest()
    {
        Shape = new BodyMap(Shape!.Grid, Shape.Layer<float>(HeightStage.Layer));
        (Coarse, Bytes) = (null, Shape.Bytes);
        _runs.Clear();
        State = BodyBakeState.Resting;
    }

    /// <summary>Whether a stage of it ever couldn't be made.</summary>
    internal bool HasFailed { get; private set; }

    internal void Resume() => (State, _hasRested) = (BodyBakeState.Baking, true);

    /// <summary>A stage can't be made. A body that was there once rests again, as what failed was most likely memory.</summary>
    internal void Fail()
    {
        HasFailed = true;
        End(BodyBakeState.Failed);
        if (_hasRested)
        {
            Rest();
        }
    }

    internal void End(BodyBakeState state)
    {
        State = state;
        Before = null;
        Read = null;
        Request = null;
    }
}

/// <summary>One stage at one size of a body, with its key; its Recipe gets the maps when it is asked for.</summary>
internal readonly record struct BodyBakeStep(BodyStage Stage, int Requests, BodyStageRecipe Recipe, UInt128 Key, bool EndsTier);
