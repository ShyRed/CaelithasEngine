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
    /// eight times this (<see cref="TerrainStats.PixelError"/>). Under <see cref="TerrainGrid.Half"/> a level lies four times
    /// as far off, so its measured error may show a quarter of this. A Node whose points lie under 2 pixels apart stays whole
    /// whatever its error, as triangles of a pixel show no more.</remarks>
    public double PixelError { get; init; } = 8;

    /// <summary>How much farther each level reaches from high above the ground, in Node sides: 1 by default, as on the
    /// ground.</summary>
    /// <remarks>From orbit the range of one Node side decides every level. That leaves an angular coast, which shifts by up to
    /// four pixels as a level hands over; at 2 it shifts by about two, at 4 by about one. More costs triangles of a pixel or
    /// two, which a GPU shades several times over, and slots of the Tile Pool: at 4 some 920 at 400 km over an Earth-sized
    /// body and 1,300 at 10 km, so raise <see cref="PoolSlots"/> with it. It grows with the eye's height over the ground, in
    /// proportion to it from <see cref="HighReachFrom"/> on, so no level gets coarser on the way down.</remarks>
    public double HighReach { get; init; } = 1;

    /// <summary>The height over the ground, in metres, up to which <see cref="HighReach"/> changes nothing.</summary>
    public const double HighReachFrom = 3_000;

    /// <summary>The height over the ground, in metres, from which <see cref="RenderingSettings.OrbitReach"/> is there in full. Lower down slots of the
    /// Tile Pool would run short: at 30 km a view holds more of the ground's fine levels than at any other height.</summary>
    public const double OrbitReachFrom = 60_000;

    /// <summary>The finest Detail Level to select; one more under <see cref="TerrainGrid.Half"/>, which draws the same
    /// triangles there.</summary>
    public int MaxLevel { get; init; } = 20;

    /// <summary>The level selection refines to at least under a camera near the ground, so objects placed on that
    /// level's ground stand on the drawn terrain (<see cref="DetailView.ContactLevel"/>); null for the Scatter's
    /// placing level on the Surface's body, <c>SurfaceScatter.LevelFor</c>, and 0 for none. One more is selected under <see cref="TerrainGrid.Half"/>, whose
    /// triangles there are this level's.</summary>
    public int? ContactLevel { get; init; }

    /// <summary>Slots in the Tile Pool: Surface Chunks resident on the GPU at once, 107,736 bytes each. The default
    /// 1,024 takes 105 MiB. A Surface that may have liquid takes 35,912 bytes more each, 35 MiB.</summary>
    public int PoolSlots { get; init; } = 1024;

    /// <summary>The most Surface Chunks integrated per Frame, 1 to 64.</summary>
    public int MaxIntegrations { get; init; } = 8;

    /// <summary>Surface Chunks in flight between request and Integration. They build on the host's Generation pool
    /// (<c>game.Generation</c>), ahead of every other kind of content, nearest and in view first.</summary>
    public int Chunks { get; init; } = 64;

    /// <summary>Whether its ground can change while it is drawn (<see cref="TerrainInstance.ChangeTo"/>), as a generated
    /// body's does while its exact ground is made. A third more memory for each slot. False by default.</summary>
    public bool CanChange { get; init; }

    /// <summary>Light Tiles on the GPU at once: Nodes of steep, rough ground lit by normals twice as fine as their points
    /// (<see cref="RenderingSettings.FineLight"/>), 66,564 bytes each, at most 2,048. The default 512 takes 33 MiB; 0 turns them off.</summary>
    /// <remarks>A view of high mountains has some 110 to 190 such Nodes, and turning round asks for as many again. A terrain whose
    /// Surface says that no part of it is rough (<see cref="ISurface.NodeError"/>) takes no memory for them.</remarks>
    public int LightTiles { get; init; } = 512;

    /// <summary>How long changing ground takes from where it was to where it is, once all of it in use has been built again;
    /// 0 for at once. 2 s by default.</summary>
    public double ChangeSeconds { get; init; } = 2;

    // Checks the values once, when the terrain is added.
    internal void Validate()
    {
        if (!(PixelError > 0 && double.IsFinite(PixelError)))
        {
            throw new ArgumentOutOfRangeException(nameof(PixelError), PixelError, "The pixel error is a positive number of pixels, such as 4.");
        }

        if (!(HighReach >= 1 && HighReach <= 16))
        {
            throw new ArgumentOutOfRangeException(nameof(HighReach), HighReach, "The reach from high up is 1 to 16 Node sides, such as 4.");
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
        ArgumentOutOfRangeException.ThrowIfNegative(LightTiles, nameof(LightTiles));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(LightTiles, 2048, nameof(LightTiles));
        if (!(ChangeSeconds >= 0 && double.IsFinite(ChangeSeconds)))
        {
            throw new ArgumentOutOfRangeException(nameof(ChangeSeconds), ChangeSeconds, "A change takes 0 seconds or more, such as 2.");
        }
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
/// <param name="PixelError">The pixel error the drawn ground was held to: <see cref="TerrainOptions.PixelError"/>, or coarser while
/// the Tile Pool was too small for it.</param>
/// <param name="Occluded">Nodes in view that the GPU's Hi-Z cull left out, read back two Frames late.</param>
/// <param name="LightTiles">Nodes that have a Light Tile (<see cref="TerrainOptions.LightTiles"/>), in view or not.</param>
/// <param name="LightTilesRequested">Light Tiles being made or still coming in. The ground is there without them, only plainer, so nothing that a player waits for should wait for them.</param>
public readonly record struct TerrainStats(
    int Selected, int Drawn, int Resident, int Requested, int Integrated, long Evicted, long Dropped, double PixelError, int Occluded, int LightTiles = 0, int LightTilesRequested = 0);
