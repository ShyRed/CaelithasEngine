using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Makes the exact ground of baked bodies in the background while the game runs, a Bake Region at a time, where
/// somebody needs it.</summary>
/// <remarks>
/// <para>
/// One for all bodies, as <see cref="BodyBakes"/> is: <see cref="Of(BodyBake)"/> gives a body's ground, and
/// <see cref="BodyGround.Want"/> says which Nodes are needed. Each region is solved by itself from the coarse map, and
/// neighbours are mixed where they meet, so the ground has the same bits whatever was visited before (ADR 0032). Solves are
/// kept in the Asset Cache.
/// </para>
/// <para>
/// A solve goes ahead of the bodies' Bakes, whatever priorities a game gives, and behind the Surface Chunks. It runs on
/// several of the pool's threads, the first ahead of placements and the others behind. Regions nobody
/// wants any more are dropped once there are more than a few dozen, the longest unwanted first.
/// </para>
/// <para>
/// Works in any game and on a Dedicated Server. All members belong to one thread, the one that calls
/// <see cref="Integrate"/>; reading ground (<see cref="IExactGround"/>) is open to every thread.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// using var regions = new BodyRegions(game.Generation, game.Assets.Cache, logger);
/// if (bake.Coarse is not null) { ground = regions.Of(bake); }
///
/// ground.Want([new GroundWant(CubeSphere.NodeAt(landingPlace, 10), Priority: 1)]);   // each Tick, as long as it is needed
/// regions.Integrate();                                                             // once a Frame or Tick
/// if (ground.TryGround(node, out var surface)) { surface.Build(node, chunk); }
/// </code>
/// </example>
public sealed partial class BodyRegions : IDisposable
{
    /// <summary>The version of everything about exact ground that no stage holds: coarse ground under the changes, how
    /// regions are cut and how they are mixed. A server and its clients must have the same.</summary>
    /// <remarks>Bump it with any change to those: it is in every solve's key, and every saved place depends on it.</remarks>
    public const int Version = 19;

    // Between a body's Bake and placements: a landing goes before another body's map, whatever priorities a game gives.
    private const GenerationBand Band = (GenerationBand)180;

    private readonly RegionStage[] _stages;
    private readonly GenerationScheduler _scheduler;
    private readonly List<BodyGround> _grounds = [];
    private bool _disposed;

    /// <summary>Makes ground on <paramref name="pool"/>.</summary>
    /// <param name="pool">The threads to use, such as <c>game.Generation</c>.</param>
    /// <param name="cache">Keeps finished solves, such as <c>game.Assets.Cache</c>. Without one they are made again, with the
    /// same bits, when a region let go is wanted again, and when Nodes nearer to a neighbour are wanted later than the
    /// rest: give a server one too.</param>
    /// <param name="logger">Hears of what fails; nobody when null.</param>
    /// <param name="time">Measures how long ground was unwanted; the system clock when null.</param>
    public BodyRegions(GenerationPool pool, AssetCache? cache = null, ILogger? logger = null, TimeProvider? time = null)
        : this(pool, cache, logger, time, DefaultStages())
    {
    }

    internal BodyRegions(GenerationPool pool, AssetCache? cache, ILogger? logger, TimeProvider? time, RegionStage[] stages)
    {
        ArgumentNullException.ThrowIfNull(pool);
        _stages = stages;
        Cache = cache is { IsEnabled: true } ? cache : null;
        Time = time ?? TimeProvider.System;
        Logger = logger ??= NullLogger.Instance;
        _scheduler = new GenerationScheduler(new GenerationOptions { Band = Band, Team = true }, Cache, Time, logger, pool);

        // Reading a solve and mixing take some milliseconds and mustn't queue behind runs of seconds, so they may take the
        // threads kept for ground. Laying out a body and its rivers, piece by piece, and a step of its drawn ground take some tens to a hundred and more, and they may not.
        Short = pool.AddLane(GenerationBand.Ground);
        Layouts = pool.AddLane(GenerationBand.Bodies);
        Solves = _scheduler.Add(new RegionSolveGenerator(logger), new Sink(this), BodyMap.Codec);
    }

