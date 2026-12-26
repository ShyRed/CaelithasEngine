using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Where a <see cref="Body"/> is: what it goes round, on which orbit, and how it turns.</summary>
/// <remarks>It counts for what the body is, not only for where: its light, days and seasons come from here, unless the
/// Recipe sets a <see cref="BodyRecipe.Orbit"/> of its own. So one Recipe in two places gives two bodies.</remarks>
/// <example>
/// <code>
/// // The second body of a generated Star System, whose frame the game has added:
/// var place = BodyPlace.Of(system, 1, frames, systemFrame);
/// </code>
/// </example>
public sealed record BodyPlace
{
    /// <summary>The frames the body's own two are added to: one that moves along the orbit, and one that turns with the
    /// ground.</summary>
    /// <remarks>Frames belong to one thread, and here that is the <see cref="BodyList"/>'s. On a client these are the main
    /// thread's own, such as those the renderer draws with, never the ones an Authority in the same process moves its Zones
    /// in.</remarks>
    public required ReferenceFrames Frames { get; init; }

    /// <summary>What it goes round: the Star System's frame, or for a moon its planet's inertial one.</summary>
    public required FrameId Around { get; init; }

    /// <summary>The way round it.</summary>
    public required Orbit Orbit { get; init; }

    /// <summary>How it turns.</summary>
    public required Spin Spin { get; init; }

    /// <summary>The light, days and seasons this gives; null for Earth's.</summary>
    public BodyOrbit? Seasons { get; init; }

    /// <summary>The place of a body of a generated Star System.</summary>
    /// <param name="system">The Star System.</param>
    /// <param name="body">The body's index in <see cref="StarSystem.Bodies"/>.</param>
    /// <param name="frames">The game's frames.</param>
    /// <param name="around">The Star System's frame, or for a moon its planet's inertial one.</param>
    public static BodyPlace Of(StarSystem system, int body, ReferenceFrames frames, FrameId around)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(frames);
        var desc = system.Bodies[body];
        return new BodyPlace { Frames = frames, Around = around, Orbit = desc.Orbit, Spin = desc.Spin, Seasons = BodyOrbit.Of(system, body) };
    }
}
