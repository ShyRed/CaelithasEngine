using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Somebody walks to a seat and gets onto it, moved and turned as a game does it.</summary>
public sealed class SeatWalkTests
{
    private const double Radius = 6_371_000;
    private static readonly ISurface Level = new HillySurface(Radius, height: 0, length: 20);

    // To a bench and turned with the back to it, to a saddle from beside it and from behind: they get on as soon as they face as they should, onto a bench once their feet are still, and not because a time limit lets them, at any rate of Frames.
    [Theory]
    [InlineData("bench", 60)]
    [InlineData("saddle", 30)]
    [InlineData("saddle", 60)]
    [InlineData("saddle from behind", 144)]
    public void Frame_OnceTheyAreThere_GetsThemOnWithoutWaiting(string what, int rate)
    {
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)), new GenContext(new GenScratch(0)));
        var isBench = what == "bench";
        var seat = isBench ? new Seat(System.Numerics.Vector3.Zero, -System.Numerics.Vector3.UnitZ) : new Seat(System.Numerics.Vector3.Zero)
        {
            Feet = [new(0.35f, -0.67f, 0.07f), new(-0.35f, -0.67f, 0.07f)], Ball = 0.06f,
            Exits = [new SeatExit(new(0.68f, -1.5f, -0.06f), new(-1, 0, 0.45f)) { Over = new SeatOver(0.1f, 0.3f) }, new SeatExit(new(-0.68f, -1.5f, -0.06f), new(1, 0, 0.45f)) { Over = new SeatOver(0.1f, 0.3f) }],
        };
        var walk = new SeatWalk(new Seated(human.Skeleton, human.Names, seat));
        var (place, axes, driver) = (new double3(0, Radius + (isBench ? 0.4 : 1.5), 0), doubleQuat.Identity, new GaitDriver(human.Skeleton, human.Gait));
        var feet = On(isBench ? new double3(0.8, Radius, -1.6) : what == "saddle" ? new double3(2.2, Radius, 0.3) : new double3(0.4, Radius, -2.4));
        var (heading, turning, velocity, there, step) = (new double3(0, 0, 1), 0.0, default(double3), -1, 1.0 / rate);
        Assert.True(walk.Begin(walk.Nearest(feet, place, axes, Level)));
        for (var frame = 0; frame < 10 * rate; frame++)
        {
            var goes = walk.Frame(feet, heading, place, axes, step, Level) ?? default;
            there = there < 0 && walk.Faces is not null ? frame : there;
            if (walk.Seated.IsActive)
            {
                Assert.InRange((frame - there) * step, 0, isBench ? 1.5 : 0.6);
                return;
            }

            var change = (goes * 1.4) - velocity;
            velocity += change * Math.Min(1, 12 * step / Math.Max(change.Length(), 1e-9));
            feet = On(feet + (velocity * step));
            var up = feet * (1 / feet.Length());
            var wanted = walk.Faces ?? (velocity.Length() > 0.1 ? velocity : heading);
            turning += ((64 * Math.Atan2(double3.Dot(double3.Cross(heading, wanted), up), double3.Dot(heading, wanted))) - (16 * turning)) * step;
            heading = (heading * Math.Cos(turning * step)) + (double3.Cross(up, heading) * Math.Sin(turning * step));
            heading -= up * double3.Dot(heading, up);
            heading *= 1 / heading.Length();
            driver.Advance(Level, new CreatureMotion(up, heading, double3.Dot(velocity, heading), turning), step);
            walk.Look(driver.Pose, step);
        }

        Assert.Fail("They never got on.");

        static double3 On(double3 at) => at * (Radius / at.Length());
    }
}
