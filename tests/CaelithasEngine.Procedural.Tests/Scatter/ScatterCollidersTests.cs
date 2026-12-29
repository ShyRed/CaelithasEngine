using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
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

    private static UniversePosition At(double3 place) => new(default, place);
}
