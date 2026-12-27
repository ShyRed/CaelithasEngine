using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using static CaelithasEngine.Procedural.Bodies.HillNoise;
using static CaelithasEngine.Procedural.Bodies.ValleyShape;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The hills rivers make, and the rivers' beds, banks and water in them: one height for every direction.</summary>
/// <remarks>
/// <para>
/// Hills rise with the distance to the rivers and gullies run down them, so all land falls towards water. Near the water each piece of
/// river counts with the level it has itself, the near ones far more, and in its water it alone. Nothing is ever picked, so nothing leaps:
/// of 90 million ways of 3 m along rivers on four Seeds none led over a step of more than 2 cm that isn't a bank.
/// </para>
/// <para>
/// It knows the ground only by its smooth height, which is given: so a change of that needs no second look at the rivers
/// (<see cref="Look"/>, then <see cref="Height"/>). Its numbers are <see cref="ValleyShape"/>'s.
/// </para>
/// <para>The same place has the same bits on every machine and thread, whatever was asked before.</para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class RiverField
{
    /// <summary>No water stands here.</summary>
    public const double Dry = double.NegativeInfinity;

    // In metres, a little less than Earth's own, so that a body of Earth's size counts as one.
    private const double EarthsCell = 9_772;

    private readonly RiverStretches? _rivers;
    private readonly double _radius;
    private readonly double _size;
    private readonly uint _key;

    /// <param name="seed">The body's.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    /// <param name="fineSize">Fine cells along a face.</param>
    /// <param name="waters">Its rivers, with all their ends found; null for a body that has none.</param>
    public RiverField(Seed seed, double radius, int fineSize, BodyWaters? waters)
    {
        var own = seed.Derive("valleys");
        _size = SizeOf(radius, fineSize);
        (_radius, _key) = (radius / _size, (uint)own.At(0).Value);
        _rivers = waters is { Rivers.Nodes: > 0 } ? new RiverStretches(waters.Ends, waters.NodeIn, radius, _size, fineSize, own) : null;
    }

    /// <summary>How large a body's cells are against Earth's, 1 at most. All lengths and heights of hills shrink with them.</summary>
    public static double SizeOf(double radius, int fineSize) => Math.Min(1, radius * Math.PI / 2 / fineSize / EarthsCell);

    /// <summary>How a noise makes something vary: from a seventh to seven times, evenly about 1.</summary>
    public static double Vary(double noise, double much)
    {
        var q = noise * much;
        q *= 0.75 / Math.Sqrt(0.5625 + (q * q));
        return (1 + q) / (1 - q);
    }

    /// <summary>All about a place that doesn't depend on its ground.</summary>
    /// <param name="direction">A unit direction.</param>
    /// <param name="isSparse">Whether neighbouring places asked for lie hundreds of metres apart. It changes the time alone.</param>
    /// <param name="place">What <see cref="Height"/> needs. Good until the same thread looks at another place.</param>
    [HotPath]
    public void Look(double3 direction, bool isSparse, out Place place)
    {
        place = default;
        place.Direction = direction;
        place.Least = double.MaxValue;
        (place.Steep, place.Floor) = (1, 1);
        if (_rivers is not null)
        {
            var desk = _rivers.Open(isSparse);
            if (desk.At(direction, out var count) is { } tile)
            {
                LookAtRivers(desk, tile, count, ref place);
            }
        }

        var noise = Eight(direction * _radius, _key, out place.Slopes);
        place.Noise = noise;
    }

    /// <summary>The ground's height at a place, and the water's.</summary>
    /// <param name="place">From <see cref="Look"/>.</param>
    /// <param name="strength">How strong the ground's noise is there, in metres.</param>
    /// <param name="smooth">The ground's height without its small hills, in metres.</param>
    /// <param name="water">The level of the river that stands there, in metres; <see cref="Dry"/> for none.</param>
    [HotPath]
    public double Height(in Place place, double strength, double smooth, out double water)
    {
        water = Dry;
        smooth /= _size;
        var hills = new Hill(this, place, strength / _size, smooth);
        var height = hills.Height();
        if (place.IsNear)
        {
            height += AtWater(place, height, ref water);
            water *= _size;
        }

        return height * _size;
    }

    // How far the rivers are and what they are like, all near stretches together, nearer ones more: so nothing jumps where two are equally near.
    private void LookAtRivers(RiverStretches.Desk desk, RiverStretches.Tile tile, int count, ref Place place)
    {
        var (zero, one) = (Vector256<float>.Zero, Vector256<float>.One);
        var at = (place.Direction - tile.Middle) * _radius;
        var nearest = Vector256.Create(1e9f);
        for (var k = 0; k < count; k++)
        {
            var group = desk.Which[k];
            var away = RiverStretches.Distance(tile, group, at, out var along);
            (desk.Away[group], desk.Along[group]) = (away, along);
            nearest = Vector256.Min(nearest, away);
        }

        var first = 1e9f;
        for (var lane = 0; lane < 8; lane++)
        {
            first = Math.Min(first, nearest[lane]);
        }

        place.Least = Math.Max(0, first);
        if (place.Least >= Reach)
        {
            return;
        }

        (place.IsNear, place.Desk, place.Tile, place.Count) = (true, desk, tile, count);
        var together = Vector256.Create((float)(1 / (Together + (TogetherShare * place.Least))));
        var beside = Vector256.Create(1 / 90f);
        var least = Vector256.Create(first);
        var (ux, uy, uz) = (Vector256.Create((float)place.Direction.X), Vector256.Create((float)place.Direction.Y), Vector256.Create((float)place.Direction.Z));
        var (px, py, pz) = (Vector256.Create((float)at.X), Vector256.Create((float)at.Y), Vector256.Create((float)at.Z));
        var (all, levels, widths, banks, turns, aways) = (zero, zero, zero, zero, zero, zero);
        var (sx, sy, sz, own, ownLevels, steeps, floors) = (zero, zero, zero, zero, zero, zero, zero);
        for (var k = 0; k < count; k++)
        {
            var group = desk.Which[k];
            var away = desk.Away[group];
            var beyond = away - least;
            var weight = Vector256.Max(zero, one - (beyond * together));
            if (weight == zero)
            {
                continue;
            }

            var rows = tile.Rows.AsSpan(group * RiverStretches.Rows, RiverStretches.Rows);
            weight *= weight;
            weight *= weight;
            weight *= rows[RiverStretches.Length];
            var along = desk.Along[group];
            var level = rows[RiverStretches.Level] + (rows[RiverStretches.Falls] * along);
            var close = Vector256.Max(zero, one - (beyond * beside));
            close *= close * rows[RiverStretches.Length];
            own += close;
            ownLevels += close * level;

            var (wx, wy, wz) = (rows[RiverStretches.Way], rows[RiverStretches.Way + 1], rows[RiverStretches.Way + 2]);
            var (x, y, z) = (px - rows[0] - (wx * along), py - rows[1] - (wy * along), pz - rows[2] - (wz * along));
            var unit = one / (away + rows[RiverStretches.Half] + Vector256.Create(0.01f));
            var side = (x * ((uy * wz) - (uz * wy))) + (y * ((uz * wx) - (ux * wz))) + (z * ((ux * wy) - (uy * wx)));
            var turn = side * unit * (rows[RiverStretches.Turn] + (rows[RiverStretches.Turns] * along)) / rows[RiverStretches.Length];
            all += weight;
            levels += weight * level;
            widths += weight * rows[RiverStretches.Width];
            banks += weight * rows[RiverStretches.Banks];
            steeps += weight * rows[RiverStretches.Steep];
            floors += weight * rows[RiverStretches.Floor];
            turns += weight * turn;
            aways += weight * Vector256.Max(zero, away);
            unit *= weight;
            sx += x * unit;
            sy += y * unit;
            sz += z * unit;
        }

        var sums = Sums(all, levels, widths, banks, turns, aways, sx, sy);
        var more = Sums(sz, ownLevels, own, steeps, floors, zero, zero, zero);
        var per = 1.0 / sums[0];
        (place.Level, place.Width, place.Banks) = (sums[1] * per, sums[2] * per, sums[3] * per);
        (place.Turn, place.Mean) = (sums[4] * per, sums[5] * per);
        place.Away = new double3(sums[6] * per, sums[7] * per, more[0] * per);
        place.OwnLevel = (double)more[1] / more[2];
        (place.Steep, place.Floor) = (more[3] * per, more[4] * per);
    }

    // How much higher or lower the rivers' beds and banks make a place.
    private double AtWater(in Place place, double height, ref double water)
    {
        var (desk, tile) = (place.Desk!, place.Tile!);
        var reach = Vector256.Create(ValleyShape.Bank);
        var (heavy, sum) = (Vector256.CreateScalar(0.01f), Vector256<float>.Zero);
        var (heaviest, level) = (Vector256<float>.Zero, Vector256<float>.Zero);
        for (var k = 0; k < place.Count; k++)
        {
            var group = desk.Which[k];
            var away = desk.Away[group];
            for (var lanes = Vector256.LessThanOrEqual(away, reach + tile.Rows[(group * RiverStretches.Rows) + RiverStretches.Beyond]).ExtractMostSignificantBits(); lanes != 0; lanes &= lanes - 1)
            {
                var lane = System.Numerics.BitOperations.TrailingZeroCount(lanes);
                if (desk.BendAt(tile.Whose[(group * 8) + lane], place.Direction, away[lane]) is { } bend)
                {
                    AtPieces(bend, (place.Direction - bend.Middle) * _radius, (float)height, ref heavy, ref sum, ref heaviest, ref level);
                }
            }
        }

        var most = 0f;
        for (var lane = 0; lane < 8; lane++)
        {
            if (heaviest[lane] > most)
            {
                (most, water) = (heaviest[lane], height + level[lane]);
            }
        }

        return (double)Sum(sum) / Sum(heavy);
    }

    private static void AtPieces(
        RiverStretches.Bend bend, double3 at, float height, ref Vector256<float> heavy, ref Vector256<float> sum, ref Vector256<float> heaviest, ref Vector256<float> levels)
    {
        var (zero, one) = (Vector256<float>.Zero, Vector256<float>.One);
        var (px, py, pz) = (Vector256.Create((float)at.X), Vector256.Create((float)at.Y), Vector256.Create((float)at.Z));
        var (half, banks, deep, ground) = (Vector256.Create(bend.Half), Vector256.Create(bend.Banks), Vector256.Create(bend.Deep), Vector256.Create(height));
        var fades = Vector256.Create(ValleyShape.Bank);
        for (var k = 0; k < bend.Count; k++)
        {
            var v = bend.Pieces.AsSpan(k * RiverStretches.PieceRows, RiverStretches.PieceRows);
            var (x, y, z) = (px - v[0], py - v[1], pz - v[2]);
            var along = Vector256.Min(one, Vector256.Max(zero, ((x * v[3]) + (y * v[4]) + (z * v[5])) * v[6]));
            (x, y, z) = (x - (v[3] * along), y - (v[4] * along), z - (v[5] * along));
            var far = Vector256.Sqrt((x * x) + (y * y) + (z * z));
            var off = far - half;
            if (Vector256.GreaterThanAll(off, fades))
            {
                continue;
            }

            // Metres over the ground as it was. The bed is a parabola; a bank leads from the water to that ground, no steeper than earth holds.
            var level = v[7] + (v[8] * along) - ground;
            var isIn = Vector256.LessThan(off, zero);
            var beside = Vector256.Max(off, zero);
            var share = far / half;
            var bed = level - (deep * (one - (share * share)));
            var low = level + (Vector256.Min(beside, Vector256.Create(2f)) * 0.1f) - (Vector256.Max(zero, beside - Vector256.Create(25f)) * 0.4f);
            var high = level + (banks * 1.3f) + (Vector256.Max(zero, beside - Vector256.Create(4f)) * 0.6f);
            var dry = Vector256.Min(high, Vector256.Max(low, level - (level * Eased(beside / (banks * 5f)))));

            var inside = one - (Vector256.Min(off, zero) / 0.3f);
            var outside = beside + Vector256.Create(0.3f);
            var weight = v[9] * Vector256.ConditionalSelect(isIn, inside * inside / 0.09f, Eased((fades - beside) / 200f) / (outside * outside));
            sum += weight * Vector256.ConditionalSelect(isIn, bed, dry);
            heavy += weight;
            var isMore = isIn & Vector256.GreaterThan(weight, heaviest);
            heaviest = Vector256.ConditionalSelect(isMore, weight, heaviest);
            levels = Vector256.ConditionalSelect(isMore, level, levels);
        }
    }

    private static Vector256<float> Eased(Vector256<float> t)
    {
        t = Vector256.Min(Vector256<float>.One, Vector256.Max(Vector256<float>.Zero, t));
        return t * t * (Vector256.Create(3f) - t - t);
    }

    /// <summary>What <see cref="Look"/> found. In metres of a body of Earth's cells.</summary>
    internal struct Place
    {
        internal double3 Direction;

        // To the nearest river, 0 in it; the mean of the near ones; and the mean unit way from them.
        internal double Least;
        internal double Mean;
        internal double3 Away;
        internal bool IsNear;

        // The near rivers' level, and the nearest one's own.
        internal double Level;
        internal double OwnLevel;
        internal double Width;
        internal double Banks;
        internal double Turn;
        internal double Steep;
        internal double Floor;
        internal Vector256<float> Noise;
        internal (double3 First, double3 Second) Slopes;
        internal RiverStretches.Desk? Desk;
        internal RiverStretches.Tile? Tile;
        internal int Count;
    }

    // The ground before the rivers' own banks.
    private readonly ref struct Hill
    {
        private readonly RiverField _of;
        private readonly ref readonly Place _place;
        private readonly double _smooth;

        // The hills' height here, less where the smooth ground lies near the sea's level; and how rugged they are, 0 to 1.
        private readonly double _tall;
        private readonly double _rough;

        // How high the noise makes a hill, about 1, and how that rises.
        private readonly double _top;
        private readonly double3 _topRises;

        public Hill(RiverField of, in Place place, double strength, double smooth)
        {
            (_of, _smooth) = (of, smooth);
            _place = ref place;
            var tall = Hills(strength);
            var room = Math.Abs(smooth) + 8;
            _tall = tall * (room / (room + (0.5 * tall)));
            _rough = Math.Clamp(_tall / 160, 0.06, 1);

            // Round tops, and dry valleys where the noise passes nought.
            double first = place.Noise[0], second = place.Noise[1];
            var (a, b) = (Math.Sqrt((first * first) + 0.012), Math.Sqrt((second * second) + 0.02));
            _top = (1.5 * a) + (0.6 * b) - 0.35;
            _topRises = (place.Slopes.First * (1.5 * first / a)) + (place.Slopes.Second * (0.6 * second / b));
        }

        public double Height()
        {
            ref readonly var place = ref _place;
            var open = _smooth - (Low * _tall) + (_tall * (Base + Crest + (Own * _top)));
            var (height, rise, stands) = (open, 1.0, _tall * (Base + Crest + (Own * _top)));
            var up = _topRises * (_tall * Own);
            var push = FirstGullies(out var along, out var sideways);
            if (place.IsNear)
            {
                var valley = Valley(push * along);
                var leaves = Ease((place.Least - Reach + Ends) / Ends);
                height = valley.Height + ((open - valley.Height) * leaves);
                var slope = ((place.Away + (sideways * push)) * valley.Slope) + (_topRises * (_tall * valley.Rise * Own));
                up = slope + ((up - slope) * leaves);
                stands = valley.Stands + ((stands - valley.Stands) * leaves);
                rise = valley.Rise + ((1 - valley.Rise) * leaves);
            }

            height += Gullies(up, stands);
            double fine = (0.005 * place.Noise[4]) + (0.0021 * place.Noise[5]) + (0.0011 * place.Noise[6]) + (0.0006 * place.Noise[7]);
            return height + (Math.Min(_tall * 1.5, 700) * fine * (0.08 + (0.9 * rise)));
        }

        // How many metres the first gullies push the hills' foot to and fro, so that spurs reach into the floor.
        private double FirstGullies(out double along, out double3 rises)
        {
            ref readonly var place = ref _place;
            (along, rises) = (0, default);
            var lead = (_topRises * (_tall * 0.25)) + (place.Away * (0.5 * Ease((Reach - place.Least) / Ends)));
            lead -= place.Direction * double3.Dot(lead, place.Direction);
            var length = lead.Length();
            if (length > 1e-6)
            {
                along = Stripes(place.Direction * _of._radius, double3.Cross(place.Direction, lead * (1 / length)), FirstGully, 1, _of._key, out rises);
            }

            var between = place.IsNear ? Math.Max(Ease(place.Away.Length() * 1.4), Ease((place.Least - Reach + Ends) / Ends)) : 1;
            return _rough * Push * Ease(length * 6) * Ease(place.Least / 160) * between;
        }

        // Beside a river: its floor, the slope up from it, and crests farther off.
        private (double Height, double Rise, double Stands, double Slope) Valley(double pushed)
        {
            ref readonly var place = ref _place;
            double broad = place.Noise[2], near = place.Noise[3];

            // Close to a river its own distance counts, farther off the mean one.
            var far = Ease((place.Least - 120) / 500);
            var from = Math.Max(0, place.Least + ((place.Mean - (Added + (AddedShare * place.Least)) - place.Least) * far));
            var width = place.Width;
            var turn = Math.Clamp(place.Turn * 900, -1, 1) * Ease(1 - (from / 1500));

            var calm = 1 / (1 + (_tall / Calm));
            var wide = Ease(width / Wide) * Ease(_tall / WideHills);
            var steep = (1 + ((place.Steep - 1) * calm)) * Vary(place.Noise[0], SideVaries * calm) * Steep * (1 + (WideSteep * wide));
            var plain = (FloorShare * width) + ValleyShape.Floor;
            var floor = plain * Math.Max(0.08, 1 + (EdgeBroad * broad) + (EdgeNear * near) + (EdgeTurn * turn)) * place.Floor;
            var span = Math.Max(Span + (SpanShare * width), _tall * SpanOfHills) * Math.Max(0.45, 1 + (0.7 * broad) + (0.4 * turn));
            var edge = EdgeFine * _rough * ((90 * near) + (45 * place.Noise[4]) + (25 * place.Noise[5])) * Ease(from / 80);
            var x = Math.Max(0, from + pushed + edge - floor);

            var begins = x / (x + Foot);
            var up = x * begins;
            var rise = 1 - DetMath.Exp(-(up * steep / span));
            var slope = steep / span * (1 - rise) * (begins * (2 - begins));

            // The floor: the bank, a low step, and a little higher towards the hills.
            var flat = place.OwnLevel + ((place.Level - place.OwnLevel) * far) + (place.Banks * (1 + (0.6 * Ease(from / (40 + width)))))
                + ((1 + (0.01 * width)) * Ease((from - (plain * (0.75 + (0.5 * broad)))) / (45 + (0.3 * width)))) + (0.004 * Math.Min(from, 1500));

            // Between two rivers close to each other nothing rises.
            var thin = 1 - ((1 - Ease((place.Away.Length() - 0.4) * 2)) * (1 - Ease((place.Least - Thin) / ThinWay)));
            var lift = Ease(x / Math.Max(LeastLift, Lift / Math.Sqrt(steep))) * thin;
            var over = Math.Max(_smooth - (Low * _tall), flat) - flat;
            var crest = x * steep;
            var falls = DetMath.Exp(-(crest * crest) / (CrestWay * CrestWay));
            var stands = (1 + (WideTall * wide)) * _tall * ((rise * (Base + (Own * _top))) + (Crest * (1 - falls))) * thin;
            var ridged = Crest * 2 * crest * steep / (CrestWay * CrestWay) * falls;
            return (flat + (over * lift) + stands, rise, stands, _tall * ((slope * (Base + (Own * _top))) + ridged));
        }

        // Finer gullies run down whatever slope the coarser ones left, so they branch off them.
        private double Gullies(double3 up, double stands)
        {
            var direction = _place.Direction;
            var at = direction * _of._radius;
            var (width, deep, height) = (Gully, GullyDeep, 0.0);
            up -= direction * double3.Dot(up, direction);

            // None under the sea.
            var dry = Ease((_smooth + 260) / 220);
            for (var k = 0u; k < 3; k++)
            {
                var slope = up.Length();
                if (slope < 1e-4)
                {
                    break;
                }

                var stripes = Stripes(at, double3.Cross(direction, up * (1 / slope)), width, 2 + k, _of._key, out var rises);
                var size = deep * (0.45 + (0.55 * _rough)) * width / (2 * Math.PI) * slope * (slope / (slope + 0.03)) / (1 + (0.8 * slope));
                stands = Math.Max(stands * dry, 0.01);
                size *= stands / (stands + (2.5 * size));
                height += size * (stripes - 0.3);
                up += rises * (size * 0.5);
                up -= direction * double3.Dot(up, direction);
                (width, deep) = (width * GullyNarrower, deep * GullyLess);
            }

            return height;
        }
    }
}
