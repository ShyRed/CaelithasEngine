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
        // Local axes: x along the wall at its middle, y up, z to its right.
        var site = HomeSite.On(ground, start, Ahead, Azimuth, 90 + Turn);
        var (origin, along, up, across) = site;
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
            points[i] = site.Ground(ground, x, z);
            var (left, right) = (site.Ground(ground, x - (0.5 * sin), z - (0.5 * cos)), site.Ground(ground, x + (0.5 * sin), z + (0.5 * cos)));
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
            site, strips.ToImmutable());

        // The far end falls away in uneven steps.
        float Standing(int i)
        {
            var share = Math.Clamp((steps - i) * step / EndFalls, 0, 1);
            return (float)(share + ((i % 2 == 0 ? 0.24 : -0.24) * share * (1 - share)));
        }
    }
}

/// <summary>A <see cref="HomeWall"/> on its ground.</summary>
/// <param name="Pieces">The wall before and behind its gap, in the site's axes.</param>
/// <param name="Site">Its axes: the ground under its middle, x along the wall there.</param>
/// <param name="Strips">The ground under it, for the grass.</param>
public sealed record HomeWallPlace(ImmutableArray<WallRecipe> Pieces, HomeSite Site, ImmutableArray<GrassStrip> Strips);
