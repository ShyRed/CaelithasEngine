using System.Buffers;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bark;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Leaves;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Trees;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Textures;

public sealed class MaterialGeneratorTests
{
    private static readonly GenContext Context = new(new GenScratch(0));

    // A material is Visual Output (ADR 0029): each template's four float maps at 128² come out the same twice, and the
    // tiling and coverage properties below hold them, with the Preview drift bound on the material sheets; no hash
    // pins them.
    [Theory]
    [InlineData(MaterialTemplate.Bark)]
    [InlineData(MaterialTemplate.Leaf)]
    [InlineData(MaterialTemplate.Rock)]
    [InlineData(MaterialTemplate.Moss)]
    [InlineData(MaterialTemplate.Soil)]
    [InlineData(MaterialTemplate.Grass)]
    [InlineData(MaterialTemplate.Twig)]
    [InlineData(MaterialTemplate.Needles)]
    [InlineData(MaterialTemplate.FieldStone)]
    [InlineData(MaterialTemplate.SplitWood)]
    [InlineData(MaterialTemplate.SawnWood)]
    [InlineData(MaterialTemplate.Charcoal)]
    [InlineData(MaterialTemplate.Cloth)]
    [InlineData(MaterialTemplate.Fur)]
    [InlineData(MaterialTemplate.Clay)]
    [InlineData(MaterialTemplate.GreyWood)]
    [InlineData(MaterialTemplate.Wool)]
    [InlineData(MaterialTemplate.Leather)]
    [InlineData(MaterialTemplate.SleekFur)]
    [InlineData(MaterialTemplate.Ash)]
    [InlineData(MaterialTemplate.AshenCoal)]
    [InlineData(MaterialTemplate.Embers)]
    [InlineData(MaterialTemplate.Metal)]
    [InlineData(MaterialTemplate.Quilted)]
    [InlineData(MaterialTemplate.WornWood)]
    [InlineData(MaterialTemplate.Hair)]
    public void Template_FixedSeed_EveryMapIsPure(MaterialTemplate template)
    {
        GoldenTest.CheckPure(new MaterialGenerator(), MaterialRecipe.From(template, Seed.From(7), 128), (bundle, golden) =>
        {
            foreach (var map in (string[])["albedo", "normal", "height", "orm"])
            {
                golden.Add<float>(Map(bundle, map).Texels);
            }
        });
    }

    // The blocks of a small leaf, every level of all four textures, come out the same twice. The encoder's own output
    // is pinned across OSes by BlockEncoderTests, and its Version moves with this Generator's.
    [Fact]
    public void Leaf_Compressed_FixedSeed_BlocksArePure()
    {
        GoldenTest.CheckPure(new MaterialTextureGenerator(), MaterialRecipe.From(MaterialTemplate.Leaf, Seed.From(7), 16), (textures, golden) =>
        {
            foreach (var texture in (ReadOnlySpan<CompressedTexture>)[textures.Albedo, textures.Normal, textures.Height, textures.OcclusionRoughnessMetallic])
            {
                foreach (var level in texture.Levels)
                {
                    golden.Add<byte>(level);
                }
            }
        });
    }

