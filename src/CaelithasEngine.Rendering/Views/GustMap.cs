using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// The gusts round one View's camera as the GPU reads them (gust-map.slang), out of the very patterns that Gameplay asks (IGustSource), so a
// banner on the processor and the grass below it feel one gust.
//
// A pattern lies still in the frame that drifts with it, so a texel is worked out once and never changes. Each of the two that overlap has a
// lattice of its own, fixed where the camera was when it came in, and a window of 64 x 64 texels at each of two sizes follows the camera over it,
// wrapped round: what comes in at one side takes the place of what left at the other. A new pattern has no strength yet when it comes in, so it is
// filled while it grows and nothing is made ahead.
//
// After a jump all is missing at once. It is filled nearest first, so many texels a Frame, and the gusts reach out from the camera as far as there are
// any. They end inside the window's edge, so a Frame still in flight doesn't read a texel that this one writes, unless the camera has gone some 9 fine
// texels since: 72 m within the Frames in flight, near 2 km/s at 60 a second. Then a gust far off may be of another place for a Frame.
internal sealed class GustMap
{
    // Texels along a side, sizes of texel, and their metres.
    public const int Side = 64;
    public const int Levels = 2;
    public const double Cell = 8;
    public const double Coarser = 4;

    // Two patterns.
    public const int Texels = 2 * Levels * Side * Side;

    // Texels that gusts reach from the camera at most, and by how many more a Frame after a jump.
    public const float MostReach = 26;
    private const float ReachesFurther = 0.5f;

    // Metres that a camera moves in a Frame at most without having jumped.
    private const double Jump = 500;

    // The window's texels from its middle out, as far as gusts reach: the corners are never read.
    private static readonly (sbyte X, sbyte Y, float Away)[] Outwards = MakeOutwards();

    private readonly Pattern[] _patterns = [new(0), new(1)];
    private double3 _last;
    private bool _hasLast;

    // Texels worked out so far, for tests and the timings.
    public long Made { get; private set; }

    // The first and the last texel that the last Update wrote; the first is the greater one if it wrote none.
    public (int First, int Last) Written { get; private set; } = (int.MaxValue, -1);

    // Whether all that is in view is there.
    public bool IsWhole { get; private set; }

    // Everything is worked out anew: for another source or body.
    public void Forget()
    {
        foreach (var pattern in _patterns)
        {
            pattern.IsUsed = false;
        }

        _hasLast = false;
    }

    // Follows the camera and fills up to so many texels. direction and metres: the camera's place, from the body's centre; toFrame turns the body's
    // axes into the camera frame's. Returns the header; where there are no gusts it has only the mean wind.
    [HotPath]
    public GustHeader Update(in GustPatterns gusts, double3 direction, double3 metres, in FrameTransform toFrame, Span<ulong> texels, int budget)
    {
        Written = (int.MaxValue, -1);
        var step = metres - _last;
        if (!_hasLast || double3.Dot(step, step) > Jump * Jump)
        {
            Forget();
        }

        (_last, _hasLast) = (metres, true);
        var mean = toFrame.ApplyDirection(gusts.Mean);
        var header = new GustHeader { Mean = new float4((float)mean.X, (float)mean.Y, (float)mean.Z, 0) };
        if (!(gusts.OldShare + gusts.NewShare > 0) || double3.Dot(gusts.Spread, gusts.Spread) <= 0)
        {
            Forget();
            IsWhole = true;
            return header;
        }

        // Whichever lasts keeps its place, and a new one takes the other's.
        var old = Find(gusts.Old) ?? Start(gusts.Old, gusts.New, direction, metres);
        var next = Find(gusts.New) ?? Start(gusts.New, gusts.Old, direction, metres);
        IsWhole = true;

        // The one that counts for more comes first.
        var (first, second) = gusts.OldShare >= gusts.NewShare ? (old, next) : (next, old);
        budget = Fill(first, first == old ? gusts.Old : gusts.New, metres, texels, budget);
        Fill(second, second == old ? gusts.Old : gusts.New, metres, texels, budget);
        header.Old = old.Row(gusts.Old, gusts.OldShare, metres, toFrame);
        header.New = next.Row(gusts.New, gusts.NewShare, metres, toFrame);
        var up = toFrame.ApplyDirection(direction);
        var along = toFrame.ApplyDirection(gusts.Spread);
        var across = toFrame.ApplyDirection(double3.Cross(direction, gusts.Spread) * GustPatterns.Aside);
        header.Along = new float4((float)along.X, (float)along.Y, (float)along.Z, 0);
        header.Across = new float4((float)across.X, (float)across.Y, (float)across.Z, 0);
        header.Up = new float4((float)(up.X * gusts.Upward), (float)(up.Y * gusts.Upward), (float)(up.Z * gusts.Upward), 0);
        return header;
    }

