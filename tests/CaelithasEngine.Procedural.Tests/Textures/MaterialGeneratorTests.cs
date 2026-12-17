using System.Buffers;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bark;
using CaelithasEngine.Procedural.Leaves;
using CaelithasEngine.Procedural.Textures;
using CsCheck;

namespace CaelithasEngine.Procedural.Tests.Textures;

public sealed class MaterialGeneratorTests
{
    private static readonly GenContext Context = new(new GenScratch(0));

    // Each template's four float maps are pinned at 128², so a change in any op, template or the packing is versioned.
    [Theory]
    [InlineData(MaterialTemplate.Bark, "albedo", "569941368b65da1651384655ebad566c")]
    [InlineData(MaterialTemplate.Bark, "normal", "c8a9ed864533da7a4428990724b14977")]
    [InlineData(MaterialTemplate.Bark, "height", "a51f28579e88a772b754d4215978a152")]
    [InlineData(MaterialTemplate.Bark, "orm", "9db643380e7067606d4ba2837d07e570")]
    [InlineData(MaterialTemplate.Leaf, "albedo", "c37a45081510710fba0c248ea27a1582")]
    [InlineData(MaterialTemplate.Leaf, "normal", "d7aba2871a4a21a9bbe6f44980f43478")]
    [InlineData(MaterialTemplate.Leaf, "height", "d190da9d194960ebbc53277399d9d31b")]
    [InlineData(MaterialTemplate.Leaf, "orm", "97ccf79ac0a17b1056b28b096f74f9ad")]
    [InlineData(MaterialTemplate.Rock, "albedo", "9a71801754bc5da0554f69f56295bd10")]
    [InlineData(MaterialTemplate.Rock, "normal", "7ab305ab4c1eae72a348b6783489f479")]
    [InlineData(MaterialTemplate.Rock, "height", "a7f77a18c0874e2bd945d35740a553f2")]
    [InlineData(MaterialTemplate.Rock, "orm", "41f1a7baba5526760f15f24731476b38")]
    [InlineData(MaterialTemplate.Moss, "albedo", "9786d4adb49005e0d56dfa0987bf9bd0")]
    [InlineData(MaterialTemplate.Moss, "normal", "ea262d2ca8537cdabd08985d8fa20978")]
    [InlineData(MaterialTemplate.Moss, "height", "080d5f253abf11b886f35c0a22834725")]
    [InlineData(MaterialTemplate.Moss, "orm", "e2482af0ad2d2ca18dd90282432aa243")]
    [InlineData(MaterialTemplate.Soil, "albedo", "5236f8d7feb2d6df85e161247b626b8b")]
    [InlineData(MaterialTemplate.Soil, "normal", "b14e1c9e6a1756fc9afde62b14e0a51f")]
    [InlineData(MaterialTemplate.Soil, "height", "a01864355b384d3214fc096f5e56b827")]
    [InlineData(MaterialTemplate.Soil, "orm", "743a34c58818babbe2d3b892ba7f3657")]
    [InlineData(MaterialTemplate.Grass, "albedo", "22d5e9b4c06e7aa4e047ad1aa506e140")]
    [InlineData(MaterialTemplate.Grass, "normal", "51d0e0f9128e25c7db3bdc3655f548d1")]
    [InlineData(MaterialTemplate.Grass, "height", "b0bd2f6d6bc91aea67167237b89b73ec")]
    [InlineData(MaterialTemplate.Grass, "orm", "b1cba01eca57dc2a54d5f0d5628f804a")]
    [InlineData(MaterialTemplate.Twig, "albedo", "a04d662a9c14c885868e16ee061649dc")]
    [InlineData(MaterialTemplate.Twig, "normal", "9eeb3b4557243aa317287e709baf5833")]
    [InlineData(MaterialTemplate.Twig, "height", "7dcd3302260ca82a2fc62db0a7502e0f")]
    [InlineData(MaterialTemplate.Twig, "orm", "9e2a2f0d3e9a1cb1ad2b45763c46772d")]
    [InlineData(MaterialTemplate.Needles, "albedo", "b1ee24ec38ffc34bc4279e130c981587")]
    [InlineData(MaterialTemplate.Needles, "normal", "44fb5ee47ea2e32c6461ebfc3ad85777")]
    [InlineData(MaterialTemplate.Needles, "height", "d0b89454c0fcff1cb5e441996e2c9360")]
    [InlineData(MaterialTemplate.Needles, "orm", "15f6b97e7c371b8e0741e46a0f812839")]
    public void Template_FixedSeed_EachMapIsPinned(MaterialTemplate template, string map, string hash)
    {
        GoldenTest.Check(new MaterialGenerator(), MaterialRecipe.From(template, Seed.From(7), 128), version: 1, hash, (bundle, golden) =>
            golden.Add<float>(Map(bundle, map).Texels));
    }

    // The blocks of a small leaf, every level of all four textures, are pinned too, so the encoder's output is checked
    // for equality across OSes here, and the Version that keys the Asset Cache moves with the maps and the encoder.
    [Fact]
    public void Leaf_Compressed_FixedSeed_BlocksArePinned()
    {
        GoldenTest.Check(new MaterialTextureGenerator(), MaterialRecipe.From(MaterialTemplate.Leaf, Seed.From(7), 16), version: 1_001_001, "f8df0212ee53925518e3904e51cc60e5", (textures, golden) =>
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

    // Every map of every template, of a leaf atlas and of a bark tile, tiles: the tile started k texels across and j down is the tile
    // rolled by (k, j), so its opposite edges continue, for any Seed. Every op is in one of them, so this covers each
    // op's wrapping; two Seeds each. Only rounding differs where noise is read a whole tile further on. The leaf
    // atlas's material is the Leaf Generator's own leaves.
    [Fact]
    public void Template_AnySeed_EveryMapTilesAcrossItsEdges()
    {
        const int size = 64;
        string[] templates = [.. Enum.GetNames<MaterialTemplate>(), "birch-leaves", "furrowed-bark"];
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
    // atlas's twigs or sprays cover about 40% of their cells and its dense cell about 60%, as the tree mesher assumes.
    [Theory]
    [InlineData("Leaf", 0.2, 0.8)]
    [InlineData("Twig", 0.4, 0.5)]
    [InlineData("Needles", 0.4, 0.5)]
    [InlineData("birch-leaves", 0.15, 0.5)]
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

    // A built-in template by name, a Leaf Generator atlas ("broadleaf-leaves" or "birch-leaves", 2 × 2) or the
    // furrowed Bark Generator tile ("furrowed-bark").
    private static MaterialRecipe Atlas(string template, Seed seed, int size) =>
        template == "furrowed-bark" ? BarkMaterials.Tile(BarkSpecies.Furrowed(seed) with { Size = size })
        : template.EndsWith("-leaves", StringComparison.Ordinal) ? LeafMaterials.Atlas(LeafAtlas(template, seed, size))
        : MaterialRecipe.From(Enum.Parse<MaterialTemplate>(template), seed, size);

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
