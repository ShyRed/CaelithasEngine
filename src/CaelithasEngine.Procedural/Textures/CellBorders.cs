using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>Plates that fill a tile, one around each of some scattered middles, and how far a point is from the nearest border between two.</summary>
/// <remarks>A border lies half way between two middles. This is its true distance, unlike F2 − F1 (<see cref="WorleyKind.Edge"/>), which stays small all over a plate
/// whose middle lies close beside another's: lines of one width need this one.</remarks>
[Deterministic]
internal sealed class CellBorders
{
    private readonly double2[] _middles;
    private readonly int _cells;

    /// <param name="seed">Picks where in its lattice cell each middle lies.</param>
    /// <param name="cells">Lattice cells along each side of the tile, over whose edges the plates go on.</param>
    public CellBorders(Seed seed, int cells)
    {
        (_cells, _middles) = (cells, new double2[cells * cells]);
        for (var k = 0; k < _middles.Length; k++)
        {
            _middles[k] = new double2(seed.At((ulong)k).At(0).ToUnitDouble(), seed.At((ulong)k).At(1).ToUnitDouble());
        }
    }

    /// <summary>How far a point is from the nearest border, in lattice cells.</summary>
    /// <param name="x">Across the tile, in lattice cells.</param>
    /// <param name="y">Down the tile.</param>
    public double DistanceAt(double x, double y)
    {
        var (column, row) = ((int)Math.Floor(x), (int)Math.Floor(y));
        var (own, least) = (default(double2), double.MaxValue);
        for (var k = 0; k < 9; k++)
        {
            var to = To((k % 3) - 1, (k / 3) - 1);
            var distance = (to.X * to.X) + (to.Y * to.Y);
            (own, least) = distance < least ? (to, distance) : (own, least);
        }

        var border = double.MaxValue;
        for (var k = 0; k < 25; k++)
        {
            var to = To((k % 5) - 2, (k / 5) - 2);
            var (apartX, apartY) = (to.X - own.X, to.Y - own.Y);
            var apart = Math.Sqrt((apartX * apartX) + (apartY * apartY));
            if (apart > 1e-9)
            {
                border = Math.Min(border, (((own.X + to.X) * apartX) + ((own.Y + to.Y) * apartY)) / (2 * apart));
            }
        }

        return border;

        double2 To(int across, int up)
        {
            var middle = _middles[((((row + up) % _cells) + _cells) % _cells * _cells) + ((((column + across) % _cells) + _cells) % _cells)];
            return new double2(column + across + middle.X - x, row + up + middle.Y - y);
        }
    }
}
