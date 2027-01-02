using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasKingdoms.Tests;

/// <summary>A game makes a stance of its own beside the engine's for slides and swimming, with what is public: this project sees nothing else of the animation.</summary>
public sealed class OwnStanceTests
{
    private const double Radius = 6_371_000;
    private const double Frame = 1.0 / 60;

    // Somebody steps up to a wall, climbs it by rungs and is back on the ground: a hand and a foot at a time go to the next rung, every other one stays on its own, and nothing jumps on the way there and back.
    [Fact]
    public void A_climb_by_rungs_holds_on_and_never_jumps()
    {
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)), new GenContext(new GenScratch(0)));
        var (driver, ground) = (new GaitDriver(human.Skeleton, human.Gait), new CaelithasEngine.Animation.Tests.HillySurface(Radius, height: 0, length: 20));
        var climb = new Climb(human.Skeleton, human.Names);
        var states = new BodyStates<bool>(human.Skeleton, human.Names);
        var (stands, climbs) = (states.Add("stands"), states.AddPosed("climbs", isCarried: true));
        stands.To(climbs, static (in bool isOnWall) => isOnWall, 0.4);
        climbs.To(stands, static (in bool isOnWall) => !isOnWall, 0.4);

        var (up, ahead, height, speed) = (new double3(0, 1, 0), new double3(0, 0, 1), 0.0, 0.0);
        int[] bones = [0, .. human.Skeleton.Legs.Select(static leg => leg.Foot), human.Names.IndexOf(HumanoidBones.LeftHand), human.Names.IndexOf(HumanoidBones.RightHand)];
        var (places, went, jumps, off, changed) = (new double3[bones.Length], new double3[bones.Length], new double[bones.Length], 0f, 0);
        for (var frame = 0; frame < 8 / Frame; frame++)
        {
            var time = frame * Frame;

            // Off the ground at once at full speed, and down onto it as fast; at the top they turn round softly.
            speed = time < 1 ? 0 : speed == 0 && height == 0 && time < 3 ? 0.4 : Math.Max(-0.4, time > 3.5 ? speed - (1.5 * Frame) : speed);
            height = Math.Max(0, height + (speed * Frame));
            var state = states.Advance(height > 0, Frame);
            changed = states.HasChanged ? frame : changed;
            if (state == climbs)
            {
                driver.Pose.PutAt(up * (Radius + height), ahead);
                climb.Apply(driver.Pose, (float)height);
            }
            else
            {
                if (states.HasChanged)
                {
                    driver.GoOnFrom(driver.Pose);
                }

                driver.Advance(ground, new CreatureMotion(up, ahead, 0), Frame);
            }

            states.Apply(driver.Pose, ground);
            for (var i = 0; i < bones.Length; i++)
            {
                var now = driver.Pose.Place(bones[i], default, Quaternion.Identity).Position;
                var step = (now - places[i]) / Frame;
                jumps[i] = frame > 2 ? Math.Max(jumps[i], (step - went[i]).Length()) : 0;
                (places[i], went[i]) = (now, step);
            }

            off = state == climbs && frame > changed + 26 ? MathF.Max(off, climb.Off(driver.Pose)) : off;
        }

        Assert.True(off < 0.01f, $"A hand or a foot is {off * 100:F1} cm off its rung.");

        // Less than the 0.4 m/s of the climb itself for the hips; a limb goes to its next rung at up to three times that.
        Assert.True(jumps[0] < 0.3, $"The hips change by {jumps[0]:F2} m/s at once.");
        Assert.True(jumps.Skip(1).Max() < 1, $"A hand or a foot changes by {jumps.Skip(1).Max():F2} m/s at once.");
    }

    // The game's own stance, for a wall half an arm ahead with a rung every 0.35 m.
    private sealed class Climb
    {
        private const float Rung = 0.35f;
        private const float Wall = 0.42f;

        private readonly Skeleton _skeleton;
        private readonly FeetOnGround _feet;
        private readonly (Reach Arm, int Hand, float Side)[] _hands;
        private readonly Vector3 _tip;
        private readonly Vector3[] _places = new Vector3[4];

        public Climb(Skeleton skeleton, BoneNames names)
        {
            (_skeleton, _feet, _tip) = (skeleton, new FeetOnGround(skeleton), new Vector3(0, -0.08f, 0));
            _hands =
            [
                (new Reach(skeleton, names, new ReachPlan(HumanoidBones.LeftUpperArm, HumanoidBones.LeftHand, _tip)), names.IndexOf(HumanoidBones.LeftHand), 1),
                (new Reach(skeleton, names, new ReachPlan(HumanoidBones.RightUpperArm, HumanoidBones.RightHand, _tip)), names.IndexOf(HumanoidBones.RightHand), -1),
            ];
        }

        // height: how far its origin has come up the wall.
        public void Apply(Pose pose, float height)
        {
            var bones = pose.Writable;
            var rest = _skeleton.Bones;
            bones[0] = new BoneTransform(rest[0].Position - new Vector3(0, 0.12f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.08f));
            for (var i = 1; i < bones.Length; i++)
            {
                ref readonly var on = ref bones[rest[i].Parent];
                bones[i] = new BoneTransform(on.Position + Vector3.Transform(rest[i].Position - rest[rest[i].Parent].Position, on.Rotation), on.Rotation);
            }

            for (var i = 0; i < 2; i++)
            {
                // The left foot goes with the right hand.
                var side = _skeleton.Legs[i].Sole.X > 0 ? 1 : -1;
                _places[i] = new Vector3(0.14f * side, Hold(height, side, 0.25f), Wall - 0.12f);
                _feet.Put(pose, i, _places[i], Quaternion.Identity);
                _places[2 + i] = new Vector3(0.24f * _hands[i].Side, Hold(height, -_hands[i].Side, 1.45f), Wall);
                _hands[i].Arm.Go(_places[2 + i], fade: 0);
                _hands[i].Arm.Apply(pose, Frame);
            }
        }

        // The farthest a hand or a sole is from where it should be.
        public float Off(Pose pose)
        {
            var most = 0f;
            for (var i = 0; i < 2; i++)
            {
                var (foot, hand) = (_skeleton.Legs[i].Foot, _hands[i].Hand);
                most = MathF.Max(most, Vector3.Distance(_places[i], At(foot, _skeleton.Legs[i].Sole - _skeleton.Bones[foot].Position)));
                most = MathF.Max(most, Vector3.Distance(_places[2 + i], At(hand, _tip)));
            }

            return most;

            Vector3 At(int bone, Vector3 offset) => pose.Bones[bone].Position + Vector3.Transform(offset, pose.Bones[bone].Rotation);
        }

        // Over its origin: a rung that stays while the body goes by, and for half of the time the way to the next but one.
        private static float Hold(float height, float side, float about)
        {
            var gone = (height / (2 * Rung)) + (side > 0 ? 0 : 0.5f);
            var (whole, part) = (MathF.Floor(gone), gone - MathF.Floor(gone));
            var moves = Math.Clamp((part - 0.5f) * 2, 0, 1);
            return about + ((whole + (moves * moves * (3 - (2 * moves))) - gone) * 2 * Rung) + (Rung / 2);
        }
    }
}
