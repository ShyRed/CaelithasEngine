using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Tests.Creatures;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Saddle, bridle and reins on animals that go, with somebody on them: the real tack against the real skin.</summary>
public sealed class TackTests
{
    // One plan with other numbers on a horse, a donkey, a goat with a child and a dragon with two between its spikes, and a pack saddle with a halter, as they stand, walk, trot and canter: no skin comes through strap, pad or
    // flap, no rein and no leather goes into neck or flank. Each rider sits on their saddle, stands in its stirrups and has the reins in their hands, all within a centimetre, and the reins' and the leathers' ends are there too.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("horse", 0)]
    [InlineData("horse", 1.5)]
    [InlineData("horse", 3.3)]
    [InlineData("horse", 4.5)]
    [InlineData("donkey", 1)]
    [InlineData("donkey", 2.2)]
    [InlineData("pack donkey", 1)]
    [InlineData("goat", 0.9)]
    [InlineData("dragon", 2)]
    public void Of_TackOnAnAnimalThatGoes_LiesOnItsSkinAndHoldsItsRider(string kind, double speed)
    {
        var isHorse = kind == "horse";
        var (plan, height, wears) = kind switch
        {
            "horse" => (AnimalPlan.BlackForestHorse, 1.5f, TackPlan.Riding), "donkey" => (TestAnimals.Donkey, 1.1f, TestTack.DonkeyRiding), "goat" => (TestAnimals.Goat, 0.75f, TestTack.GoatForAChild),
            "dragon" => (TestAnimals.Dragon, 3.5f, TestTack.DragonForTwo), _ => (TestAnimals.Donkey, 1.1f, TestTack.DonkeyPack),
        };
        var recipe = AnimalRecipe.From(plan, height, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var animal = new AnimalGenerator().Generate(recipe, Fresh());
        var tack = new TackGenerator().Generate(new TackRecipe(recipe, wears), Fresh());
        var skin = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe), Fresh()).Levels[0];
        var bones = animal.Skeleton.Bones.Length;
        Assert.Equal(animal.Skeleton.Bones, tack.Skeleton.Bones[..bones]);

        GaitDriver driver;
        if (isHorse)
        {
            var strides = new StrideClips(animal.Skeleton, animal.Names);
            foreach (var name in (string[])["horse-walk", "horse-trot", "horse-canter"])
            {
                var clip = HairTests.Clip(name);
                strides.Add(clip.Speed * MathF.Sqrt(animal.Skeleton.Legs.Average(leg => animal.Skeleton.Bones[leg.Upper].Position.Y) / clip.HipHeight), clip);
            }

            driver = new GaitDriver(animal.Skeleton, strides);
        }
        else
        {
            driver = new GaitDriver(animal.Skeleton, [animal.Gait, .. animal.Faster]);
        }

        Rider[] riders = [.. wears.Saddles.Where(static saddle => saddle.Seat is not null).Select((saddle, seat) => new Rider(tack, seat, saddle.Rider))];
        var (pose, swings) = (new Pose(tack.Skeleton), new SwingingChains(tack.Skeleton, tack.Names, ChainPlan.Of(tack)!));
        var ground = new HillySurface(6_371_000, height: 0, length: 22);
        var walk = new GaitDriverTests.Walk(6_371_000, speed);
        var level = tack.Mesh.Levels[0];

