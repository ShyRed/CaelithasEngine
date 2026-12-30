using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>A body's craters: as many as were counted on the Moon, one by hand where and as asked, and honest to who draws them.</summary>
public sealed class CraterGroundTests
{
    private const double Moon = 1_737_400;

    // Counted on the Moon (Robbins 2019 and others, docs/research/craters.md) and by the formula they follow. Older ground has the same ones and more:
    // each keeps its place, its width and its age.
    [Fact]
    public void Craters_OnOlderGround_AreTheSameAndMore_AsManyAsWereCounted()
    {
        var asked = CraterGround.ParametersOf(new BodyInput(MoonOf(CraterField.Oldest)))!.Value;
        HashSet<(double3, float, float)>? younger = null;
        foreach (var age in (double[])[3_300, 3_800, 4_000])
        {
            // All from 20 km on, and those of 1 km on a sixtieth of the body.
            var field = new CraterField(asked with { Age = age }, 7);
            var (all, count) = (new Crater[64], 0);
            field.Gather(new double3(0, 0, 1), 2, field.FirstOver(20_000), field.Kinds, ref all, ref count);
            var wide = all[..count].Where(crater => crater.Width >= 20_000).ToArray();
            var area = 4 * Math.PI * Moon * Moon / 1e6;
            Near(CraterField.CountOver(20_000, age) * area, wide.Length);
            count = 0;
            field.Gather(new double3(0.6, 0, 0.8), 0.25, field.FirstOver(1_000), field.FirstOver(20_000), ref all, ref count);
            Near(CraterField.CountOver(1_000, age) * area / 64, all[..count].Count(crater => crater.Width >= 1_000 && double3.Distance(crater.At, new double3(0.6, 0, 0.8)) < 0.25));

            var now = wide.Select(crater => (crater.At, crater.Width, crater.Age)).ToHashSet();
            Assert.True(younger is null || younger.IsSubsetOf(now), $"At {age} million years some craters are gone that were there before.");
            Assert.All(now, crater => Assert.InRange(crater.Age, 0, age));
            younger = now;
        }

        // Of the Moon's 20 km and more 5,185 to 7,062 are counted; its highlands are older than its plains.
        Assert.InRange(younger!.Count, 4_500, 7_100);

        // Three times what chance leaves, and a tenth.
        static void Near(double expected, int made) => Assert.InRange(made, (0.9 * expected) - (3 * Math.Sqrt(expected)), (1.1 * expected) + (3 * Math.Sqrt(expected)));
    }

