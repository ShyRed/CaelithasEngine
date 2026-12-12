using Brutal.Numerics;

namespace CaelithasEngine.Universe;

/// <summary>An exact location anywhere in the Universe: a Reference Frame and an offset in it, in metres.</summary>
/// <remarks>
/// <para>
/// Hold a position in the nearest frame: a Zone, a body-fixed frame, a body's inertial frame. A double keeps 0.12 µm
/// steps out to 1e9 m, so conversions between frames whose common ancestor is that close round-trip under 1 µm
/// (<see cref="ReferenceFrames.Convert"/>).
/// </para>
/// <para>
/// In a Galaxy or the Universe root a position is a whole <see cref="Sector"/> plus an offset from the Sector's centre,
/// within half a <see cref="SectorEdge"/> on each axis after a conversion; the offset then steps at most 8 m. Below a
/// Galaxy the Sector is always zero.
/// </para>
/// </remarks>
public readonly record struct UniversePosition
{
    /// <summary>The edge of a Sector in metres: 8 light-years of 9,460,730,472,580,800 m (IAU). A save-format constant.</summary>
    public const double SectorEdge = 75_685_843_780_646_400;

    /// <summary>A position in a frame below a Galaxy.</summary>
    public UniversePosition(FrameId frame, double3 offset)
        : this(frame, default, offset)
    {
    }

    /// <summary>A position in a Galaxy or the Universe root: a Sector and an offset from its centre.</summary>
    public UniversePosition(FrameId frame, long3 sector, double3 offset)
    {
        Frame = frame;
        Sector = sector;
        Offset = offset;
    }

    /// <summary>The Reference Frame the position is written in.</summary>
    public FrameId Frame { get; init; }

    /// <summary>The Sector, in a Galaxy or the Universe root; zero in every other frame.</summary>
    public long3 Sector { get; init; }

    /// <summary>The offset in metres, along the frame's axes, from its origin or from the Sector's centre.</summary>
    public double3 Offset { get; init; }
}
