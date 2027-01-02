using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Textures;

internal sealed partial class TextureGraphRunner
{
    // A piece of a crack, in tile widths: from where to where, past the tile's edge too, half as wide as so much at either end, and how strong.
    private readonly record struct CrackPiece(double X0, double Y0, double X1, double Y1, double Wide0, double Wide1, double Strength, int Crack);

    // A crack still to grow: from where, which way, how far, how wide and how strong, and how often it may branch on.
    private readonly record struct CrackStart(double X, double Y, double Way, double Length, double Width, double Strength, int Left, int Parent, Seed Draws);

    // Cells each way in which pieces are looked up, and the longest piece: shorter than a cell, so that only the nine around a place matter.
    private const int CrackCells = 48;
    private const double LongestPiece = 0.016;
    private const int MostCracks = 20_000;

    // After so many pieces drawn more urgent work may come first.
    private const int PiecesAtOnce = 64;

    // Cracks one after another until they lie as close as asked for.
    private void Fractures(in GraphNode node, Span<float> output, in GenContext context)
    {
        output.Clear();
        var pieces = Crack(node, _seed.At((ulong)node.P0), context);
        for (var k = 0; k < pieces.Count; k++)
        {
            if (k % PiecesAtOnce == 0)
            {
                context.PausePoint();
            }

            Draw(pieces[k], output);
        }
    }

    private static List<CrackPiece> Crack(in GraphNode node, Seed seed, in GenContext context)
    {
        var (spacing, length, width, wander, branches, crossing, faint) = (node.P1, node.P2, node.P3, node.P4, node.P5, node.I0 / 255.0, node.I1 / 255.0);

        // A straight line meets lines of every direction after so much on average, where they are so long together on each piece of ground.
        var wanted = Math.PI / (2 * spacing);
        var (pieces, cells, starts, path) = (new List<CrackPiece>(), new List<int>[CrackCells * CrackCells], new Stack<CrackStart>(), new List<(double X, double Y)>());
        var (laid, cracks) = (0.0, 0);
        for (var k = 0; k < MostCracks && laid < wanted; k++)
        {
            var draw = seed.At((ulong)k);

            // Most are faint, where they may be.
            var strength = 1 - (faint * Math.Sqrt(draw.At(0).ToUnitDouble()));
            starts.Push(new CrackStart(
                draw.At(1).ToUnitDouble(), draw.At(2).ToUnitDouble(), 2 * Math.PI * draw.At(3).ToUnitDouble(), length * (0.5 + draw.At(4).ToUnitDouble()), width * (0.4 + (0.6 * strength)), strength, 2, -1, draw.At(5)));
            while (starts.Count > 0 && cracks < MostCracks)
            {
                context.PausePoint();
                laid += Grow(starts.Pop(), cracks++);
            }
        }

        return pieces;

        double Grow(CrackStart start, int crack)
        {
            var step = Math.Min(LongestPiece, start.Length / 8);
            var steps = Math.Max(2, (int)Math.Round(start.Length / step));
            var (x, y, way, bend, isStopped) = (start.X, start.Y, start.Way, 0.0, false);
            path.Clear();
            path.Add((x, y));
            for (var k = 0; k < steps && !isStopped; k++)
            {
                var draw = start.Draws.At((ulong)k);
                bend = (0.75 * bend) + (0.66 * Signed(draw.At(0)));
                way += wander * bend * 6 * Math.Sqrt(step);
                var (nextX, nextY) = (x + (step * DetMath.Cos(way)), y + (step * DetMath.Sin(way)));
                if ((k > 0 || start.Parent < 0) && crossing < 1 && Meets(x, y, nextX, nextY, crack, start.Parent) is < 1 and var part && !(draw.At(1).ToUnitDouble() < crossing))
                {
                    // It ends there, and not in a point.
                    (nextX, nextY, isStopped) = (x + ((nextX - x) * part), y + ((nextY - y) * part), true);
                }

                (x, y) = (nextX, nextY);
                path.Add((x, y));
                if (start.Left > 0 && !isStopped && draw.At(2).ToUnitDouble() < branches / steps)
                {
                    var turn = (0.35 + (0.7 * draw.At(3).ToUnitDouble())) * (draw.At(4).ToUnitDouble() < 0.5 ? -1 : 1);
                    starts.Push(new CrackStart(x, y, way + turn, start.Length * (0.2 + (0.4 * draw.At(5).ToUnitDouble())), 0.7 * start.Width, 0.8 * start.Strength, start.Left - 1, crack, draw.At(6)));
                }
            }

            for (var k = 1; k < path.Count; k++)
            {
                var ((x0, y0), (x1, y1)) = (path[k - 1], path[k]);
                var (from, to) = (WideAt(k - 1), WideAt(k));
                var (column, row) = (CellAt(0.5 * (x0 + x1)), CellAt(0.5 * (y0 + y1)));
                (cells[(row * CrackCells) + column] ??= []).Add(pieces.Count);
                pieces.Add(new CrackPiece(x0, y0, x1, y1, from, to, start.Strength, crack));
            }

            return step * (path.Count - 1);

            // Out of a crack it branches from, and up to one it ends at, it is wide.
            double WideAt(int k)
            {
                var t = k / (double)(path.Count - 1);
                return 0.5 * start.Width * Math.Min(start.Parent >= 0 ? 1 : Math.Min(1, 4 * t), isStopped ? 1 : Math.Min(1, 3 * (1 - t)));
            }
        }

        // After what part of a way another crack lies across it; 1 for none.
        double Meets(double x0, double y0, double x1, double y1, int crack, int parent)
        {
            var first = 1.0;
            var (column, row) = (CellAt(0.5 * (x0 + x1)), CellAt(0.5 * (y0 + y1)));
            for (var near = 0; near < 9; near++)
            {
                var (i, j) = ((column + (near % 3) - 1 + CrackCells) % CrackCells, (row + (near / 3) - 1 + CrackCells) % CrackCells);
                foreach (var at in cells[(j * CrackCells) + i] ?? [])
                {
                    var other = pieces[at];
                    if (other.Crack == crack || other.Crack == parent)
                    {
                        continue;
                    }

                    // As if the other lay on the copy of the tile that this one has come to.
                    var (ox, oy) = (x0 + Wrap(other.X0 - x0), y0 + Wrap(other.Y0 - y0));
                    var (ax, ay, bx, by) = (x1 - x0, y1 - y0, other.X1 - other.X0, other.Y1 - other.Y0);
                    var across = (ax * by) - (ay * bx);
                    if (Math.Abs(across) < 1e-12)
                    {
                        continue;
                    }

                    var (t, u) = ((((ox - x0) * by) - ((oy - y0) * bx)) / across, (((ox - x0) * ay) - ((oy - y0) * ax)) / across);
                    first = t >= 0 && t < first && u is >= 0 and <= 1 ? t : first;
                }
            }

            return first;
        }

        static int CellAt(double at) => Math.Clamp((int)((at - Math.Floor(at)) * CrackCells), 0, CrackCells - 1);
    }

