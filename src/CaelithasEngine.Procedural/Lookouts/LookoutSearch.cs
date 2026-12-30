using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Lookouts;

/// <summary>Finds places on a baked body that are worth looking from: to land at, to start a game, for a camera or a village.</summary>
/// <remarks>
/// <para>
/// It looks over the coarse map first, on Generation threads. Exact ground differs: shores lie elsewhere and hills stand before the view.
/// So the best places are looked at again there, one after another, with others near them, until enough are good. That asks for
/// their Bake Regions, which whoever goes there needs anyway.
/// </para>
/// <para>
/// <b>It says what it couldn't find.</b> Where nothing it looked at shows what was wished for, it gives the best there is, and
/// <see cref="Lookout.IsAsWished"/> is false.
/// </para>
/// <para>
/// The same body, wishes and lights give the same places on every machine, however long it takes. A place under water is only given on
/// a body without any land. Where no land has the light asked for, it is given where that comes nearest.
/// </para>
/// <para>
/// Belongs to the thread that calls <see cref="BodyRegions.Integrate"/>. The body's ground must stay until it is done.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var search = new LookoutSearch(body.Ground, LookoutWishes.Default, [sunNow, sunLater]);
/// // each Frame or Tick:
/// if (search.Step() &amp;&amp; search.Found is [var landing, ..])
/// {
///     Land(landing.Place, landing.Heading);
///     if (!landing.IsAsWished) { log.LogWarning("Nothing on this planet shows what its name says"); }
/// }
/// </code>
/// </example>
public sealed class LookoutSearch
{
    // Spots looked at in one go, and in how many places each: a glance at all, then a full look at the best.
    private const int SpotsAtOnce = 8;
    private const int Glances = 5;
    private const int GlanceWays = 12;
    private const int SpotsAtOnceInFull = 2;
    private const int FullLooks = 8;
    private const int MostInFull = 24;

    // How far from a place of the map its better neighbours on exact ground may lie, in metres; how many are glanced at there, and how many of
    // them get a full look.
    private const double Beside = 5_000;
    private const int GlancesBeside = 40;
    private const int FullLooksBeside = 8;

    // Behind all ground that somebody stands on or comes to: its priority is the seconds until then, below 0.
    private const float Priority = -1_000;

    // Its looks over the map go as Surface Chunks two kilometres away do: behind those around a player, whose priority is their distance below 0,
    // and ahead of a planet's Bake, or somebody who asked to go there would wait for all that is still made elsewhere.
    private const float LookPriority = -2_000;

    // Places whose ground is made ahead of their turn.
    private const int Ahead = 5;

    // Two places nearer than this are one, in metres.
    private const double Apart = 40_000;

    private readonly BodyGround _ground;
    private readonly LookoutWishes _wishes;
    private readonly double3[] _lights;
    private readonly List<Lookout> _found = [];
    private readonly List<Lookout> _unchecked = [];
    private SeenGround? _seen;
    private bool _hasBegun;
    private Spot[] _spots = [];
    private Lookout[] _looks = [];
    private int _left;

    // Places by the map, best first; the one being checked, and what it needs.
    private (Lookout Look, Spot Spot)[] _likely = [];
    private int _next;
    private GroundWant[] _wants = [];

    // The same, and what the places after it need when they are sure to be tried: asked for at once, as only the last Want counts.
    private GroundWant[] _asks = [];
    private bool _isLooking;

    /// <summary>Begins to look.</summary>
    /// <param name="ground">The body's ground, such as <c>body.Ground</c>.</param>
    /// <param name="wishes">What is worth seeing.</param>
    /// <param name="lights">Directions to the light in the body's own axes, each of length 1: one for every moment at which it should be
    /// good, such as now and in five minutes. None where light doesn't count.</param>
    /// <exception cref="ArgumentException">The wishes fit no place, or a light has no direction.</exception>
    public LookoutSearch(BodyGround ground, LookoutWishes wishes, params ReadOnlySpan<double3> lights)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(wishes);
        foreach (var light in lights)
        {
            if (!(Math.Abs(double3.Dot(light, light) - 1) < 1e-6))
            {
                throw new ArgumentException($"A light's direction has to be of length 1, not {light}: divide it by its length.", nameof(lights));
            }
        }

