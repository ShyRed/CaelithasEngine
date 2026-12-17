using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bark;

/// <summary>One crack: a run of points in <see cref="BarkFracture"/>, the step it opened at and whether its ends are free.</summary>
/// <param name="Start">Its first point's index.</param>
/// <param name="Count">Its points, one per line it crosses.</param>
/// <param name="Birth">The growth step it opened at: earlier cracks have opened wider since.</param>
/// <param name="FreeStart">Whether its first point ends in sound bark (a crack tip), rather than at another crack.</param>
/// <param name="FreeEnd">Whether its last point does.</param>
internal readonly record struct BarkCrack(int Start, int Count, int Birth, bool FreeStart, bool FreeEnd);

/// <summary>
/// Cracks grown through the outer bark as the trunk's girth grows, after Lefebvre and Neyret 2002: the bark is a stack
/// of strips around the trunk, each strained as it stretches; a strip breaks where its stress over its strength is
/// greatest, and the crack runs on into the neighbouring strips while that ratio stays high, along the weak lines.
/// </summary>
/// <remarks>
/// <para>
/// A grid of <see cref="Cells"/> × <see cref="Cells"/> cells over the tile, wrapped both ways: lines (strips) by
/// position along them. A cell's stress grows with its distance to the nearest crack in its strip, capped at twice the
/// critical length, as tension builds from a free edge into a plate attached to the wood below (shear lag). A cell
/// breaks when that stress passes its strength, the critical length times one minus the weakness. Steps lower the
/// threshold from <c>2</c> to <c>1</c>, so the first cracks open at the weakest places, and the plates end between one
/// and two critical lengths wide.
/// </para>
/// <para>
/// A crack runs to the neighbouring line through the cell beside it, or one either side, with the highest ratio, less a
/// cost for turning, while the ratio stays above <see cref="Persistence"/> times the step's threshold. It stops at a
/// blocked cell (another family of cracks), joins a crack it meets, or ends free.
/// </para>
/// <para>
/// The same model runs across the trunk for the cross breaks that cut the ridges into plates, on the transposed grid
/// with the furrows blocked. Lines and positions are stored unwrapped, so a crack's points follow each other; a
/// reader wraps them. Cost grows with the cells times the cracks' total length: well under 0.1 s at 256².
/// </para>
/// </remarks>
[Deterministic]
internal sealed class BarkFracture
{
    /// <summary>The growth steps: the threshold falls from <see cref="FirstThreshold"/> to 1 over them.</summary>
    public const int Steps = 12;

    private const double FirstThreshold = 2;

    private readonly List<BarkCrack> _cracks = [];
    private readonly List<int> _lines = [];
    private readonly List<double> _places = [];

    private BarkFracture(int cells)
    {
        Cells = cells;
    }

    /// <summary>Cells along each side of the grid.</summary>
    public int Cells { get; }

    /// <summary>The cracks, in the order they opened.</summary>
    public IReadOnlyList<BarkCrack> Cracks => _cracks;

    /// <summary>Each point's line, unwrapped: a crack's points step one line at a time.</summary>
    public IReadOnlyList<int> Lines => _lines;

    /// <summary>Each point's position along its line, in cells from the cell's start, unwrapped and smoothed.</summary>
    public IReadOnlyList<double> Places => _places;

    /// <summary>Per cell, line by line, the distance in cells to the nearest crack in its line, capped at twice the critical length.</summary>
    public float[] Distance { get; private set; } = [];

    /// <summary>The share of the threshold a crack needs to keep running, from an interlace of 0 to 1.</summary>
    public static double Persistence(double interlace) => 0.95 - (0.2 * interlace);