    // Every map of every template, of a leaf atlas, of a bark tile, of a baked Leaf Cluster atlas and of the kinds of ground, tiles: the tile started k texels across and j down is the tile
    // rolled by (k, j), so its opposite edges continue, for any Seed. Every op is in one of them, so this covers each
    // op's wrapping; two Seeds each. Only rounding differs where noise is read a whole tile further on. The leaf
    // atlas's material is the Leaf Generator's own leaves.
    [Fact]
    public void Template_AnySeed_EveryMapTilesAcrossItsEdges()
    {
        const int size = 64;
        string[] templates = [.. Enum.GetNames<MaterialTemplate>(), "birch-leaves", "furrowed-bark", "conifer-twigs", "lava", "cinder", "rippled-sand", "stony-plain", "dune-sand"];
        Gen.Select(Gen.ULong, Gen.Int[1, size - 1], Gen.Int[1, size - 1]).Sample((seed, k, j) =>
        {
            foreach (var template in templates)
            {
                var recipe = Atlas(template, Seed.From(seed), size);
                var tile = new MaterialGenerator().Generate(recipe, Context);
                var moved = new MaterialGenerator().Generate(recipe, Context, k, j);
                foreach (var map in (string[])["albedo", "normal", "height", "orm"])
                {
                    var (texels, channels) = Map(tile, map);
                    var (shifted, _) = Map(moved, map);
                    for (var y = 0; y < size; y++)
                    {
                        for (var x = 0; x < size; x++)
                        {
                            for (var c = 0; c < channels; c++)
                            {
                                var expected = texels[((((((y + j) % size) * size) + ((x + k) % size)) * channels) + c)];
                                var actual = shifted[((((y * size) + x) * channels) + c)];
                                Assert.True(Math.Abs(expected - actual) <= 1e-4, $"{template} {map}[{c}] seed {seed} moved ({k}, {j}) at ({x}, {y}): {actual} for {expected}");
                            }
                        }
                    }
                }
            }
        }, iter: 2);

        // A leaf atlas's material is the Leaf Generator's own upper face wherever a leaf covers it.
        var leaves = new LeafGenerator().Generate(LeafAtlas("birch-leaves", Seed.From(5), size), Context);
        var maps = new MaterialGenerator().Generate(Atlas("birch-leaves", Seed.From(5), size), Context);
        for (var t = 0; t < size * size * 4; t++)
        {
            Assert.True(leaves.Albedo[t - (t % 4) + 3] <= 0 || leaves.Albedo[t] == maps.Albedo[t], $"albedo float {t}: {maps.Albedo[t]} for {leaves.Albedo[t]}");
        }
    }

    // A compressed leaf atlas keeps its alpha-tested coverage in every mip down to 16², within 1% of level 0, its
    // level 0 decodes close to the float maps it was encoded from, and it survives the Asset Cache's codec. A leaf-cluster
    // atlas's twigs or sprays cover about 40% of their cells and its dense cell about 60%, as the tree mesher assumes;
    // the baked ones, at true leaf size, cover 20 to 35% (docs/research/nature-twig-reference.md); a flower head atlas's
    // fourteen heads and fallen leaves fill 25 to 45% of its sixteen cells. Coverage holds within
    // 1% where N5b's brief asks 5%. The 64² coarse rung, generated on its own, holds the same picture: its coverage is
    // within 3% of the full map's (a flower head atlas's once held only its first cells, at twice the scale).
    [Theory]
    [InlineData("Leaf", 0.2, 0.8)]
    [InlineData("Twig", 0.4, 0.5)]
    [InlineData("Needles", 0.4, 0.5)]
    [InlineData("birch-leaves", 0.15, 0.5)]
    [InlineData("broadleaf-twigs", 0.26, 0.5)]
    [InlineData("birch-twigs", 0.2, 0.45)]
    [InlineData("conifer-twigs", 0.3, 0.55)]
    [InlineData("flower-heads", 0.25, 0.45)]
    public void Leaf_Compressed_KeepsCoverageDownTheMipsAndDecodesCloseToItsMaps(string template, double least, double most)
    {
        var recipe = Atlas(template, Seed.From(3), 256);
        var bundle = new MaterialGenerator().Generate(recipe, Context);
        var textures = new MaterialTextureGenerator().Generate(recipe, Context);

        Assert.Equal(Ktx2Format.Bc7Srgb, textures.Albedo.Format);
        Assert.Equal(9, textures.Albedo.Levels.Length); // 256 down to 1
        var top = Coverage(textures.Albedo, 0);
        Assert.InRange(top, least, most);
        for (var level = 1; (256 >> level) >= 16; level++)
        {
            Assert.InRange(Coverage(textures.Albedo, level), top - 0.01, top + 0.01);
        }

        var coarse = new MaterialTextureGenerator().Generate(Atlas(template, Seed.From(3), 64), Context);
        Assert.InRange(Coverage(coarse.Albedo, 0), top - 0.03, top + 0.03);

        var decoded = BlockEncoder.Decode(Ktx2Format.Bc7Srgb, 256, 256, textures.Albedo.Levels[0]);
        var error = 0.0;
        for (var t = 0; t < 256 * 256; t++)
        {
            var alpha = bundle.Albedo[(t * 4) + 3];
            error += Math.Abs((decoded[(t * 4) + 3] / 255.0) - alpha);
            if (alpha > 0.5f)
            {
                error += Math.Abs(Srgb.ToLinear(decoded[(t * 4) + 1]) - bundle.Albedo[(t * 4) + 1]);
            }
        }

        Assert.InRange(error / (256 * 256), 0, 0.01);

        // What the Asset Cache stores reads back as the same blocks.
        var writer = new ArrayBufferWriter<byte>();
        MaterialTextures.Codec.Write(textures, writer);
        var cached = MaterialTextures.Codec.Read(writer.WrittenSpan);
        Assert.Equal(textures.Albedo.Levels, cached.Albedo.Levels);
        Assert.Equal(textures.OcclusionRoughnessMetallic.Levels, cached.OcclusionRoughnessMetallic.Levels);
    }

