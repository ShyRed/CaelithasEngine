using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Tests.Meshes;
using CaelithasEngine.Procedural.Wood;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Wood;

public sealed class WoodGeneratorTests
{
    private const int Scratch = 16 << 20;

    // Mass and hull are Gameplay Output, pinned on every OS (ADR 0029), and the same made alone. The levels are Visual Output: the
    // same twice.
    [Theory]
    [InlineData(1, WoodEnd.Sawn, "daa87f6d4a59c0210718f6dd42f40d40")]
    [InlineData(3, WoodEnd.Chopped, "173d343504a0c755e8616874af508a81")]
    public void The_physics_is_pinned_and_every_level_is_pure(int split, WoodEnd end, string hash)
    {
        var recipe = new WoodRecipe(Seed.From(7)) { Split = split, To = end, Crook = 0.05, Burnt = 0.4 };
        var levels = new List<string>();
        GoldenTest.Check(new WoodGenerator(), recipe, version: 1, hash, (bundle, golden) =>
        {
            golden.Add(bundle.Physics.Mass).Add(bundle.Physics.Hulls[0].Points);
            var alone = WoodGenerator.PhysicsOf(recipe);
            Assert.Equal(bundle.Physics.Mass, alone.Mass);
            Assert.Equal(bundle.Physics.Hulls[0].Points, alone.Hulls[0].Points);
            using var one = new GoldenHash();
            foreach (var level in bundle.Levels)
            {
                one.Add(level.Vertices).Add(level.Indices);
            }

            levels.Add(one.ToString());
        }, Scratch);

        Assert.Equal(2, levels.Count);
        Assert.Equal(levels[0], levels[1]);
    }

    // Whatever is asked for, from a match to a trunk, however split, cut and burnt: every level is one closed surface that faces out,
    // as thick and long as asked, its mass is its volume's, and its hull has nearly the same size.
    [Fact]
    public void Any_piece_is_closed_and_as_large_as_asked()
    {
        var ends = Gen.Enum<WoodEnd>();
        Gen.Select(Gen.ULong, Gen.Double[0.005, 1], Gen.Double[1, 40], Gen.Double[0, 0.2], Gen.Int[1, 8], Gen.Select(ends, ends), Gen.Double[0, 1], Gen.Double[0, 1]).Sample((seed, thickness, slender, crook, split, cut, burnt, from) =>
        {
            var length = Math.Clamp(thickness * slender, 0.02, 30);
            var recipe = new WoodRecipe(Seed.From(seed)) { Length = length, Thickness = thickness, Taper = 0.5 * crook, Crook = crook, Split = split, From = cut.Item1, To = cut.Item2, Burnt = burnt, BurntFrom = from };
            var wood = new WoodGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch)));

            // The mass is that of the piece without its bark's swells, which go up to a seventh of its radius in waves longer than it is thick. Over a long piece they even out. A split one hardly longer than thick may lie
            // in a single swell, and its volume grows by the square of that.
            var most = split > 1 && length < 2.5 * thickness ? 1.3 : 1.2;
            for (var n = 0; n < MeshBundle.LevelCount; n++)
            {
                var volume = ClosedMesh.Check(wood.Levels[n], $"{recipe}, level {n}");

                // An end that is cut or broken lacks some, and a coarse level's few sides cut its corners.
                var least = (n == 3 ? 0.6 : 0.8) * (cut == (WoodEnd.Sawn, WoodEnd.Sawn) ? 1 : 0.45);
                Assert.InRange(volume * WoodGenerator.Density / wood.Physics.Mass, least, most);
            }

            // The bumps go at most a seventh of its thickness beyond the hull, splinters half of it, and a great bend a little more.
            var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (var point in wood.Physics.Hulls[0].Points)
            {
                (low, high) = (Vector3.Min(low, point), Vector3.Max(high, point));
            }

