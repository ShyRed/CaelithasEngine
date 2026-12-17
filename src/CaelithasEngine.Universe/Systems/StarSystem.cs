using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Stars;

namespace CaelithasEngine.Universe.Systems;

/// <summary>A star's address in a Galaxy: its Sector and its index there. A save stores only this and the Generator Version.</summary>
/// <param name="Sector">The Sector's integer coordinates.</param>
/// <param name="Index">The star's index within the Sector.</param>
[Deterministic]
public readonly record struct StarId(long3 Sector, int Index)
{
    /// <summary>The star's Seed in the Galaxy of <paramref name="galaxy"/>: the same for the Galaxy's sky and its Star System.</summary>
    public Seed SeedIn(Seed galaxy) => SeedFrom(StarRoot(galaxy), Sector.X, Sector.Y, Sector.Z, Index);

    // The Galaxy's root for star Seeds, which a sky query takes once and reuses for every star.
    internal static Seed StarRoot(Seed galaxy) => galaxy.Derive("star");

    internal static Seed SeedFrom(Seed root, long x, long y, long z, int index) =>
        root.At(unchecked((ulong)x)).At(unchecked((ulong)y)).At(unchecked((ulong)z)).At(unchecked((uint)index));
}

/// <summary>The input of <see cref="StarSystemGenerator"/>: the Galaxy's Seed, the star's id, and what the game asks of the Star System.</summary>
/// <param name="Galaxy">The Galaxy's Seed.</param>
/// <param name="Star">The star whose Star System this is.</param>
/// <param name="Brief">Constraints and Pins; <c>default</c> asks for nothing.</param>
[Deterministic]
public readonly record struct StarSystemRecipe(Seed Galaxy, StarId Star, SystemBrief Brief) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Galaxy);
        writer.Write(Star.Sector.X);
        writer.Write(Star.Sector.Y);
        writer.Write(Star.Sector.Z);
        writer.Write(Star.Index);
        Brief.Write(ref writer);
    }
}

/// <summary>What an Orbital Body is made of, after Chen and Kipping 2017's classes.</summary>
public enum BodyKind : byte
{
    /// <summary>Rock and metal, below 2.04 Earth masses.</summary>
    Rocky,

    /// <summary>A Neptune-like body with a deep envelope, up to 0.414 Jupiter masses.</summary>
    IceGiant,

    /// <summary>A Jupiter-like body above that.</summary>
    GasGiant,
}

/// <summary>One Orbital Body of a generated Star System: its Rails, rotation, mass and size.</summary>
/// <param name="Kind">What it is made of.</param>
/// <param name="Parent">The index of the body it orbits in <see cref="StarSystem.Bodies"/>, or −1 for the star.</param>
/// <param name="Mass">In kilograms.</param>
/// <param name="Radius">In metres.</param>
/// <param name="Orbit">Its Rails around its parent.</param>
/// <param name="Spin">Its rotation.</param>
/// <param name="TidallyLocked">Whether it keeps one face to its parent.</param>
[Deterministic]
public readonly record struct OrbitalBodyDesc(BodyKind Kind, int Parent, double Mass, double Radius, Orbit Orbit, Spin Spin, bool TidallyLocked);

/// <summary>Which constraint a check tests.</summary>
public enum ConstraintKind : byte
{
    /// <summary>The moon's periapsis is outside its planet's fluid Roche limit, <c>2.44 R (ρ_planet / ρ_moon)^⅓</c>.</summary>
    RocheLimit,

    /// <summary>The moon's apoapsis is inside 0.4 of its planet's Hill radius at the planet's periapsis.</summary>
    HillStability,

    /// <summary>The moon moves across the home's sky slower than the sky turns, so it rises in the east.</summary>
    RisesInEast,

    /// <summary>The home body's semi-major axis is inside the star's Habitable Zone, and the star inside Kopparapu's model.</summary>
    HabitableZone,
}

