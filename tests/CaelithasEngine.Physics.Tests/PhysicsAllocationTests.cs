using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Physics.Tests;

/// <summary>A step of a scene allocates nothing, whatever its Characters do.</summary>
[Collection(SerialTests.Name)]
public sealed class PhysicsAllocationTests
{
    [Fact]
    public void Steps_WithWalkersOnGroundAndAgainstAWall_AllocateNothing()
    {
        const double Radius = 6_371_000;
        var body = TestGround.Rolling(Radius, 0.2);
        var spawn = new double3(0, Radius + 3, 0);
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 2, Priority = ThreadPriority.Normal });
        using var scene = new PhysicsScene(new UniversePosition(default, spawn), Gravity.OnSurface(Radius, 9.81));
        var ground = scene.AddGround(body, pool);
        var wall = new PhysicsDescription(0, default, boxes: [new BoxCollider(default, Quaternion.Identity, new Vector3(1, 5, 20))]);
        scene.AddStatic(wall, new UniversePosition(default, spawn + new double3(4, 0, 0)));
        var gate = scene.AddMoving(wall, new UniversePosition(default, spawn - new double3(4, 0, 0)));
        for (var i = 0; i < 4; i++)
        {
            scene.AddCharacter(new UniversePosition(default, spawn + new double3(0, 0, 2 * i)));
        }

        Eventually.Until(
            () =>
            {
                scene.Advance(TimeSpan.FromMilliseconds(16));
                return ground.Readiness == Readiness.Placed;
            },
            "the ground around the Characters");
        var steps = 0;
        Allocations.AssertNone(() =>
        {
            steps++;
            for (var i = 0; i < scene.Characters.Length; i++)
            {
                scene.Characters[i].Input = new CharacterInput { Move = new double3(steps % 240 < 120 ? 1 : -1, 0, 0.1), Run = i % 2 == 0, Jump = steps % 90 == 0 };
            }

            gate.MoveTo(new UniversePosition(default, spawn - new double3(4 + Math.Sin(steps * 0.02), 0, 0)), new doubleQuat(0, Math.Sin(steps * 0.01), 0, Math.Cos(steps * 0.01)));
            scene.Advance(TimeSpan.FromMilliseconds(16));
            scene.CastSphere(scene.Characters[0].Position, new double3(0, 1, -3), 0.2);
            scene.Shift(new double3(0.5, 0, 0));
        }, runs: 600);
    }
}