    // Cracks laid as lines: a straight way across meets one after as much as is asked for, over the tile's edge too. Where they meet they cross or the later one ends, as asked: then it is the
    // letter T and not an X. The densest and longest that may be asked for come to an end too, by a number of cracks and not by chance.
    [Theory]
    [InlineData("an uneven net", 0.1, 0.4, 0.3, 0.0)]
    [InlineData("long, straight and across everything", 0.12, 2.5, 0.0, 1.0)]
    public void Fractures_LieAsFarApartAsAsked_AndCrossOrEnd(string what, double spacing, double length, double wander, double crossing)
    {
        const int Size = 1024;
        foreach (var (shortest, most) in (ReadOnlySpan<(double, double)>)[(0.02, 0), (4, 0), (4, 1)])
        {
            var extreme = new TextureGraphBuilder();
            var (dense, flat) = (extreme.Fractures(new FractureOptions { Spacing = 0.01, Length = shortest, Width = 0.0005, Wander = 1, Branches = 6, Crossing = most }), extreme.Constant(0.5));
            var covered = new MaterialGenerator().Generate(
                new MaterialRecipe(Seed.From(1), extreme.Build(new MaterialChannels(extreme.Map(flat, [new ColourStop(0, 1, 1, 1), new ColourStop(1, 1, 1, 1)]), extreme.HeightToNormal(flat, 0.01), dense, flat, flat, flat)), 128), Context).Height;
            Assert.True(covered.Count(value => value > 0) > covered.Length / 4);
        }

        var (met, edge, crosses, ends) = (0.0, 0, 0, 0);
        for (var seed = 0UL; seed < 4; seed++)
        {
            var graph = new TextureGraphBuilder();
            var lines = graph.Fractures(new FractureOptions { Spacing = spacing, Length = length, Width = 0.006, Wander = wander, Crossing = crossing, Faint = 0 });
            var plain = graph.Constant(0.5);
            var height = new MaterialGenerator().Generate(
                new MaterialRecipe(Seed.From(seed), graph.Build(new MaterialChannels(graph.Map(plain, [new ColourStop(0, 1, 1, 1), new ColourStop(1, 1, 1, 1)]), graph.HeightToNormal(plain, 0.01), lines, plain, plain, plain)), Size), Context).Height;
            bool IsIn(int x, int y) => height[((y & (Size - 1)) * Size) + (x & (Size - 1))] > 0.25f;
            for (var line = 0; line < Size; line += 16)
            {
                for (var at = 0; at < Size; at++)
                {
                    met += (IsIn(at, line) && !IsIn(at - 1, line) ? 1 : 0) + (IsIn(line, at) && !IsIn(line, at - 1) ? 1 : 0);
                }

                edge += IsIn(0, line) != IsIn(Size - 1, line) ? 1 : 0;
            }

            // Around a place in the middle of a crack: two arms on a line, three where one ends at it or two cross at a narrow angle, four where they cross.
            for (var y = 0; y < Size; y += 2)
            {
                for (var x = 0; x < Size; x += 2)
                {
                    if (height[(y * Size) + x] < 0.9f)
                    {
                        continue;
                    }

                    var arms = 0;
                    for (var k = 0; k < 64; k++)
                    {
                        arms += Arm(k) && !Arm(k - 1) ? 1 : 0;
                    }

                    (crosses, ends) = (crosses + (arms == 4 ? 1 : 0), ends + (arms == 3 ? 1 : 0));

                    bool Arm(int k) => IsIn(x + (int)Math.Round(10 * Math.Cos(k * Math.PI / 32)), y + (int)Math.Round(10 * Math.Sin(k * Math.PI / 32)));
                }
            }
        }

        var apart = 4 * 2 * (Size / 16) / met;
        Assert.True(Math.Abs((apart / spacing) - 1) < 0.35, $"{what}: one every {apart:0.000} of the tile.");
        Assert.True(edge < 0.1 * 4 * (Size / 16), $"{what}: {edge} places of its edges don't go on.");
        Assert.True(crossing > 0 ? crosses > 0.5 * ends : crosses < 0.2 * ends, $"{what}: {crosses} places where two cross and {ends} where one ends.");
    }