    private Pattern? Find(in GustPattern gust) => Is(_patterns[0], gust) ? _patterns[0] : Is(_patterns[1], gust) ? _patterns[1] : null;

    private static bool Is(Pattern pattern, in GustPattern gust) => pattern.IsUsed && pattern.Seed == gust.Seed.Value;

    [HotPath]
    private Pattern Start(in GustPattern gust, in GustPattern other, double3 direction, double3 metres)
    {
        var pattern = Is(_patterns[0], other) ? _patterns[1] : _patterns[0];
        pattern.Begin(gust, direction, metres);
        return pattern;
    }

    [HotPath]
    private int Fill(Pattern pattern, in GustPattern gust, double3 metres, Span<ulong> texels, int budget)
    {
        for (var level = 0; level < Levels; level++)
        {
            ref var window = ref pattern.Windows[level];
            var cell = CellOf(level);
            var (x, y) = pattern.PlaceOf(metres - gust.Drift, cell);
            var (cx, cy) = ((long)Math.Floor(x), (long)Math.Floor(y));
            if (cx != window.X || cy != window.Y || !window.IsPlaced)
            {
                (window.X, window.Y, window.IsPlaced, window.Next) = (cx, cy, true, 0);
            }

            var offset = ((pattern.Index * Levels) + level) * Side * Side;
            while (window.Next < Outwards.Length)
            {
                ref readonly var at = ref Outwards[window.Next];
                var (i, j) = (cx + at.X, cy + at.Y);
                var texel = (int)(((j & (Side - 1)) * Side) + (i & (Side - 1)));
                ref var has = ref window.Has[texel];
                var key = ((i & 0xFFFF_FFFF) << 32) | (j & 0xFFFF_FFFF);
                if (has != key || !window.IsFilled[texel])
                {
                    if (budget-- <= 0)
                    {
                        IsWhole = false;
                        break;
                    }

                    texels[offset + texel] = Packed(gust.Undrifted(pattern.Origin + (pattern.AxisX * ((i + 0.5) * cell)) + (pattern.AxisY * ((j + 0.5) * cell))));
                    (has, window.IsFilled[texel]) = (key, true);
                    Written = (Math.Min(Written.First, offset + texel), Math.Max(Written.Last, offset + texel));
                    Made++;
                }

                window.Next++;
            }

            // As far as all is there, and no faster than so much a Frame.
            var there = window.Next < Outwards.Length ? Math.Max(0, Outwards[window.Next].Away - 2) : MostReach;
            window.Reach = Math.Min(Math.Min(there, MostReach), window.Reach + ReachesFurther);
        }

        return Math.Max(0, budget);
    }

    private static double CellOf(int level) => level == 0 ? Cell : Cell * Coarser;

    // Three halves.
    private static ulong Packed(double3 v) => Bits(v.X) | (Bits(v.Y) << 16) | (Bits(v.Z) << 32);

    private static ulong Bits(double value) => BitConverter.HalfToUInt16Bits((Half)value);