    /// <summary>Whether the ground is drawn here, not only stood on: then <see cref="BodyGround.Drawn"/> and
    /// <see cref="BodyGround.TryStep"/> follow what is made. A Dedicated Server leaves it off.</summary>
    /// <remarks>It keeps the solves of the regions a body holds and of their neighbours, 0.2 MB each.</remarks>
    public bool IsDrawn { get; init; }

    /// <summary>As <see cref="BodyList.LeastFarRiver"/>.</summary>
    internal double LeastFarRiver { get; set; } = RiverLines.UsualLeast;

    internal AssetCache? Cache { get; }

    internal TimeProvider Time { get; }

    internal ILogger Logger { get; }

    internal GenerationLane Short { get; }

    internal GenerationLane Layouts { get; }

    internal GeneratorRequests<RegionSolveRecipe, BodyMap> Solves { get; }

    /// <summary>How long ground is still made after somebody last wanted it, so that pacing over a border throws nothing
    /// away.</summary>
    internal TimeSpan Linger { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How many coarse cells' rivers are laid out in one go: these take 0.05 to 0.15 s.</summary>
    internal int WaysAtOnce { get; init; } = 5_000;

    /// <summary>How often <see cref="Integrate"/> was called.</summary>
    internal long Calls { get; private set; }

    /// <summary>Whether nobody wants any more what was last wanted then: some seconds ago, and for a few calls, or a Frame of many
    /// seconds would take the ground from under a player.</summary>
    internal bool IsLeft((long At, long Call) wanted) => Calls - wanted.Call > 2 && Time.GetElapsedTime(wanted.At) > Linger;

    /// <summary>Regions a body keeps though nobody wants them.</summary>
    internal int Kept { get; init; } = 64;

    /// <summary>Every stage of a solve, in order.</summary>
    internal static RegionStage[] DefaultStages() => [new RegionHeightStage(), new RegionErosionStage()];

    /// <summary>The exact ground of a body, empty at first: ask for Nodes with <see cref="BodyGround.Want"/>. The same object
    /// for the same body.</summary>
    /// <param name="bake">The body; its <see cref="BodyBake.Coarse"/> map must be there.</param>
    /// <exception cref="ArgumentException">The body has no coarse map yet.</exception>
    /// <exception cref="ObjectDisposedException">The regions are disposed.</exception>
    public BodyGround Of(BodyBake bake)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(bake);
        return bake.Coarse is { } coarse
            ? Of(bake.Recipe, coarse, KeyOf(bake))
            : throw new ArgumentException("This body has no coarse map yet, from which its exact ground is made: wait until BodyBake.Coarse is there.", nameof(bake));
    }

    /// <summary>A ground of its own for a body, whatever others there are like it: steps, wants and forgetting are each
    /// body's. What two bodies need alike is solved once.</summary>
    internal BodyGround New(BodyBake bake) => New(bake.Recipe, bake.Coarse!, KeyOf(bake));

    // Of all a region reads of the coarse map: drainage is the last stage that gives some of it, or the lakes' where a body asks for any but full
    // ones. What comes behind may change without any region being solved again.
    private static UInt128 KeyOf(BodyBake bake)
    {
        var last = Array.FindLastIndex(bake.Steps, step => step.Stage is DrainageStage || (step.Stage is LakeStage && bake.Recipe.Lakes.Evaporation != 0));
        return bake.Steps[last < 0 ? ^1 : last].Key;
    }

    internal BodyGround Of(in BodyRecipe recipe, BodyMap coarse, UInt128 key)
    {
        foreach (var known in _grounds)
        {
            if (known.CoarseKey == key && known.Recipe == recipe)
            {
                return known;
            }
        }

        return New(recipe, coarse, key);
    }

    private BodyGround New(in BodyRecipe recipe, BodyMap coarse, UInt128 key)
    {
        var input = new BodyInput(recipe);
        var ground = new BodyGround(this, recipe, coarse, key, Array.ConvertAll(_stages, stage => stage.For(input)));
        _grounds.Add(ground);
        return ground;
    }

