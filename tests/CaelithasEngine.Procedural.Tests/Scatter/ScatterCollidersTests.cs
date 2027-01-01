using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Procedural.Tests.Scatter;

/// <summary>A Scatter's things are in the way where they are placed, as large and turned as they are.</summary>
public sealed class ScatterCollidersTests
{
    // Each tree is a ball at the end of an arm along its own +X, so its place, scale and turn all have to be right. Trees below the
    // smallest scale, the third variant and the bushes are not in the way. Nor are the rocks, whose maker fails: the trees still are.
    [Fact]
    public void Trees_AreInTheWay_WhereTheyArePlacedAndTurned()
    {
        const float Smallest = 1;
        var ground = ScatterTests.Ground;
        var scatter = new ScatterGenerator().Generate(ScatterTests.Meadow with { Radius = ground.Radius }, new GenContext(new GenScratch(0)));
        var node = CubeSphere.NodeAt(double3.Normalize(new double3(0.5, 0.7, 0.3)), scatter.Level);
        var placed = new ScatterChunk(scatter);
        var around = new ScatterGround();
        around.Build(ground, node);
        scatter.Place(around, placed);
        Assert.NotEmpty(placed.Layer(0).ToArray());

        var made = new int[2];
        Func<GenContext, PhysicsDescription> Ball(int variant) => _ =>
        {
            Interlocked.Increment(ref made[variant]);
            return new PhysicsDescription(0, default, capsules: [new CapsuleCollider(new Vector3(1, 1, 0), new Vector3(1, 1, 0), 0.3f)]);
        };

        static PhysicsDescription Broken(GenContext context) => throw new InvalidOperationException("This maker never works.");
        var log = Substitute.For<ILogger>();
        log.IsEnabled(default).ReturnsForAnyArgs(true);

        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });
        using var scene = new PhysicsScene(At(placed.Origin), Gravity.OnSurface(ground.Radius, 9.81));
        var colliders = scene.AddGround(ground, pool, new GroundColliderOptions
        {
            Sources = [new ScatterColliders(scatter, [new("rocks", [Broken, Broken]), new("trees", [Ball(0), Ball(1), null]) { SmallestScale = Smallest }], log)],
        });
        scene.AddCharacter(At(placed.Origin));
        Eventually.Until(() => scene.Advance(TimeSpan.Zero) == 0 && colliders.Readiness == Readiness.Placed, "the ground with its trees");

        // Somebody small, asked for right at each ball.
        var asked = new CharacterSettings { Height = 0.4f, Radius = 0.1f, StepHeight = 0.1f };
        var north = double3.Cross(placed.Up, placed.East);
        var (hits, open, others) = (0, 0, 0);
        foreach (var tree in placed.Layer(0))
        {
            var (sin, cos) = Math.SinCos(tree.Turn * 2 * Math.PI);
            var arm = (placed.East * cos) + (north * sin) + placed.Up;
            var ball = placed.Origin + new double3(tree.Position.X, tree.Position.Y, tree.Position.Z) + (arm * tree.Scale);
            var hasRoom = scene.HasRoom(At(ball - (placed.Up * 0.2)), asked);
            if (tree.Variant < 2 && tree.Scale >= Smallest)
            {
                Assert.False(hasRoom, $"The tree at {tree.Position} isn't in the way.");
                hits++;
            }
            else
            {
                others++;
                open += hasRoom ? 1 : 0;
            }
        }

        // Another tree's ball may be there by chance, but seldom.
        Assert.True(hits > 10 && others > 10 && open > 0.8 * others, $"{hits} in the way, {open} of {others} others not.");

        // Each once, however many of it stand on however many chunks, and only what occurs: a stand's Light Context may leave one out.
        Assert.All(made, times => Assert.InRange(times, 0, 1));
        Assert.All(placed.Layer(0).ToArray().Where(tree => tree.Variant < 2 && tree.Scale >= Smallest), tree => Assert.Equal(1, made[tree.Variant]));

        // Once for each of the two variants, however many chunks want them.
        Assert.Equal(2, log.ReceivedCalls().Count(call => call.GetMethodInfo().Name == nameof(ILogger.Log)));
    }

    // Who walks up a slope and over slabs that lie along it steps on them as they lie, and goes on: nobody hangs at an edge.
    [Fact]
    public void Slabs_ThatLieAlongTheSlope_CarryWhoWalksOverThem()
    {
        var ground = ScatterTests.Ground;
        var slab = RockRecipe.From(RockShape.Slab, Seed.From(1));
        var layer = new ScatterLayer("slabs", 2.5) { MaxSlope = 35, Sink = 0.08, Footprints = [0.52], Lean = [1] };
        var scatter = new ScatterGenerator().Generate(new ScatterRecipe(Seed.From(7), ground.Radius, [layer]), new GenContext(new GenScratch(0)));
        var (placed, around) = (new ScatterChunk(scatter), new ScatterGround());

        // The slab that leans most of those with room round them in the Node.
        around.Build(ground, ScatterTests.Centre("interior"));
        scatter.Place(around, placed);
        var middle = placed.Layer(0).ToArray().Select((instance, i) => (Place: new double3(instance.Position.X, instance.Position.Y, instance.Position.Z), Axis: placed.AxisOf(0, i)))
            .Where(one => one.Place.Length() < 25).MinBy(one => double3.Dot(one.Axis, placed.Up));
        var up = placed.Up;
        var uphill = double3.Normalize((up * double3.Dot(middle.Axis, up)) - middle.Axis);
        uphill = double3.Normalize(uphill - (up * double3.Dot(uphill, up)));
        Assert.True(Math.Acos(double3.Dot(middle.Axis, up)) > 0.1, "No slab leans.");

        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });
        var slabAt = placed.Origin + middle.Place;
        using var scene = new PhysicsScene(At(slabAt), Gravity.OnSurface(ground.Radius, 9.81));
        var colliders = scene.AddGround(ground, pool, new GroundColliderOptions { Sources = [new ScatterColliders(scatter, [new("slabs", [context => new RockColliderGenerator().Generate(slab, context)])])] });
        var from = double3.Normalize(slabAt - (uphill * 5));
        var walker = scene.AddCharacter(At(from * (ground.Radius + ground.Sample(from).Height + 0.5)), new CharacterSettings { WalkSpeed = 1.5f });
        var (stoodOnIt, flat, slowest) = (0, 0.0, double.MaxValue);
        for (var i = 0; i < 9 * PhysicsScene.StepsPerSecond; i++)
        {
            Eventually.Until(() => scene.Advance(TimeSpan.Zero) == 0 && colliders.Readiness == Readiness.Placed, "the ground with its slabs");
            walker.Input = i < 40 ? default : new CharacterInput { Move = uphill };
            var before = double3.Dot(walker.Position.Offset, uphill);
            scene.Step();
            slowest = i < 100 ? double.MaxValue : Math.Min(slowest, (double3.Dot(walker.Position.Offset, uphill) - before) * PhysicsScene.StepsPerSecond);

            // Right over its middle they stand on its top, which is square to its axis.
            var place = walker.Position.Offset - slabAt;
            var level = place - (up * double3.Dot(place, up));
            if (level.Length() < 0.25)
            {
                stoodOnIt += place.Length() > 0.1 && walker.Footing == Footing.Ground ? 1 : 0;
                flat = Math.Max(flat, double3.Dot(walker.GroundNormal, middle.Axis));
            }
        }

        Assert.True(stoodOnIt > 5, $"They stood on the slab for {stoodOnIt} steps.");
        Assert.True(flat > 0.98, $"The slab's top is {Math.Acos(flat):F2} from its axis.");
        Assert.True(slowest > 0.15, $"They slowed down to {slowest:F2} m/s at an edge.");
    }

    private static UniversePosition At(double3 place) => new(default, place);
}