    // A line as wide as its two ends say, highest in the middle. One narrower than a texel and a half is as wide as that and fainter.
    private void Draw(in CrackPiece piece, Span<float> output)
    {
        var least = 0.75 / _size;
        var reach = Math.Max(Math.Max(piece.Wide0, piece.Wide1), least);
        var (dx, dy) = (piece.X1 - piece.X0, piece.Y1 - piece.Y0);
        var along = Math.Max((dx * dx) + (dy * dy), 1e-18);
        var (left, right) = ((int)Math.Floor(((Math.Min(piece.X0, piece.X1) - reach) * _size) - 0.5), (int)Math.Ceiling(((Math.Max(piece.X0, piece.X1) + reach) * _size) - 0.5));
        var (top, bottom) = ((int)Math.Floor(((Math.Min(piece.Y0, piece.Y1) - reach) * _size) - 0.5), (int)Math.Ceiling(((Math.Max(piece.Y0, piece.Y1) + reach) * _size) - 0.5));
        for (var y = top; y <= bottom; y++)
        {
            var row = WrapIndex(y - _originY) * _size;
            for (var x = left; x <= right; x++)
            {
                var (px, py) = (((x + 0.5) / _size) - piece.X0, ((y + 0.5) / _size) - piece.Y0);
                var t = Clamp01(((px * dx) + (py * dy)) / along);
                var wide = piece.Wide0 + ((piece.Wide1 - piece.Wide0) * t);
                var (ax, ay) = (px - (dx * t), py - (dy * t));
                var away = Math.Sqrt((ax * ax) + (ay * ay));
                var drawn = Math.Max(wide, least);
                var value = (float)(piece.Strength * (wide / drawn) * Clamp01(1 - (away / drawn)));
                ref var there = ref output[row + WrapIndex(x - _originX)];
                there = Math.Max(there, value);
            }
        }
    }
}