            var slack = new Vector3((float)(0.7 * thickness), (float)((0.15 * thickness) + (0.035 * crook * length)), (float)((0.15 * thickness) + (0.035 * crook * length)));
            Assert.True(Vector3.Min(wood.BoundsMin, low - slack) == low - slack && Vector3.Max(wood.BoundsMax, high + slack) == high + slack, $"{recipe} reaches from {wood.BoundsMin} to {wood.BoundsMax}, its hull from {low} to {high}.");
            Assert.InRange(high.X - low.X, 0.99 * length, 1.01 * length);
        }, iter: 150, seed: "4aSq93qhAlJ4");
    }

    // Wound cloth of any size and care is closed at every level, about as large as asked, and the same twice.
    [Fact]
    public void Any_wrap_is_closed_and_about_as_large_as_asked()
    {
        Gen.Select(Gen.ULong, Gen.Double[0.01, 1], Gen.Double[1, 10], Gen.Double[0.1, 1], Gen.Double[0, 1], Gen.Double[0, 1]).Sample((seed, thickness, slender, strip, lumps, burnt) =>
        {
            var recipe = new WrapRecipe(Seed.From(seed)) { Length = Math.Max(thickness * slender, 0.02), Thickness = thickness, Taper = 0.5 * burnt, Strip = Math.Max(thickness * strip, 0.004), Lumps = lumps, Burnt = burnt };
            GoldenTest.CheckPure(new WrapGenerator(), recipe, (bundle, golden) =>
            {
                for (var n = 0; n < MeshBundle.LevelCount; n++)
                {
                    var volume = ClosedMesh.Check(bundle.Levels[n], $"{recipe}, level {n}");
                    Assert.InRange(volume * WrapGenerator.Density / bundle.Physics.Mass, 0.25, 1.45);
                    golden.Add(bundle.Levels[n].Vertices).Add(bundle.Levels[n].Indices);
                }

                Assert.Equal(recipe.Length, bundle.BoundsMax.X - bundle.BoundsMin.X, 1e-3 * recipe.Length);
            }, Scratch);
        }, iter: 60);
    }

    // An ember bed of any size stays within its width and close to the ground, the same twice; it glows only where there are coals, and a
    // bed with more ash has more grey coals and fewer black ones.
    [Fact]
    public void Any_ember_bed_stays_in_its_place_and_glows_only_among_coals()
    {
        var many = new EmberBedGenerator().Generate(new EmberBedRecipe(Seed.From(3)) { Coals = 90 }, new GenContext(new GenScratch(Scratch)));
        TestContext.Current.TestOutputHelper?.WriteLine("a bed of 90 coals, glow and all, has triangles " + string.Join(", ", many.Levels.ToArray().Select(level => level.Triangles)));
        Gen.Select(Gen.ULong, Gen.Double[0.1, 5], Gen.Double[0.05, 0.33], Gen.Double[0.03, 0.33], Gen.Int[0, 200], Gen.Double[0, 1], Gen.Double[0, 1]).Sample((seed, width, height, size, coals, ash, ragged) =>
        {
            var recipe = new EmberBedRecipe(Seed.From(seed)) { Width = width, Height = Math.Clamp(height * width, 0.005, 1), Coals = coals, CoalSize = Math.Clamp(size * width, 0.01, 0.5), Ash = ash, Ragged = ragged };
            GoldenTest.CheckPure(new EmberBedGenerator(), recipe, (bundle, golden) =>
            {
                var most = (0.52 * width) + (1.6 * recipe.CoalSize);
                Assert.True(Math.Max(Math.Max(bundle.BoundsMax.X, bundle.BoundsMax.Z), -Math.Min(bundle.BoundsMin.X, bundle.BoundsMin.Z)) < most, $"{recipe} reaches from {bundle.BoundsMin} to {bundle.BoundsMax}.");
                Assert.InRange(bundle.BoundsMax.Y, 0.3 * recipe.Height, (2 * recipe.Height) + (4 * recipe.CoalSize));
                foreach (var level in bundle.Levels)
                {
                    golden.Add(level.Vertices).Add(level.Indices);
                    Assert.True(coals > 0 || level.Submeshes.Length == 1, "A bed without coals is all ash.");
                }
            }, 2 * Scratch);
        }, iter: 60);

        var shares = Enumerable.Range(0, 3).Select(n => Shares(new EmberBedRecipe(Seed.From(3)) { Ash = n / 2.0 })).ToArray();
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("; ", shares.Select(s => $"ash {s[0]:P0}, black {s[1]:P0}, ashen {s[2]:P0}, glow {s[3]:P0}")));
        Assert.True(shares[0][2] == 0 && shares[1][2] > 0 && shares[1][2] < shares[2][2] && shares[0][1] > shares[1][1] && shares[1][1] > 0 && shares[2][1] == 0);
        Assert.InRange(shares[1][EmberBedMaterials.Glow], 0.05, 0.3);

        // The share of each material in the area, seen from straight above and as if nothing hid anything.
        double[] Shares(EmberBedRecipe recipe)
        {
            var level = new EmberBedGenerator().Generate(recipe, new GenContext(new GenScratch(Scratch))).Levels[0];
            var areas = new double[EmberBedMaterials.Count];
            foreach (var part in level.Submeshes)
            {
                for (var i = (int)part.FirstIndex; i < part.FirstIndex + part.IndexCount; i += 3)
                {
                    var (a, b, c) = (level.Vertices[(int)level.Indices[i]].Position, level.Vertices[(int)level.Indices[i + 1]].Position, level.Vertices[(int)level.Indices[i + 2]].Position);
                    areas[part.Material] += Math.Max(0, Vector3.Cross(b - a, c - a).Y / 2);
                }
            }

            return [.. areas.Select(area => area / areas.Sum())];
        }
    }

    // Wood that burns down keeps its shape and turns to char from where the fire is: none of it, more and more, and then all.
    [Fact]
    public void More_burnt_is_more_char_from_the_fire_on()
    {
        var log = WoodRecipe.Firewood(Seed.From(4)) with { BurntFrom = 1 };
        var before = 0.0;
        var whole = Made(0);
        for (var burnt = 0.0; burnt <= 1; burnt += 0.125)
        {
            var now = Made(burnt);
            Assert.Equal(whole.Physics.Hulls[0].Points, now.Physics.Hulls[0].Points);
            var (charred, all, nearest) = Area(now.Levels[0]);
            Assert.InRange(charred / all, burnt == 0 ? 0 : before + 1e-6, burnt == 0 ? 0 : 1);
            Assert.True(burnt is 0 or 1 || Math.Abs(1 - burnt - nearest) < 0.12, $"The char at {burnt} ends at {nearest} of the length.");
            before = charred / all;
        }

        Assert.Equal(1, before, 1e-9);

        MeshBundle Made(double burnt) => new WoodGenerator().Generate(log with { Burnt = burnt }, new GenContext(new GenScratch(Scratch)));

        // The char's area, all of it, and how far from the far end it comes, as a share of the length.
        (double Charred, double All, double Nearest) Area(DetailLevel level)
        {
            var (charred, all, nearest) = (0.0, 0.0, 1.0);
            foreach (var part in level.Submeshes)
            {
                for (var i = (int)part.FirstIndex; i < part.FirstIndex + part.IndexCount; i += 3)
                {
                    var (a, b, c) = (level.Vertices[(int)level.Indices[i]].Position, level.Vertices[(int)level.Indices[i + 1]].Position, level.Vertices[(int)level.Indices[i + 2]].Position);
                    var area = Vector3.Cross(b - a, c - a).Length() / 2;
                    all += area;
                    if (part.Material == WoodMaterials.Charcoal)
                    {
                        charred += area;
                        nearest = Math.Min(nearest, (a.X / log.Length) + 0.5);
                    }
                }
            }

            return (charred, all, nearest);
        }
    }

    // In every pile the pieces lie on the ground or on one another: none under the ground, none in the middle of another, and round a
    // fire the end that burns is the one at the middle.
    [Theory]
    [InlineData("star", 2)]
    [InlineData("star", 5)]
    [InlineData("star", 6)]
    [InlineData("star", 9)]
    [InlineData("tent", 6)]
    [InlineData("stack", 7)]
    public void Pieces_of_a_pile_lie_beside_one_another(string kind, int count)
    {
        const double Length = 0.5;
        const double Thickness = 0.1;
        var places = kind switch
        {
            "star" => WoodPile.Star(Seed.From(3), count, Length, Thickness),
            "tent" => WoodPile.Tent(Seed.From(3), count, Length, Thickness),
            _ => WoodPile.Stack(Seed.From(3), count, 4, Length, Thickness),
        };
        Assert.Equal(kind == "stack" ? 26 : count, places.Length);
        var axes = places.Select(p => (From: End(p, -1), To: End(p, 1))).ToArray();
        for (var i = 0; i < axes.Length; i++)
        {
            Assert.InRange(Math.Min(axes[i].From.Y, axes[i].To.Y), 0.28 * Thickness, 10);
            if (kind != "stack")
            {
                Assert.True(new Vector2(axes[i].From.X, axes[i].From.Z).Length() < new Vector2(axes[i].To.X, axes[i].To.Z).Length() - (0.4 * Length));
            }

            for (var k = 0; k < i; k++)
            {
                var nearest = double.MaxValue;
                for (var a = 0; a <= 20; a++)
                {
                    for (var b = 0; b <= 20; b++)
                    {
                        nearest = Math.Min(nearest, Vector3.Distance(Vector3.Lerp(axes[i].From, axes[i].To, a / 20f), Vector3.Lerp(axes[k].From, axes[k].To, b / 20f)));
                    }
                }

                Assert.True(nearest > 0.8 * Thickness, $"Pieces {k} and {i} of a {kind} are {nearest} m apart, and {Thickness} m thick.");
            }
        }

        static Vector3 End(MeshTransform place, int side) => place.Translation + Vector3.Transform(new Vector3((float)(side * Length / 2), 0, 0), place.Rotation);
    }
}
