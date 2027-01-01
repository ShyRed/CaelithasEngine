using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Gameplay.Movement;
using CaelithasEngine.Physics;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Gameplay.Tests;

/// <summary>Somebody steers a long body by its paces, seen by how the body goes in its Physics Scene.</summary>
public sealed class PacesTests
{
    private static readonly double3 North = new(0, 0, 1);

    // A horse with three paces and a hand cart with one. A tap goes a pace faster, and not past the last; one back goes slower; it slows down for a sharp bend and is fast again after it; without a way it stops. It is the same at 30 and at
    // 240 Frames a second.
    [Theory]
    [InlineData("horse")]
    [InlineData("cart")]
    public void Steer_ByTaps_GoesThePacesAndStops(string kind)
    {
        float[] speeds = kind == "horse" ? [1.5f, 3.3f, 4.5f] : [1.2f];
        var settings = kind == "horse" ? new LongBodySettings { Will = 0.7f } : new LongBodySettings { Length = 2.4f, Radius = 0.55f, Height = 1.1f, StepHeight = 0.15f, Pivot = -0.3f, TopSpeed = 1.6f };
        var (slow, fast) = (Ride(30), Ride(240));
        Assert.InRange(double3.Distance(slow, fast), 0, 0.15);

        double3 Ride(int rate)
        {
            using var scene = Hall();
            var (body, paces) = (scene.AddLongBody(new UniversePosition(default, default), North, settings), new Paces(new PacePlan([.. speeds])));
            Go(North, 3);
            Assert.Equal(speeds[0], body.Speed, 0.01);
            for (var pace = 1; pace <= speeds.Length; pace++)
            {
                paces.Faster();
                Go(North, 3);
                Assert.Equal(speeds[Math.Min(pace, speeds.Length - 1)], body.Speed, 0.01);
            }

            var east = new double3(1, 0, 0);
            Go(east, 0.5);
            Go(east, 5);
            Assert.InRange(double3.Dot(body.Heading, east), 0.99, 1);
            Assert.Equal(speeds[^1], body.Speed, 0.01);
            if (speeds.Length > 1)
            {
                paces.Slower();
                Go(east, 3);
                Assert.Equal(speeds[^2], body.Speed, 0.01);
            }

            // Without a way it stops straight on, wherever its rider looks.
            var faces = body.Heading;
            Go(default, 4);
            Assert.InRange(double3.Dot(body.Heading, faces), 0.9999, 1.0001);
            Assert.Equal(0, body.Speed, 1e-6);
            Assert.Equal(0, paces.Pace);
            return body.Position.Offset;

            void Go(double3 way, double seconds)
            {
                for (var i = 0; i < seconds * rate; i++)
                {
                    body.Input = paces.Steer(way, body.Heading);
                    scene.Advance(TimeSpan.FromSeconds(1.0 / rate));
                }
            }
        }
    }

    // At a trot its rider holds what lets them look freely and looks back over the shoulder by 150 degrees, with ahead still held: it goes on as it went. They let go and the view comes back: it doesn't swing either. Then the way is where they
    // look again. To a side it turns from where it faces, also while they look back.
    [Fact]
    public void WayOf_LookingBackFreely_KeepsTheWayUntilTheViewIsBack()
    {
        using var scene = Hall();
        var (body, paces, sight) = (scene.AddLongBody(new UniversePosition(default, default), North, new LongBodySettings { Will = 0.7f }), new Paces(new PacePlan([1.5f, 3.3f])) { Pace = 2 }, new SightSteering());
        var (looks, most) = (0.0, 0.0);
        Go(2, 0, isFree: false);
        Go(0.4, 150 / 0.4, isFree: true);
        Go(2, 0, isFree: true);
        Assert.Equal(150, looks, 1.0);
        for (var i = 0; i < 120; i++)
        {
            // As a camera comes round to where the body faces, and only as long as it is asked to.
            looks += sight.ComesBack ? -looks * 0.08 : 0;
            Go(1 / 60.0, 0, isFree: false);
        }

        Assert.False(sight.IsFree);
        Assert.InRange(looks, 0, 3.1);
        Assert.InRange(most, 0, 3.1);
        Assert.Equal(3.3, body.Speed, 0.05);

        Go(0.2, 400, isFree: true);
        Go(1.5, 0, isFree: true, right: 1);
        var turned = Facing();
        Assert.InRange(turned, 20, 180);
        Go(2, 0, isFree: true);
        Assert.InRange(Facing(), turned - 1, turned + 40);

        void Go(double seconds, double turns, bool isFree, float right = 0)
        {
            for (var i = 0; i < Math.Round(seconds * 60); i++)
            {
                looks += turns / 60;
                var (sin, cos) = Math.SinCos(looks * Math.PI / 180);
                body.Input = paces.Steer(sight.WayOf(new float2(right, 1), new double3(-sin, -0.1, cos), body.Heading, new double3(0, 1, 0), isFree), body.Heading);
                scene.Advance(TimeSpan.FromSeconds(1 / 60.0));
                most = right == 0 ? Math.Max(most, Facing()) : most;
            }
        }

        double Facing() => Math.Acos(Math.Clamp(double3.Dot(body.Heading, North), -1, 1)) * 180 / Math.PI;
    }

    // While somebody gets on it stands, whatever the player's keys say and however near a tree is that its will would rather be off from, and forgets the pace it had.
    [Fact]
    public void Steer_WhileItIsToStand_StaysWhereItIs()
    {
        using var scene = Hall();
        scene.AddStatic(new PhysicsDescription(0, default, capsules: [new CapsuleCollider(new Vector3(0, 0, 0), new Vector3(0, 5, 0), 0.25f)]), new UniversePosition(default, new double3(0.7, 0, 1.2)));
        var (body, paces) = (scene.AddLongBody(new UniversePosition(default, default), North, new LongBodySettings { Will = 1 }), new Paces(new PacePlan([1.5f, 3.3f])) { Pace = 2, Stands = true });
        scene.Advance(TimeSpan.FromSeconds(0.1));
        var (place, heading) = (body.Position.Offset, body.Heading);
        for (var i = 0; i < 240; i++)
        {
            body.Input = paces.Steer(new double3(1, 0, 0), body.Heading);
            scene.Advance(TimeSpan.FromSeconds(1 / 60.0));
        }

        Assert.InRange(double3.Distance(place, body.Position.Offset), 0, 0.001);
        Assert.InRange(double3.Dot(heading, body.Heading), 0.99999, 1.00001);
        Assert.Equal(0, paces.Pace);
    }

    // A stick that is tilted further and further goes through all paces, and a hand that trembles at the border of two doesn't change between them.
    [Fact]
    public void TiltTo_FurtherAndBack_TakesEachPaceOnce()
    {
        var (paces, taken) = (new Paces(new PacePlan([1.5f, 3.3f, 4.5f])), new List<int> { 0 });
        for (var i = 0; i <= 400; i++)
        {
            paces.TiltTo((i <= 200 ? i / 200.0 : (400 - i) / 200.0) + (i % 2 == 0 ? 0.02 : 0));
            if (paces.Pace != taken[^1])
            {
                taken.Add(paces.Pace);
            }
        }

        Assert.Equal([0, 1, 2, 3, 2, 1, 0], taken);
    }

    private static PhysicsScene Hall()
    {
        var scene = new PhysicsScene(new UniversePosition(default, default), Gravity.Uniform(new double3(0, -9.81, 0)));
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, -1, 0), Quaternion.Identity, new Vector3(200, 1, 200))]), new UniversePosition(default, default));
        return scene;
    }
}
