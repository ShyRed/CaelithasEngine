using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Rails;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>Where a body's star stands, and what its way over the sky does to the day's temperature.</summary>
/// <remarks>
/// <para>
/// A body in a Star System has its orbit and spin from there. For another the Recipe's day, year, tilt and midsummer make both, with the prime meridian
/// anywhere: so there is one way for all, a day of 60 hours and a pole that lies on its side too.
/// </para>
/// <para>
/// <b>The day</b> is one wave, that part of the light which turns with the hour, late by an eighth of a day: ground that takes up heat and gives it back
/// is, whatever the day's length, and what it swings by grows with the root of that (the balance of a half space under a periodic flux). Over a day it adds up to
/// 0, so the Climate's mean stays. In a polar night it is still, in a polar day at its strongest for the sun's height.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class WeatherSun
{
    // Kelvin that a place swings to either side per unit of the light's own wave, over an Earth's day under Earth's light and air: sea, land in much
    // rain, and what dry land has more. Half of it is the wave at the equator when day and night are equal.
    private const double OverSea = 1.2;
    private const double WetLand = 10;
    private const double DryLand = 11;
    private const double DriesBy = 0.5;

    // Thin air neither holds the ground's heat by night nor carries it off by day: so many times as much without any, half of it at so many bar.
    private const double WithoutAir = 12;
    private const double HalfOfAir = 0.02;

    // A day so many times as long as Earth's is no day any more, and the most that a place swings, as a share of its temperature.
    private const double NoDay = 100;
    private const double MostOfMean = 0.3;

    // The cosine and sine of an eighth of a turn.
    private const double Eighth = 0.707_106_781_186_547_5;

    // The sun that thermals and the ground's warmth follow is that of an hour and a half ago, a sixteenth of a day.
    private const double Lag = Math.PI / 8;

    private readonly Orbit _orbit;
    private readonly Spin _spin;
    private readonly double _cosLag;
    private readonly double _sinLag;

    /// <summary>The star of a body.</summary>
    /// <param name="nature">The body's day, year and tilt, for what the others leave open.</param>
    /// <param name="aroundStar">The orbit round the star, or null.</param>
    /// <param name="spin">How the body turns, or null.</param>
    public WeatherSun(in BodyNature nature, Orbit? aroundStar, Spin? spin)
    {
        // A pole that leans as Spin.FromOrbit has it is at midsummer 270 degrees past the node.
        _orbit = aroundStar ?? Orbit.Pinned(1, (long)(nature.Orbit.Year * 1e6), new OrbitElements { Eccentricity = nature.Orbit.Eccentricity, ArgumentOfPeriapsis = (1.5 * Math.PI) - nature.Orbit.Midsummer });
        _spin = spin ?? Spin.FromOrbit(_orbit, nature.Orbit.Tilt, (long)(nature.Orbit.Day * 1e6), 0);
        var pole = Turned(Rotation.Normalize(_spin.Pole), double3.UnitZ);
        var turns = (_orbit.PeriodMicroseconds / (double)_spin.PeriodMicroseconds) - (double3.Dot(pole, _orbit.Normal) < 0 ? -1 : 1);
        var days = _orbit.PeriodMicroseconds / 86_400e6 / Math.Max(1e-9, Math.Abs(turns));
        HasDays = 1 - Rise((days - (NoDay / 2)) / (NoDay / 2));
        (_cosLag, _sinLag) = (DetMath.Cos(Lag * HasDays), DetMath.Sin(Lag * HasDays));
        Strength = nature.Orbit.Light / new BodyOrbit().Light * Math.Sqrt(Math.Min(days, NoDay)) * HasDays
            * (1 + (WithoutAir / (1 + (nature.Pressure / HalfOfAir)))) / (1 + (WithoutAir / (1 + (1 / HalfOfAir))));
    }

    /// <summary>1 for a body with days, down to 0 for one that keeps one face to its star.</summary>
    public double HasDays { get; }

    /// <summary>What the body's light, air and day's length make of the swing, against Earth's; 0 where the star stands still.</summary>
    public double Strength { get; }

    /// <summary>The year's angle, as <see cref="BodyClimate.SeasonAt"/> has it.</summary>
    [HotPath]
    public double SeasonAt(UniverseTime time) => BodyClimate.SeasonAt(_orbit, time);

    /// <summary>The unit direction towards the star, in the body-fixed frame.</summary>
    [HotPath]
    public double3 At(UniverseTime time)
    {
        var away = _orbit.PositionAt(time);
        var towards = away * (-1 / Math.Sqrt(double3.Dot(away, away)));
        var turn = _spin.RotationAt(time);
        return Turned(new doubleQuat(-turn.X, -turn.Y, -turn.Z, turn.W), towards);
    }

    /// <summary>The unit direction towards the star of a sixteenth of a day ago, whose light the ground has taken up by now.</summary>
    /// <param name="sun">From <see cref="At"/>.</param>
    [HotPath]
    public double3 Late(double3 sun) => new((sun.X * _cosLag) - (sun.Y * _sinLag), (sun.X * _sinLag) + (sun.Y * _cosLag), sun.Z);

    /// <summary>The day's wave for the winds between warm and cool ground: some 1.25 in the afternoon and -0.75 for most of the night where the sun stands
    /// high at noon, less elsewhere, 0 over the day.</summary>
    /// <param name="place">The unit direction.</param>
    /// <param name="sun">From <see cref="At"/>.</param>
    [HotPath]
    public double Breathes(double3 place, double3 sun)
    {
        var a = place.Z * sun.Z;
        var b = Math.Sqrt(((place.X * place.X) + (place.Y * place.Y)) * ((sun.X * sun.X) + (sun.Y * sun.Y)));
        var left = Rise(0.5 + (0.5 * a / (b + 1e-9)));
        var wave = left * (((place.X * sun.X) + (place.Y * sun.Y) + (sun.X * place.Y) - (sun.Y * place.X)) * Eighth);

        // And one twice a day, which makes the day's half shorter and stronger.
        var most = b * left;
        return Math.Min(2, Strength) * 2 * (wave + (0.25 * ((2 * wave * wave / (most + 1e-9)) - most)));
    }

    /// <summary>What a place swings by under Earth's light, air and day, in kelvin per unit of the light's wave.</summary>
    /// <param name="sea">1 at sea, 0 on land.</param>
    /// <param name="rain">Metres a year.</param>
    public static double SwingOf(double sea, double rain) => (OverSea * sea) + ((WetLand + (DryLand * DetMath.Exp(-rain / DriesBy))) * (1 - sea));

    /// <summary>How many showers there are at this hour against the day's mean: a wave with a mean of 1 over the day.</summary>
    /// <param name="place">The unit direction.</param>
    /// <param name="sun">From <see cref="At"/>.</param>
    /// <param name="sea">1 at sea, 0 on land.</param>
    /// <param name="strength">Times how far it goes to either side.</param>
    [HotPath]
    public static double Showers(double3 place, double3 sun, double sea, double strength)
    {
        // On land they follow the light, 4.5 hours of 24 after noon, at sea they come 18 after it, less.
        var a = place.Z * sun.Z;
        var b = Math.Sqrt(((place.X * place.X) + (place.Y * place.Y)) * ((sun.X * sun.X) + (sun.Y * sun.Y)));
        // The wave with the light's own factor is 0.56 at most, on any body at any place: under 1 with all that a recipe may ask for.
        var land = 1.4 * Rise(0.5 + (0.5 * a / (b + 1e-9))) * (1 - sea);
        var (cos, sin) = ((place.X * sun.X) + (place.Y * sun.Y), (sun.X * place.Y) - (sun.Y * place.X));
        return 1 + (strength * ((land * ((cos * 0.382_683_432_365_089_8) + (sin * 0.923_879_532_511_286_7))) - (0.2 * sea * sin)));
    }

    /// <summary>How much warmer than its day's mean a place is at this hour, in kelvin.</summary>
    /// <param name="place">The unit direction.</param>
    /// <param name="sun">From <see cref="At"/>.</param>
    /// <param name="swing">From <see cref="SwingOf"/>, times <see cref="Strength"/>.</param>
    /// <param name="mean">The place's temperature, in kelvin.</param>
    [HotPath]
    public static double Warms(double3 place, double3 sun, double swing, double mean)
    {
        // The light on level ground is a + b cos h, with the hour h from noon, where it is above 0. Of its wave over the day this much is left.
        var a = place.Z * sun.Z;
        var b = Math.Sqrt(((place.X * place.X) + (place.Y * place.Y)) * ((sun.X * sun.X) + (sun.Y * sun.Y)));
        var left = Rise(0.5 + (0.5 * a / (b + 1e-9)));

        // b cos h and b sin h, and from them the same an eighth of a day later.
        var (cos, sin) = ((place.X * sun.X) + (place.Y * sun.Y), (sun.X * place.Y) - (sun.Y * place.X));
        return Math.Min(swing, MostOfMean * mean) * left * ((cos * Eighth) + (sin * Eighth));
    }

    private static double3 Turned(doubleQuat by, double3 v)
    {
        var axis = new double3(by.X, by.Y, by.Z);
        var across = double3.Cross(axis, v) * 2;
        return v + (across * by.W) + double3.Cross(axis, across);
    }
}