    // Its light must follow its heights, its Bounds hold for every place, a grid miss no more than is said, and up close the ground is what is
    // drawn. On a body like the Moon, on the smallest there is, and on one like Mars, whose air has filled them.
    [Theory]
    [InlineData(Moon, 0, false)]
    [InlineData(BodyRecipe.MinRadius, 0, false)]
    [InlineData(3_390_000, 0.006, false)]
    [InlineData(Moon, 0, true)] // all of it in one large young crater: terraces, bays and peaks
    public void Ground_WithCraters_IsWithinWhatIsSaid(double radius, double pressure, bool isInOne)
    {
        LandformPin pin = new("Copernicus", LandformKind.Crater, 9.6, -20) { Width = 93_000 };
        var recipe = MoonOf(4_000) with { Radius = radius, Pressure = pressure };
        recipe = isInOne ? recipe with { Landforms = recipe.Landforms with { Pins = [pin] } } : recipe;
        var middle = SphereWays.PlaceAt(pin.LatitudeDegrees, pin.LongitudeDegrees);
        var ground = new CoarseSurface(recipe, SharedBodies.Through<HeightStage>(recipe));
        var (random, chunk) = (new Random(3), new SurfaceChunk());
        var (over, crooked, all) = (0, 0, 0);
        for (var n = 0; n < 120; n++)
        {
            var node = CubeSphere.NodeAt(isInOne ? Unit(middle + (Anywhere(random) * (50_000 / radius))) : Anywhere(random), n % 18);
            chunk.GridStep = 1 + (n / 18 % 2);
            ground.Build(node, chunk);
            var (bounds, error) = (ground.Bounds(node), ground.NodeError(node, node.Level));
            Assert.InRange(bounds.Min, ground.Relief.Min - 0.01, bounds.Max);
            Assert.InRange(bounds.Max, bounds.Min, ground.Relief.Max + 0.01);
            Assert.All(chunk.Heights.ToArray(), height => Assert.InRange(height, bounds.Min, bounds.Max));
            NodeBoundsLimit.Holds(node, radius, bounds);
            for (var m = 0; m < 150; m++)
            {
                var (i, j) = (random.Next(SurfaceChunk.Quads), random.Next(SurfaceChunk.Quads));
                var direction = CubeSphere.LatticeDirection(node, (2 * i) + 1, (2 * j) + 1, 2 * SurfaceChunk.Quads);
                var sample = ground.Sample(direction);
                Assert.InRange(sample.Height, bounds.Min, bounds.Max);
                if (node.Level >= SurfaceScatter.LevelFor(radius) + chunk.GridStep - 1)
                {
                    Assert.Equal((float)ground.Sample(CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads)).Height, chunk.Heights[SurfaceChunk.IndexOf(i, j)]);
                }

                if (chunk.GridStep == 1)
                {
                    var drawn = (chunk.Points[SurfaceChunk.IndexOf(i, j)] + chunk.Points[SurfaceChunk.IndexOf(i + 1, j + 1)]) * 0.5;
                    over += double3.Distance(drawn, direction * (radius + sample.Height)) <= error ? 0 : 1;
                    crooked += Tilt(direction, sample.Normal) < 0.03 ? 0 : 1;
                    all++;
                }
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Of {all} points {over} lie farther off than said, and {crooked} have another slope than their heights.");
        Assert.True(over <= all / 1_000, $"{over} of {all} points lie farther off than their Node's error.");
        Assert.True(crooked <= all / 100, $"{crooked} of {all} points have a normal that isn't their heights'.");

        // How far the normal leans from that of the heights a step to each side.
        double Tilt(double3 place, double3 normal)
        {
            var east = Unit(double3.Cross(new double3(0, 0, 1), place)) * (0.25 / radius);
            var north = double3.Cross(place, east);
            return double3.Distance(normal, Unit(double3.Cross(At(place + east) - At(place - east), At(place + north) - At(place - north))));

            double3 At(double3 at) => Unit(at) * (radius + ground.Sample(Unit(at)).Height);
        }
    }

    // On another Seed too, and on ground that keeps no others: as deep as asked, however old, and from rim to rim as wide.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 3_800)]
    public void PinnedCrater_LiesWhereAndAsAsked(ulong seed, double age)
    {
        LandformPin pin = new("Copernicus", LandformKind.Crater, 9.6, -20) { Width = 93_000, Height = 3_800, Age = age };
        var plain = MoonOf(age) with { Seed = seed, Relief = 0 };
        var recipe = plain with { Landforms = plain.Landforms with { Pins = [pin] } };
        var ground = new CoarseSurface(recipe, SharedBodies.Through<HeightStage>(recipe));
        var middle = SphereWays.PlaceAt(pin.LatitudeDegrees, pin.LongitudeDegrees);
        var east = Unit(double3.Cross(new double3(0, 0, 1), middle));
        var north = double3.Cross(middle, east);
        var (rim, floor) = (Around(1), Around(0.3));
        Assert.InRange(rim - floor, 0.95 * 3_800, 1.05 * 3_800);
        Assert.True(Around(0.9) < rim - 300 && Around(1.1) < rim - 100, "The rim isn't where it should be.");

        // A small one in the middle of a large one: a place is the same whatever its thread was asked before.
        var both = plain with { Landforms = plain.Landforms with { Pins = [pin with { Name = "Small", Width = 30_000, Height = null, Age = 100 }, pin with { Name = "Large", Width = 120_000, Height = null, Age = 800 }] } };
        for (var k = 0; k < 8; k++)
        {
            var (sine, cosine) = Math.SinCos(k * Math.PI / 4);
            var way = (east * cosine) + (north * sine);
            var (inside, outside) = (Unit(middle + (way * (10_000 / Moon))), Unit(middle + (way * (50_000 / Moon))));
            var fresh = new CoarseSurface(both, SharedBodies.Through<HeightStage>(recipe)).Sample(inside).Height;
            var other = new CoarseSurface(both, SharedBodies.Through<HeightStage>(recipe));
            other.Sample(outside);
            Assert.Equal(fresh, other.Sample(inside).Height);
        }

        // The middle one of the heights around it.
        double Around(double x) => Enumerable.Range(0, 180).Select(k =>
        {
            var (sine, cosine) = Math.SinCos(k * Math.PI / 90);
            return ground.Sample(Unit(middle + (((east * cosine) + (north * sine)) * (x * 46_500 / Moon)))).Height;
        }).Order().ElementAt(90);
    }

    // The same bits on every machine.
    [Fact]
    public void Ground_WithCraters_IsPinnedByAGoldenHash()
    {
        var recipe = MoonOf(4_000);
        var ground = new CoarseSurface(recipe, SharedBodies.Through<HeightStage>(recipe));
        using var hash = new GoldenHash();
        var chunk = new SurfaceChunk();
        foreach (var level in (int[])[2, 7, 11, 15])
        {
            ground.Build(CubeSphere.NodeAt(Unit(new double3(0.3, -0.5, 0.8)), level), chunk);
            hash.Add<float>(chunk.Heights);
        }

        // One with terraces and peaks, on its wall and in its middle, and one as wide that was asked to be shallow.
        var pinned = recipe with { Landforms = recipe.Landforms with { Pins = [new LandformPin("One", LandformKind.Crater, 10, 20) { Width = 93_000, Age = 800 }, new LandformPin("Two", LandformKind.Crater, -10, 20) { Width = 93_000, Height = 300, Age = 800 }] } };
        ground = new CoarseSurface(pinned, SharedBodies.Through<HeightStage>(recipe));
        foreach (var (latitude, level) in ((double, int)[])[(11.1, 7), (11.1, 10), (11.3, 14), (10.1, 9), (10.05, 13), (-10.1, 10)])
        {
            ground.Build(CubeSphere.NodeAt(SphereWays.PlaceAt(latitude, 20), level), chunk);
            hash.Add<float>(chunk.Heights);
        }

        Assert.Equal("4d793eb3b16be2ec922518bb30fa3a5c", hash.ToString());
    }

    private static BodyRecipe MoonOf(double age) => new()
    {
        Seed = 7, Radius = Moon, Relief = 0.3, OceanShare = 0, Pressure = 0, Tectonics = new Tectonics { Style = TectonicStyle.None }, Landforms = new Landforms { ResurfacingAge = age },
    };

    private static double3 Anywhere(Random random)
    {
        var (z, angle) = ((2 * random.NextDouble()) - 1, random.NextDouble() * Math.Tau);
        var across = Math.Sqrt(1 - (z * z));
        return new double3(across * Math.Cos(angle), across * Math.Sin(angle), z);
    }

    private static double3 Unit(double3 v) => v * (1 / v.Length());
}
