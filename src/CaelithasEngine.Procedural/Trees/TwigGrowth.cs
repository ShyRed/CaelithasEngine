using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Leaves;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>Three doubles with plain arithmetic in a fixed order: no SIMD and no fused multiply-add, so a bake is the same on every OS.</summary>
internal readonly record struct TwigVec(double X, double Y, double Z)
{
    public static readonly TwigVec Front = new(0, 0, 1);

    public double Length => Math.Sqrt((X * X) + (Y * Y) + (Z * Z));

    public static TwigVec operator +(TwigVec a, TwigVec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static TwigVec operator -(TwigVec a, TwigVec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static TwigVec operator -(TwigVec a) => new(-a.X, -a.Y, -a.Z);

    public static TwigVec operator *(TwigVec a, double b) => new(a.X * b, a.Y * b, a.Z * b);

    public static double Dot(TwigVec a, TwigVec b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    public static TwigVec Cross(TwigVec a, TwigVec b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    // The unit vector along this one, or the fallback when it is too short to have a direction.
    public TwigVec Unit(TwigVec fallback)
    {
        var length = Length;
        return length > 1e-12 ? this * (1 / length) : fallback;
    }

    // The direction at an angle from straight up in the card's plane, positive to the right.
    public static TwigVec InPlane(double angle) => new(DetMath.Sin(angle), DetMath.Cos(angle), 0);
}

/// <summary>A piece of shoot, a tapered cylinder with round ends, in the twig's frame.</summary>
/// <param name="A">Its lower end.</param>
/// <param name="B">Its upper end.</param>
/// <param name="RadiusA">Its radius at <paramref name="A"/>.</param>
/// <param name="RadiusB">Its radius at <paramref name="B"/>.</param>
/// <param name="AgeA">How old its wood is at <paramref name="A"/>, 0 a current-year shoot's tip and 1 the main shoot's base.</param>
/// <param name="AgeB">How old its wood is at <paramref name="B"/>.</param>
internal readonly record struct TwigStem(TwigVec A, TwigVec B, double RadiusA, double RadiusB, double AgeA, double AgeB);

/// <summary>A leaf or needle on a twig, in the twig's frame.</summary>
/// <param name="Base">Where its petiole leaves the shoot.</param>
/// <param name="Forward">Along its petiole and midrib, towards its tip.</param>
/// <param name="Up">Its upper face's normal at the base; a needle's is unused.</param>
/// <param name="Scale">Its size against the leaf atlas's, which draws leaves at their true size.</param>
/// <param name="Droop">How far the blade bends down by its tip, in radians.</param>
/// <param name="Cell">Which of the leaf atlas's 16 leaves it shows.</param>
/// <param name="Needle">Whether it is a needle, drawn turned to face the front about its own axis.</param>
internal readonly record struct TwigLeaf(TwigVec Base, TwigVec Forward, TwigVec Up, double Scale, double Droop, int Cell, bool Needle);

/// <summary>
/// Grows one cell's twig, or fan of twigs, from the middle of the cell's bottom edge: its shoots as stems and its leaves
/// as frames, in metres, X right, Y up the cell and Z towards the front.
/// </summary>
/// <remarks>
/// A shoot grows node by node, turning alternately by the Recipe's zigzag. Distichous shoots put one leaf a node on
/// alternate sides, or, on the main shoot's older part, a short shoot with a few leaves bunched at its tip; blades turn
/// to face the front, tilted by the leaf inclination and twisted at random, as a leaf mosaic does. Spiral shoots carry
/// needles at the golden angle all round, turned partly to the sides. Some nodes bear side shoots instead, on alternate
/// sides, and with <see cref="TwigRecipe.Orders"/> 2 those bear their own.
/// </remarks>
[Deterministic]
internal sealed class TwigGrowth
{
    // The golden angle, between successive needles of a spiral: 137.5°.
    private const double GoldenAngle = 2.399963229728653;

    // The leaf atlas's leaves along a side: 16 leaves to pick from.
    public const int LeafCells = 4;

    // The most leaves or needles in one cell, so the densest Recipe in range stays within a few hundred MB.
    public const int MaxLeaves = 100_000;

    private readonly TwigRecipe _recipe;
    private readonly double _height;
    private readonly double _reach;
    private int _needle;

    private TwigGrowth(in TwigRecipe recipe, double height)
    {
        _recipe = recipe;
        _height = height;

        // How far a leaf reaches past its node: the longest blade and petiole, so a shoot stops short of the cell's edge
        // by that much and its leaves still fit.
        var leaves = recipe.Leaves;
        _reach = 0.8 * leaves.Length.Max * (1 + leaves.Petiole.Max);
    }

    public List<TwigStem> Stems { get; } = [];

    public List<TwigLeaf> Leaves { get; } = [];

    /// <summary>Shoots grown, short shoots included.</summary>
    public int Shoots { get; private set; }

    /// <summary>The shoots' total length, in metres.</summary>
    public double ShootLength { get; private set; }

    /// <summary>Grows <paramref name="twigs"/> twigs from one base, fanned when more than one, the main shoot <paramref name="height"/> metres long at most.</summary>
    public static TwigGrowth Grow(in TwigRecipe recipe, Seed seed, int twigs, double height)
    {
        var growth = new TwigGrowth(recipe, height);
        var spread = twigs > 1 ? 0.7 / (twigs - 1) : 0;
        for (var t = 0; t < twigs; t++)
        {
            var key = seed.At((ulong)t);
            var length = height * LeafOutline.Between(recipe.Length.Min, recipe.Length.Max, key.At(0)) * (twigs > 1 ? 0.85 : 1);
            var angle = (twigs > 1 ? (t * spread) - 0.35 : 0) + (0.08 * LeafOutline.Signed(key.At(1)));
            growth.Shoot(default, angle, length, recipe.ShootRadius.Base, recipe.ShootRadius.Tip, 0, 1, key.At(2));
        }

        return growth;
    }

    // A shoot from start at an angle from straight up, with its nodes, leaves and side shoots. Age runs from its base's to
    // 0 at its tip.
    private void Shoot(TwigVec start, double angle, double length, double baseRadius, double tipRadius, int order, double baseAge, Seed key)
    {
        var r = _recipe;
        Shoots++;
        var spiral = r.Arrangement == TwigArrangement.Spiral;
        var side = key.At(0).ToUnitDouble() < 0.5 ? -1 : 1;
        var sideShoots = order == 0 ? Count(r.SideShoots, key.At(1)) : order < r.Orders ? Count(r.SideShoots, key.At(1)) / 2 : 0;

        // Side shoots at evenly spread, jittered shares of the shoot, from 15% to 80% of the way up.
        Span<double> at = stackalloc double[16];
        for (var i = 0; i < sideShoots; i++)
        {
            at[i] = 0.15 + (0.65 * (i + 0.5 + (0.4 * LeafOutline.Signed(key.At(10 + (ulong)i)))) / sideShoots);
        }

        var next = 0;
        var (position, s, node) = (start, 0.0, 0);
        var bend = 0.04 * LeafOutline.Signed(key.At(2));
        while (s < length - 1e-9)
        {
            var nodeKey = key.At(100 + (ulong)node);
            var step = Math.Min(LeafOutline.Between(r.Internode.Min, r.Internode.Max, nodeKey.At(0)), length - s);
            var last = s + step >= length - 1e-9;
            var turn = (node % 2 == 0 ? 1 : -1) * side * r.Zigzag * 0.5;
            var direction = TwigVec.InPlane(angle + turn + bend);
            var end = position + (direction * step);
            var (from, to) = (s / length, (s + step) / length);
            var (radiusFrom, radiusTo) = (Lerp(baseRadius, tipRadius, from), Lerp(baseRadius, tipRadius, to));
            Stems.Add(new TwigStem(position, end, radiusFrom, radiusTo, baseAge * (1 - from), baseAge * (1 - to)));
            ShootLength += step;
            if (spiral)
            {
                Needles(position, end, radiusFrom, radiusTo, 1 - (0.5 * (from + to) * (1 - r.TipScale)), nodeKey.At(1));
            }

            angle += bend * 0.5;
            position = end;
            s += step;
            node++;
            var share = s / length;
            if (next < sideShoots && share >= at[next] && !last)
            {
                var childAngle = angle + (side * r.SideShootAngle * (0.85 + (0.3 * nodeKey.At(3).ToUnitDouble())));
                var child = Math.Min(LeafOutline.Between(r.SideShootLength.Min, r.SideShootLength.Max, nodeKey.At(2)) * (length - s), Room(position, childAngle));
                var radius = Lerp(baseRadius, tipRadius, share) * 0.75;
                Shoot(position, childAngle, child, radius, tipRadius * 0.8, order + 1, baseAge * (1 - share) * 0.8, nodeKey.At(4));
                next++;
            }
            else if (!spiral)
            {
                var scale = 1 - ((1 - r.TipScale) * share);
                var radius = Lerp(baseRadius, tipRadius, share);
                if (order == 0 && share < r.SpurShare && !last)
                {
                    Spur(position, angle, side, radius, scale, nodeKey.At(5));
                }
                else
                {
                    Leaf(position, angle + (side * LeafOutline.Between(r.LeafAngle.Min, r.LeafAngle.Max, nodeKey.At(6))), side, radius, scale, nodeKey.At(7));
                }
            }

            side = -side;
        }

        // A distichous shoot ends in a leaf beside its terminal bud.
        if (!spiral)
        {
            Leaf(position, angle + (side * 0.4 * LeafOutline.Between(r.LeafAngle.Min, r.LeafAngle.Max, key.At(3))), side, tipRadius, r.TipScale, key.At(4));
        }
    }

    // A short shoot from a node, with its leaves bunched and fanned at its tip.
    private void Spur(TwigVec node, double angle, int side, double radius, double scale, Seed key)
    {
        var r = _recipe;
        var direction = angle + (side * 0.8 * LeafOutline.Between(r.LeafAngle.Min, r.LeafAngle.Max, key.At(0)));
        var length = LeafOutline.Between(r.SpurLength.Min, r.SpurLength.Max, key.At(1));
        var tip = node + (TwigVec.InPlane(direction) * length);
        Stems.Add(new TwigStem(node, tip, radius * 0.8, radius * 0.7, 0.3, 0.2));
        Shoots++;
        ShootLength += length;
        var leaves = Count(r.SpurLeaves, key.At(2));
        for (var i = 0; i < leaves; i++)
        {
            var fan = (i - (0.5 * (leaves - 1))) * 0.55;
            Leaf(tip, direction + fan + (0.15 * LeafOutline.Signed(key.At(10 + (ulong)i))), fan >= 0 ? side : -side, radius * 0.7, scale * 0.9, key.At(20 + (ulong)i));
        }
    }

    // A leaf at a node, its petiole at an angle in the card's plane, its blade turned to face the front.
    private void Leaf(TwigVec node, double angle, int side, double radius, double scale, Seed key)
    {
        var r = _recipe;
        var pitch = 0.15 * LeafOutline.Signed(key.At(0));
        var forward = (TwigVec.InPlane(angle) * DetMath.Cos(pitch)) + (TwigVec.Front * DetMath.Sin(pitch));
        var up = (TwigVec.Front - (forward * TwigVec.Dot(forward, TwigVec.Front))).Unit(TwigVec.Front);
        var roll = (side * LeafOutline.Between(r.Inclination.Min, r.Inclination.Max, key.At(1))) + (r.Twist * LeafOutline.Signed(key.At(2)));
        var across = TwigVec.Cross(forward, up);
        up = (up * DetMath.Cos(roll)) + (across * DetMath.Sin(roll));
        var droop = r.Droop * (0.7 + (0.6 * key.At(3).ToUnitDouble()));
        var cell = (int)(key.At(4).ToUnitDouble() * LeafCells * LeafCells);
        var size = scale * (0.9 + (0.2 * key.At(5).ToUnitDouble()));
        Leaves.Add(new TwigLeaf(node + (forward * radius), forward, up, size, droop, cell, false));
    }

    // Needles along a piece of shoot, at the Recipe's density, each the golden angle round from the one before.
    private void Needles(TwigVec from, TwigVec to, double radiusFrom, double radiusTo, double scale, Seed key)
    {
        var r = _recipe;
        var along = to - from;
        var length = along.Length;
        var axis = along.Unit(new TwigVec(0, 1, 0));
        var sideways = TwigVec.Cross(axis, TwigVec.Front).Unit(new TwigVec(1, 0, 0));
        var count = Math.Min((int)((length * r.NeedleDensity) + key.At(0).ToUnitDouble()), MaxLeaves - Leaves.Count);
        var (spread, around) = (key.At(1), key.At(2));
        for (var i = 0; i < count; i++)
        {
            var t = (i + spread.At((ulong)i).ToUnitDouble()) / Math.Max(count, 1);
            var turn = _needle++ * GoldenAngle;
            var (c, s) = (DetMath.Cos(turn), DetMath.Sin(turn) * (1 - r.Flatten));
            var radial = ((sideways * c) + (TwigVec.Front * s)).Unit(sideways);
            var needleKey = around.At((ulong)i);
            var tilt = r.NeedleAngle * (0.85 + (0.3 * needleKey.At(0).ToUnitDouble()));
            var forward = (axis * DetMath.Cos(tilt)) + (radial * DetMath.Sin(tilt));
            var radius = Lerp(radiusFrom, radiusTo, t);
            var cell = (int)(needleKey.At(1).ToUnitDouble() * LeafCells * LeafCells);
            Leaves.Add(new TwigLeaf(from + (along * t) + (radial * radius), forward, radial, scale * (0.85 + (0.3 * needleKey.At(2).ToUnitDouble())), 0, cell, true));
        }
    }

    // How far a shoot may grow from a point at an angle before its leaves would cross the cell's sides or top: the twig
    // fills its card instead of being shrunk to fit it.
    private double Room(TwigVec from, double angle)
    {
        var direction = TwigVec.InPlane(angle);
        var (half, top) = ((0.5 * _height) - _reach, _height - _reach);
        var room = double.MaxValue;
        if (direction.X > 1e-9)
        {
            room = Math.Min(room, (half - from.X) / direction.X);
        }
        else if (direction.X < -1e-9)
        {
            room = Math.Min(room, (-half - from.X) / direction.X);
        }

        if (direction.Y > 1e-9)
        {
            room = Math.Min(room, (top - from.Y) / direction.Y);
        }

        return Math.Max(room, 0.25 * _reach);
    }

    private static int Count((int Min, int Max) range, Seed key) => range.Min + (int)(key.ToUnitDouble() * (range.Max - range.Min + 1));

    private static double Lerp(double a, double b, double t) => a + ((b - a) * t);
}
