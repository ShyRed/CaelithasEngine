using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Animation.Tests;

/// <summary>How bodies hold themselves while their feet slide, on two legs and on four.</summary>
public sealed class SlideStanceTests
{
    private const double Radius = 6_371_000;
    private const double Frame = 1.0 / 60;

    // A body stands, slides faster and faster for three seconds, is stopped at once, and stands again. Meanwhile its soles are on the ground, its hips are lower the faster it goes, it leans back against the slide, and a person has one
    // side ahead where a body on four legs faces the way it goes. Nothing jumps but what its knees take up.
    [Theory]
    [InlineData("person", 0)]
    [InlineData("person", 30)]
    [InlineData("person", 55)]
    [InlineData("stone", 0)]
    [InlineData("stone", 55)]
    [InlineData("hind", 40)]
    public void Apply_WhileFeetSlide_BracesTheBodyOnTheGround(string body, double degrees)
    {
        var (skeleton, names, gait, plan) = Body(body);
        var (ground, driver, slide) = (new SlopeSurface(Radius, degrees, 200), new GaitDriver(skeleton, gait), new SlideStance(skeleton, names, plan));
        var states = new BodyStates<double>(skeleton, names);
        var (goes, slides) = (states.Add("goes"), states.AddPosed("slides", standsOnGround: true));
        goes.To(slides, static (in double speed) => speed > 0.5, 0.3);
        slides.To(goes, static (in double speed) => speed < 0.2, 0.35);

        var length = skeleton.Legs.Average(leg => skeleton.Bones[leg.Upper].Position.Y - leg.Sole.Y);
        var falls = degrees * Math.PI / 180;
        var (way, along, speed, heading) = (new double3(0, -Math.Sin(falls), Math.Cos(falls)), 30.0, 0.0, new double3(0.1, 0, 0.995));
        var (hips, went, least, seen) = (default(double3), default(double3), double.PositiveInfinity, new List<string>());
        var (jump, off, offs, slow, fast) = ((Most: 0.0, At: 0.0), 0.0, (Leg: 0, At: 0.0), 0.0, 0.0);
        for (var frame = 0; frame < 6 / Frame; frame++)
        {
            var time = frame * Frame;
            speed = time is > 1 and < 4 ? speed + (1.5 * Frame) : 0;
            along += speed * Frame;
            var up = new double3(0, Radius, 0) + (way * along);
            up /= up.Length();
            var state = states.Advance(speed, Frame);
            var pose = driver.Pose;
            if (state == slides)
            {
                if (states.HasChanged)
                {
                    slide.Begin();
                }

                heading += (slide.Faces(up, heading, way * speed) - heading) * (6 * Frame);
                pose.PutAt(up * (Radius + ground.Sample(up).Height), heading);
                slide.Apply(pose, ground, way * speed, Frame);
            }
            else
            {
                if (states.HasChanged)
                {
                    driver.GoOnFrom(pose);
                }

                driver.Advance(ground, new CreatureMotion(up, heading, 0), Frame);
            }

            states.Apply(pose, ground);
            if (seen.Count == 0 || seen[^1] != state.Name)
            {
                seen.Add(state.Name);
            }

            var now = pose.Place(0, default, Quaternion.Identity).Position;
            var step = (now - hips) / Frame;
            jump = time > 0.5 && (step - went).Length() > jump.Most ? ((step - went).Length(), time) : jump;
            (hips, went) = (now, step);
            if (state != slides || time < 1.8)
            {
                continue;
            }

            foreach (var leg in skeleton.Legs)
            {
                var bearing = leg.Hoof < 0 ? leg.Foot : leg.Hoof;
                var sole = pose.Place(bearing, leg.Sole - skeleton.Bones[bearing].Position, Quaternion.Identity).Position;
                var gap = Math.Abs(sole.Length() - Radius - ground.Sample(sole / sole.Length()).Height);
                (off, offs) = gap > off ? (gap, (skeleton.Legs.IndexOf(leg), time)) : (off, offs);
            }

            // Its own up, and which way it faces, against the slide.
            var own = pose.Place(0, Vector3.UnitY, Quaternion.Identity).Position - now;
            var (back, facing) = (double3.Dot(own, way), double3.Dot(heading, new double3(0, 0, 1)) / heading.Length());
            var rest = skeleton.Bones[0].Position.Y - skeleton.Legs[0].Sole.Y;
            var sunk = rest - double3.Dot(now - (up * (Radius + ground.Sample(up).Height)), up);
            (slow, fast) = (time < 1.9 ? sunk : slow, time < 3.9 ? sunk : fast);
            if (time is > 3 and < 3.9)
            {
                // Square to the slope it would have none of the slide in it.
                Assert.True(back < -0.05, $"{time:F2} s: it leans along the slide by {back:F2}, and should lean back.");
                Assert.True(body == "person" ? facing is > 0.3 and < 0.7 : facing > 0.99, $"{time:F2} s: it faces the slide by {facing:F2}.");
            }
        }

        Assert.Equal(["goes", "slides", "goes"], seen);
        Assert.True(off < 0.01, $"A sole is {off * 100:F1} cm off the ground, leg {offs.Leg} at {offs.At:F2} s.");
        Assert.True(fast > slow + (0.03 * length) && fast > 0.1 * length, $"The hips come down by {slow:F2} m at first and by {fast:F2} m when it is fast.");

        // It is stopped from 4.5 m/s within a Frame: that is the body's own, and what of it goes down is what the knees take up.
        Assert.True(jump.At is > 3.95 and < 4.1 && jump.Most < 4.6, $"The hips change by {jump.Most:F2} m/s at once at {jump.At:F2} s.");
    }

    [Fact]
    public void Apply_AllocatesNothing()
    {
        var (skeleton, names, _, plan) = Body("person");
        var (ground, slide, pose) = (new SlopeSurface(Radius, 50, 200), new SlideStance(skeleton, names, plan), new Pose(skeleton));
        var up = new double3(0, 1, 1e-6);
        pose.PutAt(up / up.Length() * (Radius + ground.Sample(up).Height), new double3(1, 0, 1));
        Allocations.AssertNone(() => slide.Apply(pose, ground, slide.Faces(up, new double3(0, 0, 1), new double3(0, -2, 2)), Frame), runs: 200);
    }

    private static (Skeleton Skeleton, BoneNames Names, Gait Gait, SlidePlan Plan) Body(string body)
    {
        var context = new GenContext(new GenScratch(0));
        switch (body)
        {
            case "person":
                var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)), context);
                var arms = new ClipDraft("arms", 1).Turn(HumanoidBones.LeftUpperArm, 0, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.4f)).Turn(HumanoidBones.LeftUpperArm, 1, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f)).Build();
                return (human.Skeleton, human.Names, human.Gait, SlidePlan.OnTwoLegs with { Arms = arms });
            case "hind":
                var hind = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From(5)), context);
                return (hind.Skeleton, hind.Names, hind.Gait, SlidePlan.OnFourLegs);
            default:
                var walker = GaitDriverTests.Walker(4, 3);
                return (walker.Skeleton, walker.Names, walker.Gait, SlidePlan.OnFourLegs);
        }
    }
}
