using System.Diagnostics.CodeAnalysis;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// Exact ground asked for in time: whoever moves finds it made, over every kind of border and at every speed the design
/// names, and when solving is too slow for that, a game goes on and says that the ground isn't there.
/// </summary>
[Collection(SerialTests.Name)]
public sealed class GroundAheadTests
{
    // From the middle of a region over a border inside a face, a region's corner, a cube edge and a cube corner, at a
    // glider's speed and in low orbit, on Earth's size and on small moons'. W5c gives the solves at a corner 6 s; here they
    // get 10 s each, one after another, and 2 s where the regions are only 4 km wide. With 40 s each, low orbit is too fast: the ground comes late, and until then
    // nobody is told that it is there.
    [Theory]
    [InlineData(6_371_000, 40, 10, false)]
    [InlineData(6_371_000, 7_700, 10, false)]
    [InlineData(6_371_000, 7_700, 40, true)]
    [InlineData(200_000, 40, 10, false)]
    [InlineData(200_000, 240, 10, false)]
    [InlineData(BodyRecipe.MinRadius, 40, 2, false)]
    public void Wants_OnTheWayOverABorder_HaveTheGroundMadeInTime_OrItIsntPlaced(double radius, double speed, double seconds, bool isLate)
    {
        var late = 0;
        var wants = new GroundWant[GroundAhead.MostWants];
        foreach (var (s, t) in ((double, double)[])[(0.25, 0.18), (0.25, 0.25), (0, 0.18), (0, 0)])
        {
            var ground = new SlowGround(radius, seconds);
            var from = CubeSphere.Direction(0, 0.1875, 0.1875);
            var border = CubeSphere.Direction(0, s, t);
            var axis = Unit(double3.Cross(from, border));
            var ahead = double3.Cross(axis, from);
            var arc = Math.Acos(double3.Dot(from, border)) * 1.6;
            var step = Math.Clamp(1_000 / speed, 0.2, 20);
            var isFirst = true;
            for (var angle = 0.0; angle < arc; angle += speed * step / radius)
            {
                var up = (from * Math.Cos(angle)) + (ahead * Math.Sin(angle));
                var who = new GroundAhead(up * (radius * 1.02)) { Velocity = double3.Cross(axis, up) * (speed * 1.02) };
                var count = who.Wants(ground, wants);
                ground.Go(wants.AsSpan(0, count), isFirst ? 1_000 : step);
                isFirst = false;

                var isPlaced = who.ReadinessIn(ground) == Readiness.Placed;
                late += isPlaced ? 0 : 1;
                if (isPlaced)
                {
                    foreach (var place in Around(up, 2_000 / radius))
                    {
                        Assert.Equal(GroundState.Exact, ground.StateOf(CubeSphere.NodeAt(place, 20)));
                    }
                }
            }
        }

        Assert.Equal(isLate, late > 0);
    }