    // What a kind of ground asks for is what its maps show, whatever its Seed: its colour, how large its stones are, how much lichen is on it, and how much
    // its brightness varies, which photographs have far more of than paint (docs/research/volcanic-ground.md). Broken lava, cinder and a river's gravel
    // come from one Recipe, and so do the plains of a hot and a cold desert, as bright as satellites see stony desert; dunes and a beach come from another, and
    // are as bright as the sand that is asked for (docs/research/desert-ground.md). A dry lake's salt and mud come from a third. Broken lava, pale lichen over
    // black gaps, varies most: by 1.03, and a standard deviation of 0.02 from Seed to Seed. The first Seed's, the most of 2,566, varies by 1.10.
    [Fact]
    public void Ground_AnySeed_ShowsWhatItsRecipeAsksFor()
    {
        const int size = 256;
        Shows(324785888649);
        Gen.ULong.Sample(Shows, iter: 3);

        static void Shows(ulong number)
        {
            var seed = Seed.From(number);
            var lava = Seen(GroundMaterials.Of(new LavaGround(), seed, size));
            var broken = Seen(GroundMaterials.Of(RubbleGround.BrokenLava, seed, size));
            var cinder = Seen(GroundMaterials.Of(RubbleGround.Cinder, seed, size));
            var gravel = Seen(GroundMaterials.Of(RubbleGround.RiverGravel, seed, size));
            var plain = Seen(GroundMaterials.Of(RubbleGround.StonyPlain, seed, size));
            var salt = Seen(GroundMaterials.Of(CrustGround.Salt, seed, size));
            var mud = Seen(GroundMaterials.Of(CrustGround.Mud, seed, size));
            foreach (var (name, seen, least, most, calm, rough) in (ReadOnlySpan<(string, Ground, double, double, double, double)>)
                [
                    ("lava", lava, 0.010, 0.030, 0.3, 1.1), ("broken lava", broken, 0.025, 0.060, 0.3, 1.2), ("cinder", cinder, 0.030, 0.070, 0.3, 1.1), ("gravel", gravel, 0.12, 0.26, 0.3, 1.1), ("stony plain", plain, 0.13, 0.18, 0.4, 1.1),
                    ("cold plain", Seen(GroundMaterials.Of(RubbleGround.ColdPlain, seed, size)), 0.12, 0.19, 0.25, 1.1), ("dune", Seen(GroundMaterials.Of(SandGround.Dune, seed, size)), 0.32, 0.37, 0.1, 1.1),
                    ("beach", Seen(GroundMaterials.Of(SandGround.Beach, seed, size)), 0.31, 0.36, 0.05, 1.1), ("salt", salt, 0.45, 0.62, 0.03, 0.3), ("mud", mud, 0.15, 0.26, 0.1, 0.5),
                    ("water ice", Seen(GroundMaterials.Of(CrustGround.WaterIce, seed, size)), 0.27, 0.36, 0.02, 0.3),
                ])
            {
                Assert.True(seen.Brightness >= least && seen.Brightness <= most, $"{name}, seed {number}: {seen.Brightness:0.000} bright");
                Assert.True(seen.Varies > calm && seen.Varies < rough, $"{name}, seed {number}: varies by {seen.Varies:0.00}");
            }

            // As much dust shows between the stones as is asked for.
            foreach (var share in (ReadOnlySpan<double>)[0.35, 0.7])
            {
                var height = new MaterialGenerator().Generate(GroundMaterials.Of(RubbleGround.StonyPlain with { FineShare = share }, seed, 512), Context).Height;
                var free = height.Count(one => one < 0.27) / (double)height.Length;
                Assert.True(Math.Abs(free - share) < 0.08, $"seed {number}: {free:0.00} of the ground is free for {share}");
            }

            // It is darker than old lava, which is grown over.
            Assert.True(lava.Brightness < 0.8 * broken.Brightness, $"seed {number}: lava {lava.Brightness:0.000} beside old lava {broken.Brightness:0.000}");

            // Lava's skin is grey, cinder has red-brown grains.
            Assert.True(lava.RedToBlue < 1.25 && cinder.RedToBlue > 1.4, $"seed {number}: red to blue {lava.RedToBlue:0.00} and {cinder.RedToBlue:0.00}");

            var bare = Seen(GroundMaterials.Of(RubbleGround.BrokenLava with { Lichen = 0 }, seed, size));
            Assert.True(broken.Brightness > bare.Brightness, $"seed {number}: lichen makes {bare.Brightness:0.000} to {broken.Brightness:0.000}");

            // Ridges of salt along the cracks are brighter than what lies between.
            var ridged = Seen(GroundMaterials.Of(CrustGround.SaltPlates, seed, size));
            var flat = Seen(GroundMaterials.Of(CrustGround.SaltPlates with { Edge = 0 }, seed, size));
            Assert.True(ridged.Brightness > flat.Brightness, $"seed {number}: ridges make {flat.Brightness:0.000} to {ridged.Brightness:0.000}");

            // Where a crust's lumps grow over its cracks, less of the dark beneath shows.
            var ragged = Seen(GroundMaterials.Of(CrustGround.Mud with { Ragged = 1 }, seed, size));
            Assert.True(ragged.Brightness > mud.Brightness, $"seed {number}: ragged cracks make {mud.Brightness:0.000} to {ragged.Brightness:0.000}");

            // The form for weak GPUs has all of the gaps' darkness in its colour.
            var weak = Seen(GroundMaterials.Of(RubbleGround.BrokenLava, seed, size, isPlain: true));
            Assert.True(weak.Brightness < broken.Brightness, $"seed {number}: {weak} beside {broken}");
        }
    }

