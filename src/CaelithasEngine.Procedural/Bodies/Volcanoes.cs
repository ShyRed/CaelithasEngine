using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Noise;
using static CaelithasEngine.Procedural.Bodies.SphereWays;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What <see cref="HeightStage"/> reads of a body's <see cref="Landforms"/>.</summary>
/// <param name="Chains">Of volcanoes, in times Earth's.</param>
/// <param name="Height">Of volcanoes, in times the usual.</param>
/// <param name="Pins">Those placed by hand.</param>
/// <param name="Radius">The body's, as pins are given in metres.</param>
internal readonly record struct LandformParameters(double Chains, double Height, LandformPins Pins, double Radius) : IRecipe
{
    /// <summary>Old ranges, in times Earth's.</summary>
    public double Ranges { get; init; }

    /// <summary>Steep volcanoes, in times Earth's.</summary>
    public double Steep { get; init; }

    /// <summary>Archipelagos, in times Earth's.</summary>
    public double Archipelagos { get; init; }

    /// <summary>What their islands are like. It isn't written: no stage reads it, only the ground (<see cref="IslandGround"/>).</summary>
    public IslandShape Islands { get; init; }

    // The smallest body that is warm enough inside, in Earth's masses.
    private const double LeastMass = 0.1;

    /// <summary>Those of a body; null when it has none, and then it has the ground and the keys it had before there were any.</summary>
    public static LandformParameters? Of(BodyInput body)
    {
        var asked = AmountsOf(body);
        var chains = asked.VolcanoHeight == 0 ? 0 : asked.VolcanoChains!.Value;
        var steep = asked.VolcanoHeight == 0 ? 0 : asked.SteepVolcanoes!.Value;
        var ranges = asked.OldRanges!.Value;
        var archipelagos = asked.Archipelagos!.Value;
        return chains == 0 && steep == 0 && ranges == 0 && archipelagos == 0 && asked.Pins.Count == 0 ? null
            : new LandformParameters(chains, asked.VolcanoHeight, asked.Pins, body.Recipe.Radius)
            {
                Ranges = ranges, Steep = steep, Archipelagos = archipelagos, Islands = asked.Islands,
            };
    }

    /// <summary>What a body's Recipe asks for, with the amounts it leaves to the body worked out.</summary>
    public static Landforms AmountsOf(BodyInput body)
    {
        var asked = body.Recipe.Landforms;
        var (isCold, hasPlates) = (body.Nature.Mass < LeastMass * Climate.BodyNature.EarthMass, body.Recipe.Tectonics.Style != TectonicStyle.None);
        var chains = asked.VolcanoChains ?? (isCold ? 0
            : 0.3 + (1.7 * body.Recipe.Seed.Derive("volcano-chains").Derive("amount").ToUnitDouble()));

        // Where a plate goes under another: without plates none does.
        var steep = asked.SteepVolcanoes ?? (isCold || !hasPlates ? 0
            : 0.3 + (1.7 * body.Recipe.Seed.Derive("steep-volcanoes").Derive("amount").ToUnitDouble()));

        // Where plates met long ago: without plates nothing did.
        var ranges = asked.OldRanges ?? (!hasPlates ? 0
            : 0.3 + (1.7 * body.Recipe.Seed.Derive("old-ranges").Derive("amount").ToUnitDouble()));

        // Where plates push the ground up faster than it wears down.
        var walls = asked.YoungRanges ?? (!hasPlates ? 0
            : 0.6 + (0.8 * body.Recipe.Seed.Derive("young-ranges").Derive("amount").ToUnitDouble()));

        // Along the shelves of continents: a body without a sea or without land has none.
        var archipelagos = asked.Archipelagos ?? (body.Nature.OceanShare is <= 0 or >= 1 ? 0
            : 0.3 + (1.7 * body.Recipe.Seed.Derive("archipelagos").Derive("amount").ToUnitDouble()));
        return asked with
        {
            VolcanoChains = chains, SteepVolcanoes = steep, OldRanges = ranges, Archipelagos = archipelagos, YoungRanges = walls,
            ResurfacingAge = CraterGround.IsWet(body) ? 0 : asked.ResurfacingAge ?? CraterGround.OwnAge(body),
        };
    }

    public void Write(ref RecipeWriter writer)
    {
        writer.Write("landforms");
        writer.Write(Chains);
        writer.Write(Height);
        writer.Write(Pins.Count);
        foreach (var pin in Pins)
        {
            pin.Write(ref writer);
        }

        writer.Write(Radius);
        if (Ranges != 0)
        {
            writer.Write("old-ranges");
            writer.Write(Ranges);
        }

        if (Steep != 0)
        {
            writer.Write("steep-volcanoes");
            writer.Write(Steep);
        }

        if (Archipelagos != 0)
        {
            writer.Write("archipelagos");
            writer.Write(Archipelagos);
        }
    }

    /// <summary>Whether there may be volcanoes.</summary>
    public bool HasVolcanoes => Chains > 0 || HasPin(LandformKind.Volcano) || HasPin(LandformKind.VolcanoChain);

    /// <summary>Whether there may be old ranges.</summary>
    public bool HasRanges => Ranges > 0 || HasPin(LandformKind.OldRange);

    /// <summary>Whether there may be steep volcanoes.</summary>
    public bool HasSteep => Steep > 0 || HasPin(LandformKind.SteepVolcano);

    /// <summary>Whether there may be archipelagos.</summary>
    public bool HasArchipelagos => Archipelagos > 0 || HasPin(LandformKind.Archipelago);

    /// <summary>Whether one of a kind is pinned.</summary>
    public bool HasPin(LandformKind kind)
    {
        foreach (var pin in Pins)
        {
            if (pin.Kind == kind)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The most a pinned one asks for, in metres of the finished body.</summary>
    public double MostPinned
    {
        get
        {
            var most = 0.0;
            foreach (var pin in Pins)
            {
                most = Math.Max(most, pin.Height ?? 0);
            }

            return most;
        }
    }
}

/// <summary>The volcanoes of a body: where hotspots built them, how plates carried them off, and the ground they add.</summary>
/// <remarks>
/// <para>
/// Each hotspot comes from its own number, so more of them move none that is there. The highest volcano at a place counts and
/// not their sum, so their order can't matter and a row of them doesn't pile up.
/// </para>
/// <para>
/// Numbers are from docs/research/volcanoes-and-old-ranges.md. The coarse map holds nothing under some 60 km of radius, so these are
/// larger than most of Earth's, and stand farther apart.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class Volcanoes
{
    /// <summary>The layer of how young the ground is: 255 on a volcano that still grows, 0 on all other ground. Only a body that was
    /// asked to have volcanoes has it.</summary>
    public const string Young = "young";

    /// <summary>The most that volcanoes add to a body's highest ground, in metres before its scale and at the usual height: with what a
    /// single cell needs beyond the summit it is read as.</summary>
    public const double Most = 1.5 * (LandHeight + Swell);

    /// <summary>The same without plates, where a volcano stays over its hotspot.</summary>
    public const double MostAlone = 1.5 * AloneHeight;

    // So many hotspots are Earth's: fewer than the 44 to 49 of the lists, as many of those are too small for the map.
    private const int Hotspots = 20;
    private const int HotspotsAlone = 5;

    // Metres over the sea of the highest young volcano in it, over the ground of one on land, and of one on a body without plates.
    private const double SeaHeight = 4_500;
    private const double LandHeight = 4_000;
    private const double AloneHeight = 14_000;

    // How far the sea floor rises around young ones, and how far out.
    private const double Swell = 900;
    private const double SwellReach = 650 * Km;

    // Between volcanoes in the sea what they poured out has grown together: metres over the floor.
    private const double Ridge = 3_200;
    private const double RidgeReach = 120 * Km;

    // How fast a plate of speed 1 goes, in chords per million years: 8.6 cm a year.
    private const double Speed = 86 * Km;

    private const int MostInAChain = 60;

    // How far a volcano's foot can lie from its middle, in times its reach: along the rift, where the ground is bent the most.
    private const double MostReach = 1.7;

    // Cells looked at together.
    private const int Run = 32;

    private readonly List<Volcano> _all = [];
    private readonly LandformParameters _parameters;
    private readonly double _scale;
    private readonly Fbm _bend;

    /// <param name="parameters">What is asked for.</param>
    /// <param name="scale">What all heights are multiplied by afterwards.</param>
    /// <param name="seed">The body's.</param>
    public Volcanoes(LandformParameters parameters, double scale, Seed seed)
    {
        (_parameters, _scale) = (parameters, scale);

        // Down to waves of two cells of the coarse map.
        _bend = PlateModel.Fields.Octaves(seed.Derive("volcano-bend"), 40, 0.8, 3, 256);
    }

    /// <summary>Finds where they stand on ground without them, anew at each call.</summary>
    /// <param name="seed">The body's.</param>
    /// <param name="plates">What moves them; null on a body without plates.</param>
    /// <param name="ownerOf">The plate at a place.</param>
    /// <param name="ground">Metres at a place, on any zero.</param>
    /// <param name="sea">The sea's level on that zero.</param>
    /// <param name="highest">The highest a summit may stand over it: below 0 on a body without land.</param>
    public void Place(Seed seed, PlateModel? plates, Func<double3, int> ownerOf, Func<double3, double> ground, double sea, double highest)
    {
        _all.Clear();
        var site = new Site(plates, ownerOf, ground, sea, highest);
        seed = seed.Derive("volcano-chains");
        var count = (int)((plates is null ? HotspotsAlone : Hotspots) * _parameters.Chains);
        for (var k = 0; k < count; k++)
        {
            var own = seed.At((ulong)k);
            var place = Anywhere(own);
            var vigour = 0.45 + (0.55 * own.At(2).ToUnitDouble());
            if (plates is null)
            {
                var size = own.At(3).ToUnitDouble();
                Add(site, place, vigour * _parameters.Height * AloneHeight, (150 + (200 * size)) * Km, 60 * own.At(4).ToUnitDouble(), breadth: 1, hasSwell: false, lasts: 60, own.At(5).ToUnitDouble());
            }
            else
            {
                var life = own.At(3).ToUnitDouble();
                Chain(site, own.Derive("volcanoes"), place, vigour, null, null, null, 4 + (60 * life * life * life), null);
            }
        }

        foreach (var pin in _parameters.Pins)
        {
            var place = PlaceAt(pin.LatitudeDegrees, pin.LongitudeDegrees);
            double? height = pin.Height is { } asked && _scale > 0 ? asked / _scale : null;
            double? reach = pin.Width / (2 * _parameters.Radius);
            if (pin.Kind == LandformKind.VolcanoChain)
            {
                double? heading = pin.HeadingDegrees * Math.PI / 180;
                Chain(site, Seed.From(0).Derive(pin.Name), place, 1, height, reach, heading, 40, pin.Length / _parameters.Radius);
            }
            else if (pin.Kind == LandformKind.Volcano)
            {
                var wide = reach ?? (90 * Km);
                Add(site, place, height, wide, pin.Age, Math.Clamp((wide - (150 * Km)) / (150 * Km), 0, 1), hasSwell: false, lasts: 4, Seed.From(0).Derive(pin.Name).ToUnitDouble());
            }
        }

        // Summits that share cells are fitted one after the other, so by a rule of their own and not as they were named.
        _all.Sort(static (a, b) => a.Summit != b.Summit ? a.Summit.CompareTo(b.Summit)
            : a.Place.X != b.Place.X ? a.Place.X.CompareTo(b.Place.X)
            : a.Place.Y != b.Place.Y ? a.Place.Y.CompareTo(b.Place.Y)
            : a.Place.Z != b.Place.Z ? a.Place.Z.CompareTo(b.Place.Z) : a.Reach.CompareTo(b.Reach));
    }

    /// <summary>Raises the ground by them.</summary>
    /// <param name="grid">The cells.</param>
    /// <param name="height">Their ground, on the zero of <see cref="Place"/>.</param>
    /// <param name="uplift">What mountains raised of it.</param>
    /// <param name="isExact">Whether each is made steeper and its summit brought to its height. Without, only the sea's level can be
    /// worked out from the ground.</param>
    /// <param name="context">The stage's threads.</param>
    /// <returns>Layer <see cref="Young"/>.</returns>
    public byte[] Raise(BodyGrid grid, float[] height, float[] uplift, bool isExact, GenContext context)
    {
        // On the shape's wide cells the mean over each, or a volcano would stand as high as its summit over all of one.
        var parts = Math.Max(1, 256 / grid.Size);
        var young = new byte[grid.Count];
        var bare = uplift.AsSpan().ToArray();
        var isSharp = parts == 1 && isExact;
        var bends = context.Rent<double>(isSharp ? grid.Count : 0);
        if (isSharp)
        {
            Bend(grid, bends, context);
        }

        context.For(grid.Count / Run, 64, (from, to) =>
        {
            var (near, far, nearCell, farCell) = (new List<Volcano>(), new List<Volcano>(), new List<Volcano>(), new List<Volcano>());
            for (var run = from; run < to; run++)
            {
                Near(grid, run * Run, near, far);
                for (var cell = run * Run; cell < (run + 1) * Run && near.Count + far.Count > 0; cell++)
                {
                    var (rise, swell, fresh) = isSharp ? Sharp(near, far, grid, cell, bends.Span) : parts == 1 ? At(near, far, grid.Direction(cell)) : MeanOver(near, far, nearCell, farCell, grid, cell, parts);
                    height[cell] += (float)(rise + swell);
                    uplift[cell] += (float)rise;
                    young[cell] = (byte)Math.Round(255 * fresh);
                }
            }
        });
        if (isSharp)
        {
            Fit(grid, height, uplift, bare);
        }

        return young;
    }

    // What distances are multiplied by, once for each cell that a volcano or one beside it can reach: every cell is asked for by its
    // neighbours too, and noise is most of the work. 1 elsewhere, where it can't matter.
    private void Bend(BodyGrid grid, Memory<double> bends, GenContext context) => context.For(grid.Count / Run, 64, (from, to) =>
    {
        var (near, far) = (new List<Volcano>(), new List<Volcano>());
        for (var run = from; run < to; run++)
        {
            bends.Span.Slice(run * Run, Run).Fill(1);
            Near(grid, run * Run, near, far);
            for (var cell = run * Run; cell < (run + 1) * Run && near.Count > 0; cell++)
            {
                var place = grid.Direction(cell);
                foreach (ref readonly var volcano in CollectionsMarshal.AsSpan(near))
                {
                    if (volcano.MayReach(place))
                    {
                        bends.Span[cell] = BendAt(place);
                        break;
                    }
                }
            }
        }
    });

    // A few cells around each summit take what it lacks or has too much. Each round reads all of them first.
    private void Fit(BodyGrid grid, float[] height, float[] uplift, float[] bare)
    {
        const int Rounds = 5;
        const double Reach = 1.7;
        var cellLength = Math.PI / 2 / grid.Size;
        Span<double> weights = stackalloc double[9];
        Span<int> cells = stackalloc int[9];
        var lacks = new double[_all.Count];
        var isLower = new bool[_all.Count];
        for (var k = 0; k < isLower.Length; k++)
        {
            foreach (var other in _all)
            {
                // Under a higher one there is no summit to bring anywhere.
                isLower[k] |= other.Summit > _all[k].Summit && Square(other.Place - _all[k].Place) < 0.25 * other.Reach * other.Reach;
            }
        }

        for (var round = 0; round < Rounds; round++)
        {
            var field = new BodyField(new BodyMap(grid, new BodyLayer<float>("height", height)), "height", unfinished: false, isForSamples: true);
            for (var k = 0; k < lacks.Length; k++)
            {
                lacks[k] = _all[k].Summit - field.Sample(_all[k].Place);
            }

            for (var k = 0; k < lacks.Length; k++)
            {
                if (isLower[k])
                {
                    continue;
                }

                var home = grid.CellAt(_all[k].Place);
                var (sum, squares) = (0.0, 0.0);
                for (var slot = -1; slot < BodyGrid.Slots; slot++)
                {
                    var cell = slot < 0 ? home : grid.Neighbour(home, slot);
                    cells[slot + 1] = cell;
                    var t = cell < 0 ? 1 : Square(grid.Direction(cell) - _all[k].Place) / (Reach * Reach * cellLength * cellLength);
                    var weight = t < 1 ? (1 - t) * (1 - t) : 0;
                    weights[slot + 1] = weight;
                    (sum, squares) = (sum + weight, squares + (weight * weight));
                }

                for (var slot = 0; slot < cells.Length; slot++)
                {
                    if (weights[slot] > 0)
                    {
                        // No more is taken than a volcano gave.
                        var more = Math.Max((float)(lacks[k] * weights[slot] * sum / squares), bare[cells[slot]] - uplift[cells[slot]]);
                        height[cells[slot]] += more;
                        uplift[cells[slot]] += more;
                    }
                }
            }
        }
    }

    // One hotspot's volcanoes: as the plate goes over it, each is carried on, so the older ones lie farther along its way.
    private void Chain(in Site site, Seed seed, double3 place, double vigour, double? height, double? reach, double? heading, double life, double? length)
    {
        var plate = site.OwnerOf(place);
        var axis = heading is { } way ? AxisTowards(place, way) : site.Plates is { } plates ? plates.SpinOf(plate) : AxisTowards(place, 0);
        var turning = Math.Sqrt(Square(axis));
        axis = turning > 1e-9 ? axis * (1 / turning) : AxisTowards(place, 0);
        var arm = Math.Sqrt(Math.Max(1e-4, Square(double3.Cross(axis, place))));
        var speed = Speed * (heading is null ? Math.Clamp(turning * arm, 0.2, 1.4) : 1);
        var side = seed.Derive("side").Value & 1;
        var along = 0.0;
        double3? before = null;
        for (var k = 0; k < MostInAChain; k++)
        {
            var own = seed.At((ulong)k);
            var age = along / speed;
            if (length is { } most ? along > most : age > life)
            {
                break;
            }

            var middle = Turned(axis, along / arm, place);
            if (heading is null && site.Plates is not null && site.OwnerOf(middle) != plate)
            {
                break;
            }

            // They stand on two uneven lines, by turns.
            var aside = k == 0 ? 0 : (((ulong)k + side) % 2 == 0 ? 1 : -1) * 55 * Km * own.At(0).ToUnitDouble();
            var at = middle + (axis * aside);
            at = Unit(at);

            // Few are large, and now and then hardly anything came up.
            var share = k == 0 ? 1 : 0.35 + (0.65 * own.At(1).ToUnitDouble());
            var wide = (reach ?? ((60 + (50 * vigour)) * Km)) * (0.65 + (0.35 * share));
            Add(site, at, height * share, wide, age, 0, hasSwell: true, lasts: 4, own.At(3).ToUnitDouble(), vigour * share, before);
            before = at;
            var gap = own.At(2).ToUnitDouble();
            along += (35 + (110 * gap * Math.Sqrt(gap))) * Km;
        }
    }

    // height: of the summit when it was young, over the sea or over the ground where that is higher; null for the usual. lasts: how
    // many million years go by before rivers work on it as on any ground. turn: which way its rift runs, of a whole turn.
    private void Add(in Site site, double3 place, double? height, double reach, double age, double breadth, bool hasSwell, double lasts, double turn, double vigour = 1, double3? before = null)
    {
        var floor = site.Ground(place) - site.Sea;

        // 1 on deep sea floor, 0 on land.
        var deep = Math.Clamp((-floor - 500) / 2_000, 0, 1);
        deep = deep * deep * (3 - (2 * deep));
        var usual = vigour * _parameters.Height;
        var ground = Math.Max(0, floor);

        // In the sea its own weight and the cooling plate take it down, and waves cut off what stands above: first an island, then
        // for a while a flat top at the sea's level, then one below it.
        var asked = height ?? (((1 - deep) * LandHeight) + (deep * SeaHeight)) * usual;
        var left = age <= 1 ? 1 : DetMath.Exp(-(age - 1) / 3.5);
        var sunk = 25 * Math.Max(0, age - 28);
        // A small one goes under early, a large one stays at the sea's level for long.
        var inSea = (asked * left) - sunk - (Math.Max(0, 1 - (asked / SeaHeight)) * 2_000 * (1 - left));
        var onLand = ground + (asked * DetMath.Exp(-age / 40));
        var top = Math.Min(site.Highest, site.Plates is null ? onLand : ((1 - deep) * onLand) + (deep * inSea));
        var rise = top - floor;
        if (rise <= 0)
        {
            return;
        }

        // What waves and rain took off the top leaves it flat.
        var cut = deep * 0.5 * asked * (1 - left);
        _all.Add(new Volcano(
            place, reach, rise + cut, rise, breadth, Math.Clamp(1 - (age / lasts), 0, 1),
            !hasSwell ? 0 : Swell * (0.3 + (0.7 * deep)) * Math.Min(1, usual) * DetMath.Exp(-age / 25), top + site.Sea, before ?? place,
            before is null ? 0 : deep * Math.Max(0, Math.Min(Ridge * usual, 0.8 * rise)), double3.Cross(AxisTowards(place, 2 * Math.PI * turn), place)));
    }

    // Those whose ground reaches a run of cells of one row, and those that only lift the floor there.
    private void Near(BodyGrid grid, int first, List<Volcano> near, List<Volcano> far)
    {
        var middle = grid.Direction(first + (Run / 2));
        var half = Math.Sqrt(Math.Max(Square(grid.Direction(first) - middle), Square(grid.Direction(first + Run - 1) - middle))) + (2.0 / grid.Size);
        near.Clear();
        far.Clear();
        Pick(_all, middle, half, near, far);
    }

    // The same of some volcanoes, for all places no farther than half, a chord, from a middle. Any other raises nothing there.
    private static void Pick(List<Volcano> from, double3 middle, double half, List<Volcano> near, List<Volcano> far)
    {
        foreach (ref readonly var volcano in CollectionsMarshal.AsSpan(from))
        {
            var away = Square(volcano.Place - middle);
            var (ground, floor) = (half + volcano.GroundReach, half + SwellReach);
            if (away < ground * ground)
            {
                near.Add(volcano);
            }
            else if (volcano.Swell > 0 && away < floor * floor)
            {
                far.Add(volcano);
            }
        }
    }

    // The map is read smoothly, which takes a third of such a summit. So each gets steeper than it should look, by itself, or a
    // neighbour would take from it. The ground never sinks for it.
    private (double Rise, double Swell, double Young) Sharp(List<Volcano> near, List<Volcano> far, BodyGrid grid, int cell, ReadOnlySpan<double> bent)
    {
        const double Sharper = 1;
        var place = grid.Direction(cell);
        var (rise, swell, young) = (0.0, 0.0, 0.0);
        Span<double3> beside = stackalloc double3[BodyGrid.Slots];
        Span<double> bends = stackalloc double[BodyGrid.Slots];
        var bend = bent[cell];
        var isKnown = false;
        foreach (ref readonly var volcano in CollectionsMarshal.AsSpan(far))
        {
            swell = Math.Max(swell, volcano.SwellAt(place));
        }

        foreach (ref readonly var volcano in CollectionsMarshal.AsSpan(near))
        {
            (swell, young) = (Math.Max(swell, volcano.SwellAt(place)), Math.Max(young, volcano.YoungAt(place, bend)));
            var own = volcano.RiseAt(place, bend);
            if (own <= 0)
            {
                continue;
            }

            for (var slot = 0; slot < beside.Length && !isKnown; slot++)
            {
                // At a cube corner one is missing.
                (beside[slot], bends[slot]) = grid.Neighbour(cell, slot) is >= 0 and var other ? (grid.Direction(other), bent[other]) : (place, bend);
            }

            isKnown = true;
            var (sides, corners) = (0.0, 0.0);
            for (var slot = 0; slot < beside.Length; slot++)
            {
                var there = volcano.RiseAt(beside[slot], bends[slot]);
                (sides, corners) = slot < 4 ? (sides + there, corners) : (sides, corners + there);
            }

            rise = Math.Max(rise, own + (Sharper * (own - ((0.5625 * own) + (0.09375 * sides) + (0.015625 * corners)))));
        }

        // The swell is part of what lifts the summit.
        return (Math.Max(0, rise - swell), swell, young);
    }

    private (double Rise, double Swell, double Young) At(List<Volcano> near, List<Volcano> far, double3 place)
    {
        var (rise, swell, young, bend, isBent) = (0.0, 0.0, 0.0, 1.0, false);
        foreach (ref readonly var volcano in CollectionsMarshal.AsSpan(far))
        {
            swell = Math.Max(swell, volcano.SwellAt(place));
        }

        foreach (ref readonly var volcano in CollectionsMarshal.AsSpan(near))
        {
            if (!isBent && volcano.MayReach(place))
            {
                (bend, isBent) = (BendAt(place), true);
            }

            (rise, swell, young) = (Math.Max(rise, volcano.RiseAt(place, bend)), Math.Max(swell, volcano.SwellAt(place)), Math.Max(young, volcano.YoungAt(place, bend)));
        }

        return (Math.Max(0, rise - swell), swell, young);
    }

    private (double Rise, double Swell, double Young) MeanOver(List<Volcano> near, List<Volcano> far, List<Volcano> nearCell, List<Volcano> farCell, BodyGrid grid, int cell, int parts)
    {
        var (face, x, y) = grid.Place(cell);

        // On few, wide cells a run of them goes round a quarter of the body, with hundreds of volcanoes, and each part would ask all.
        var (middle, half) = (grid.Direction(cell), 0.0);
        for (var corner = 0; corner < 4; corner++)
        {
            half = Math.Max(half, Square(Universe.Surfaces.CubeSphere.Direction(face, (x + (corner & 1)) / (double)grid.Size, (y + (corner >> 1)) / (double)grid.Size) - middle));
        }

        half = Math.Sqrt(half) + 1e-9;
        nearCell.Clear();
        farCell.Clear();
        Pick(near, middle, half, nearCell, farCell);
        Pick(far, middle, half, nearCell, farCell);
        var step = 1.0 / (grid.Size * parts);
        var (rise, swell, young) = (0.0, 0.0, 0.0);
        for (var k = 0; k < parts * parts; k++)
        {
            var part = At(nearCell, farCell, Universe.Surfaces.CubeSphere.Direction(face, ((x * parts) + (k % parts) + 0.5) * step, ((y * parts) + (k / parts) + 0.5) * step));
            (rise, swell, young) = (rise + part.Rise, swell + part.Swell, young + part.Young);
        }

        var share = 1.0 / (parts * parts);
        return (rise * share, swell * share, young * share);
    }

    // What distances to a summit are multiplied by at a place, so that no foot is a circle.
    private double BendAt(double3 place) => 1 + Math.Clamp(_bend.Sample(place), -0.3, 0.3);

    /// <summary>What is known of the ground they are placed on.</summary>
    private readonly record struct Site(PlateModel? Plates, Func<double3, int> OwnerOf, Func<double3, double> Ground, double Sea, double Highest);

    /// <param name="Place">Of its middle.</param>
    /// <param name="Reach">From there to its foot, as a chord.</param>
    /// <param name="Full">Metres from its foot to where its flanks would meet.</param>
    /// <param name="Top">Metres from its foot to its top, lower where that is flat.</param>
    /// <param name="Breadth">0 for a shield as on Earth, 1 for one as on Mars.</param>
    /// <param name="Young">1 for one that still grows.</param>
    /// <param name="Swell">Metres by which the ground around it is lifted.</param>
    /// <param name="Summit">Where its top is to be read, on the ground's zero.</param>
    /// <param name="Before">The next younger one of its chain.</param>
    /// <param name="Ridge">Metres from the floor to the ridge between the two.</param>
    /// <param name="Rift">The way along which it splits and grows longer.</param>
    private readonly record struct Volcano(double3 Place, double Reach, double Full, double Top, double Breadth, double Young, double Swell, double Summit, double3 Before, double Ridge, double3 Rift)
    {
        /// <summary>From its middle to the farthest ground it or its ridge can raise.</summary>
        public double GroundReach { get; } = Math.Max(MostReach * Reach, Ridge > 0 ? RidgeReach + Math.Sqrt(Square(Before - Place)) : 0);

        /// <summary>Whether its foot may lie so far out, however the ground is bent there.</summary>
        public bool MayReach(double3 place) => Square(place - Place) < MostReach * MostReach * Reach * Reach;

        /// <summary>Metres from its foot to its ground, and to the ridge that leads to it.</summary>
        public double RiseAt(double3 place, double bend)
        {
            var rise = 0.0;
            var square = Nearness(place, bend);
            if (square < Reach * Reach)
            {
                // Measured: shields as (1 − x)^1.5, and as (1 − x²)² the broad ones of Mars.
                var x = Math.Sqrt(square) / Reach;
                var (steep, broad) = ((1 - x) * Math.Sqrt(1 - x), (1 - (x * x)) * (1 - (x * x)));
                rise = Math.Min(Full * (steep + (Breadth * (broad - steep))), Top);
            }

            if (Ridge > 0)
            {
                var back = Before - Place;
                var t = Math.Clamp(double3.Dot(place - Place, back) / Square(back), 0, 1);
                var away = Square(place - Place - (back * t)) / (RidgeReach * RidgeReach);
                rise = Math.Max(rise, away < 1 ? Ridge * (1 - away) * (1 - away) : 0);
            }

            return rise;
        }

        // The square of how far a place is, shorter along the rift and longer across it: a third longer than wide.
        private double Nearness(double3 place, double bend)
        {
            var away = place - Place;
            var along = double3.Dot(away, Rift);
            return bend * bend * ((1.3 * Square(away)) - (0.57 * along * along));
        }

        public double SwellAt(double3 place)
        {
            var t = 1 - (Square(place - Place) / (SwellReach * SwellReach));
            return t > 0 ? Swell * t * t : 0;
        }

        public double YoungAt(double3 place, double bend)
        {
            var x = Math.Sqrt(Nearness(place, bend)) / Reach;
            return x < 1 ? Young * Math.Min(1, 3 * (1 - x)) : 0;
        }
    }
}