    // At any place, height and speed, on any body: all ground near the way is named, the near reach ahead of all else, no
    // Node twice for either, and never more than there is room for.
    [Fact]
    public void Wants_AnywhereAtAnySpeed_NameAllGroundNearTheWay_AndTheNearReachFirst()
    {
        var random = new Random(6);
        var wants = new GroundWant[GroundAhead.MostWants];
        var most = 0;
        for (var n = 0; n < 2_000; n++)
        {
            var radius = BodyRecipe.MinRadius * Math.Pow(BodyRecipe.MaxRadius / BodyRecipe.MinRadius, random.NextDouble());
            var ground = new SlowGround(radius, 1);
            var up = Unit(Direction(random));
            // Every third goes straight up or down, where rounding leaves a direction that means nothing.
            var velocity = (n % 3) switch { 0 => up, 1 => -up, _ => Direction(random) } * Math.Pow(10, (random.NextDouble() * 7) - 1);
            var height = 1 + random.NextDouble();
            var side = radius * Math.PI / 2 / (1 << ground.CoarsestLevel);
            var near = n % 2 == 0 ? Math.Min(2_000, side) : side * random.NextDouble();
            var who = new GroundAhead(up * (radius * height)) { Velocity = velocity, NearReach = near };
            var named = wants.AsSpan(0, who.Wants(ground, wants)).ToArray();
            most = Math.Max(most, named.Length);

            Assert.Equal(named.Length, named.Select(want => (want.Node, want.Priority == 0)).Distinct().Count());
            foreach (var place in Around(up, near / radius))
            {
                Assert.Contains(named, want => want.Priority == 0 && CubeSphere.NodeAt(place, want.Node.Level) == want.Node);
            }

            var along = velocity - (up * double3.Dot(velocity, up));
            var angle = Math.Min(along.Length() / height * 20, side) / radius * random.NextDouble();
            var later = along.Length() > 1e-6 * velocity.Length() ? (up * Math.Cos(angle)) + (Unit(along) * Math.Sin(angle)) : up;
            foreach (var place in Around(later, (near + (side / 8)) / radius))
            {
                Assert.Contains(named, want => want.Priority < 0 && CubeSphere.NodeAt(place, want.Node.Level) == want.Node);
            }

            // What is farther off is less urgent, and more so for whoever is faster.
            var ahead = named.Where(want => want.Priority < 0).OrderBy(want => CubeSphere.Bounds(want.Node, radius, default).DistanceTo(up * radius)).ToArray();
            Assert.Equal(ahead.OrderByDescending(want => want.Priority).Select(want => want.Priority), ahead.Select(want => want.Priority));
            Assert.True(CubeSphere.Bounds(ahead[^1].Node, radius, default).DistanceTo(up * radius) < near + 2 || ahead[0].Priority > ahead[^1].Priority);
            var fast = wants.AsSpan(0, (who with { Velocity = along * 1e6 }).Wants(ground, wants)).ToArray().ToDictionary(want => (want.Node, want.Priority == 0), want => want.Priority);
            Assert.True(!fast.TryGetValue((ahead[^1].Node, false), out var sooner) || sooner >= ahead[^1].Priority);
            Assert.Equal(GroundState.Missing, who.StateIn(ground));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{most} Nodes at most");
    }

    // A server whose solves don't end: every Tick runs, nobody is told that they can land, and once the solves end, they can.
    [Fact]
    public void Game_WhoseSolvesAreSlow_TicksOn_AndIsPlacedOnceTheyEnd()
    {
        using var gate = new ManualResetEventSlim();
        var landing = new LandingFeature(gate);
        using var host = TestHost.Start(builder => builder.Use(landing));
        Eventually.Until(
            () =>
            {
                host.Authority.RunTicks(1);
                return landing.HasStarted;
            },
            "a solve runs");
        var before = host.Authority.TicksRun;

        host.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(before + (30L * host.Authority.TicksPerSecond), host.Authority.TicksRun);
        Assert.All(landing.Told, readiness => Assert.Equal(Readiness.None, readiness));
        gate.Set();
        Eventually.Until(
            () =>
            {
                host.Authority.RunTicks(1);
                return landing.Told[^1] == Readiness.Placed;
            },
            "the landing place is there");
        Assert.True(landing.HasGround);
    }

    [Fact]
    public void Ahead_OutsideItsRange_ThrowsNamingIt()
    {
        var place = new double3(1, 0, 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GroundAhead(default(double3)));
        Assert.Contains("no place", Assert.Throws<InvalidOperationException>(() => default(GroundAhead).StateIn(new SlowGround(6_371_000, 1))).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GroundAhead(place) { Velocity = new double3(double.NaN, 0, 0) });
        Assert.Throws<ArgumentOutOfRangeException>(() => new GroundAhead(place) { NearReach = 0 });
        Assert.Contains("MostWants", Assert.Throws<ArgumentException>(() => new GroundAhead(place).Wants(new SlowGround(6_371_000, 1), new GroundWant[3])).Message, StringComparison.Ordinal);
    }

    private static double3 Unit(double3 v) => v / v.Length();

    private static double3 Direction(Random random)
    {
        while (true)
        {
            var v = new double3((2 * random.NextDouble()) - 1, (2 * random.NextDouble()) - 1, (2 * random.NextDouble()) - 1);
            if (v.Length() is > 0.1 and < 1)
            {
                return Unit(v);
            }
        }
    }

    // A place, and twelve on a circle a little under the angle around it.
    private static IEnumerable<double3> Around(double3 up, double angle)
    {
        yield return up;
        var side = Unit(double3.Cross(up, Math.Abs(up.X) < 0.5 ? new double3(1, 0, 0) : new double3(0, 1, 0)));
        var other = double3.Cross(up, side);
        for (var k = 0; k < 12; k++)
        {
            var (sin, cos) = Math.SinCos(k * Math.PI / 6);
            yield return Unit((up * Math.Cos(angle * 0.999)) + (((side * cos) + (other * sin)) * Math.Sin(angle * 0.999)));
        }
    }

    // A body's Bake Regions as they are cut, solved one after another, each in the same time, the most urgent first.
    private sealed class SlowGround(double radius, double seconds) : IExactGround
    {
        private readonly BakeRegions _cut = new(256);
        private readonly HashSet<int> _solved = [];
        private double _left;

        public double Radius => radius;

        public int CoarsestLevel => _cut.NodeOf(0).Level;

        public GroundState StateOf(NodeId node) => _cut.Needs(node).All(_solved.Contains) ? GroundState.Exact : GroundState.Missing;

        public bool TryGround(NodeId node, [NotNullWhen(true)] out ISurface? ground) => throw new NotSupportedException();

        public void Go(ReadOnlySpan<GroundWant> wants, double time)
        {
            var needed = new Dictionary<int, float>();
            foreach (var (node, priority) in wants)
            {
                foreach (var region in _cut.Needs(node))
                {
                    needed[region] = Math.Max(priority, needed.GetValueOrDefault(region, float.MinValue));
                }
            }

            var open = needed.Where(need => !_solved.Contains(need.Key)).OrderByDescending(need => need.Value).ThenBy(need => need.Key).ToArray();
            _left = open.Length == 0 ? 0 : _left + time;
            foreach (var (region, _) in open)
            {
                if (_left < seconds)
                {
                    return;
                }

                _left -= seconds;
                _solved.Add(region);
            }

            _left = 0;
        }
    }

    // Asks for the ground of a landing place each Tick and notes what it would tell a player.
    private sealed class LandingFeature(ManualResetEventSlim gate) : Feature, ITickSystem, IDisposable
    {
        private readonly BodyRecipe _recipe = new() { Seed = 47 };
        private readonly GatedStage _stage = new(gate);
        private readonly GroundWant[] _wants = new GroundWant[GroundAhead.MostWants];
        private BodyRegions? _regions;
        private BodyGround? _ground;

        public override string UseCall => "UseLanding()";

        public List<Readiness> Told { get; } = [];

        public bool HasStarted => _stage.HasStarted;

        public bool HasGround => _ground!.TryGround(CubeSphere.NodeAt(Landing.Position, 12), out _);

        private GroundAhead Landing => new(CubeSphere.Direction(0, 0.3, 0.3) * _recipe.Radius);

        public void Tick(in TickContext tick)
        {
            _ground!.Want(_wants.AsSpan(0, Landing.Wants(_ground, _wants)));
            _regions!.Integrate();
            Told.Add(Landing.ReadinessIn(_ground));
        }

        public void Dispose() => _regions?.Dispose();

        protected override void Start(GameContext game)
        {
            _regions = new BodyRegions(game.Generation, cache: null, logger: null, game.Time, [new RegionHeightStage(), _stage]);
            _ground = _regions.Of(_recipe, BodyBakes.BakeNow(_recipe, 64, new GenScratch(1 << 20)), 1);
            game.Authority.Add(this);
        }
    }

    private sealed class GatedStage(ManualResetEventSlim gate) : RegionStage<NoParameters>
    {
        private volatile bool _hasStarted;

        public bool HasStarted => _hasStarted;

        public override string Id => "gated";

        public override int Version => 1;

        protected override NoParameters Read(BodyInput body) => default;

        protected override ChangeLimit Limit(NoParameters parameters) => default;

        protected override BodyMap Run(NoParameters parameters, RegionStageInput input, GenContext context)
        {
            _hasStarted = true;
            while (!gate.IsSet)
            {
                context.PausePoint();
                Thread.Yield();
            }

            return new BodyMap(input.Grid);
        }
    }
}
