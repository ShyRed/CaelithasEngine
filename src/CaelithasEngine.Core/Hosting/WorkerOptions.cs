namespace CaelithasEngine.Core.Hosting;

/// <summary>How many cores the host's worker schedulers share, and the priority their workers run at.</summary>
/// <remarks>
/// The owner threads (the Authority thread, the main thread) each keep one core and run jobs too. The remaining cores
/// go to the <see cref="GameContext.Simulation"/> and <see cref="GameContext.Frame"/> workers, split evenly when one
/// process runs both, with the odd core to <see cref="GameContext.Frame"/>. Each scheduler gets at least one worker.
/// </remarks>
public sealed record WorkerOptions
{
    private readonly int _processorCount = Environment.ProcessorCount;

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
