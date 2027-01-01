using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasKingdoms.Game;

namespace CaelithasKingdoms.Tests;

/// <summary>How the traveller comes to sit on the bench by the tower's fire, and gets up again.</summary>
public sealed class BenchSeatTests
{
    private const double Frame = 1.0 / 60;

    // From beside the fire, from the door's side and from right before it, they walk there, turn round on feet that step and don't slide, sit where the plank is and stay; asked to walk on they get up, once there is room. From too far off
    // nothing happens.
    [Theory]
    [InlineData(-1.4, -0.9, true)]
    [InlineData(1.2, -1.3, true)]
    [InlineData(0.1, -0.7, true)]
    [InlineData(-1.5, -4, false)]
    public void Interact_NearTheBench_SitsTheTravellerDown(double along, double before, bool isNear)
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var place = HomeTower.Sample.On(world.Ground, world.Point * (1 / world.Point.Length()));
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)) with { Male = 0.8f }, new GenContext(new GenScratch(0)));
        var (skeleton, names) = (human.Skeleton, human.Names);
        var moves = new TravellerMoves(skeleton, names, new GaitDriver(skeleton, new StrideClips(skeleton, names).Add(1.4f, TravellerMovesTests.Clip("strides", "walk")).Add(3, TravellerMovesTests.Clip("strides", "run"))), null, null, null);
        var (hasRoom, turned, began) = (false, 0, 0);
        var bench = new BenchSeat(place.Bench, world.Ground, (_, _) => hasRoom);
        bench.Fit(skeleton, names);

        // With a torch in the right hand, whose arm goes over the Seat.
        var (torch, layers, near) = (new TorchHand(human), new PoseLayers(skeleton, names), double.MaxValue);
        layers.Add(HumanoidBones.RightUpperArm).Play(torch.Arm, fade: 0);

        var site = place.Bench.SeatAt;
        var at = site.Origin + (site.X * along) + (site.Z * before);
        var up = at * (1 / at.Length());
        var feet = up * (world.Ground.Radius + world.Ground.Sample(up).Height);
        var (heading, turning, velocity, slides, sits, sat) = (site.Z, 0.0, default(double3), 0.0, 0, false);
        double3[] stood = [], was = new double3[2];
        var wasDown = new bool[2];
        for (var frame = 0; frame < 14 / Frame; frame++)
        {
            var isAsked = frame > 9 / Frame;
            hasRoom = frame > 10 / Frame;
            // From the door's side they change their mind half way down, and half way up again.
            var turnsBack = along > 1 && ((turned == 0 && bench.Share > 0.5) || (turned == 1 && bench.Share < 0.4));
            turned += turnsBack ? 1 : 0;
            hasRoom |= turned == 1;
            var goes = bench.Frame(feet, heading, pressed: frame == 30 || turnsBack, wants: isAsked && bench.IsSitting, Frame) ?? default;

            // As the player's body and their figure do it.
            var change = (goes * 1.4) - velocity;
            velocity += change * Math.Min(1, 12 * Frame / Math.Max(change.Length(), 1e-9));
            velocity -= up * double3.Dot(velocity, up);
            up = (feet + (velocity * Frame)) * (1 / (feet + (velocity * Frame)).Length());
            feet = up * (world.Ground.Radius + world.Ground.Sample(up).Height);
            var wanted = bench.Faces ?? (velocity.Length() > 0.1 ? velocity : heading);
            turning += ((bench.TurnPull * bench.TurnPull * Math.Atan2(double3.Dot(double3.Cross(heading, wanted), up), double3.Dot(heading, wanted))) - (2 * bench.TurnPull * turning)) * Frame;
            heading = (heading * Math.Cos(turning * Frame)) + (double3.Cross(up, heading) * Math.Sin(turning * Frame));
            heading -= up * double3.Dot(heading, up);
            heading *= 1 / heading.Length();
            moves.Frame(world.Ground, new CreatureMotion(up, heading, double3.Dot(velocity, heading), turning), new FootPlace(feet, up, true), 0, false, Frame);
            bench.Apply(moves.Pose, Frame);
            layers.Apply(moves.Pose, Frame);
            foreach (var part in (string[])[HumanoidBones.Head, HumanoidBones.Neck, HumanoidBones.Chest, HumanoidBones.LeftLowerArm])
            {
                near = Math.Min(near, (torch.Hold(moves.Pose).Flame - moves.Pose.Place(names.IndexOf(part), default, System.Numerics.Quaternion.Identity).Position).Length());
            }
            double3[] now = [.. skeleton.Legs.Select(leg => moves.Pose.Place(leg.Foot, leg.Sole - skeleton.Bones[leg.Foot].Position, System.Numerics.Quaternion.Identity).Position)];
            for (var i = 0; i < stood.Length; i++)
            {
                // What a foot stands on stays as its heel comes up for a step; and whoever sits down or gets up has both feet flat, or lifts one to set it right.
                var foot = moves.Feet[i];
                slides = foot.IsDown && !foot.HasLanded && wasDown[i] ? Math.Max(slides, (foot.Position - was[i]).Length()) : slides;
                var (went, high) = (now[i] - stood[i], now[i].Length() - world.Ground.Radius - world.Ground.Sample(now[i] * (1 / now[i].Length())).Height);
                slides = bench.Share > 0 && high < 0.01 ? Math.Max(slides, (went - (up * double3.Dot(went, up))).Length()) : slides;
                wasDown[i] = foot.IsDown;
                was[i] = moves.Feet[i].Position;
            }

            stood = now;
            began = began == 0 && bench.Share > 0 ? frame : began;
            if (bench.IsSitting)
            {
                sits++;
                sat = true;
                var hips = moves.Pose.Place(skeleton.Legs[0].Upper, default, System.Numerics.Quaternion.Identity).Position - site.Origin;
                Assert.InRange(double3.Dot(hips, site.Y), 0.08, 0.17);
                Assert.InRange(Math.Abs(double3.Dot(hips, site.Z)), 0, 0.05);
                Assert.True(frame < 11 / Frame, "They still sit, though there is room.");
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"flame at least {near:F2} m from head, trunk and left arm; down after {(began - 30) * Frame:F2} s; slides {slides * 1000:F1} mm");
        Assert.True(near > 0.35, $"The torch burns {near * 100:F0} cm from them.");
        Assert.Equal(isNear, sat);
        Assert.Equal(along > 1 ? 2 : 0, turned);
        Assert.False(bench.IsBusy);
        Assert.True(!isNear || sits > (along > 1 ? 2.5 : 3.5) / Frame, $"They sat for {sits * Frame:F1} s.");
        Assert.True(slides < 0.003, $"A foot that stands slides by {slides * 1000:F0} mm in a Frame.");
    }
}
