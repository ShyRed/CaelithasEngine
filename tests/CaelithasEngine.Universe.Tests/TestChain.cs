using Brutal.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// A Reference Frame chain shaped like a real one, drawn from a Seed: a Galaxy, a Star System, a planet and its moon,
/// each with an inertial and a body-fixed frame, and one Zone on each surface.
/// </summary>
internal sealed record TestChain(
    ReferenceFrames Frames,
    FrameId Galaxy,
    FrameId System,
    FrameId Planet,
    FrameId PlanetFixed,
    FrameId ZoneA,
    FrameId Moon,
    FrameId MoonFixed,
    FrameId ZoneB)
{
    /// <summary>One year of Universe Time.</summary>
    public const long Year = 31_557_600_000_000;

    /// <summary>Frames below the Star System, in the order <see cref="Frame"/> numbers them.</summary>
    public const int FrameCount = 6;

    /// <summary>Builds a chain. Where the Star System and the planet sit does not change anything below the planet.</summary>
    /// <param name="seed">Draws the moon, the spins, the Zones and every rotation.</param>
    /// <param name="sector">The Star System's Sector in the Galaxy.</param>
    /// <param name="systemOffset">The Star System's offset inside that Sector.</param>
    /// <param name="planetOffset">The planet's position in the Star System.</param>
    public static TestChain Build(Seed seed, long3 sector, double3 systemOffset, double3 planetOffset)
    {
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(new long3(3, -7, 11), new double3(1e15, -2e15, 5e14)));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(sector, systemOffset, RandomRotation(seed.Derive("system"))));
        var planet = frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(planetOffset, RandomRotation(seed.Derive("planet"))));
        var planetFixed = frames.AddBodyFixed(planet, RandomSpin(seed.Derive("planet spin")));
        var zoneA = frames.Add(FrameKind.Zone, planetFixed, FramePlacement.At(RandomDirection(seed.Derive("zone a")) * 6.4e6));
        var moon = frames.Add(FrameKind.BodyInertial, planet, FramePlacement.At(RandomDirection(seed.Derive("moon")) * Uniform(seed.Derive("moon distance"), 1e7, 5e8), RandomRotation(seed.Derive("moon rotation"))));
        var moonFixed = frames.AddBodyFixed(moon, RandomSpin(seed.Derive("moon spin")));
        var zoneB = frames.Add(FrameKind.Zone, moonFixed, FramePlacement.At(RandomDirection(seed.Derive("zone b")) * 1.7e6));
        frames.Update(new UniverseTime((long)(seed.Derive("time").ToUnitDouble() * 1000 * Year)));
        return new TestChain(frames, galaxy, system, planet, planetFixed, zoneA, moon, moonFixed, zoneB);
    }

    /// <summary>A frame below the Star System, numbered 0 to <see cref="FrameCount"/> − 1.</summary>
    public FrameId Frame(int index) => index switch
    {
        0 => Planet,
        1 => PlanetFixed,
        2 => ZoneA,
        3 => Moon,
        4 => MoonFixed,
        _ => ZoneB,
    };

    /// <summary>A point a frame of that number would hold: up to 3 km in a Zone, 1e7 m body-fixed, 5e8 m inertial.</summary>
    public static double3 PointIn(int index, Seed seed) => RandomDirection(seed) * seed.Derive("length").ToUnitDouble() * (index switch
    {
        2 or 5 => 3e3,
        1 or 4 => 1e7,
        _ => 5e8,
    });

    public static double3 RandomDirection(Seed seed)
    {
        var z = Uniform(seed.Derive("z"), -1, 1);
        var phi = Uniform(seed.Derive("phi"), 0, 2 * Math.PI);
        var r = Math.Sqrt(1 - (z * z));
        return new double3(r * Math.Cos(phi), r * Math.Sin(phi), z);
    }

    public static doubleQuat RandomRotation(Seed seed) =>
        Rotation.About(RandomDirection(seed.Derive("axis")), Uniform(seed.Derive("angle"), -Math.PI, Math.PI));

    public static Spin RandomSpin(Seed seed) => new(
        RandomRotation(seed.Derive("pole")),
        (long)Uniform(seed.Derive("period"), 3.6e9, 3e12),
        new UniverseTime((long)Uniform(seed.Derive("epoch"), -Year, Year)),
        Uniform(seed.Derive("angle"), 0, 2 * Math.PI));

    public static double Uniform(Seed seed, double min, double max) => min + ((max - min) * seed.ToUnitDouble());
}
