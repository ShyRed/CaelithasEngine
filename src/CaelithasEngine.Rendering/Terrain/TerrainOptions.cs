using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

/// <summary>How a terrain Surface is drawn and streamed: <see cref="Renderer.AddTerrain"/>.</summary>
public sealed record TerrainOptions
{
    /// <summary>The largest screen-space error to accept, in pixels: a Node splits while its vertex spacing shows more.</summary>
    /// <remarks>Halving it about doubles the Nodes near the ground. The default 8 needs about 1,300 slots at 1080p on
    /// the ground; with fewer, selection coarsens up to twice this until what the Views keep fits
    /// (<see cref="TerrainStats.PixelError"/>), and past that refines no further where the pool is full. The View's
    /// projection scale over the error in use needs to be 50 or more for selection to reach the finest level under the
    /// camera: 1080p at a 60 degree field of view allows up to 18 px.</remarks>
    public double PixelError { get; init; } = 8;

    /// <summary>The finest Detail Level to select.</summary>
    public int MaxLevel { get; init; } = 20;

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
