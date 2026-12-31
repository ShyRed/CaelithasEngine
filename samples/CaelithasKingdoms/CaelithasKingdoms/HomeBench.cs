using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Wood;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms;

/// <summary>A plank gone grey on two debarked logs, by the tower's fire (docs/design/wood.md).</summary>
/// <param name="Seat">The plank.</param>
/// <param name="SeatAt">Its axes: x along it, y up.</param>
/// <param name="Logs">What it lies on, and each one's axes: x along the log.</param>
[Deterministic]
public sealed record HomeBench(BoardRecipe Seat, HomeSite SeatAt, ImmutableArray<(WoodRecipe Log, HomeSite At)> Logs)
{
    // A third of a metre high, for who sits by a low fire.
    private const double LogThickness = 0.26;
    private const double LogLength = 0.44;
    private const double Apart = 0.42;

    // How far a log has settled into the ground, and the plank onto the log.
    private const double Settled = 0.025;

    /// <summary>The bench along a site's x.</summary>
    /// <param name="ground">The home's exact ground.</param>
    /// <param name="site">The tower's axes.</param>
    /// <param name="at">Its middle, along x and z.</param>
    public static HomeBench On(ISurface ground, in HomeSite site, Vector2 at)
    {
        ArgumentNullException.ThrowIfNull(ground);
        var seed = Seed.From(0xBE_7C);
        var seat = new BoardRecipe(seed) { Length = 1.3, Width = 0.29, Thickness = 0.072, Worn = 0.012, Sag = 0.024, Tint = new Vector3(0.78f, 0.75f, 0.73f), EndTint = new Vector3(0.42f, 0.44f, 0.5f) };

        // It lies as the ground does along it, and level across.
        var (left, right) = (site.Ground(ground, at.X - Apart, at.Y), site.Ground(ground, at.X + Apart, at.Y));
        var along = Unit(right - left);
        var across = Unit(Cross(along, site.Y));
        var up = Cross(across, along);
        var logs = ImmutableArray.CreateBuilder<(WoodRecipe, HomeSite)>(2);
        foreach (var (foot, own) in (ReadOnlySpan<(double3, ulong)>)[(left, 1), (right, 2)])
        {
            var log = new WoodRecipe(seed.Derive("log").At(own)) { Length = LogLength, Thickness = LogThickness, Taper = 0.04, Crook = 0.01 };
            logs.Add((log, new HomeSite(foot + (up * ((LogThickness / 2) - Settled)), across, up, along * -1)));
        }

        // Its underside where the logs carry it, a little above its middle, as it hangs.
        var share = Apart / (seat.Length / 2);
        var hangs = seat.Sag * ((share * share) - (1.0 / 3));
        var high = LogThickness - (1.4 * Settled) + (seat.Thickness / 2) - hangs;
        return new HomeBench(seat, new HomeSite(((left + right) / 2) + (up * high), along, up, across), logs.MoveToImmutable());
    }

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Unit(double3 v) => v * (1 / Math.Sqrt(double3.Dot(v, v)));
}
