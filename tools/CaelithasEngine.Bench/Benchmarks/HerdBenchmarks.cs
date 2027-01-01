using System.Runtime.CompilerServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Gameplay.Movement;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// What a Tick costs a member of a herd (<see cref="Herd"/>): <c>Gameplay.HerdMemberOf8</c> and <c>Gameplay.HerdMemberOf100</c>, and <c>Fleeing</c> from something that stays behind them, on ground
/// with a round thing every 17 m. Each looks at all others, so one of a hundred costs more; a Tick of all is that many times it.
/// </summary>
internal sealed class HerdMembers(int members, bool flees = false) : Benchmark
{
    private const int Ticks = 100;

    private readonly Frightening[] _behind = new Frightening[1];
    private Herd _herd = null!;
    private FlatMap _map = null!;

    public override string Name => $"Gameplay.HerdMemberOf{members}{(flees ? "Fleeing" : "")}";

    public override int OperationsPerInvoke => Ticks * members;

    public override void Setup(BenchContext context)
    {
        var ground = new Stones();
        _map = ground.Map;
        var plan = new HerdPlan
        {
            Near = 3,
            Habits =
            [
                new("graze") { Seconds = (4, 11) },
                new("step on") { Seconds = (4, 8), Pace = 0.3, Metres = (0.7, 1.8) },
                new("walk on") { Seconds = (10, 25), Weight = 0.1, Catching = 4, Pace = 0.75, Metres = (5, 11) },
                new("run") { Seconds = 5, Weight = 0, Pace = 2.6, Metres = 10 },
            ],
            Shy = [new("dog") { Notices = 30, Noticing = "graze", Flees = 25, Fleeing = "run", Safe = 40 }],
        };
        _herd = new Herd(plan, ground, default, Seed.From(7));
        for (var i = 0; i < members; i++)
        {
            _herd.Add(new SteeringPlan(0.8, 1.3), ground.Map.Standing(new double2(((i % 10) - 4.5) * 4, ((i / 10) - 4.5) * 4), new double2(1, 0)));
        }
    }

    public override void Invoke()
    {
        for (var i = 0; i < Ticks; i++)
        {
            // It keeps up with them, 15 m behind, so that they never feel safe.
            if (flees)
            {
                _behind[0] = new Frightening(0, _map.PlaceAt(_herd.Members[0].Course.Direction) + new double2(-15, 0), 3);
            }

            _herd.Tick([], flees ? _behind : [], 1.0 / 30);
        }
    }

    private sealed class Stones : IOpenGround
    {
        public FlatMap Map { get; } = new(new double3(1, 0.4, 0.3), 200_000);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public double RoomAt(double2 place)
        {
            var x = place.X - 8.5 - (17 * Math.Round((place.X - 8.5) / 17));
            var y = place.Y - 8.5 - (17 * Math.Round((place.Y - 8.5) / 17));
            return Math.Max(0, Math.Sqrt((x * x) + (y * y)) - 0.5);
        }
    }
}