    private static (sbyte X, sbyte Y, float Away)[] MakeOutwards()
    {
        var all = new (sbyte X, sbyte Y, float Away)[Side * Side];
        for (var k = 0; k < all.Length; k++)
        {
            var (x, y) = ((k % Side) - (Side / 2), (k / Side) - (Side / 2));
            all[k] = ((sbyte)x, (sbyte)y, MathF.Sqrt((x * x) + (y * y)));
        }

        all = Array.FindAll(all, at => at.Away <= MostReach + 2);
        Array.Sort(all, (a, b) => a.Away.CompareTo(b.Away) is not 0 and var order ? order : ((a.Y * Side) + a.X).CompareTo((b.Y * Side) + b.X));
        return all;
    }

    private struct Window
    {
        public long X;
        public long Y;
        public bool IsPlaced;

        // The first of Outwards that may be missing.
        public int Next;
        public float Reach;
        public long[] Has;
        public bool[] IsFilled;
    }

    private sealed class Pattern
    {
        public readonly int Index;
        public readonly Window[] Windows = new Window[Levels];

        public Pattern(int index)
        {
            Index = index;
            for (var level = 0; level < Levels; level++)
            {
                Windows[level] = new Window { Has = new long[Side * Side], IsFilled = new bool[Side * Side] };
            }
        }

        public bool IsUsed { get; set; }

        public ulong Seed { get; private set; }

        public double3 Origin { get; private set; }

        public double3 AxisX { get; private set; }

        public double3 AxisY { get; private set; }

        [HotPath]
        public void Begin(in GustPattern gust, double3 up, double3 metres)
        {
            (IsUsed, Seed, Origin) = (true, gust.Seed.Value, metres - gust.Drift);
            var aside = Math.Abs(up.Z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0);
            var x = double3.Cross(aside, up);
            AxisX = x * (1 / Math.Sqrt(double3.Dot(x, x)));
            AxisY = double3.Cross(up, AxisX);
            for (var level = 0; level < Levels; level++)
            {
                ref var window = ref Windows[level];
                Array.Clear(window.IsFilled);
                (window.IsPlaced, window.Next, window.Reach) = (false, 0, 0);
            }
        }

        public (double X, double Y) PlaceOf(double3 undrifted, double cell)
        {
            var from = undrifted - Origin;
            return (double3.Dot(from, AxisX) / cell, double3.Dot(from, AxisY) / cell);
        }

        [HotPath]
        public GustRow Row(in GustPattern gust, double share, double3 metres, in FrameTransform toFrame)
        {
            var (x, y) = (toFrame.ApplyDirection(AxisX), toFrame.ApplyDirection(AxisY));
            var (fine, coarse) = (PlaceOf(metres - gust.Drift, Cell), PlaceOf(metres - gust.Drift, Cell * Coarser));
            return new GustRow
            {
                AxisX = new float4((float)x.X, (float)x.Y, (float)x.Z, (float)share),
                AxisY = new float4((float)y.X, (float)y.Y, (float)y.Z, Index),
                Place = new float4(Wrapped(fine.X), Wrapped(fine.Y), Wrapped(coarse.X), Wrapped(coarse.Y)),
                Reach = new float4(Windows[0].Reach, Windows[1].Reach, 0, 0),
            };
        }

        // Within the window's side, so that a float keeps its digits.
        private static float Wrapped(double at) => (float)(at - (Math.Floor(at / Side) * Side));
    }
}

// gust-map.slang's GustRow: a pattern's axes in the camera frame's axes, with its share and which half of the texels it has; the camera's place on
// it in texels of each size, wrapped; and how many texels it reaches.
[StructLayout(LayoutKind.Sequential)]
internal struct GustRow
{
    public float4 AxisX;
    public float4 AxisY;
    public float4 Place;
    public float4 Reach;
}

// gust-map.slang's GustHeader: both patterns, and what their numbers stand for in m/s in the camera frame's axes.
[StructLayout(LayoutKind.Sequential)]
internal struct GustHeader
{
    public GustRow Old;
    public GustRow New;
    public float4 Along;
    public float4 Across;
    public float4 Up;
    public float4 Mean;
}
