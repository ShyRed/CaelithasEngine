using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Tests.Creatures;

public sealed class StoneWalkerGeneratorTests
{
    // Its bones, its gait and which stone hangs where are Gameplay Output, the same bits on every OS (ADR 0029).
    [Theory]
    [InlineData(2, "41ebe4d11ae0084046a773a82ee0ac71")]
    [InlineData(4, "edce3916a84f5a9416d810e5e2998fec")]
    [InlineData(6, "f37a31c511c146296b734f9604cd444f")]
    public void Bones_gait_and_stones_are_pinned(int legs, string hash) =>
        GoldenTest.Check(new StoneWalkerGenerator(), StoneWalkerRecipe.From(legs, Seed.From(7)), version: 2, hash, (walker, golden) =>
        {
            foreach (var bone in walker.Skeleton.Bones)
            {
                golden.Add(bone.Parent).Add<Vector3>([bone.Position]);
            }

            foreach (var leg in walker.Skeleton.Legs)
            {
                golden.Add(leg.Upper).Add(leg.Lower).Add(leg.Foot).Add<Vector3>([leg.Sole, leg.Pole]);
            }

            var gait = walker.Gait;
            golden.Add(walker.Skeleton.Head).Add<float>(gait.Phases.AsSpan())
                .Add<float>([gait.Duty, gait.Stride, gait.Speed, gait.Lift, gait.Bob, gait.Sway, walker.Mass, walker.Radius]);
            foreach (var swing in gait.Swings)
            {
                golden.Add(swing.Bone).Add(swing.Phase).Add(swing.Angle);
            }

            foreach (var stone in walker.Stones)
            {
                golden.Add(stone.Rock).Add(stone.Bone).Add<Vector3>([stone.Offset]).Add<Quaternion>([stone.Turn]).Add(stone.Scale);
            }

            foreach (var rock in walker.Rocks)
            {
                golden.Add((long)rock.Seed.Value).Add((int)rock.Shape).Add<Vector3>([rock.Size]);
            }

            golden.Add<Vector3>(walker.Physics.Hulls[0].Points);
        });

    // Whatever the Seed: 12 to 20 stones of at most eight kinds, feet on the ground, legs that are bent a little at rest and
    // reach their feet over a whole stance on the flat, at the slowest pace and the briskest. What people run into is as high as its trunk, begins
    // over what one steps on, and is no wider than the room it takes.
    [Fact]
    public void Any_walker_can_stand_and_walk()
    {
        for (var seed = 0UL; seed < 200; seed++)
        {
            foreach (var legs in (ReadOnlySpan<int>)[2, 4, 6])
            {
                var recipe = StoneWalkerRecipe.From(legs, Seed.From(seed)) with { Pace = (seed % 3) switch { 0 => 0.06, 1 => 0.02, _ => 0.1 } };
                var walker = new StoneWalkerGenerator().Generate(recipe, new GenContext(new GenScratch(0)));

                Assert.InRange(walker.Stones.Length, 12, 20);
                Assert.InRange(walker.Rocks.Length, 5, 8);
                Assert.Equal(legs, walker.Skeleton.Legs.Length);
                Assert.InRange(walker.Gait.Speed, 0.5f, 1.5f);
                Assert.InRange(walker.Mass, 500, 30_000);
                var bones = walker.Skeleton.Bones;
                var points = walker.Physics.Hulls[0].Points.ToArray();
                Assert.InRange(points.Min(point => point.Y), 0.4f, 0.8f);
                Assert.InRange(points.Max(point => point.Y), bones[0].Position.Y + 0.3f, 4);
                Assert.InRange(points.Max(point => new Vector2(point.X, point.Z).Length()), 0.5f, walker.Radius + 0.1f);
                foreach (var leg in walker.Skeleton.Legs)
                {
                    var (hip, knee, ankle) = (bones[leg.Upper].Position, bones[leg.Lower].Position, bones[leg.Foot].Position);
                    var length = Vector3.Distance(hip, knee) + Vector3.Distance(knee, ankle);
                    var stance = new Vector3(0, 0, walker.Gait.Duty * walker.Gait.Stride / 2);

                    Assert.Equal(0, leg.Sole.Y);
                    Assert.True(Vector3.Distance(hip, ankle) < 0.96f * length, $"{legs} legs, Seed {seed}: a leg stands straight");
                    Assert.True(Math.Max(Vector3.Distance(hip, ankle + stance), Vector3.Distance(hip, ankle - stance)) < 0.985f * length, $"{legs} legs, Seed {seed}: a stance of {2 * stance.Z:F2} m is too long for a leg of {length:F2} m");
                }
            }
        }
    }
}