/// <summary>How a constraint check came out.</summary>
public enum CheckOutcome : byte
{
    /// <summary>The constraint holds.</summary>
    Held,

    /// <summary>It does not hold, and a Pin it depends on is set: the Recipe chose it (ADR 0023).</summary>
    BrokenByPin,

    /// <summary>It does not hold with physical values, after 16 seeded attempts.</summary>
    Unmet,
}

/// <summary>One constraint check's result.</summary>
/// <param name="Kind">The constraint.</param>
/// <param name="Outcome">Whether it held, a Pin broke it, or physics could not meet it.</param>
/// <param name="BrokenBy">The Pin named when <see cref="Outcome"/> is <see cref="CheckOutcome.BrokenByPin"/>: the first set in the check's order.</param>
public readonly record struct ConstraintResult(ConstraintKind Kind, CheckOutcome Outcome, SystemPin BrokenBy);

/// <summary>A generated Star System: its star, its Orbital Bodies on Rails, the home body and its moon, and the constraint checks.</summary>
/// <remarks>
/// Planets come first in <see cref="Bodies"/>, by semi-major axis, then moons grouped by planet. Immutable and safe to
/// read from any thread. A game decides which <see cref="CheckOutcome"/>s are errors: a realistic one may refuse any
/// check that did not hold, the sample accepts what its Pins break.
/// </remarks>
[Deterministic]
[GameplayOutput]
public sealed class StarSystem
{
    private readonly OrbitalBodyDesc[] _bodies;
    private readonly ConstraintResult[] _checks;

    internal StarSystem(StarId id, in Star star, HabitableZone zone, OrbitalBodyDesc[] bodies, int home, int moon, ConstraintResult[] checks)
    {
        Id = id;
        Star = star;
        HabitableZone = zone;
        _bodies = bodies;
        Home = home;
        Moon = moon;
        _checks = checks;
    }

    /// <summary>The star's id.</summary>
    public StarId Id { get; }

    /// <summary>The star, at the root of the Star System.</summary>
    public Star Star { get; }

    /// <summary>The star's Habitable Zone.</summary>
    public HabitableZone HabitableZone { get; }

    /// <summary>Every Orbital Body: planets by semi-major axis, then moons.</summary>
    public ReadOnlySpan<OrbitalBodyDesc> Bodies => _bodies;

    /// <summary>The index of the home body in <see cref="Bodies"/>.</summary>
    public int Home { get; }

    /// <summary>The index of the home body's moon in <see cref="Bodies"/>.</summary>
    public int Moon { get; }

    /// <summary>The constraint checks: Roche limit, Hill stability and rising in the east for the home's moon, then the Habitable Zone if the Brief asks.</summary>
    public ReadOnlySpan<ConstraintResult> Checks => _checks;

    /// <summary>Whether every check held or was broken by a Pin: none is <see cref="CheckOutcome.Unmet"/>.</summary>
    public bool ConstraintsHold
    {
        get
        {
            foreach (var check in _checks)
            {
                if (check.Outcome == CheckOutcome.Unmet)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>The moon's angular diameter from the home's surface at the zenith and the mean distance, in radians.</summary>
    public double MoonAngularSize =>
        2 * DetMath.Asin(_bodies[Moon].Radius / (_bodies[Moon].Orbit.SemiMajorAxis - _bodies[Home].Radius));

    /// <summary>The home body's sky, for the sun and moon seen from its surface and the Rise Search.</summary>
    /// <param name="refraction">Refraction at the horizon: <see cref="Rails.HomeSky.StandardRefraction"/> under an Atmosphere, 0 airless.</param>
    public HomeSky HomeSky(double refraction) => new()
    {
        Orbit = _bodies[Home].Orbit,
        Spin = _bodies[Home].Spin,
        Radius = _bodies[Home].Radius,
        SunRadius = Star.Radius,
        MoonOrbit = _bodies[Moon].Orbit,
        MoonRadius = _bodies[Moon].Radius,
        Refraction = refraction,
    };
}