        // The upper sides: what lies on the skin may sink into it, and the bit is meant to be inside.
        var heights = Heights(level, skin, new Pose(tack.Skeleton), animal.Skeleton);
        var outside = Enumerable.Range(0, heights.Length).Where(v => heights[v].Height > 0.0055f).ToArray();
        var (least, where, into) = (float.MaxValue, "", 0);
        for (var frame = 0; frame < 300; frame++)
        {
            var motion = walk.Next(frame, 1 / 60.0);
            driver.Advance(ground, motion, 1 / 60.0);
            pose.Follow(driver.Pose, bones);
            foreach (var rider in riders)
            {
                rider.Sit(driver.Pose, tack, swings);
            }

            swings.Apply(pose, motion.Direction * -9.81, default, 1 / 60.0);
            if (frame < 60)
            {
                continue;
            }

            foreach (var rider in riders)
            {
                rider.Check(pose, tack);
            }

            if (frame % 12 != 0)
            {
                continue;
            }

            heights = Heights(level, skin, pose, animal.Skeleton);
            foreach (var v in outside)
            {
                into += heights[v].Height < 0 ? 1 : 0;
                if (heights[v].Height < least)
                {
                    (least, where) = (heights[v].Height, $"what lies at {level.Vertices[v].Position}, held by {tack.Names.All[level.Weights[v][0].Bone]}, near {animal.Names.All[skin.Weights[heights[v].Skin][0].Bone]}, frame {frame}");
                }
            }
        }

