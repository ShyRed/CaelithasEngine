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

        Ridden[] riders = [.. wears.Saddles.Where(static saddle => saddle.Seat is not null).Select((saddle, seat) => new Ridden(tack, seat, saddle.Rider))];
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
                rider.Sit(driver.Pose, swings);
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

    // Somebody gets onto a horse at the left and at the right, a child onto a goat, and the second rider onto a dragon from a block, while the animal shifts a little. They turn back half way and go on after all, and get off where there
    // is room. Nothing of them jerks; a foot in its iron stays there; no leg goes through the back; hips, soles and palms end up where the tack has them, and they stand afterwards as they stood before, to the bit.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("horse", 0)]
    [InlineData("horse", 1)]
    [InlineData("goat", 0)]
    [InlineData("dragon", 0)]
    public void SitDown_OverTheBackOfAMountOfAnyHeight_GoesThroughNothingAndNeverJerks(string kind, int exit)
    {
        var (plan, height, wears, at) = kind switch
        {
            "horse" => (AnimalPlan.BlackForestHorse, 1.5f, TackPlan.Riding, 0), "goat" => (TestAnimals.Goat, 0.75f, TestTack.GoatForAChild, 0), _ => (TestAnimals.Dragon, 3.5f, TestTack.DragonForTwo, 1),
        };
        var block = kind == "dragon" ? 2.15f : 0;
        var recipe = AnimalRecipe.From(plan, height, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var tack = new TackGenerator().Generate(new TackRecipe(recipe, wears), Fresh());
        var seat = Seat.Of(tack, at);
        seat = seat with { Exits = [.. seat.Exits.Select(one => one with { At = one.At + new Vector3(0, block, 0) })] };
        var skin = new AnimalMeshGenerator().Generate(new AnimalMeshRecipe(recipe), Fresh()).Levels[1];
        var rider = new Ridden(tack, at, wears.Saddles[at].Rider, seat);
        var mount = new Pose(tack.Skeleton);
        var ground = new double3(0, 6_371_000, 0);
        mount.PutAt(ground, new double3(0, 0, 1));
        Assert.True(rider.Reaches(mount, exit));
        if (kind == "horse")
        {
            Assert.False(new Ridden(tack, at, 1.4f, seat).Reaches(mount, exit));
        }

        rider.Begin(exit);
        var (hips, head) = (new Course(), new Course());
        var (least, sits, slid, off) = (float.MaxValue, 0f, 0.0, 0.0);
        var (ends, last) = (default(double3), default(double3));
        for (var frame = 0; frame < 900; frame++)
        {
            switch (frame)
            {
                case 90:
                    Assert.True(rider.Seated.GetUp());
                    break;
                case 110:
                    Assert.True(rider.Seated.SitDown(exit));
                    break;
                case 420:
                    Assert.True(rider.Seated.IsSitting);

                    // The side they came by is taken.
                    Assert.True(rider.Seated.GetUp((place, _) => place.X < 0 == (exit == 0)));
                    Assert.Equal(1 - exit, rider.Seated.Exit);

                    // Right below the iron lies a rock: there is room half a metre away.
                    ends = rider.EndAside(mount, new double3(exit == 0 ? -0.3 : 0.3, 0, -0.4));
                    break;
            }

            mount.PutAt(ground + (new double3(0.002, 0.004, 0) * Math.Sin(frame * 0.05)), new double3(0, 0, 1));
            rider.Show(mount);
            if (!rider.Seated.IsActive)
            {
                continue;
            }

            hips.Goes(rider.Hips);
            head.Goes(rider.Head);
            last = rider.Stands;
            if (rider.Seated.IsSitting && frame > 400)
            {
                off = Math.Max(off, rider.Off(mount));
            }

            // The foot of this side, from when it is in its iron until the other one leads down.
            var near = rider.Seated.Exit;
            var sole = rider.Sole(near);
            var place = mount.Place(tack.Names.IndexOf(tack.Seats[at].Bone), tack.Seats[at].Feet[near], Quaternion.Identity).Position;
            if (rider.Seated.Share > 0)
            {
                slid = Math.Max(slid, double3.Distance(sole, place));
            }

            if (frame == 400)
            {
                // Who sits presses their thighs against it.
                sits = Math.Min(rider.Room(skin), 0);
            }
            else if (frame % 5 == 0)
            {
                least = Math.Min(least, rider.Room(skin));
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{kind} by exit {exit}: legs {least * 1000:F0} mm off the skin at the least and {sits * 1000:F0} on the seat, {off * 1000:F1} mm off seat, irons and reins, the foot {slid * 1000:F1} off its iron; hips pushed by {hips.Most:F1} m/s², the head by {head.Most:F1}.");
        Assert.False(rider.Seated.IsActive);
        Assert.True(rider.StandsAsBefore);
        Assert.InRange(double3.Distance(last, ends), 0, 0.02);
        Assert.InRange(least, sits - 0.01f, 1);
        Assert.InRange(off, 0, 0.01);
        Assert.InRange(slid, 0, 0.01);
        Assert.InRange(hips.Most, 0, 16);
        Assert.InRange(head.Most, 0, 20);
    }

    // At a walk, a trot and a canter a rider's head goes on evenly: it never nods ahead and back like a pigeon's, by the numbers the maintainer's eye asked for, and goes up and down less than the saddle.
    [Fact]
    [Trait("Category", "Slow")]
    public void Apply_InEveryGait_KeepsTheRidersHeadFromNodding()
    {
        var recipe = AnimalRecipe.From(AnimalPlan.BlackForestHorse, 1.5f, Seed.From(1)) with { Variety = 0, GirthVariety = 0 };
        var horse = new AnimalGenerator().Generate(recipe, Fresh());
        var tack = new TackGenerator().Generate(new TackRecipe(recipe, TackPlan.Riding), Fresh());
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.75f, Seed.From(7)), Fresh());
        foreach (var (speed, most) in ((double, double)[])[(1.5, 0.016), (3.3, 0.01), (4.5, 0.02)])
        {
            var strides = new StrideClips(horse.Skeleton, horse.Names);
            foreach (var (name, pace) in ((string, float)[])[("walk", 1.5f), ("trot", 3.3f), ("canter", 4.5f)])
            {
                strides.Add(pace, HairTests.Clip("horse-" + name));
            }

            var (driver, mount) = (new GaitDriver(horse.Skeleton, strides), new Pose(tack.Skeleton));
            var (rider, pose, stands) = (new Rider(human.Skeleton, human.Names, tack), new Pose(human.Skeleton), new Pose(human.Skeleton));
            var (ground, up, way) = (new HillySurface(6_371_000, height: 0, length: 22), new double3(0, 1, 0), new double3(0, 0, 1));
            var (ahead, high, seat) = ((Least: double.MaxValue, Most: double.MinValue), (Least: double.MaxValue, Most: double.MinValue), (Least: double.MaxValue, Most: double.MinValue));
            rider.Seated.Put();
            for (var frame = 0; frame < 480; frame++)
            {
                up = (up + (way * (speed / 60 / 6_371_000))) / (up + (way * (speed / 60 / 6_371_000))).Length();
                way -= up * double3.Dot(way, up);
                way /= way.Length();
                driver.Advance(ground, new CreatureMotion(up, way, speed), 1 / 60.0);
                mount.Follow(driver.Pose, horse.Skeleton.Bones.Length);
                pose.Follow(stands, stands.Bones.Length);
                rider.Apply(pose, mount, null, 1 / 60.0);
                if (frame >= 240)
                {
                    var head = pose.Place(human.Skeleton.Head, default, Quaternion.Identity).Position;
                    ahead = Wider(ahead, double3.Dot(head - driver.Pose.Origin, way));
                    high = Wider(high, head.Length());
                    seat = Wider(seat, mount.Place(tack.Names.IndexOf(tack.Seats[0].Bone), tack.Seats[0].At, Quaternion.Identity).Position.Length());
                }
            }

            TestContext.Current.TestOutputHelper?.WriteLine($"At {speed} m/s the head goes {(ahead.Most - ahead.Least) * 1000:F0} mm ahead and back and {(high.Most - high.Least) * 1000:F0} up and down, the saddle {(seat.Most - seat.Least) * 1000:F0}.");
            Assert.InRange(ahead.Most - ahead.Least, 0, most);
            Assert.InRange(high.Most - high.Least, 0, 0.95 * (seat.Most - seat.Least));
        }

        static (double Least, double Most) Wider((double Least, double Most) range, double to) => (Math.Min(range.Least, to), Math.Max(range.Most, to));
    }

    // A rider whose right hand is busy has both reins in the left one, and lays them down where the plan has them once they get off. Nothing of it allocates.
    [Fact]
    [Trait("Category", "Slow")]
    public void OneHand_WithTheOtherOneBusy_HoldsAllReinsUntilTheyGetOff()
    {
        var tack = new TackGenerator().Generate(new TackRecipe(AnimalRecipe.From(AnimalPlan.BlackForestHorse, 1.5f, Seed.From(1)), TackPlan.Riding), Fresh());
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.75f, Seed.From(7)), Fresh());
        var (rider, mount, lines) = (new Rider(human.Skeleton, human.Names, tack) { OneHand = 0 }, new Pose(tack.Skeleton), new SwingingChains(tack.Skeleton, tack.Names, ChainPlan.Of(tack)!));
        var (pose, stands) = (new Pose(human.Skeleton), new Pose(human.Skeleton));
        mount.PutAt(new double3(0, 6_371_000, 0), new double3(0, 0, 1));
        rider.Seated.Put();
        Frames(60);
        Assert.All(Reins(), static far => Assert.InRange(far, 0, 0.12));
        rider.OneHand = null;
        Frames(60);
        Assert.InRange(Reins()[1], 0.12, 0.3);
        Allocations.AssertNone(() => Frames(1), runs: 50);
        Assert.True(rider.Seated.GetUp());
        Frames(300);
        Assert.False(rider.Seated.IsActive);
        foreach (var line in tack.Lines.Where(static line => line.HeldOn is not null))
        {
            var lies = mount.Place(tack.Names.IndexOf(line.HeldOn!), line.HeldAt, Quaternion.Identity).Position;
            Assert.InRange(double3.Distance(mount.Place(tack.Names.IndexOf(line.Bones[^1]), line.Tip, Quaternion.Identity).Position, lies), 0, 0.01);
        }

        void Frames(int count)
        {
            for (var i = 0; i < count; i++)
            {
                pose.Follow(stands, stands.Bones.Length);
                rider.Apply(pose, mount, lines, 1 / 60.0);
                lines.Apply(mount, new double3(0, -9.81, 0), default, 1 / 60.0);
            }
        }

        // How far the ends of both are from the left hand's knuckles.
        double[] Reins()
        {
            var knuckle = pose.Place(human.Names.IndexOf(HumanoidBones.LeftMiddleProximal), default, Quaternion.Identity).Position;
            return [.. tack.Lines.Where(static line => !line.IsStirrup).Select(line => double3.Distance(mount.Place(tack.Names.IndexOf(line.Bones[^1]), line.Tip, Quaternion.Identity).Position, knuckle))];
        }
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
    private sealed class Ridden
    {
        private readonly Human _human;
        private readonly Rider _rider;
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
        private double _near = double.MaxValue;
        private double _far;

        public Ridden(TackBundle tack, int seat, float height, Seat? sits = null)
        {
            (_seat, _at) = (seat, tack.Seats[seat]);
            _human = new HumanGenerator().Generate(HumanRecipe.From(height, Seed.From(7)), Fresh());
            _rider = new Rider(_human.Skeleton, _human.Names, tack, seat, sits);
            (_pose, _stands, _seated, _bone) = (new Pose(_human.Skeleton), new Pose(_human.Skeleton), _rider.Seated, tack.Names.IndexOf(_at.Bone));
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

        public Seated Seated => _seated;

        public double3 Hips => (At(_human.Skeleton.Legs[0].Upper) + At(_human.Skeleton.Legs[1].Upper)) / 2;

        public double3 Head => At(_human.Skeleton.Head);

        public double3 Stands => _pose.Origin;

        public bool StandsAsBefore => _pose.Bones.SequenceEqual(_stands.Bones);

        public bool Reaches(Pose mount, int exit)
        {
            var (place, axes) = mount.Place(_bone, default, Quaternion.Identity);
            return _seated.Reaches(exit, place, axes);
        }

        // Gets off to a place beside their exit.
        public double3 EndAside(Pose mount, double3 aside)
        {
            var (place, axes) = mount.Place(_bone, default, Quaternion.Identity);
            var ends = _seated.Stand(_seated.Exit, place, axes).Place + aside;
            _rider.EndAt(ends);
            return ends;
        }

        // Stands at an exit, and begins to get on.
        public void Begin(int exit)
        {
            _seated.Release(0);
            _pose.Follow(_stands, _stands.Bones.Length);
            _seated.Apply(_pose, default, doubleQuat.Identity, 1);
            Assert.True(_seated.SitDown(exit));
        }

        public void Show(Pose mount)
        {
            _pose.Follow(_stands, _stands.Bones.Length);
            if (_seated.Share <= 0)
            {
                // Not quite where they should stand, nor quite round, as somebody who walked there.
                var (place, axes) = mount.Place(_bone, default, Quaternion.Identity);
                var (at, heading) = _seated.Stand(_seated.Exit, place, axes);
                _pose.PutAt(at + new double3(0.02, 0, 0.03), heading + (double3.Cross(new double3(0, 1, 0), heading) * 0.15));
            }

            _rider.Apply(_pose, mount, null, 1 / 60.0);
        }

        // What of a foot stands in its iron.
        public double3 Sole(int leg) => _pose.Place(_human.Skeleton.Legs[leg].Foot, _seated.HoldOf(leg), Quaternion.Identity).Position;

        // How far hips, soles and palms are off their places.
        public double Off(Pose mount)
        {
            var most = double3.Distance(Hips, On(_at.At + new Vector3(0, _seated.Under, 0)));
            for (var side = 0; side < 2; side++)
            {
                most = Math.Max(most, double3.Distance(Sole(side), On(_at.Feet[side])));
                most = _at.Hands.IsEmpty ? most : Math.Max(most, double3.Distance(_pose.Place(_hands[side], _palms[side], Quaternion.Identity).Position, On(_seated.Seat.Hands[side].At)));
            }

            return most;

            double3 On(Vector3 at) => mount.Place(_bone, at, Quaternion.Identity).Position;
        }

        // How far the legs are off a skin at rest, as rods as thick as they are; below 0 inside.
        public float Room(DetailLevel skin)
        {
            var least = float.MaxValue;
            foreach (var leg in _human.Skeleton.Legs)
            {
                foreach (var (from, to, thick) in (ReadOnlySpan<(int, int, float)>)[(leg.Upper, leg.Lower, 0.065f), (leg.Lower, leg.Foot, 0.045f)])
                {
                    // Not at the hip itself, which sits on the saddle.
                    for (var k = 1; k <= 4; k++)
                    {
                        var wide = double3.Lerp(At(from), At(to), k / 4.0);
                        var (at, best, far) = (new Vector3((float)wide.X, (float)(wide.Y - 6_371_000), (float)wide.Z), 0, float.MaxValue);
                        for (var v = 0; v < skin.Vertices.Length; v++)
                        {
                            var d = Vector3.DistanceSquared(skin.Vertices[v].Position, at);
                            (best, far) = d < far ? (v, d) : (best, far);
                        }

                        var side = Vector3.Dot(at - skin.Vertices[best].Position, skin.Vertices[best].Normal) < 0 ? -1 : 1;
                        least = Math.Min(least, (side * MathF.Sqrt(far)) - (thick * _human.Skeleton.Bones[leg.Upper].Position.Y / 0.92f));
                    }
                }
            }

            return least;
        }

        private double3 At(int bone) => _pose.Place(bone, default, Quaternion.Identity).Position;

        public string Worst => $"The rider's hips are {_hips * 1000:F1} mm off the {_at.Saddle} at most, feet {_feet * 1000:F1} off the stirrups, reins {_reins * 1000:F1} off the middle knuckle and {(_far - _near) * 1000:F0} longer and shorter between hand and mouth; the irons are {_ends * 1000:F1} off them.";

        // Sits, and takes reins and stirrups.
        public void Sit(Pose animal, SwingingChains swings)
        {
            _pose.Follow(_stands, _stands.Bones.Length);
            _rider.Apply(_pose, animal, swings, 1 / 60.0);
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

                var side = hanging.Side > 0 ? 0 : 1;
                var end = pose.Place(tack.Names.IndexOf(hanging.Bones[^1]), hanging.Tip, Quaternion.Identity).Position;
                if (hanging.IsStirrup)
                {
                    _feet = Math.Max(_feet, double3.Distance(Sole(side), pose.Place(_bone, _at.Feet[side], Quaternion.Identity).Position));
                    _ends = Math.Max(_ends, double3.Distance(end, Sole(side)));
                    continue;
                }

                // A rein comes in at the little finger, and is as long as it was: the hand goes along with the mouth.
                _reins = Math.Max(_reins, double3.Distance(end, At(_human.Names.IndexOf((side == 0 ? "left" : "right") + "MiddleProximal"))));
                var far = double3.Distance(end, pose.Place(tack.Names.IndexOf(hanging.Bones[0]), default, Quaternion.Identity).Position);
                (_near, _far) = (Math.Min(_near, far), Math.Max(_far, far));
            }

            Assert.InRange(_hips, 0, 0.01);
            Assert.InRange(_feet, 0, 0.01);
            Assert.InRange(_reins, 0, 0.12);
            Assert.InRange(_ends, 0, 0.01);
        }
    }

    // A place from Frame to Frame, and how hard it is pushed at most.
    private sealed class Course
    {
        private readonly List<double3> _places = [];

        public double Most { get; private set; }

        public void Goes(double3 place)
        {
            _places.Add(place);
            if (_places.Count > 2)
            {
                Most = Math.Max(Most, (_places[^1] - (_places[^2] * 2) + _places[^3]).Length() * 3600);
            }
        }
    }
}