    private readonly record struct Ground(double Brightness, double Varies, double RedToBlue);

    private static Ground Seen(MaterialRecipe recipe)
    {
        var albedo = new MaterialGenerator().Generate(recipe, Context).Albedo;
        double red = 0, blue = 0, sum = 0, squares = 0;
        for (var t = 0; t < albedo.Length; t += 4)
        {
            var light = (0.2126 * albedo[t]) + (0.7152 * albedo[t + 1]) + (0.0722 * albedo[t + 2]);
            (red, blue, sum, squares) = (red + albedo[t], blue + albedo[t + 2], sum + light, squares + (light * light));
        }

        var mean = sum / (albedo.Length / 4);
        return new Ground(mean, Math.Sqrt(Math.Max(0, (squares / (albedo.Length / 4)) - (mean * mean))) / mean, red / blue);
    }

    // Low dunes of sand with ripples that follow each: what a game builds from Lobe, Along and Waves itself, nothing like lava.
    private static MaterialRecipe RippledSand(Seed seed, int size)
    {
        var g = new TextureGraphBuilder();
        var dunes = new SplatOptions { Shape = SplatShape.Lobe, Count = 24, Size = 0.2, Stretch = 0.6, RotationJitter = 0.05, Seed = 2 };
        var ripples = g.Waves(g.Splat(dunes with { Output = SplatOutput.Along }), count: 40);
        var height = g.Blend(BlendMode.Add, g.Levels(g.Splat(dunes), 0, 1, 0, 0.8), ripples, opacity: 0.2);
        var colour = g.Map(height, [ColourStop.FromSrgb(0, 150, 120, 84), ColourStop.FromSrgb(1, 204, 176, 132)]);
        return new MaterialRecipe(seed, g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.01), height, g.Constant(0.9), g.HeightToAO(height, 0.02, 0.01), g.Constant(0))), size);
    }

    // A built-in template by name, a Leaf Generator atlas ("broadleaf-leaves" or "birch-leaves", 2 × 2), the
    // furrowed Bark Generator tile ("furrowed-bark"), a Twig Generator's baked atlas ("broadleaf-twigs",
    // "birch-twigs" or "conifer-twigs"), the default flower head atlas ("flower-heads"), or a kind of ground ("lava", "cinder", "rippled-sand", "stony-plain" or "dune-sand").
    private static MaterialRecipe Atlas(string template, Seed seed, int size) =>
        template == "furrowed-bark" ? BarkMaterials.Tile(BarkSpecies.Furrowed(seed) with { Size = size })
        : template == "flower-heads" ? FlowerHeadMaterials.Atlas(new FlowerHeadRecipe { Seed = seed }, size)
        : template == "lava" ? GroundMaterials.Of(new LavaGround(), seed, size)
        : template == "cinder" ? GroundMaterials.Of(RubbleGround.Cinder, seed, size)
        : template == "rippled-sand" ? RippledSand(seed, size)
        : template == "stony-plain" ? GroundMaterials.Of(RubbleGround.StonyPlain, seed, size)
        : template == "dune-sand" ? GroundMaterials.Of(SandGround.Dune, seed, size)
        : template.EndsWith("-twigs", StringComparison.Ordinal) ? TwigMaterials.Atlas(Twigs(template, seed) with { Size = size })
        : template.EndsWith("-leaves", StringComparison.Ordinal) ? LeafMaterials.Atlas(LeafAtlas(template, seed, size))
        : MaterialRecipe.From(Enum.Parse<MaterialTemplate>(template), seed, size);

    private static TwigRecipe Twigs(string template, Seed seed) => template switch
    {
        "birch-twigs" => TwigSpecies.Birch(seed),
        "conifer-twigs" => TwigSpecies.Conifer(seed),
        _ => TwigSpecies.Broadleaf(seed),
    };

    private static LeafRecipe LeafAtlas(string template, Seed seed, int size) =>
        (template == "birch-leaves" ? LeafSpecies.Birch(seed) : LeafSpecies.Broadleaf(seed)) with { Size = size, Cells = 2 };

    private static (float[] Texels, int Channels) Map(MaterialBundle bundle, string map) => map switch
    {
        "albedo" => (bundle.Albedo, 4),
        "normal" => (bundle.Normal, 2),
        "height" => (bundle.Height, 1),
        _ => (bundle.OcclusionRoughnessMetallic, 3),
    };

    private static double Coverage(CompressedTexture texture, int level)
    {
        var size = texture.Width >> level;
        var rgba = BlockEncoder.Decode(texture.Format, size, size, texture.Levels[level]);
        var above = 0;
        for (var i = 3; i < rgba.Length; i += 4)
        {
            above += rgba[i] > 127 ? 1 : 0;
        }

        return above / (double)(size * size);
    }
}