        // Too small on the screen to swing, what hangs still goes along with the animal, and reins stay where they lie.
        var still = new SwingingChains(tack.Skeleton, tack.Names, ChainPlan.Of(tack)! with { SwitchScreenHeight = 0.05f }) { ScreenHeight = 0.01f };
        pose.Follow(driver.Pose, bones);
        still.Apply(pose, new double3(0, -9.81, 0), default, 1 / 60.0);
        foreach (var line in tack.Lines)
        {
            var (first, last) = (tack.Names.IndexOf(line.Bones[0]), tack.Names.IndexOf(line.Bones[^1]));
            var on = tack.Skeleton.Bones[first].Parent;
            Assert.InRange(double3.Distance(pose.Place(first, default, Quaternion.Identity).Position, driver.Pose.Place(on, tack.Skeleton.Bones[first].Position - tack.Skeleton.Bones[on].Position, Quaternion.Identity).Position), 0, 1e-3);
            if (line.HeldOn is { } holds)
            {
                Assert.InRange(double3.Distance(pose.Place(last, line.Tip, Quaternion.Identity).Position, driver.Pose.Place(animal.Names.IndexOf(holds), line.HeldAt, Quaternion.Identity).Position) - still.Missing(tack.Lines.IndexOf(line)), -0.005, 0.005);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{kind} at {speed} m/s: {100.0 * into / (outside.Length * 20):F2}% inside, {least * 1000:F1} mm off the skin at the least, {where}. {string.Join(' ', riders.Select(static rider => rider.Worst))}");
        Assert.InRange(least, -0.003f * height, 1);
        Assert.InRange((double)into / (outside.Length * 20), 0, 0.001);
    }

    // How high each of its places is over the skin nearest to it.
    private static (float Height, int Skin)[] Heights(DetailLevel tack, DetailLevel skin, Pose pose, Skeleton animal)
    {
        var (on, places, outwards) = (HairTests.Bent(tack, pose.Skeleton, pose), HairTests.Bent(skin, animal, pose), HairTests.Bent(skin, animal, pose, isNormal: true));
        var heights = new (float, int)[on.Length];
        Parallel.For(0, on.Length, v =>
        {
            var (best, far) = (0, float.MaxValue);
            for (var s = 0; s < places.Length; s++)
            {
                var d = Vector3.DistanceSquared(on[v], places[s]);
                (best, far) = d < far ? (s, d) : (best, far);
            }

            heights[v] = (Vector3.Dot(on[v] - places[best], Vector3.Normalize(outwards[best])), best);
        });
        return heights;
    }

    private static GenContext Fresh() => new(new GenScratch(64 << 20));

    // Somebody on the saddle, by the seat the tack itself gives.
    private sealed class Rider
    {
        private readonly Human _human;
        private readonly Seated _seated;
        private readonly Pose _pose;
        private readonly Pose _stands;
        private readonly int _bone;
        private readonly int _seat;
        private readonly TackRider _at;
        private readonly Vector3[] _palms = new Vector3[2];
        private readonly int[] _hands;
        private double _hips;
        private double _feet;
        private double _reins;
        private double _ends;

        public Rider(TackBundle tack, int seat, float height)
        {
            (_seat, _at) = (seat, tack.Seats[seat]);
            _human = new HumanGenerator().Generate(HumanRecipe.From(height, Seed.From(7)), Fresh());
            (_pose, _stands, _seated, _bone) = (new Pose(_human.Skeleton), new Pose(_human.Skeleton), new Seated(_human.Skeleton, _human.Names, Seat.Of(tack, seat)), tack.Names.IndexOf(_at.Bone));
            _hands = [_human.Names.IndexOf(HumanoidBones.LeftHand), _human.Names.IndexOf(HumanoidBones.RightHand)];
            string[] knuckles = [HumanoidBones.LeftMiddleProximal, HumanoidBones.RightMiddleProximal];
            for (var side = 0; side < 2; side++)
            {
                // The middle of a palm: near the knuckles, on the side that faces the body as the arm hangs.
                var along = _human.Skeleton.Bones[_human.Names.IndexOf(knuckles[side])].Position - _human.Skeleton.Bones[_hands[side]].Position;
                var inwards = new Vector3(side == 0 ? -1 : 1, 0, 0);
                _palms[side] = (along * 0.8f) + (Vector3.Normalize(inwards - (along * (Vector3.Dot(inwards, along) / along.LengthSquared()))) * (along.Length() * 0.2f));
            }

            _seated.Put();
        }

        public string Worst => $"The rider's hips are {_hips * 1000:F1} mm off the {_at.Saddle} at most, feet {_feet * 1000:F1} off the stirrups, hands {_reins * 1000:F1} off the reins' place; what they hold is {_ends * 1000:F1} off them.";

        // Sits, and takes reins and stirrups.
        public void Sit(Pose animal, TackBundle tack, SwingingChains swings)
        {
            _pose.Follow(_stands, _stands.Bones.Length);
            var (place, axes) = animal.Place(_bone, default, Quaternion.Identity);
            var (at, heading) = _seated.Stand(0, place, axes);
            _pose.PutAt(at, heading);
            _seated.Apply(_pose, animal, _bone, 1 / 60.0);
            for (var line = 0; line < tack.Lines.Length; line++)
            {
                if (tack.Lines[line].Seat == _seat)
                {
                    swings.HoldAt(line, Holds(tack.Lines[line]));
                }
            }
        }

        public void Check(Pose pose, TackBundle tack)
        {
            var hips = (_pose.Place(_human.Skeleton.Legs[0].Upper, default, Quaternion.Identity).Position + _pose.Place(_human.Skeleton.Legs[1].Upper, default, Quaternion.Identity).Position) / 2;
            _hips = Math.Max(_hips, double3.Distance(hips, pose.Place(_bone, _at.At + new Vector3(0, _seated.Under, 0), Quaternion.Identity).Position));
            for (var line = 0; line < tack.Lines.Length; line++)
            {
                var hanging = tack.Lines[line];
                if (hanging.Seat != _seat)
                {
                    continue;
                }

                var holds = Holds(hanging);
                var place = pose.Place(_bone, (hanging.IsStirrup ? _at.Feet : _at.Hands)[hanging.Side > 0 ? 0 : 1], Quaternion.Identity).Position;
                var end = pose.Place(tack.Names.IndexOf(hanging.Bones[^1]), hanging.Tip, Quaternion.Identity).Position;
                ref var worst = ref hanging.IsStirrup ? ref _feet : ref _reins;
                worst = Math.Max(worst, double3.Distance(holds, place));
                _ends = Math.Max(_ends, double3.Distance(end, holds));
            }

            Assert.InRange(_hips, 0, 0.01);
            Assert.InRange(_feet, 0, 0.01);
            Assert.InRange(_reins, 0, 0.01);
            Assert.InRange(_ends, 0, 0.01);
        }

        private double3 Holds(TackHanging line)
        {
            var side = line.Side > 0 ? 0 : 1;
            var leg = _human.Skeleton.Legs[side];
            return line.IsStirrup ? _pose.Place(leg.Foot, leg.Sole - _human.Skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position : _pose.Place(_hands[side], _palms[side], Quaternion.Identity).Position;
        }
    }
}
