namespace CaelithasEngine.Core.Hosting;

/// <summary>How many cores the host's worker schedulers share, and the priority their workers run at.</summary>
/// <remarks>
/// The owner threads (the Authority thread, the main thread) each keep one core and run jobs too. The remaining cores
/// go to the <see cref="GameContext.Simulation"/> and <see cref="GameContext.Frame"/> workers, split evenly when one
/// process runs both, with the odd core to <see cref="GameContext.Frame"/>. Each scheduler gets at least one worker.
/// The <see cref="GameContext.Generation"/> pool runs on half those cores in play, rounded up, plus up to two kept for
/// Surface Chunks (<see cref="Generation.GenerationPoolOptions.GroundThreads"/>), and on all of them in menus and while
/// paused (<see cref="Generation.GenerationPool.Boosted"/>).
/// </remarks>
public sealed record WorkerOptions
{
    private readonly int _processorCount = Environment.ProcessorCount;
    private readonly int? _generationThreads;

    /// <summary>The cores to share out; the machine's count by default.</summary>
    public int ProcessorCount
    {
        get => _processorCount;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _processorCount = value;
        }
    }

    /// <summary>
    /// The workers' priority: below normal by default, so a game's owner threads win the cores. Tests use normal,
    /// because Windows starves below-normal threads under load.
    /// </summary>
    public ThreadPriority Priority { get; init; } = ThreadPriority.BelowNormal;

    /// <summary>The <see cref="GameContext.Generation"/> pool's threads in play; null for half the cores the owner
    /// threads leave, rounded up, plus up to two kept for Surface Chunks. In menus and while paused it runs on all those
    /// cores, or this many if more.</summary>
    public int? GenerationThreads
    {
        get => _generationThreads;
        init
        {
            if (value is { } threads)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(threads, nameof(GenerationThreads));
            }

            _generationThreads = value;
        }
    }

    // The Generation pool's threads for these roles: in play, half the cores the owner threads leave, rounded up, as the
    // Frame and Simulation workers' jobs come in bursts beside it; boosted, all of them.
    // Plus up to two kept for the ground, as nothing preempts a long Generator run; with GenerationThreads set, two of
    // those, one in four at most.
    internal (int Play, int Boosted, int Ground) GenerationSplit(ProcessRoles roles)
    {
        var owners = ((roles & ProcessRoles.Authority) != 0 ? 1 : 0) + ((roles & ProcessRoles.Client) != 0 ? 1 : 0);
        var workers = Math.Max(1, ProcessorCount - owners);
        if (GenerationThreads is { } threads)
        {
            return (threads, Math.Max(threads, workers), Math.Min(2, threads / 4));
        }

        var content = (workers + 1) / 2;
        var ground = Math.Min(2, workers - content);
        return (content + ground, workers, ground);
    }

    // The workers each scheduler gets for these roles: (Simulation, Frame), zero for a role the process lacks.
    internal (int Simulation, int Frame) Split(ProcessRoles roles)
    {
        var authority = (roles & ProcessRoles.Authority) != 0;
        var client = (roles & ProcessRoles.Client) != 0;
        var workers = Math.Max(0, ProcessorCount - (authority ? 1 : 0) - (client ? 1 : 0));
        if (authority && client)
        {
            return (Math.Max(1, workers / 2), Math.Max(1, workers - (workers / 2)));
        }

        return (authority ? Math.Max(1, workers) : 0, client ? Math.Max(1, workers) : 0);
    }
}