        (_ground, _wishes, _lights) = (ground, wishes.Checked(), lights.ToArray());
    }

    /// <summary>Whether it has ended.</summary>
    public bool IsDone { get; private set; }

    /// <summary>Why it found nothing; null otherwise.</summary>
    public Exception? Failure { get; private set; }

    /// <summary>What it has found, best first; empty until <see cref="IsDone"/>.</summary>
    /// <remarks>As many as <see cref="LookoutWishes.Places"/>, or fewer on a body too small for so many.</remarks>
    public IReadOnlyList<Lookout> Found => IsDone ? _found : [];

    /// <summary>How many places it has looked at on exact ground.</summary>
    public int Tried { get; private set; }

    /// <summary>Goes on. Call it once a Frame or Tick, before <see cref="BodyRegions.Integrate"/>, until it is done.</summary>
    /// <returns><see cref="IsDone"/>.</returns>
    [HotPath]
    public bool Step()
    {
        if (IsDone || _isLooking)
        {
            return IsDone;
        }

        if (_ground.CantBeLaidOut)
        {
            FailWithTheGround();
            return true;
        }

        // Rivers are laid out behind the map, a second or so later.
        if (!_hasBegun && (_ground.IsLaidOut || (_wishes.Kinds & LookoutKinds.Rivers) == 0))
        {
            _hasBegun = true;
            Begin();
        }

        if (_wants.Length == 0)
        {
            return false;
        }

        _ground.Want(_asks);
        foreach (var want in _wants)
        {
            if (_ground.StateOf(want.Node) == GroundState.Missing)
            {
                return false;
            }
        }

        LookBeside();
        return IsDone;
    }

    private void Begin() => Start(new LayOutWork(this));

    private void Start(ShortWork work) => _ground.Regions.Layouts.Enqueue(work, LookPriority, GenerationBand.Ground);

    // The places of the map one after another, until enough are good or as many were tried as the wishes allow.
    private void TryNext()
    {
        _wants = [];
        _found.Sort(Better);
        var promised = _next < _likely.Length ? _likely[_next].Look.Points : double.NegativeInfinity;

        // Past the last try it goes on only for as many places as were asked for that somebody can stand on: a place of the map may be under
        // water. There are a few dozen at most.
        var isOut = Tried >= _wishes.Tries && _found.Count(CanStand) >= _wishes.Places;
        var isEnough = _found.Count >= _wishes.Places && _found[_wishes.Places - 1].IsAsWished && _found[_wishes.Places - 1].Points >= _wishes.Enough * promised;
        if (isEnough || isOut || _next == _likely.Length)
        {
            End();
            return;
        }

        _wants = NodesAround(MiddleOf(_likely[_next]));

        // A search that takes the first good place would make this for nothing. One that wants the best tries them all, so their ground is made side by
        // side; they are still judged one after another, so the place found is the same.
        var tries = !double.IsPositiveInfinity(_wishes.Enough) ? 0 : Math.Min(Math.Min(Ahead, _wishes.Tries - Tried - 1), _likely.Length - _next - 1);
        _asks = tries <= 0 ? _wants : [.. _wants, .. Enumerable.Range(_next + 1, tries).SelectMany(k => NodesAround(MiddleOf(_likely[k]))).Select(want => want with { Priority = Priority - 1 })];
    }

    private void End()
    {
        // What wasn't found on exact ground is taken from the map, as long as no more is known of it.
        for (var k = _next; k < _likely.Length; k++)
        {
            _unchecked.Add(_likely[k].Look);
        }

        // The map can't tell that a place shows what was wished for: exact ground may differ.
        _unchecked.Sort(Better);
        var sure = _found.FindLastIndex(CanStand) + 1;
        _found.InsertRange(sure, _unchecked.Select(one => one with { IsAsWished = false }));
        if (_found.Count > _wishes.Places)
        {
            _found.RemoveRange(_wishes.Places, _found.Count - _wishes.Places);
        }

        if (_found.Count == 0)
        {
            Fail(new InvalidOperationException("The body has no place to look from."));
            return;
        }

        (IsDone, _wants, _asks, _seen, _looks, _likely) = (true, [], [], null, [], []);
    }

    private void FailWithTheGround() => Fail(new InvalidOperationException("The body's ground can't be laid out, so there is no place on it. The log says why."));

    private void Fail(Exception failure) => (Failure, IsDone, _wants, _asks) = (failure, true, [], []);

    private void LookBeside()
    {
        var exact = new List<(NodeId, FineSurface)>();
        foreach (var want in _wants)
        {
            if (_ground.TryGround(want.Node, out var surface))
            {
                exact.Add((want.Node, (FineSurface)surface));
            }
        }

        if (exact.Count == 0)
        {
            // It can't be made there.
            _unchecked.Add(_likely[_next++].Look);
            Tried++;
            TryNext();
            return;
        }

        _isLooking = true;
        Start(new BesideWork(this, _seen!.With([.. exact]), MiddleOf(_likely[_next])));
    }

    // All that is looked at around a place: every Node of one size that the square about it meets. Its points lie closer together than any such
    // Node is wide, near a cube's corner too, where they are narrowest.
    private GroundWant[] NodesAround(double3 place)
    {
        var reach = ReachBeside + _seen!.ExactReach + 200;
        var level = _ground.CoarsestLevel;
        while (level < NodeId.MaxLevel && Math.PI / 2 * _ground.Radius / (1L << (level + 1)) > 3 * reach)
        {
            level++;
        }

        const int Side = 6;
        var (east, north, nodes) = (new Compass(place).Way(0.25), new Compass(place).Way(0), new List<NodeId>());
        for (var k = 0; k < (Side + 1) * (Side + 1); k++)
        {
            var (x, y) = ((k % (Side + 1) * 2.0 / Side) - 1, (k / (Side + 1) * 2.0 / Side) - 1);
            nodes.Add(CubeSphere.NodeAt(SphereWays.Unit(place + (((east * x) + (north * y)) * (reach / _ground.Radius))), level));
        }

        return [.. nodes.Distinct().Select(node => new GroundWant(node, Priority))];
    }

    private bool CanStand(Lookout one) => one.IsExact && one.Sight.IsDry && one.Sight.Slope <= _wishes.SteepestGround;

    // Islands are narrow: they need a closer look to be found at all.
    private int WaysOfAGlance => _wishes.AsksForIslands ? 2 * GlanceWays : GlanceWays;

    private double ReachBeside => Math.Min(Beside, 0.02 * _ground.Radius);

    // On a river itself; elsewhere where the map's best place is.
    private static double3 MiddleOf(in (Lookout Look, Spot Spot) likely) => likely.Spot.River > 0 ? likely.Spot.Middle : likely.Look.Place;

    // Dry ones first, then those level enough to stand on, then those that show what was wished for, then by points, then, where none has light, by what they would have with it.
    private int Better(Lookout a, Lookout b)
    {
        var order = b.Sight.IsDry.CompareTo(a.Sight.IsDry);
        order = order != 0 ? order : (b.Sight.Slope <= _wishes.SteepestGround).CompareTo(a.Sight.Slope <= _wishes.SteepestGround);
        order = order != 0 ? order : b.IsAsWished.CompareTo(a.IsAsWished);
        order = order != 0 ? order : b.Points.CompareTo(a.Points);
        order = order != 0 ? order : _wishes.PointsOf(b.Sight with { Light = 1 }).CompareTo(_wishes.PointsOf(a.Sight with { Light = 1 }));
        return order != 0 ? order : (b.Place.X, b.Place.Y, b.Place.Z).CompareTo((a.Place.X, a.Place.Y, a.Place.Z));
    }

    private Lookout Best(SeenGround ground, List<double3> places, int ways)
    {
        var best = default(Lookout);
        for (var k = 0; k < places.Count; k++)
        {
            var look = ground.Look(places[k], _lights, _wishes, ways);
            best = k == 0 || Better(look, best) < 0 ? look : best;
        }

        return best;
    }

    // Looks at all spots in pieces, so that no Generation thread is held for long.
    private void LookOver(Spot[] spots, bool isFull)
    {
        (_spots, _looks) = (spots, new Lookout[spots.Length]);
        var atOnce = isFull ? SpotsAtOnceInFull : SpotsAtOnce;
        _left = (spots.Length + atOnce - 1) / atOnce;
        for (var from = 0; from < spots.Length; from += atOnce)
        {
            Start(new SpotsWork(this, from, Math.Min(atOnce, spots.Length - from), isFull));
        }
    }

    private void LandSpots(bool isFull)
    {
        if (--_left > 0 || IsDone)
        {
            return;
        }

        var order = Enumerable.Range(0, _spots.Length).ToArray();
        Array.Sort(order, (a, b) => Better(_looks[a], _looks[b]));
        if (!isFull)
        {
            LookOver([.. order.Take(Math.Max(MostInFull, 2 * _wishes.Tries)).Select(k => _spots[k])], isFull: true);
            return;
        }

        var apart = Math.Min(Apart, 0.05 * _ground.Radius) / _ground.Radius;
        var likely = new List<(Lookout Look, Spot Spot)>();
        foreach (var k in order)
        {
            if (likely.TrueForAll(other => (other.Look.Place - _looks[k].Place).Length() > apart))
            {
                likely.Add((_looks[k], _spots[k]));
            }
        }

        _likely = [.. likely];
        TryNext();
    }

    /// <summary>The map's ground, and where on it a look is worth it.</summary>
    private sealed class LayOutWork(LookoutSearch search) : ShortWork
    {
        private LookoutSearch _search = search;
        private MapShape? _shape = search._ground.Shape;
        private SeenGround? _seen;
        private Spot[] _spots = [];
        private bool _isLand;

        public override void Land()
        {
            if (Failure is { } failure)
            {
                _search.Fail(failure);
                return;
            }

            _search._seen = _seen;
            if (_isLand)
            {
                _search.LookOver(_spots, isFull: false);
                return;
            }

            // All sea: the shallowest, on whose surface somebody stands until something floats.
            foreach (var spot in _spots.AsSpan(0, Math.Min(_spots.Length, _search._wishes.Places)))
            {
                _search._found.Add(_seen!.Look(spot.Middle, _search._lights, _search._wishes));
            }

            _search.End();
        }

        public override void LetGo() => (_search, _shape, _seen) = (null!, null, null);

        protected override void Work()
        {
            _shape ??= new MapShape(_search._ground.Recipe, _search._ground.Coarse);
            _seen = new SeenGround(_search._ground, _shape);
            _spots = Spots.Of(_search._ground, _shape, _search._lights, _search._wishes, out _isLand);
        }
    }

    /// <summary>The best place of each of some spots, by the map.</summary>
    private sealed class SpotsWork(LookoutSearch search, int from, int count, bool isFull) : ShortWork
    {
        private LookoutSearch _search = search;

        public override void Land()
        {
            if (Failure is { } failure)
            {
                _search.Fail(failure);
                return;
            }

            _search.LandSpots(isFull);
        }

        public override void LetGo() => _search = null!;

        protected override void Work()
        {
            var (ground, places) = (_search._seen!, new List<double3>());
            for (var k = from; k < from + count; k++)
            {
                places.Clear();
                ref readonly var spot = ref _search._spots[k];
                Spots.PlacesIn(ground, _search._ground.Coarse.Grid, spot, isFull ? FullLooks : Glances, places);
                var look = _search.Best(ground, places, isFull ? SeenGround.Ways : _search.WaysOfAGlance);
                _search._looks[k] = spot.River > 0 ? _search._wishes.Rate(look with { Sight = look.Sight with { River = spot.River } }) : look;
            }
        }
    }

    /// <summary>The best place on exact ground at or beside one of the map.</summary>
    private sealed class BesideWork(LookoutSearch search, SeenGround ground, double3 middle) : ShortWork
    {
        private LookoutSearch _search = search;
        private SeenGround _ground = ground;
        private Lookout _best;

        public override void Land()
        {
            if (Failure is { } failure)
            {
                _search.Fail(failure);
                return;
            }

            _search._isLooking = false;
            _search._found.Add(_best);
            _search._next++;
            _search.Tried++;
            _search.TryNext();
        }

        public override void LetGo() => (_search, _ground) = (null!, null!);

        protected override void Work()
        {
            var reach = _search.ReachBeside / _ground.Radius;
            var (places, axes) = (new List<double3>(), new Compass(middle));
            Spots.Around(middle, reach, GlancesBeside, places);

            // A shore lies between places of which one is dry.
            for (var way = 0; way < 12; way++)
            {
                var heading = axes.Way(way / 12.0) * reach;
                for (var part = 0; part < 4; part++)
                {
                    Spots.AboveShore(_ground, middle + (heading * (part / 4.0)), middle + (heading * ((part + 1) / 4.0)), places);
                }
            }

            var glances = places.ConvertAll(place => _ground.Look(place, _search._lights, _search._wishes, _search.WaysOfAGlance));
            glances.Sort(_search.Better);
            _best = _search.Best(_ground, [.. glances.Take(FullLooksBeside).Select(look => look.Place)], SeenGround.Ways);
        }
    }
}
