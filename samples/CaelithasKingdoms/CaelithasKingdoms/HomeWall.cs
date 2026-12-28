using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Structures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms;

/// <summary>
/// The old field wall in the home's meadow: where it runs, seen from the morning's start, its gap and its fallen end
/// (docs/design/structures.md). A place like this is found by a search on gentle ground clear of rocks and shrubs, then
/// pinned; <c>HomeWallTests</c> holds it to those rules on the exact ground and the full Scatter.
/// </summary>
/// <param name="Seed">Picks its stones.</param>
/// <param name="Ahead">Metres from the start to its middle.</param>
/// <param name="Azimuth">Where the middle lies from there, in degrees clockwise from north.</param>
/// <param name="Turn">Its direction there, in degrees clockwise from square to the line of sight.</param>
/// <param name="Bend">How much it bends to the left, in degrees over its whole length.</param>
/// <param name="Length">Its length in metres.</param>
[Deterministic]
public readonly record struct HomeWall(Seed Seed, double Ahead, double Azimuth, double Turn, double Bend, double Length)
{
    /// <summary>The steepest ground it stands on, along and across, as metres per metre.</summary>
    public const double Steepest = 0.27;

    /// <summary>How far its middle keeps from trees, shrubs and rocks, in metres past their own size.</summary>
    public const double Clear = 1.0;

    // A gap to walk through, with a built end on each side, and the far end, which falls away over some metres.
    private const double GapAt = 0.36;
    private const int GapSteps = 2;
    private const double EndFalls = 5;

    /// <summary>The sample's wall.</summary>
    public static HomeWall Sample { get; } = new(Seed.From(11), Ahead: 18, Azimuth: 61, Turn: -38, Bend: -16, Length: 72);

    /// <summary>The wall on its ground.</summary>
    /// <param name="ground">The home's exact ground.</param>
    /// <param name="start">The start's direction from the body's centre.</param>
    /// <returns>Its two pieces, their axes and what the grass does beside them.</returns>
    public HomeWallPlace On(ISurface ground, double3 start)
    {
        ArgumentNullException.ThrowIfNull(ground);
        var east = Unit(new double3(-start.Y, start.X, 0));
        var (sight, _) = Turned(start, Cross(start, east), Azimuth);
        var up = Unit(start + (sight * (Ahead / ground.Radius)));
        var away = Unit(sight - (up * double3.Dot(sight, up)));
        var (along, across) = Turned(up, away, 90 + Turn);
        var origin = up * (ground.Radius + ground.Sample(up).Height);

        // Local axes: x along the wall at its middle, y up, z to its right.
        var steps = (int)Math.Ceiling(Length);
        var step = Length / steps;
        var line = ImmutableArray.CreateBuilder<WallPoint>(steps + 1);
        var points = new double3[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var s = (i * step) - (Length * 0.5);
            var bend = Bend * Math.PI / 180 / Length;
            var (sin, cos) = (DetMath.Sin(s * bend), DetMath.Cos(s * bend));
            var (x, z) = Bend == 0 ? (s, 0) : (sin / bend, -(1 - cos) / bend);
            points[i] = Ground(x, z);
            var (left, right) = (Ground(x - (0.5 * sin), z - (0.5 * cos)), Ground(x + (0.5 * sin), z + (0.5 * cos)));
            var p = points[i] - origin;
            line.Add(new WallPoint(
                new Vector3((float)double3.Dot(p, along), (float)double3.Dot(p, up), (float)double3.Dot(p, across)),
                (float)double3.Dot(left - right, up), Standing(i)));
        }

        var gap = (int)(GapAt * steps);
        var strips = ImmutableArray.CreateBuilder<GrassStrip>(steps);
        for (var i = 0; i < steps; i++)
        {
            if (i < gap || i >= gap + GapSteps)
            {
                // What fell keeps the grass away on both sides.
                var rubble = 4 * Standing(i) * (1 - Standing(i));
                strips.Add(new GrassStrip(points[i], points[i + 1], 0.08f + (0.7f * rubble), 0.35f + (0.3f * rubble)) { Verge = 0.7f, VergeHeight = 1.25f, Start = (float)(i * step) });
            }
        }

        var whole = line.MoveToImmutable();
        return new HomeWallPlace(
            [new WallRecipe(Seed, whole[..(gap + 1)]), new WallRecipe(Seed.At(1), whole[(gap + GapSteps)..])],
            origin, along, up, across, strips.ToImmutable());

        // The far end falls away in uneven steps.
        float Standing(int i)
        {
            var share = Math.Clamp((steps - i) * step / EndFalls, 0, 1);
            return (float)(share + ((i % 2 == 0 ? 0.24 : -0.24) * share * (1 - share)));
        }

        double3 Ground(double x, double z)
        {
            var direction = Unit(origin + (along * x) + (across * z));
            return direction * (ground.Radius + ground.Sample(direction).Height);
        }
    }

    // A heading turned clockwise seen from above, and the one square to it on its right.
    private static (double3 Way, double3 Right) Turned(double3 up, double3 heading, double degrees)
    {
        var right = Cross(heading, up);
        var (sin, cos) = (DetMath.Sin(degrees * Math.PI / 180), DetMath.Cos(degrees * Math.PI / 180));
        return ((heading * cos) + (right * sin), (right * cos) - (heading * sin));
    }

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Unit(double3 v) => v * (1 / Math.Sqrt(double3.Dot(v, v)));
}

/// <summary>A <see cref="HomeWall"/> on its ground.</summary>
/// <param name="Pieces">The wall before and behind its gap, in local axes from <paramref name="Origin"/>.</param>
/// <param name="Origin">The ground under its middle, in metres from the body's centre.</param>
/// <param name="X">The local x axis: along the wall at its middle.</param>
/// <param name="Y">The local y axis: up.</param>
/// <param name="Z">The local z axis: to the wall's right.</param>
/// <param name="Strips">The ground under it, for the grass.</param>
public sealed record HomeWallPlace(ImmutableArray<WallRecipe> Pieces, double3 Origin, double3 X, double3 Y, double3 Z, ImmutableArray<GrassStrip> Strips);
