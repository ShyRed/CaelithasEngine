using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

/// <summary>How a terrain Surface is drawn and streamed: <see cref="Renderer.AddTerrain"/>.</summary>
public sealed record TerrainOptions
{
    /// <summary>The largest screen-space error to accept, in pixels: a Node splits while its level's measured error,
    /// <see cref="ISurface.LevelError"/>, shows more.</summary>
    /// <remarks>Every level's range is also at least one of its Node sides wide (<see cref="DetailView.MinReach"/>),
    /// which balancing needs, so on smooth ground the error decides only how deep selection goes under the camera. The
    /// default 8 needs about 900 slots at 1080p on the ground. With fewer, selection coarsens until what the Views keep
    /// fits: the error and the floor first, the floor down to 0.85 sides, then by shedding the deepest levels, up to
    /// eight times this (<see cref="TerrainStats.PixelError"/>).</remarks>
    public double PixelError { get; init; } = 8;

    /// <summary>The finest Detail Level to select.</summary>
    public int MaxLevel { get; init; } = 20;

    /// <summary>The level selection refines to at least under a camera near the ground, so objects placed on that
    /// level's ground stand on the drawn terrain (<see cref="DetailView.ContactLevel"/>); null for the Scatter's
    /// placing level on the Surface's body, <c>SurfaceScatter.LevelFor</c>, and 0 for none.</summary>
    public int? ContactLevel { get; init; }

    /// <summary>Slots in the Tile Pool: Surface Chunks resident on the GPU at once, 107,736 bytes each. The default
    /// 1,024 takes 105 MiB.</summary>
    public int PoolSlots { get; init; } = 1024;

    /// <summary>The most Surface Chunks integrated per Frame, 1 to 64.</summary>
    public int MaxIntegrations { get; init; } = 8;

    /// <summary>Surface Chunks in flight between request and Integration.</summary>
    public int Chunks { get; init; } = 64;

    /// <summary>Generation threads building Surface Chunks.</summary>
    public int Threads { get; init; } = 2;

    /// <summary>The Generation threads' priority: below normal in a game, so they never starve the tick.</summary>
    public ThreadPriority Priority { get; init; } = ThreadPriority.BelowNormal;

    // Checks the values once, when the terrain is added.
    internal void Validate()
    {
        if (!(PixelError > 0 && double.IsFinite(PixelError)))
        {
            throw new ArgumentOutOfRangeException(nameof(PixelError), PixelError, "The pixel error is a positive number of pixels, such as 4.");
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)MaxLevel, (uint)NodeId.MaxLevel, nameof(MaxLevel));
        if (ContactLevel is { } contact)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)contact, (uint)NodeId.MaxLevel, nameof(ContactLevel));
        }

        // Six roots stay resident, and a split needs its four children: fewer slots could never refine.
        ArgumentOutOfRangeException.ThrowIfLessThan(PoolSlots, 32, nameof(PoolSlots));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxIntegrations, nameof(MaxIntegrations));

        // The Tile Pool records one copy region per integrated Surface Chunk on the stack.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxIntegrations, 64, nameof(MaxIntegrations));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Chunks, nameof(Chunks));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Threads, nameof(Threads));
    }
}

/// <summary>What a terrain streamed and drew in the last Frame, summed over its Views, with running totals.</summary>
/// <param name="Selected">Nodes the Views' Detail Level selections chose.</param>
/// <param name="Drawn">Nodes in view: selected, resident, in the frustum and above the horizon. The GPU then culls them
/// against each View's Hi-Z pyramid: <paramref name="Occluded"/>.</param>
/// <param name="Resident">Surface Chunks in the Tile Pool.</param>
/// <param name="Requested">Surface Chunks requested and not yet integrated.</param>
/// <param name="Integrated">Surface Chunks integrated in the last Frame.</param>
/// <param name="Evicted">Surface Chunks evicted from the Tile Pool so far, those whose screen-space error is lowest
/// first.</param>
/// <param name="Dropped">Built Surface Chunks thrown away so far because every slot held a Node in use.</param>
/// <param name="PixelError">The pixel error selection used: <see cref="TerrainOptions.PixelError"/>, or coarser while
/// the Tile Pool was too small for it.</param>
/// <param name="Occluded">Nodes in view that the GPU's Hi-Z cull left out, read back two Frames late.</param>
public readonly record struct TerrainStats(
    int Selected, int Drawn, int Resident, int Requested, int Integrated, long Evicted, long Dropped, double PixelError, int Occluded);
