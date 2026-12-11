namespace CaelithasEngine.Core.Hosting;

/// <summary>What a process runs: an Authority, a client, or both in one process.</summary>
[Flags]
public enum ProcessRoles
{
    /// <summary>Neither, such as a tool that only runs Generators.</summary>
    None = 0,

    /// <summary>Runs the Tick on the Authority thread, with the <see cref="GameContext.Simulation"/> scheduler.</summary>
    Authority = 1,

    /// <summary>Runs Frames on the main thread, with the <see cref="GameContext.Frame"/> scheduler.</summary>
    Client = 2,
}