    /// <summary>Takes in what was finished and asks for what comes next. Call it once a Frame or Tick. Allocates nothing when
    /// nothing changed.</summary>
    /// <exception cref="ObjectDisposedException">The regions are disposed.</exception>
    public void Integrate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Calls++;
        TakeIn(Layouts);
        TakeIn(Short);
        _scheduler.Integrate();
        var now = Time.GetTimestamp();
        foreach (var ground in _grounds)
        {
            ground.Advance(now);
        }
    }

    /// <summary>Lets go of the region nobody has wanted for longest, over all bodies.</summary>
    /// <returns>False if all there are are wanted, or were some seconds ago.</returns>
    internal bool EvictOldest()
    {
        var (oldest, at) = ((BodyGround?)null, long.MaxValue);
        foreach (var ground in _grounds)
        {
            if (ground.OldestUnwanted() is { } wanted && wanted < at)
            {
                (oldest, at) = (ground, wanted);
            }
        }

        return oldest?.EvictOldest() == true;
    }

    /// <summary>Forgets a body's ground: what is being made for it stops. Ground already given out stays as it is.</summary>
    /// <returns>Whether it was known.</returns>
    public bool Forget(BodyGround ground)
    {
        ArgumentNullException.ThrowIfNull(ground);
        if (!_grounds.Remove(ground))
        {
            return false;
        }

        ground.Stop();
        return true;
    }

    /// <summary>Stops everything being made and gives the pool's lanes back.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var ground in _grounds)
        {
            ground.Stop();
        }

        _grounds.Clear();
        _disposed = true;
        Short.Dispose();
        Layouts.Dispose();
        _scheduler.Dispose();
    }

    private static void TakeIn(GenerationLane lane)
    {
        while (lane.TryTakeFinished(out var request, out var work))
        {
            lane.Release(request);
            var landed = (ShortWork)work;
            landed.Land();
            landed.LetGo();
        }
    }

    [LoggerMessage(1, LogLevel.Error, "A body's coarse map can't give exact ground: none of the body's ground will be made")]
    internal static partial void LogLayoutFailed(ILogger logger, Exception exception);

    [LoggerMessage(4, LogLevel.Error, "A body's coarse map can't give its regions rivers and ridges: all of them get plain ground, on every machine")]
    internal static partial void LogNoErosion(ILogger logger, Exception exception);

    [LoggerMessage(5, LogLevel.Error, "A body's coarse map can't give its places Surface Classes: its ground is made without them, on every machine")]
    internal static partial void LogNoClasses(ILogger logger, Exception exception);

    [LoggerMessage(3, LogLevel.Error, "The next step of a body's drawn ground can't be made: it stays as it is drawn now until other ground is made")]
    internal static partial void LogStepFailed(ILogger logger, Exception exception);

    [LoggerMessage(2, LogLevel.Error, "Bake Region {Region} can't be mixed from its solves: it gets no more ground")]
    internal static partial void LogMixFailed(ILogger logger, Exception exception, int region);

    // One run serves every ground that asked for the same solve: the Recipe names only the first.
    private sealed class Sink(BodyRegions regions) : IGenerationSink<RegionSolveRecipe, BodyMap>
    {
        public void Integrate(UInt128 key, in RegionSolveRecipe recipe, BodyMap output)
        {
            foreach (var ground in regions._grounds)
            {
                ground.Land(recipe.Region, key, output);
            }
        }
    }
}

/// <summary>Some milliseconds of work on a Generation thread, then back on the owner's.</summary>
internal abstract class ShortWork : IStreamingWork
{
    public StreamingRequest Request { get; set; }

    public Exception? Failure { get; private set; }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An exception escaping a Generation thread ends the process; Land decides what it means.")]
    public void Read()
    {
        try
        {
            Work();
        }
        catch (Exception e)
        {
            Failure = e;
        }
    }

    public void Decode()
    {
    }

    public void Cancelled() => LetGo();

    /// <summary>On the owner thread, once it is done.</summary>
    public abstract void Land();

    /// <summary>Drops what it points to, once it has landed or was cancelled: an idle Generation thread may keep its last work
    /// for long, and with it a whole body.</summary>
    public abstract void LetGo();

    protected abstract void Work();
}
