using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Hands held as a pose says, whatever the body's own look like at rest.</summary>
public sealed class HandPoseTests
{
    private static readonly HandPose Straight = new() { Knuckles = 0, MiddleJoints = 0, EndJoints = 0, Thumb = Vector3.UnitX, ThumbJoints = 0 };

    // On a small and a large person, both hands: fingers are bent and spread as far as the pose says, from straight and not from rest, the thumb points its way, and the left hand is the right one's mirror image.
    [Theory]
    [InlineData(1.55f, "relaxed")]
    [InlineData(1.95f, "relaxed")]
    [InlineData(1.55f, "loose fist")]
    [InlineData(1.95f, "grip")]
    [InlineData(1.74f, "straight")]
    public void AddTo_AnyBody_BendsBothHandsAlike(float height, string what)
    {
        var hand = what switch { "relaxed" => HandPose.Relaxed, "loose fist" => HandPose.LooseFist, "grip" => HandPose.Grip, _ => Straight };
        var human = new HumanGenerator().Generate(HumanRecipe.From(height, Seed.From(7)), new GenContext(new GenScratch(0)));
        var (skeleton, names) = (human.Skeleton, human.Names);
        var draft = new ClipDraft(what, seconds: 1);
        hand.AddTo(hand.AddTo(draft, 0, skeleton, names, isLeft: true), 0, skeleton, names, isLeft: false);
        var layers = new PoseLayers(skeleton, names);
        layers.Add(HandPose.Fingers).Play(draft.Build(), fade: 0);
        var pose = new Pose(skeleton);
        layers.Apply(pose, 0);

        foreach (var (side, s) in ((string, float)[])[("left", 1), ("right", -1)])
        {
            Vector3 At(string bone) => pose.Bones[names.IndexOf(side + bone)].Position;
            var along = Vector3.Normalize(At("MiddleProximal") - At("Hand"));
            var across = At("IndexProximal") - At("MiddleProximal");
            across = Vector3.Normalize(across - (along * Vector3.Dot(across, along)));
            var palm = s * Vector3.Cross(along, across);
            foreach (var finger in (string[])["Index", "Middle"])
            {
                var (first, second) = (At(finger + "Intermediate") - At(finger + "Proximal"), At(finger + "Distal") - At(finger + "Intermediate"));
                Assert.Equal(hand.Knuckles, Bend(along, first), 0.02f);
                Assert.Equal(hand.MiddleJoints, Bend(first, second), 0.02f);

                // At rest the index finger stands 0.3 off the middle one, and bent like that it stuck up from the fist.
                Assert.All([first, second], way => Assert.Equal(finger == "Index" ? hand.Spread : 0, MathF.Asin(Vector3.Dot(Vector3.Normalize(way), across)), 0.01f));
            }

            var thumb = Vector3.Normalize(At("ThumbProximal") - At("ThumbMetacarpal"));
            Assert.True(Vector3.Distance(Vector3.Normalize(hand.Thumb), new Vector3(Vector3.Dot(thumb, along), Vector3.Dot(thumb, across), Vector3.Dot(thumb, palm))) < 0.02f, $"{side}: the thumb points along {thumb}.");

            // Its next bone is bent from there as far as the pose says, over the palm to the other fingers. A first try left what it stands to the side at rest, and the thumb of a fist went through the index finger.
            var next = Vector3.Normalize(At("ThumbDistal") - At("ThumbProximal"));
            Assert.Equal(hand.ThumbJoints, MathF.Asin(Vector3.Distance(thumb, next) / 2) * 2, 0.02f);
            Assert.True(hand.ThumbJoints == 0 || Vector3.Dot(next - thumb, palm - across) > 0, $"{side}: the thumb bends away from the fingers.");

            // Seen from the side, along the knuckles: fingers spread as well.
            float Bend(Vector3 from, Vector3 to) => MathF.Atan2(Vector3.Dot(to, palm), Vector3.Dot(to, along)) - MathF.Atan2(Vector3.Dot(from, palm), Vector3.Dot(from, along));
        }

        foreach (var bone in names.All.Where(static name => name.StartsWith("left", StringComparison.Ordinal)))
        {
            var (left, right) = (pose.Bones[names.IndexOf(bone)].Position, pose.Bones[names.IndexOf("right" + bone[4..])].Position);
            Assert.True(Vector3.Distance(left, right with { X = -right.X }) < 0.004f * height, $"{bone} is at {left}, and the right one at {right}.");
        }
    }

    // Closed round something slantwise the curled fingers turn along with it, on both hands: what they bend about leans to the fingertips at the index finger. The thumb stays where it was, and a pose without a slant is what it was.
    [Fact]
    public void AddTo_ASlantedGrip_TurnsTheFingersAlong()
    {
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.8f, Seed.From(7)), new GenContext(new GenScratch(0)));
        foreach (var side in (string[])["left", "right"])
        {
            var (square, slanted) = (Hinge(HandPose.Pole with { Slant = 0 }), Hinge(HandPose.Pole));
            Assert.Equal(0, square.Angle, 0.02f);
            Assert.InRange(slanted.Angle, 0.4f * HandPose.Pole.Slant, 0.8f * HandPose.Pole.Slant);
            Assert.Equal(square.Thumb, slanted.Thumb);

            (float Angle, Vector3 Thumb) Hinge(HandPose hand)
            {
                var layers = new PoseLayers(human.Skeleton, human.Names);
                layers.Add(HandPose.Fingers).Play(hand.AddTo(new ClipDraft("hand", seconds: 1), 0, human.Skeleton, human.Names, side == "left").Build(), fade: 0);
                var pose = new Pose(human.Skeleton);
                layers.Apply(pose, 0);
                Vector3 At(string bone) => pose.Bones[human.Names.IndexOf(side + bone)].Position;
                var along = Vector3.Normalize(At("MiddleProximal") - At("Hand"));
                var across = At("IndexProximal") - At("MiddleProximal");
                across = Vector3.Normalize(across - (along * Vector3.Dot(across, along)));
                var hinge = Vector3.Cross(At("MiddleIntermediate") - At("MiddleProximal"), At("MiddleDistal") - At("MiddleIntermediate"));
                hinge *= MathF.Sign(Vector3.Dot(hinge, across));
                return (MathF.Atan2(Vector3.Dot(hinge, along), Vector3.Dot(hinge, across)), At("ThumbDistal"));
            }
        }
    }

    [Fact]
    public void AddTo_ABodyWithoutFingers_IsRefused()
    {
        var walker = GaitDriverTests.Walker(2, 3);
        Assert.Throws<ArgumentException>("names", () => HandPose.Relaxed.AddTo(new ClipDraft("hand", 1), 0, walker.Skeleton, walker.Names, isLeft: true));
    }
}
