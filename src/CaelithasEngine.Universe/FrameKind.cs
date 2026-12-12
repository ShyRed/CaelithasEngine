namespace CaelithasEngine.Universe;

/// <summary>What a Reference Frame is attached to, which fixes where it may sit in the chain.</summary>
public enum FrameKind
{
    /// <summary>The Universe root, which places Galaxies. There is one, and nothing converts through it unless it must.</summary>
    Root,

    /// <summary>A Galaxy, placed in the root by Sector. Its positions are Sectors plus offsets.</summary>
    Galaxy,

    /// <summary>A Star System's barycentre, placed in its Galaxy by Sector; inertial (it never spins).</summary>
    StarSystem,

    /// <summary>An Orbital Body's centre with non-rotating axes, under a Star System or, for a moon, another body.</summary>
    BodyInertial,

    /// <summary>An Orbital Body's frame turning with it, under its inertial frame, driven by a <see cref="Spin"/>.</summary>
    BodyFixed,

    /// <summary>A Zone's origin, under a body-fixed frame (on a surface), a body's inertial frame or a Star System (in space).</summary>
    Zone,
}