    /// <summary>Grows the cracks.</summary>
    /// <param name="cells">Cells along each side.</param>
    /// <param name="strength">Per cell, line by line, the bark's strength, 0 (no strength) to 1.</param>
    /// <param name="critical">The critical length, in cells: plates end one to two of it wide.</param>
    /// <param name="interlace">How freely cracks wander sideways and run on, 0 to 1.</param>
    /// <param name="blocked">Per cell, whether no crack may open or run there; empty for none.</param>
    /// <param name="seed">Jitters each crack's turns.</param>
    /// <param name="context">Checked for cancellation once a crack.</param>
    public static BarkFracture Grow(int cells, ReadOnlySpan<float> strength, double critical, double interlace, ReadOnlySpan<bool> blocked, Seed seed, in GenContext context)
    {
        var fracture = new BarkFracture(cells);
        var m = cells;
        var cap = 2 * critical;
        var distance = new float[m * m];
        Array.Fill(distance, (float)cap);
        var lineBest = new double[m];
        var lineArg = new int[m];
        var stamp = new int[m];
        var own = new double[m];
        for (var line = 0; line < m; line++)
        {
            Best(line, m, distance, strength, critical, blocked, lineBest, lineArg);
        }

        var persistence = Persistence(interlace);
        var turn = 0.01 + (0.12 * (1 - interlace));
        var up = new List<(int Line, double Place)>();
        var down = new List<(int Line, double Place)>();
        var reach = (int)Math.Ceiling(cap);

        // Each crack zeroes the distance at the cell it opened at, so no cell opens twice: at most m² cracks.
        for (var step = 0; step < Steps; step++)
        {
            var threshold = FirstThreshold + ((1 - FirstThreshold) * step / (Steps - 1));
            while (fracture._cracks.Count < m * m)
            {
                context.ThrowIfCancelled();
                var y0 = 0;
                for (var line = 1; line < m; line++)
                {
                    if (lineBest[line] > lineBest[y0])
                    {
                        y0 = line;
                    }
                }

                if (lineBest[y0] < threshold)
                {
                    break;
                }

                var x0 = lineArg[y0];
                var crack = fracture._cracks.Count;
                stamp[y0] = crack + 1;
                own[y0] = x0;
                var jitter = seed.At((ulong)crack);
                var walk = new Walker(m, distance, strength, critical, blocked, stamp, own, crack + 1, threshold * persistence, turn, interlace);
                var freeStart = walk.Run(-1, y0, x0, jitter.At(0), up);
                var freeEnd = walk.Run(1, y0, x0, jitter.At(1), down);

                var start = fracture._lines.Count;
                for (var i = up.Count - 1; i >= 0; i--)
                {
                    fracture.Add(up[i]);
                }

                fracture.Add((y0, x0));
                foreach (var point in down)
                {
                    fracture.Add(point);
                }

                var count = fracture._lines.Count - start;
                fracture._cracks.Add(new BarkCrack(start, count, step, freeStart, freeEnd));

                // The strips the crack crosses relax around the cells it walked, its own cell to 0.
                for (var i = start; i < start + count; i++)
                {
                    var line = BarkField.Wrap(fracture._lines[i], m);
                    var at = (int)Math.Floor(fracture._places[i] + 0.5);
                    for (var j = -reach; j <= reach; j++)
                    {
                        ref var d = ref distance[(line * m) + BarkField.Wrap(at + j, m)];
                        d = Math.Min(d, Math.Abs(j));
                    }

                    Best(line, m, distance, strength, critical, blocked, lineBest, lineArg);
                }

                Smooth(fracture._places, start, count, freeStart, freeEnd);
            }
        }

        fracture.Distance = distance;
        return fracture;
    }

    private void Add((int Line, double Place) point)
    {
        _lines.Add(point.Line);
        _places.Add(point.Place);
    }

