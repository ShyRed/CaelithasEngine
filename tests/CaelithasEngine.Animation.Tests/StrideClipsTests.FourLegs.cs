using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation.Tests;

public sealed partial class StrideClipsTests
{
    // A horse's walk, trot and canter, traced from old plates, on the horse and on a hind, whose legs are longer below and bent otherwise. From standing through every gait and back, on the level and on slopes: a hoof that
    // stands stays where it is while the pastern on it gives, no bone jumps, and nothing pushes the body harder than its trot does by itself, though the hooves land in another order in each gait. At a stride's own
    // pace the body goes up and down as traced, and each hoof stands for about as long.
    [Theory]
    [InlineData("horse", 0, 0.015f)]
    [InlineData("horse", 12, 0.02f)]
    [InlineData("horse", -12, 0.025f)]
    [InlineData("hind", 0, 0.03f)]
    [InlineData("horse", 15, 0.02f)]
    [InlineData("horse", -15, 0.025f)]
    [InlineData("horse", 25, 0.02f)]
    [InlineData("horse", -25, 0.025f)]
    [InlineData("hind", 15, 0.03f)]
    [InlineData("hind", -15, 0.03f)]
    [InlineData("horse", 0, 0.025f, 0.6)]
    [InlineData("horse", 12, 0.04f, 0, 45)]
    [InlineData("horse", -12, 0.025f, 0, 45)]
    public void Advance_OnFourLegs_GoesFromGaitToGaitWithoutAJerk(string body, double degrees, float slides, double bends = 0, double turnsAt = 0)
    {
        // It canters over the crest, or through the hollow, where the slope turns after so many metres.
        var (plan, height) = body == "horse" ? (AnimalPlan.BlackForestHorse, 1.5f) : (AnimalPlan.RedDeerHind, 1.05f);
        var animal = new AnimalGenerator().Generate(AnimalRecipe.From(plan, height, Seed.From(1)) with { Variety = 0, GirthVariety = 0 }, new GenContext(new GenScratch(0)));
        var (skeleton, names) = (animal.Skeleton, animal.Names);
        StrideClip[] clips = [new(Clip("horse-walk"), skeleton, names), new(Clip("horse-trot"), skeleton, names), new(Clip("horse-canter"), skeleton, names)];
        var strides = new StrideClips(skeleton, names).Add(clips[0].Speed, Clip("horse-walk")).Add(clips[1].Speed, Clip("horse-trot")).Add(clips[2].Speed, Clip("horse-canter"));

        // Six seconds at each pace, after one of standing, and from one to the next as gently as a horse does it.
        // Up and down 25 degrees no faster than a horse goes there. In a bend, 2.5 m wide at a walk and 7.5 m at a canter, it also turns on the spot, and backs off at the end.
        var goes = Math.Abs(degrees) > 20 ? 0.57 : 1;
        double[] paces = [0, goes * clips[0].Speed, goes * clips[1].Speed, goes * clips[2].Speed, goes * clips[1].Speed, goes * clips[0].Speed, 0, .. bends == 0 ? (double[])[] : [-0.8]];
        var now = 0.0;
        var ground = new Slope(degrees, turnsAt > 0 ? turnsAt : null);
        var frames = Walk(new GaitDriver(skeleton, strides), ground, 0, seconds: (6 * paces.Length) - 5, turns: bends, goes: at => now += Math.Clamp(paces[Math.Min(paces.Length - 1, (int)((at + 5) / 6))] - now, -1.5 * Frame, 1.5 * Frame));

        // The quickest is the pastern of a fore leg as it flicks back in the trot: traced, it turns by up to 0.38 in a Frame of these, 0.77 in a sixtieth of a second. A smaller body is quicker by the root.
        KeepsFeetAndBones(skeleton, names, frames, slides, turns: 0.77f * MathF.Sqrt(1.5f / height), atFirst: degrees > 0 ? 0.025f : null);
        var over = frames.Select(static frame => frame.Over + frame.Ground).ToArray();
        var (trot, all) = (Push(over[Of(2)], Frame, isLoop: false), Push(over, Frame, isLoop: false));
        TestContext.Current.TestOutputHelper?.WriteLine($"{body} at {degrees} degrees{(turnsAt > 0 ? ", a crest" : "")}: pushed by {all.Up:F2} g up and {all.Down:F2} g down, in the trot alone {trot.Up:F2} and {trot.Down:F2}");

        // Down a slope it trots more softly than on the level, where its trot pushes it by 0.95 g: it may be pushed as hard as there. A little harder on steeper ground and over a crest.
        var least = Math.Abs(degrees) > 20 || turnsAt > 0 ? 1.1f : Math.Abs(degrees) > 12 ? 1 : 0.95f;
        Assert.True(all.Up < 1.25f * MathF.Max(trot.Up, least) && all.Down < 1.25f * MathF.Max(trot.Down, least), $"The body is pushed by {all.Up:F2} g up and {all.Down:F2} g down, in its trot alone by {trot.Up:F2} and {trot.Down:F2}.");
        for (var gait = 0; gait < clips.Length; gait++)
        {
            var steady = frames[Of(gait + 1)];

            // Gone steadily no hoof that stands slides or hangs over the ground by a centimetre, or by two at 25 degrees. Its canter goes over the crest, where one hoof is left behind for a moment.
            KeepsFeetAndBones(skeleton, names, steady, slides: turnsAt > 0 ? slides : goes < 1 ? 0.02f : 0.01f, turns: 0.77f * MathF.Sqrt(1.5f / height), ground: turnsAt > 0 ? null : ground, hangs: goes < 1 ? 0.02f : 0.01f);
            for (var leg = 0; leg < skeleton.Legs.Length && goes == 1; leg++)
            {
                Assert.Equal(clips[gait].Duty, steady.Count(frame => frame.Down[leg]) / (float)steady.Count, 0.06f);
            }

            if (degrees == 0)
            {
                var (from, to) = Stride([.. steady]);
                var (hips, own) = (steady[from..to].Select(static frame => frame.Bones[0].Position.Y).ToArray(), Recorded(skeleton, clips[gait]).Select(static pose => pose[0].Y).ToArray());
                var apart = hips.Select((y, i) => MathF.Abs(y - hips.Average() - (At(own, i / (float)hips.Length) - own.Average()))).Max();
                Assert.True(apart < 0.01f, $"In gait {gait} the pelvis is {apart * 100:F1} cm from where it was traced.");
            }
        }

        if (body == "horse" && degrees == 0)
        {
            // A hoof that carries comes off its heel only once its leg is behind: as it stops or turns on the spot the clip's stride goes on, and hooves under the body once stood on their tips for a second, by 55 degrees. It may land on its tip and has a tenth of a second to come down.
            const int Landing = (int)(0.1 / Frame);
            var (tips, when) = (0f, 0);
            for (var i = Landing; i < frames.Count; i++)
            {
                foreach (var leg in skeleton.Legs.Where((leg, at) => frames[(i - Landing)..(i + 1)].All(frame => frame.Down[at]) && frames[i].Bones[leg.Hoof].Position.Z > skeleton.Bones[leg.Hoof].Position.Z))
                {
                    var tip = MathF.Asin(MathF.Abs(Vector3.Transform(Vector3.UnitZ, frames[i].Bones[leg.Hoof].Rotation).Y)) * 180 / MathF.PI;
                    (tips, when) = tip > tips ? (tip, i) : (tips, when);
                }
            }

            TestContext.Current.TestOutputHelper?.WriteLine($"a hoof under the body is up to {tips:F1} degrees off the ground, at {when * Frame:F1} s");
            Assert.True(tips < 5, $"{when * Frame:F2} s: a hoof that stands under the body is {tips:F0} degrees off the ground.");

            // Once a gait goes steadily no hoof that stands moves by a centimetre. While it changes some drag for longer.
            foreach (var pace in (int[])[1, 2, 3])
            {
                KeepsFeetAndBones(skeleton, names, frames[Of(pace)], slides: 0.01f, turns: 0.77f);
            }

            // It walks over a straight foreleg, as on the plate: until just before the hoof lifts, the knee is no more than 12 degrees from straight. A few millimetres that a leg has to give once made it tremble by 14.
            var (walk, fore) = (frames[Of(1)], skeleton.Legs[2]);
            var bent = Enumerable.Range(0, walk.Count - 12).Where(i => walk[i].Down[2] && walk[i + 12].Down[2]).Max(i => Bent(walk[i].Bones, fore.Lower, fore.Cannon, fore.Foot));
            Assert.True(bent < 12, $"The knee it stands on is {bent:F0} degrees from straight.");

            // And as a fore hoof leaves the ground in the canter its knee folds in one go: held down for longer than the clip's stands, it once opened by 12 degrees again on the way, for a twentieth of a second.
            foreach (var leg in (int[])[2, 3])
            {
                var (canter, hoof, folded, opens) = (frames[Of(3)], skeleton.Legs[leg], 60f, 0f);
                for (var i = 1; i < canter.Count - 20; i++)
                {
                    // From a sixth of a second after it landed, still standing, until it has folded by 60 degrees.
                    folded = canter[i].Down[leg] && !canter[i - 1].Down[leg] ? 0 : folded;
                    if (folded < 60 && canter[i + 20] is var frame && Bent(frame.Bones, hoof.Lower, hoof.Cannon, hoof.Foot) is var bend)
                    {
                        (folded, opens) = (Math.Max(folded, bend), folded > 15 ? Math.Max(opens, folded - bend) : opens);
                    }
                }

                Assert.True(opens < 6, $"As leg {leg} lifts its knee opens by {opens:F0} degrees again before it has folded.");
            }
        }

        static float Bent(BoneTransform[] bones, int above, int at, int below)
        {
            var (upper, lower) = (bones[at].Position - bones[above].Position, bones[below].Position - bones[at].Position);
            return MathF.Atan2(Vector3.Cross(upper, lower).Length(), Vector3.Dot(upper, lower)) * 180 / MathF.PI;
        }

        // The last three seconds of a pace, once it goes steadily.
        static Range Of(int pace) => (int)(((6 * pace) - 2) / Frame)..(int)(((6 * pace) + 1) / Frame);
    }
}
