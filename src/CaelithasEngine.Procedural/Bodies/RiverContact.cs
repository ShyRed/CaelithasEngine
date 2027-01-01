using System.Numerics;
using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A reach laid out as far as needed to find where a side river first touches it, bends and all.</summary>
/// <remarks>
/// Rivers run side by side for a while before they meet, so their bends often touch earlier than their courses. In nature that is the
/// confluence. Courses without bends turn away all that is far apart; only where they come near are bends worked out, once for all
/// that ask.
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class RiverContact
{
    // Steps in a block: what is laid out and compared at once. They have eight places, both ends counted.
    private const int Block = 7;
    private const int Lanes = 8;

    // How much farther apart than before the bending of space two places may lie on the ground, and the other way round.
    private const double Stretch = 2;

    // Metres a step is cut into where water is near, short against the narrowest river, and how many at most.
    private const double Smallest = 2;
    private const int MostParts = 64;

    // How often the last step before the contact is cut into eight: to millimetres.
    private const int Cuts = 4;

    private readonly RiverReach _reach;
    private readonly double _radius;
    private readonly int _blocks;
    private readonly double _most;

    // Of each block's course without bends: its middle and half its length, against the first place, all in radii.
    private readonly double3 _origin;
    private readonly float[] _x;
    private readonly float[] _y;
    private readonly float[] _z;
    private readonly float[] _reaches;

    // The same around every eight blocks.
    private readonly (double3 Middle, double Reach)[] _groups;

    // Of each block that was asked for its places, and what a distance needs of its steps in metres from the first one: where each begins,
    // how it goes on, one over its square, and half the water's width.
    private readonly double3[]?[] _places;
    private readonly Vector256<float>[]?[] _steps;

    // What was found of its banks last. One thread at a time has it.
    private RiverBanks.Knots _banks;

    /// <param name="reach">The reach.</param>
    /// <param name="radius">The body's, in metres.</param>
    public RiverContact(in RiverReach reach, double radius)
    {
        (_reach, _radius) = (reach, radius);
        _blocks = (reach.Steps + Block - 1) / Block;
        (_places, _steps) = (new double3[]?[_blocks], new Vector256<float>[]?[_blocks]);
        var padded = (_blocks + Lanes - 1) & -Lanes;
        (_x, _y, _z, _reaches) = (new float[padded], new float[padded], new float[padded], new float[padded]);
        _origin = reach.WithoutBends(0);
        var from = _origin;
        for (var block = 0; block < padded; block++)
        {
            if (block >= _blocks)
            {
                _reaches[block] = float.NegativeInfinity;
                continue;
            }

            var to = reach.WithoutBends((block + 1.0) / _blocks);
            var middle = ((from + to) * 0.5) - _origin;
            (_x[block], _y[block], _z[block], _reaches[block]) = ((float)middle.X, (float)middle.Y, (float)middle.Z, (float)((to - from).Length() * 0.55));
            from = to;
        }

        _groups = new (double3, double)[padded / Lanes];
        for (var group = 0; group < _groups.Length; group++)
        {
            var (first, last) = (group * Lanes, Math.Min(_blocks, (group + 1) * Lanes) - 1);
            var middle = (new double3(_x[first], _y[first], _z[first]) + new double3(_x[last], _y[last], _z[last])) * 0.5;
            var most = 0.0;
            for (var block = first; block <= last; block++)
            {
                most = Math.Max(most, (new double3(_x[block], _y[block], _z[block]) - middle).Length() + _reaches[block]);
            }

            _groups[group] = (middle + _origin, most);
        }

        // Banks lead its middle aside before space is bent.
        _most = (reach.Swings + reach.LedAside + (Stretch * (reach.Strays - reach.LedAside)) + (Stretch * RiverShape.WidthOf(reach.Most) / 2)) / radius;
    }

    private int All => _blocks * Block;

    /// <summary>The first place along a side river whose middle lies in another's water.</summary>
    /// <param name="branch">The side river's last reach.</param>
    /// <param name="others">What it may touch.</param>
    /// <param name="end">Where along the branch.</param>
    /// <param name="level">How high the other's water stands there.</param>
    /// <returns>False if it touches none.</returns>
    public static bool TryFind(RiverContact branch, List<RiverContact> others, out double end, out double level)
    {
        var near = new List<(RiverContact Course, int Block)>();
        var groups = new List<(RiverContact Course, int Group)>();
        for (var group = 0; group < branch._groups.Length; group++)
        {
            // Most of two courses lies far apart.
            groups.Clear();
            foreach (var other in others)
            {
                for (var there = 0; there < other._groups.Length; there++)
                {
                    var (own, its) = (branch._groups[group], other._groups[there]);
                    if ((own.Middle - its.Middle).Length() < own.Reach + its.Reach + branch._most + other._most)
                    {
                        groups.Add((other, there));
                    }
                }
            }

            for (var block = group * Lanes; groups.Count > 0 && block < Math.Min(branch._blocks, (group + 1) * Lanes); block++)
            {
                near.Clear();
                foreach (var (other, there) in groups)
                {
                    branch.TakeNear(block, other, there, near);
                }

                if (near.Count > 0 && branch.TryFindIn(block, near, out end, out level))
                {
                    return true;
                }
            }
        }

        (end, level) = (1, 0);
        return false;
    }

    private bool TryFindIn(int block, List<(RiverContact Course, int Block)> near, out double end, out double level)
    {
        var own = PlacesOf(block);
        var last = BeyondAll(own[0], near, out _);
        for (var step = 0; step < Block; step++)
        {
            // A step may lead over a whole brook, so where water is nearer than its length it is taken in smaller ones.
            var length = (own[step + 1] - own[step]).Length() * _radius;
            var next = BeyondAll(own[step + 1], near, out level);
            var least = Math.Min(last, next);
            last = next;
            if (least > length)
            {
                continue;
            }

            var (dry, wet) = ((((double)block * Block) + step) / All, (((double)block * Block) + step + 1) / All);
            if (FirstIn(dry, wet, Math.Min((int)Math.Ceiling(length / Smallest), MostParts)) is not ({ } from, var to, var there))
            {
                continue;
            }

            (dry, wet, level) = (from, to, there);
            for (var cut = 0; cut < Cuts; cut++)
            {
                if (FirstIn(dry, wet, Lanes) is ({ } closer, var end2, var level2))
                {
                    (dry, wet, level) = (closer, end2, level2);
                }
            }

            end = wet;
            return true;
        }

        (end, level) = (1, 0);
        return false;

        // Of even parts of a stretch the first whose end lies in the water. A river that begins in the other's water ends at once.
        (double? Dry, double Wet, double Level) FirstIn(double from, double to, int parts)
        {
            Span<double> where = stackalloc double[parts];
            Span<double3> there = stackalloc double3[parts];
            for (var part = 0; part < parts; part++)
            {
                where[part] = part == parts - 1 ? to : from + ((to - from) * (part + 1) / parts);
            }

            _reach.Lay(where, there, ref _banks);
            for (var part = 0; part < parts; part++)
            {
                if (BeyondAll(there[part], near, out var stands) <= 0)
                {
                    return (part == 0 ? from : where[part - 1], where[part], stands);
                }
            }

            return (null, 0, 0);
        }
    }

    // How many metres a place lies beyond the nearest water's edge, and how high that stands.
    private static double BeyondAll(double3 place, List<(RiverContact Course, int Block)> near, out double level)
    {
        var (nearest, course, at) = (float.PositiveInfinity, default(RiverContact), 0.0);
        foreach (var (other, block) in near)
        {
            var beyond = other.Beyond(place, block, nearest, out var t);
            if (beyond < nearest)
            {
                (nearest, course, at) = (beyond, other, t);
            }
        }

        level = course?._reach.LevelAt(at) ?? 0;
        return nearest;
    }

    private void TakeNear(int block, RiverContact other, int group, List<(RiverContact Course, int Block)> near)
    {
        var (x, y, z) = (
            Vector256.Create((float)(_origin.X - other._origin.X + _x[block])),
            Vector256.Create((float)(_origin.Y - other._origin.Y + _y[block])),
            Vector256.Create((float)(_origin.Z - other._origin.Z + _z[block])));
        var most = Vector256.Create((float)(_most + other._most) + _reaches[block]);
        var from = group * Lanes;
        var (dx, dy, dz) = (x - Vector256.Create(other._x, from), y - Vector256.Create(other._y, from), z - Vector256.Create(other._z, from));
        var isNear = Vector256.LessThan(Vector256.Sqrt((dx * dx) + (dy * dy) + (dz * dz)), most + Vector256.Create(other._reaches, from));
        for (var bits = isNear.ExtractMostSignificantBits(); bits != 0; bits &= bits - 1)
        {
            near.Add((other, from + BitOperations.TrailingZeroCount(bits)));
        }
    }

    private double3[] PlacesOf(int block)
    {
        if (_places[block] is { } known)
        {
            return known;
        }

        Span<double> at = stackalloc double[Block + 1];
        for (var step = 0; step <= Block; step++)
        {
            at[step] = (((double)block * Block) + step) / All;
        }

        var places = new double3[Block + 1];
        _reach.Lay(at, places, ref _banks);
        return _places[block] = places;
    }

    // Over a block's steps: negative in the water, infinite past the river's end, and where it is no less than what is known already.
    private float Beyond(double3 place, int block, float known, out double t)
    {
        var places = PlacesOf(block);
        var steps = _steps[block] ??= StepsOf(block, places);
        var own = (place - places[0]) * _radius;
        var (x, y, z) = (Vector256.Create((float)own.X) - steps[0], Vector256.Create((float)own.Y) - steps[1], Vector256.Create((float)own.Z) - steps[2]);
        var along = Vector256.Min(Vector256<float>.One, Vector256.Max(Vector256<float>.Zero, ((x * steps[3]) + (y * steps[4]) + (z * steps[5])) * steps[6]));
        (x, y, z) = (x - (steps[3] * along), y - (steps[4] * along), z - (steps[5] * along));
        var beyond = Vector256.Sqrt((x * x) + (y * y) + (z * z)) - steps[7];
        if (!Vector256.LessThanAny(beyond, Vector256.Create(known)))
        {
            t = 0;
            return float.PositiveInfinity;
        }

        var (nearest, at) = (float.PositiveInfinity, 0);
        for (var step = 0; step < Block; step++)
        {
            if (beyond[step] < nearest && (((double)block * Block) + step + along[step]) / All <= _reach.End)
            {
                (nearest, at) = (beyond[step], step);
            }
        }

        t = (((double)block * Block) + at + along[at]) / All;
        return nearest;
    }

    private Vector256<float>[] StepsOf(int block, double3[] places)
    {
        // The lane without a step is always far away.
        Span<float> rows = stackalloc float[8 * Lanes];
        rows.Clear();
        rows[^1] = float.NegativeInfinity;
        Span<double> middles = stackalloc double[Block], swells = stackalloc double[Block];
        for (var step = 0; step < Block; step++)
        {
            middles[step] = (((double)block * Block) + step + 0.5) / All;
        }

        _reach.Swell(middles, swells, ref _banks);
        for (var step = 0; step < Block; step++)
        {
            var (from, way) = ((places[step] - places[0]) * _radius, (places[step + 1] - places[step]) * _radius);
            var square = double3.Dot(way, way);
            (rows[step], rows[Lanes + step], rows[(2 * Lanes) + step]) = ((float)from.X, (float)from.Y, (float)from.Z);
            (rows[(3 * Lanes) + step], rows[(4 * Lanes) + step], rows[(5 * Lanes) + step]) = ((float)way.X, (float)way.Y, (float)way.Z);
            rows[(6 * Lanes) + step] = square > 0 ? (float)(1 / square) : 0;
            rows[(7 * Lanes) + step] = (float)(RiverShape.WidthOf(_reach.DischargeAt(middles[step])) / 2 * swells[step]);
        }

        var steps = new Vector256<float>[8];
        for (var row = 0; row < steps.Length; row++)
        {
            steps[row] = Vector256.Create<float>(rows.Slice(row * Lanes, Lanes));
        }

        return steps;
    }
}