    // Runs one crack from its first cell, one line at a time, in either direction.
    private readonly ref struct Walker(
        int m, float[] distance, ReadOnlySpan<float> strength, double critical, ReadOnlySpan<bool> blocked, int[] stamp, double[] own, int mark,
        double stop, double turn, double interlace)
    {
        private readonly ReadOnlySpan<float> _strength = strength;
        private readonly ReadOnlySpan<bool> _blocked = blocked;

        // Walks from (y0, x0) in direction dy; returns whether it ended free. A crack that meets another joins it; one
        // that comes round to its own lines (it ran the tile's height, or its two ends meet) closes on itself, its last
        // points eased onto its own place there, so it continues without a step.
        public bool Run(int dy, int y0, int x0, Seed jitter, List<(int Line, double Place)> points)
        {
            points.Clear();
            var y = y0;
            var x = x0;
            for (var n = 1; n <= m; n++)
            {
                y += dy;
                var wy = BarkField.Wrap(y, m);
                if (stamp[wy] == mark)
                {
                    // The same place one or more tiles across, nearest to where the walk is.
                    var target = own[wy] + (m * Math.Floor(((x - own[wy]) / m) + 0.5));
                    var ease = Math.Min(points.Count, Math.Max(8, (int)(4 * Math.Abs(target - x))));
                    for (var i = 0; i < ease; i++)
                    {
                        var k = points.Count - ease + i;
                        points[k] = (points[k].Line, points[k].Place + ((target - x) * (i + 1) / (ease + 1)));
                    }

                    points.Add((y, target));
                    return false;
                }

                var best = double.NegativeInfinity;
                var dx = 0;
                var noise = jitter.At((ulong)n);
                for (var k = -1; k <= 1; k++)
                {
                    var cell = (wy * m) + BarkField.Wrap(x + k, m);
                    if (_blocked.Length > 0 && _blocked[cell])
                    {
                        continue;
                    }

                    var score = Ratio(distance[cell], _strength[cell], critical) - (turn * Math.Abs(k));
                    score += 0.06 * interlace * (noise.At((ulong)(k + 1)).ToUnitDouble() - 0.5);
                    if (score > best)
                    {
                        best = score;
                        dx = k;
                    }
                }

                if (double.IsNegativeInfinity(best))
                {
                    return false;
                }

                var next = (wy * m) + BarkField.Wrap(x + dx, m);
                if (distance[next] < 1)
                {
                    // Meets another crack: joins it.
                    x += dx;
                    points.Add((y, x));
                    stamp[wy] = mark;
                    own[wy] = x;
                    return false;
                }

                if (Ratio(distance[next], _strength[next], critical) < stop)
                {
                    return true;
                }

                x += dx;
                points.Add((y, x));
                stamp[wy] = mark;
                own[wy] = x;
            }

            return false;
        }
    }

    private static double Ratio(float distance, float strength, double critical) => distance / (critical * Math.Max(strength, 0.05));

    private static void Best(int line, int m, float[] distance, ReadOnlySpan<float> strength, double critical, ReadOnlySpan<bool> blocked, double[] lineBest, int[] lineArg)
    {
        var best = double.NegativeInfinity;
        var arg = 0;
        for (var x = 0; x < m; x++)
        {
            var cell = (line * m) + x;
            if (blocked.Length > 0 && blocked[cell])
            {
                continue;
            }

            var ratio = Ratio(distance[cell], strength[cell], critical);
            if (ratio > best)
            {
                best = ratio;
                arg = x;
            }
        }

        lineBest[line] = best;
        lineArg[line] = arg;
    }

    // Two passes of a [1 2 1] filter along the crack, keeping ends that join another crack where they joined.
    private static void Smooth(List<double> places, int start, int count, bool freeStart, bool freeEnd)
    {
        if (count < 3)
        {
            return;
        }

        Span<double> copy = count <= 1024 ? stackalloc double[count] : new double[count];
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < count; i++)
            {
                copy[i] = places[start + i];
            }

            for (var i = 0; i < count; i++)
            {
                var keep = (i == 0 && !freeStart) || (i == count - 1 && !freeEnd);
                if (keep)
                {
                    continue;
                }

                var before = copy[Math.Max(i - 1, 0)];
                var after = copy[Math.Min(i + 1, count - 1)];
                places[start + i] = (before + (2 * copy[i]) + after) / 4;
            }
        }
    }
}
