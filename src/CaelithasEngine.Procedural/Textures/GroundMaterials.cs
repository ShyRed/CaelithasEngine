using Brutal.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>Lava that flowed and set: lobes that lie over one another, some with a skin in ropes round their front, rusty or grown over in places.</summary>
/// <remarks>Lengths are in metres, colours linear, each part from 0 to 1. <see cref="GroundMaterials.Of(in LavaGround, Seed, int, bool)"/> makes its maps.</remarks>
/// <example>
/// <code>
/// var young = new LavaGround { Lichen = 0 };
/// var red = new LavaGround { Skin = new float3(0.09f, 0.04f, 0.03f), Rust = 1, WrinkleMetres = 0.2 };
/// </code>
/// </example>
public readonly record struct LavaGround()
{
    /// <summary>How much ground a tile covers, from 1 to 32: 4 by default, a terrain's.</summary>
    public double TileMetres { get; init; } = 4;

    /// <summary>How wide its widest lobes are, a sixteenth to half of a tile: 1.6 by default. Others are down to an eighth of that.</summary>
    public double LobeMetres { get; init; } = 1.6;

    /// <summary>How far it is from one large rope to the next: 0.11 by default. Finer ones lie between them.</summary>
    public double WrinkleMetres { get; init; } = 0.11;

    /// <summary>From the deepest crease to the highest lobe: 0.22 by default.</summary>
    public double DepthMetres { get; init; } = 0.22;

    /// <summary>The mean colour of its skin.</summary>
    public float3 Skin { get; init; } = new(0.0145f, 0.0142f, 0.0142f);

    /// <summary>How much of its creases is rusty, from 0 to 1.</summary>
    public double Rust { get; init; } = 0.4;

    /// <summary>How much of its lobes pale lichen covers, from 0 to 1: more with age.</summary>
    public double Lichen { get; init; } = 0.1;
}

/// <summary>Ground of loose stones lying on each other, large ones between small ones: cinder, broken lava, scree or a river's gravel.</summary>
/// <remarks>Lengths are in metres, colours linear, each part from 0 to 1. <see cref="GroundMaterials.Of(in RubbleGround, Seed, int, bool)"/> makes its maps.</remarks>
/// <example>
/// <code>
/// var paleGravel = RubbleGround.RiverGravel with { Stone = new float3(0.4f, 0.38f, 0.34f) };
/// </code>
/// </example>
public readonly record struct RubbleGround()
{
    /// <summary>The broken, clinkery lava of a flow some hundred years old: brown, full of holes, with lichen on top.</summary>
    public static RubbleGround BrokenLava { get; } = new()
    {
        Smallest = 0.09, Largest = 0.48, Coarse = 0.9, DepthMetres = 0.24, Roughness = 1, Stone = new float3(0.040f, 0.033f, 0.026f), Other = new float3(0.056f, 0.036f, 0.025f),
        OtherShare = 0.2, Lichen = 0.6,
    };

    /// <summary>Cinder, what a volcano throws out: black grains and red-brown ones of 1 to 5 centimetres.</summary>
    public static RubbleGround Cinder { get; } = new()
    {
        TileMetres = 2, Smallest = 0.024, Largest = 0.055, Coarse = 0.12, DepthMetres = 0.036, Roughness = 0.8, Stone = new float3(0.049f, 0.042f, 0.036f),
        Other = new float3(0.084f, 0.046f, 0.033f), OtherShare = 0.35,
    };

    /// <summary>A river's gravel: grey and brown pebbles, worn round.</summary>
    public static RubbleGround RiverGravel { get; } = new()
    {
        TileMetres = 2, Smallest = 0.03, Largest = 0.12, Coarse = 0.5, DepthMetres = 0.05, Roughness = 0.1, Rounded = 0.9, Stone = new float3(0.20f, 0.19f, 0.17f),
        Other = new float3(0.22f, 0.15f, 0.10f), OtherShare = 0.3,
    };

    /// <summary>A hot desert's plain: dark, half worn stones of 3 to 17 centimetres, close together on pale dust.</summary>
    public static RubbleGround StonyPlain { get; } = new()
    {
        Smallest = 0.028, Largest = 0.17, Coarse = 0.72, DepthMetres = 0.06, Roughness = 0.35, Rounded = 0.18, Stone = new float3(0.138f, 0.094f, 0.057f), Other = new float3(0.21f, 0.118f, 0.066f), OtherShare = 0.16,
        FineShare = 0.35, Fine = new float3(0.54f, 0.375f, 0.220f),
    };

    /// <summary>A cold desert's plain: grey-brown, sharp-edged stones up to 26 centimetres on pale grit.</summary>
    public static RubbleGround ColdPlain { get; } = new()
    {
        Smallest = 0.028, Largest = 0.26, Coarse = 0.70, DepthMetres = 0.06, Roughness = 0.35, Rounded = 0.05, Longer = 1.7, Stone = new float3(0.166f, 0.134f, 0.104f), Other = new float3(0.22f, 0.160f, 0.108f), OtherShare = 0.3,
        FineShare = 0.3, Fine = new float3(0.40f, 0.300f, 0.200f),
    };

    /// <summary>How much ground a tile covers, from 0.25 to 32: 4 by default, a terrain's.</summary>
    public double TileMetres { get; init; } = 4;

    /// <summary>The width of its small stones, at least a 200th of a tile.</summary>
    public double Smallest { get; init; } = 0.09;

    /// <summary>The width of its large stones, up to a quarter of a tile.</summary>
    public double Largest { get; init; } = 0.4;

    /// <summary>How much of it the large ones cover, from 0 to 1.</summary>
    public double Coarse { get; init; } = 0.5;

    /// <summary>How round they are worn, from 0, broken, to 1.</summary>
    public double Rounded { get; init; }

    /// <summary>How full of holes and lumps they are, from 0, smooth, to 1, clinker.</summary>
    public double Roughness { get; init; } = 0.4;

    /// <summary>From the deepest gap to the highest stone.</summary>
    public double DepthMetres { get; init; } = 0.2;

    /// <summary>The mean colour of most of the stones.</summary>
    public float3 Stone { get; init; } = new(0.15f, 0.13f, 0.11f);

    /// <summary>The mean colour of the others.</summary>
    public float3 Other { get; init; } = new(0.15f, 0.11f, 0.08f);

    /// <summary>How many are of the other colour, from 0 to 1.</summary>
    public double OtherShare { get; init; } = 0.2;

    /// <summary>How much of their tops pale lichen covers, from 0 to 1.</summary>
    public double Lichen { get; init; }

    /// <summary>How much of the ground no stone covers, so that dust or sand shows, up to 0.98: 0, the default, for a heap of stones on stones.</summary>
    /// <remarks>From above 0 on they lie one beside the other, only here and there one on another, as on a plain. Then hardly less than 0.3 stays free, as no more of them find room.</remarks>
    public double FineShare { get; init; }

    /// <summary>How much longer than wide stones on such a plain are on average, from 1 to 3.</summary>
    public double Longer { get; init; } = 1.35;

    /// <summary>How deep the deepest of them sit in it, from 0, all on top, to 1, up to their tops: 0.3 by default. The more, the more unlike
    /// their rims are, and the more dust shows.</summary>
    public double Buried { get; init; } = 0.3;

    /// <summary>The mean colour of that dust or sand.</summary>
    public float3 Fine { get; init; } = new(0.36f, 0.25f, 0.15f);
}

/// <summary>Sand in ripples, as wind or water lays it: a dune, a beach, or snow that has drifted.</summary>
/// <remarks>Lengths are in metres, colours linear, each part from 0 to 1. The ripples run across the tile, their short sides down it.
/// <see cref="GroundMaterials.Of(in SandGround, Seed, int, bool)"/> makes its maps.</remarks>
/// <example>
/// <code>
/// var black = SandGround.Dune with { Colour = new float3(0.05f, 0.048f, 0.046f) };
/// </code>
/// </example>
public readonly record struct SandGround()
{
    /// <summary>Dry sand of a desert: ripples of 10 centimetres with a long side to the wind and a short one behind.</summary>
    public static SandGround Dune { get; } = new();

    /// <summary>A beach's pale sand: narrower, rounder ripples as waves leave them, alike on both sides, and level places between.</summary>
    public static SandGround Beach { get; } = new()
    {
        Ripple = 0.07, DepthMetres = 0.012, Lee = 0, Wander = 0.7, Level = 0.45, Colour = new float3(0.40f, 0.33f, 0.235f), Trough = 0.8,
    };

    /// <summary>How much ground a tile covers, from 0.25 to 32: 4 by default, a terrain's.</summary>
    public double TileMetres { get; init; } = 4;

    /// <summary>From one crest to the next, at least a 100th of a tile and at most a quarter.</summary>
    public double Ripple { get; init; } = 0.1;

    /// <summary>From the deepest trough to the highest crest.</summary>
    public double DepthMetres { get; init; } = 0.015;

    /// <summary>How much shorter and steeper one side is, from 0, alike, as waves make them, to 1, as wind does.</summary>
    public double Lee { get; init; } = 0.65;

    /// <summary>How far the crests wander from a straight line, from 0 to 3.</summary>
    public double Wander { get; init; } = 1.7;

    /// <summary>How much flatter the ripples are where they are flattest, from 0, all alike, to 1, level there.</summary>
    public double Level { get; init; } = 0.6;

    /// <summary>Its mean colour.</summary>
    public float3 Colour { get; init; } = new(0.470f, 0.326f, 0.182f);

    /// <summary>How bright a trough is against a crest, from 0 to 1: coarse, dark grains gather there.</summary>
    public double Trough { get; init; } = 0.65;
}

/// <summary>Cracks in a <see cref="CrustGround"/> that are lines and no borders of plates (<see cref="TextureGraphBuilder.Fractures"/>). Lengths are in metres.</summary>
/// <param name="Spacing">How far apart they lie on average.</param>
/// <param name="Length">How long most are. Past the tile's width one goes on over its edge.</param>
/// <param name="Width">How wide the strongest are.</param>
public readonly record struct CrustFractures(double Spacing, double Length, double Width)
{
    /// <summary><see cref="FractureOptions.Wander"/>: 0 for straight ones.</summary>
    public double Wander { get; init; } = 0.3;

    /// <summary><see cref="FractureOptions.Branches"/>.</summary>
    public double Branches { get; init; }

    /// <summary><see cref="FractureOptions.Crossing"/>: 1 where they cross, as in ice, 0 where each ends at the first it meets, as in mud.</summary>
    public double Crossing { get; init; } = 1;

    /// <summary><see cref="FractureOptions.Faint"/>.</summary>
    public double Faint { get; init; } = 0.5;
}

/// <summary>Ground that water left and the sun dried: a skin of salt or mud, broken by cracks, with what is beneath showing where it is gone.</summary>
/// <remarks>Lengths are in metres, colours linear, each part from 0 to 1. <see cref="GroundMaterials.Of(in CrustGround, Seed, int, bool)"/> makes its maps.</remarks>
/// <example>
/// <code>
/// var whiter = CrustGround.Salt with { Crust = new float3(0.75f, 0.74f, 0.72f), BeneathShare = 0 };
/// </code>
/// </example>
public readonly record struct CrustGround()
{
    /// <summary>The pale grey salt of a dry lake: lumpy as cauliflower, with ragged cracks that its lumps close here and there.</summary>
    public static CrustGround Salt { get; } = new()
    {
        Plate = 0.7, Crack = 0.024, Open = 0.55, Nested = 0.4, Ragged = 1, Edge = 0.2, Rise = 0.4, Lump = 0.05, Lumpy = 1, DepthMetres = 0.08, Crust = new float3(0.60f, 0.60f, 0.60f), Beneath = new float3(0.17f, 0.145f, 0.115f),
    };

    /// <summary>Salt that grew in the cracks of a wet floor: plates a step wide between narrow white ridges.</summary>
    public static CrustGround SaltPlates { get; } = new()
    {
        Plate = 1, Crack = 0, Open = 0.9, Nested = 0.35, Lump = 0.045, Lumpy = 0.35, Edge = 0.1, Rise = 1, DepthMetres = 0.09, Crust = new float3(0.40f, 0.39f, 0.375f),
        EdgeColour = new float3(0.68f, 0.66f, 0.62f), Beneath = new float3(0.22f, 0.19f, 0.155f),
    };

    /// <summary>A lake's mud, dried: flat plates with sharp, deep cracks, smaller ones within larger ones.</summary>
    public static CrustGround Mud { get; } = new()
    {
        Plate = 0.34, Crack = 0.02, Open = 1, Nested = 0.75, Lump = 0.03, Lumpy = 0.2, DepthMetres = 0.035, Crust = new float3(0.27f, 0.225f, 0.17f), Beneath = new float3(0.08f, 0.062f, 0.045f),
    };

    /// <summary>A lake's bare ice after a long frost: nearly smooth and blue, with fine white cracks that come and go. The sea's is greyer.</summary>
    public static CrustGround WaterIce { get; } = new()
    {
        Plate = 1, Crack = 0, Milky = 0.5, Lump = 0.09,
        Fine = new CrustFractures(0.18, 1.2, 0.014) { Wander = 0.25, Branches = 2, Crossing = 0.5, Faint = 0.6 }, Large = new CrustFractures(3.2, 9, 0.036) { Wander = 0.05, Branches = 3 },
        Lumpy = 0.22, DepthMetres = 0.004, Roughness = 0.2, Crust = new float3(0.15f, 0.34f, 0.46f), Beneath = new float3(0.46f, 0.58f, 0.64f),
    };

    /// <summary>How much ground a tile covers, from 0.25 to 32: 4 by default, a terrain's.</summary>
    public double TileMetres { get; init; } = 4;

    /// <summary>How far apart cracks lie, at least a 50th of a tile and at most a quarter.</summary>
    public double Plate { get; init; } = 0.4;

    /// <summary>How wide they are, up to a quarter of a plate.</summary>
    public double Crack { get; init; } = 0.02;

    /// <summary>How much of them is open, from 0, none, to 1: closed plates all over.</summary>
    public double Open { get; init; } = 1;

    /// <summary>How many of the plates smaller cracks divide, twice over, from 0 to 1.</summary>
    public double Nested { get; init; }

    /// <summary>How ragged they are, from 0, cut clean, to 1: the crust's lumps grow over their sides and here and there close them.</summary>
    public double Ragged { get; init; }

    /// <summary>The width of the lumps on the crust, at least a 200th of a tile.</summary>
    public double Lump { get; init; } = 0.04;

    /// <summary>How lumpy it is, from 0, smooth, to 1.</summary>
    public double Lumpy { get; init; } = 0.4;

    /// <summary>Cracks as lines, beside those between the plates or, with a <see cref="Crack"/> of 0, in their place: many fine ones; null, the default, for none.</summary>
    public CrustFractures? Fine { get; init; }

    /// <summary>And a few large ones across them; null, the default, for none.</summary>
    public CrustFractures? Large { get; init; }

    /// <summary>How much the crust around such lines takes of what shows in them, as ice does that is full of tiny cracks, from 0, the default, to 1.</summary>
    public double Milky { get; init; }

    /// <summary>How wide a raised edge runs along the cracks, both sides together: 0 for none, up to half a plate.</summary>
    public double Edge { get; init; }

    /// <summary>How far that rises, from 0 to 1.</summary>
    public double Rise { get; init; } = 0.6;

    /// <summary>Its colour; null for the crust's.</summary>
    public float3? EdgeColour { get; init; }

    /// <summary>From the bottom of a crack to the highest edge.</summary>
    public double DepthMetres { get; init; } = 0.03;

    /// <summary>The crust's mean colour.</summary>
    public float3 Crust { get; init; } = new(0.4f, 0.38f, 0.35f);

    /// <summary>The colour of what is beneath: in cracks, and where the crust is gone.</summary>
    public float3 Beneath { get; init; } = new(0.17f, 0.14f, 0.11f);

    /// <summary>How rough it is to light, from 0.05, as a mirror, to 1: 0.92 by default, which has no shine.</summary>
    public double Roughness { get; init; } = 0.92;

    /// <summary>How much of the ground has no crust, from 0 to 1. A tile has room for a patch or two, by which one sees it come again on open ground: 0 there, and
    /// another ground beside it for the patches.</summary>
    public double BeneathShare { get; init; }
}

/// <summary>Kinds of bare ground as material Recipes, for a terrain's layers.</summary>
/// <remarks>
/// A material repeats once in the kind's own <c>TileMetres</c>, so on a terrain its texture scale is <c>TerrainMaterial.TileSize / TileMetres</c>, a whole
/// number, and its height scale <c>DepthMetres / TileMetres</c>.
/// </remarks>
/// <example>
/// <code>
/// var maps = new MaterialTextureGenerator().Generate(GroundMaterials.Of(RubbleGround.Cinder, Seed.From(5), 1024), context);
/// var cinder = renderer.CreateMaterial(maps, textureScale: new float2(2, 2), heightScale: 0.018f);
/// terrain.Material = usual with { Classes = grounds.With("ash", new ClassGround(new TerrainLayer(cinder), maps.MeanColour())) };
/// </code>
/// </example>
public static class GroundMaterials
{
    // Pale grey-green crusts, dark and light.
    private static readonly float3 LichenDark = new(0.115f, 0.120f, 0.084f);
    private static readonly float3 LichenLight = new(0.40f, 0.40f, 0.27f);

    // Of young crusts, which are thin and let the rock through.
    private static readonly float3 CrustDark = new(0.048f, 0.051f, 0.036f);
    private static readonly float3 CrustLight = new(0.074f, 0.077f, 0.057f);

    /// <summary>Lava that flowed, as a Recipe.</summary>
    /// <param name="ground">What it is like.</param>
    /// <param name="seed">Picks where everything lies.</param>
    /// <param name="size">Texels along each side (<see cref="MaterialRecipe.Size"/>).</param>
    /// <param name="isPlain">For weak GPUs: its gaps are dark in the colour itself, so that colour and normal map are enough, with
    /// <see cref="MaterialTextures.MeanRoughness"/> for all of it. It is also more even, as nothing hides its repeat there. False by default.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value of <paramref name="ground"/> is out of its range.</exception>
    public static MaterialRecipe Of(in LavaGround ground, Seed seed, int size, bool isPlain = false)
    {
        Range(ground.TileMetres, 1, 32, nameof(ground.TileMetres));
        Range(ground.LobeMetres, ground.TileMetres / 16, ground.TileMetres / 2, nameof(ground.LobeMetres));
        Range(ground.WrinkleMetres, ground.TileMetres / 128, ground.TileMetres / 4, nameof(ground.WrinkleMetres));
        Range(ground.DepthMetres, 0, ground.TileMetres / 4, nameof(ground.DepthMetres));
        Range(ground.Rust, 0, 1, nameof(ground.Rust));
        Range(ground.Lichen, 0, 1, nameof(ground.Lichen));
        Colour(ground.Skin, nameof(ground.Skin));
        return new MaterialRecipe(seed, Lava(ground, isPlain), size);
    }

    /// <summary>Loose stones, as a Recipe.</summary>
    /// <inheritdoc cref="Of(in LavaGround, Seed, int, bool)"/>
    public static MaterialRecipe Of(in RubbleGround ground, Seed seed, int size, bool isPlain = false)
    {
        Range(ground.TileMetres, 0.25, 32, nameof(ground.TileMetres));
        Range(ground.Largest, ground.TileMetres / 200, ground.TileMetres / 4, nameof(ground.Largest));
        Range(ground.Smallest, ground.TileMetres / 200, ground.Largest, nameof(ground.Smallest));
        Range(ground.DepthMetres, 0, ground.TileMetres / 4, nameof(ground.DepthMetres));
        Range(ground.Coarse, 0, 1, nameof(ground.Coarse));
        Range(ground.Rounded, 0, 1, nameof(ground.Rounded));
        Range(ground.Roughness, 0, 1, nameof(ground.Roughness));
        Range(ground.OtherShare, 0, 1, nameof(ground.OtherShare));
        Range(ground.Lichen, 0, 1, nameof(ground.Lichen));
        Range(ground.FineShare, 0, 0.98, nameof(ground.FineShare));
        Range(ground.Longer, 1, 3, nameof(ground.Longer));
        Range(ground.Buried, 0, 1, nameof(ground.Buried));
        Colour(ground.Stone, nameof(ground.Stone));
        Colour(ground.Other, nameof(ground.Other));
        Colour(ground.Fine, nameof(ground.Fine));
        return new MaterialRecipe(seed, ground.FineShare > 0 ? Paved(ground, isPlain) : Rubble(ground, isPlain), size);
    }

    /// <summary>Sand in ripples, as a Recipe.</summary>
    /// <param name="ground">What it is like.</param>
    /// <param name="seed">Picks where everything lies.</param>
    /// <param name="size">Texels along each side (<see cref="MaterialRecipe.Size"/>).</param>
    /// <param name="isPlain">As for loose stones.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value of <paramref name="ground"/> is out of its range.</exception>
    public static MaterialRecipe Of(in SandGround ground, Seed seed, int size, bool isPlain = false)
    {
        Range(ground.TileMetres, 0.25, 32, nameof(ground.TileMetres));
        Range(ground.Ripple, ground.TileMetres / 100, ground.TileMetres / 4, nameof(ground.Ripple));
        Range(ground.DepthMetres, 0, ground.TileMetres / 4, nameof(ground.DepthMetres));
        Range(ground.Lee, 0, 1, nameof(ground.Lee));
        Range(ground.Wander, 0, 3, nameof(ground.Wander));
        Range(ground.Level, 0, 1, nameof(ground.Level));
        Range(ground.Trough, 0, 1, nameof(ground.Trough));
        Colour(ground.Colour, nameof(ground.Colour));
        return new MaterialRecipe(seed, Rippled(ground, isPlain), size);
    }

    private static TextureGraph Rippled(SandGround ground, bool isPlain)
    {
        var g = new TextureGraphBuilder();
        var ripple = ground.Ripple;
        int Cells(double ripples) => Math.Clamp((int)Math.Round(ground.TileMetres / (ripples * ripple)), 1, 512);
        var down = (int)Math.Round(ground.TileMetres / ripple);
        var bend = g.Blend(BlendMode.Multiply, Sum(g, (g.Noise(NoiseKind.Fbm, Cells(26), 2, 1), 1), (g.Noise(NoiseKind.Fbm, Cells(7.5), 2, 2), 0.47)), g.Constant(3.2 * ground.Wander));
        var train = g.Ripples(bend, down, spread: 0.04, lean: ground.Lee, seed: 3);

        // Flatter here, higher there.
        var high = g.Levels(g.Noise(NoiseKind.Fbm, Cells(11), 3, 6), 0.28, 0.72, 0.9 * (1 - ground.Level), 0.9);
        var ripples = Sum(g, (g.Constant(0.5), 1), (g.Blend(BlendMode.Multiply, train, high), 1), (high, -0.5));

        // Less of the sky reaches the short side: it rises where the same ripples a little farther on are higher.
        var lee = g.Levels(g.Blend(BlendMode.Multiply, g.Blend(BlendMode.Subtract, g.Ripples(g.Blend(BlendMode.Add, bend, g.Constant(0.08)), down, spread: 0.04, lean: ground.Lee, seed: 3), train), high), 0.08, 0.45);
        var grain = g.Noise(NoiseKind.Fbm, Math.Clamp((int)Math.Round(ground.TileMetres / 0.016), 1, 512), 3, 7);
        var height = g.Levels(Sum(g, (ripples, 0.88), (g.Noise(NoiseKind.Fbm, Cells(14), 3, 8), 0.10), (grain, 0.012)), 0, 1);

        // The shades' own mean comes out near 1, so the sand is as bright as asked for.
        var mean = 0.5 * (ground.Trough + 1.08);
        var colour = g.Map(g.Levels(ripples, 0.15, 0.75), [Stop(0, ground.Colour * (float)(ground.Trough / mean)), Stop(1, ground.Colour * (float)(1.08 / mean))]);
        colour = Shade(g, colour, lee, 1, 1 - (0.3 * ground.Lee));
        colour = Shade(g, colour, g.Levels(grain, 0.2, 0.8), 0.84, 1.16);
        colour = Shade(g, colour, g.Levels(g.Noise(NoiseKind.Fbm, Cells(1.5), 4, 9), 0.3, 0.7), 0.95, 1.05);

        // Beside another ground its heights are nearly even: what is lower drowns in it and what is higher looks out, and no crest cuts through a stone.
        return Built(g, colour, g.Levels(height, 0, 1, 0.32, 0.42), height, g.Constant(0.9), ground.DepthMetres / ground.TileMetres, 0.12 * ripple / ground.TileMetres, isPlain);
    }

    /// <summary>A dried crust, as a Recipe.</summary>
    /// <param name="ground">What it is like.</param>
    /// <param name="seed">Picks where everything lies.</param>
    /// <param name="size">Texels along each side (<see cref="MaterialRecipe.Size"/>).</param>
    /// <param name="isPlain">As for loose stones.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value of <paramref name="ground"/> is out of its range.</exception>
    public static MaterialRecipe Of(in CrustGround ground, Seed seed, int size, bool isPlain = false)
    {
        Range(ground.TileMetres, 0.25, 32, nameof(ground.TileMetres));
        Range(ground.Plate, ground.TileMetres / 50, ground.TileMetres / 4, nameof(ground.Plate));
        Range(ground.Crack, 0, ground.Plate / 4, nameof(ground.Crack));
        Range(ground.Open, 0, 1, nameof(ground.Open));
        Range(ground.Ragged, 0, 1, nameof(ground.Ragged));
        Range(ground.Lump, ground.TileMetres / 200, ground.TileMetres / 4, nameof(ground.Lump));
        Range(ground.Lumpy, 0, 1, nameof(ground.Lumpy));
        Range(ground.Nested, 0, 1, nameof(ground.Nested));
        Range(ground.Edge, 0, ground.Plate / 2, nameof(ground.Edge));
        Range(ground.Milky, 0, 1, nameof(ground.Milky));
        Range(ground.Rise, 0, 1, nameof(ground.Rise));
        Range(ground.DepthMetres, 0, ground.TileMetres / 4, nameof(ground.DepthMetres));
        Range(ground.BeneathShare, 0, 1, nameof(ground.BeneathShare));
        Range(ground.Roughness, 0.05, 1, nameof(ground.Roughness));
        Colour(ground.Crust, nameof(ground.Crust));
        Colour(ground.Beneath, nameof(ground.Beneath));
        Colour(ground.EdgeColour ?? ground.Crust, nameof(ground.EdgeColour));
        return new MaterialRecipe(seed, Crusted(ground, isPlain), size);
    }

    private static TextureGraph Crusted(CrustGround ground, bool isPlain)
    {
        var g = new TextureGraphBuilder();
        var tile = ground.TileMetres;
        int Cells(double metres) => Math.Clamp((int)Math.Round(tile / metres), 1, 512);

        // Plates of three sizes, each in the larger ones, bent so that no crack runs straight. How far a border lies is in plates.
        var bend = g.Noise(NoiseKind.Fbm, Cells(0.9 * ground.Plate), 3, 1);
        var (crack, edge) = (g.Constant(0), g.Constant(0));
        var grown = ground.Ragged > 0 ? g.Noise(NoiseKind.Fbm, Cells(1.2 * ground.Lump), 3, 13) : crack;
        for (var size = 0; size < (ground.Nested > 0 ? 3 : 1); size++)
        {
            var plate = ground.Plate * Math.Pow(0.44, size);
            var border = Border(g, Cells(plate), (uint)(2 + size), bend, 0.05 * ground.Plate / tile);
            var share = size == 0 ? ground.Open : ground.Open * ground.Nested * (size == 1 ? 0.8 : 0.5);
            var isOpen = share >= 1 ? g.Constant(1) : g.Levels(g.Noise(NoiseKind.Fbm, Cells(1.6 * plate), 3, (uint)(20 + size)), 0.70 - (0.42 * share), 0.76 - (0.42 * share));
            var less = Math.Pow(0.55, size);
            if (ground.Crack > 0)
            {
                var width = 0.5 * ground.Crack * less / plate;
                var side = ground.Ragged > 0 ? Sum(g, (border, 1), (grown, 6 * ground.Ragged * width), (g.Constant(1), -2.6 * ground.Ragged * width)) : border;
                crack = g.Blend(BlendMode.Max, crack, g.Blend(BlendMode.Multiply, g.Levels(side, 0.6 * width, 1.5 * width, 1 - (0.2 * size), 0), isOpen));
            }

            if (ground.Edge > 0)
            {
                var width = 0.5 * ground.Edge * less / plate;
                edge = g.Blend(BlendMode.Max, edge, g.Blend(BlendMode.Multiply, g.Levels(border, 0.15 * width, 1.1 * width, less, 0, LevelsCurve.Smooth), isOpen));
            }
        }

        // Lines: many fine ones, fainter, and a few large ones, a little jagged. Around them the crust is full of what is too small to see.
        var milk = g.Constant(0);
        if (ground.Fine is not null || ground.Large is not null)
        {
            var lines = g.Constant(0);
            foreach (var (fractures, strength, number) in (ReadOnlySpan<(CrustFractures?, double, uint)>)[(ground.Fine, 0.8, 40), (ground.Large, 1, 41)])
            {
                if (fractures is { } some)
                {
                    lines = g.Blend(BlendMode.Max, lines, g.Levels(g.Fractures(new FractureOptions
                    {
                        Spacing = some.Spacing / tile, Length = some.Length / tile, Width = some.Width / tile, Wander = some.Wander, Branches = some.Branches, Crossing = some.Crossing, Faint = some.Faint, Seed = number,
                    }), 0, 1, 0, strength));
                }
            }

            lines = g.Warp(lines, g.Noise(NoiseKind.Fbm, Cells(0.25), 2, 42), 0.0035 / (tile * tile));
            crack = g.Blend(BlendMode.Max, crack, lines);
            if (ground.Milky > 0)
            {
                milk = Sum(g, (g.Levels(g.Blur(lines, 0.048 / tile), 0, 0.4), 0.9 * ground.Milky), (g.Levels(g.Blur(lines, 0.2 / tile), 0.02, 0.2), 0.5 * ground.Milky));
            }
        }

        // Round lumps, close together, on lumps twice and five times as wide, all pushed about so that they aren't of one size.
        var grain = g.Noise(NoiseKind.Fbm, Cells(0.5 * ground.Lump), 3, 5);
        var push = g.Noise(NoiseKind.Fbm, Cells(3 * ground.Lump), 3, 11);
        TextureNode Lumps(double times, uint number) =>
            g.Warp(g.Levels(g.Worley(WorleyKind.F1, Cells(times * ground.Lump), number), 0, 0.95, 1, 0), push, 0.6 * ground.Lump / tile * ground.Lump / tile);
        var lumps = Sum(g, (Lumps(1, 6), 0.36), (Lumps(2.2, 7), 0.28), (Lumps(5, 12), 0.18), (grain, 0.18));
        var gone = ground.BeneathShare <= 0
            ? g.Constant(0)
            : g.Levels(Sum(g, (g.Noise(NoiseKind.Fbm, Cells(1.4), 5, 8), 0.8), (lumps, -0.12), (g.Constant(1), 0.1)), 0.62 - (0.42 * ground.BeneathShare), 0.68 - (0.42 * ground.BeneathShare));
        var height = Sum(g, (g.Constant(1), 0.42), (g.Noise(NoiseKind.Fbm, 3, 3, 9), 0.14), (lumps, 0.38 * ground.Lumpy), (grain, 0.10), (edge, 0.40 * ground.Rise), (g.Blend(BlendMode.Multiply, edge, lumps), 0.22 * ground.Rise));
        height = g.Levels(Sum(g, (height, 1), (crack, -0.55), (gone, -0.16)), 0, 1);

        // Darker between the lumps, and each patch of crust a shade of its own.
        var colour = g.Blend(BlendMode.Lerp, g.Constant(1), g.Levels(lumps, 0.1, 0.7, 0.72, 1.12), g.Constant(ground.Lumpy));
        colour = g.Blend(BlendMode.Multiply, g.Map(g.Constant(0), [Stop(0, ground.Crust), Stop(1, ground.Crust)]), colour);
        colour = Shade(g, colour, g.Levels(g.Noise(NoiseKind.Fbm, Cells(0.9), 4, 10), 0.3, 0.7), 0.9, 1.1);
        colour = Shade(g, colour, g.Levels(grain, 0.25, 0.75), 0.9, 1.1);
        var beneath = g.Map(g.Levels(grain, 0.25, 0.75), [Stop(0, ground.Beneath * 0.75f), Stop(1, ground.Beneath * 1.25f)]);
        colour = g.Blend(BlendMode.Lerp, colour, beneath, g.Blend(BlendMode.Max, gone, g.Blend(BlendMode.Max, crack, milk)));
        if (ground.Edge > 0 && ground.EdgeColour is { } pale)
        {
            colour = g.Blend(BlendMode.Lerp, colour, g.Map(lumps, [Stop(0.1, pale * 0.8f), Stop(0.7, pale * 1.1f)]), g.Levels(edge, 0.08, 0.45));
        }

        return Built(g, colour, height, height, g.Constant(ground.Roughness), ground.DepthMetres / tile, 0.5 * ground.Plate / tile, isPlain);
    }

    // strength: how far a border is pushed for a slope of the bend by a whole tile, in tiles.
    private static TextureNode Border(TextureGraphBuilder g, int plates, uint seed, TextureNode bend, double strength) =>
        g.Warp(g.Worley(WorleyKind.Border, plates, seed), bend, strength / plates);

    private static TextureGraph Lava(LavaGround ground, bool isPlain)
    {
        var g = new TextureGraphBuilder();
        var tile = ground.TileMetres;
        int Cells(double metres) => Math.Clamp((int)Math.Round(tile / metres), 1, 512);
        var across = Math.Max(2, (int)Math.Ceiling(tile / ground.LobeMetres));

        // Lobes of three sizes over a rough floor. Each is high at its front and runs out at its far end, so few creases go all the way round: with a crease
        // round every hump it would look like dried mud. Its number and how far along it a place lies come from whichever lobe is on top there.
        var form = g.Levels(g.Noise(NoiseKind.Fbm, across + 2, 3, 3), 0.3, 0.7, isPlain ? 0.3 : 0.12, isPlain ? 0.46 : 0.34);
        var its = g.Constant(0);
        var along = g.Levels(g.Noise(NoiseKind.Fbm, across, 2, 4), 0, 1, 0, 0.6);
        ReadOnlySpan<(double Width, double Cover, double Top, double Stretch)> sizes = [(1, 2, 1, 2.1), (0.475, 1.2, 0.88, 2.3), (0.225, 1, 0.66, 1.9)];
        for (var k = 0; k < sizes.Length; k++)
        {
            var (width, cover, top, stretch) = sizes[k];
            var radius = 0.5 * width * ground.LobeMetres / tile;
            var options = new SplatOptions
            {
                Shape = SplatShape.Lobe, Size = radius, SizeJitter = 0.45, Stretch = stretch, HeightJitter = 0.5, RotationJitter = 0.2, Seed = (uint)(5 + k),
                Count = Math.Min(65_536, (int)Math.Round(cover / (Math.PI * stretch * 0.52 * radius * radius))),
            };
            var tops = g.Levels(g.Splat(options), 0, 1, 0, top);
            var above = g.Levels(g.Blend(BlendMode.Subtract, tops, form), 0, 1e-5);
            its = g.Blend(BlendMode.Lerp, its, g.Splat(options with { Output = SplatOutput.Number }), above);
            along = g.Blend(BlendMode.Lerp, along, g.Splat(options with { Output = SplatOutput.Along }), above);
            form = g.Blend(BlendMode.Max, form, tops);
        }

        // No lobe is an ellipse.
        var sway = g.Noise(NoiseKind.Fbm, across, 3, 1);
        var frays = g.Noise(NoiseKind.Fbm, across * 5, 3, 2);
        TextureNode Bent(TextureNode input) => g.Warp(g.Warp(input, sway, 0.27 / (across * across)), frays, 0.0036 / (across * across));
        // Softened by a few texels, as a number and a length jump from one lobe to the next.
        (form, its, along) = (Bent(form), g.Blur(Bent(its), 0.0025), Bent(along));

        // Nothing as wide as the tile: one deep hollow, seen again and again, draws rows. Low has nothing else against them.
        var flat = isPlain ? 0.85 : 0.4;
        form = g.Levels(Sum(g, (form, 1), (g.Blur(form, 0.08), -flat), (g.Constant(1), 0.5 * flat)), 0, 1);

        // The skin was pushed into ropes round the front of its lobe, in bundles on some lobes and not at all on others, with threads between them.
        var count = tile / (1.2 * ground.WrinkleMetres);
        var push = Sum(g, (along, 1), (g.Noise(NoiseKind.Fbm, across * 2, 4, 8), 0.03), (g.Noise(NoiseKind.Fbm, across * 10, 3, 9), 0.006));
        var ropes = Sum(g, (g.Waves(push, count), 0.32), (g.Waves(Sum(g, (push, 1), (g.Noise(NoiseKind.Fbm, across * 3, 3, 10), 2 / (2.9 * count))), 2.9 * count), 0.3),
            (g.Levels(g.Noise(NoiseKind.Fbm, (across * 3) + 1, 3, 11, cellsDown: across * 23), 0.3, 0.7), 0.5), (g.Constant(1), -0.06));
        var roped = g.Blend(BlendMode.Multiply, g.Levels(Sum(g, (its, 1), (g.Noise(NoiseKind.Fbm, across + 2, 3, 12), 0.7)), 0.86, 1.04),
            g.Levels(g.Noise(NoiseKind.Fbm, (across * 2) + 1, 3, 13), 0.4, 0.62));
        var raised = g.Blend(BlendMode.Multiply, roped, g.Levels(form, 0.15, 0.5));
        var folds = g.Blur(Sum(g, (g.Blend(BlendMode.Multiply, ropes, raised), 1), (raised, -0.5), (g.Constant(1), 0.5)), 0.0012);
        var grain = g.Noise(NoiseKind.Fbm, Cells(0.065), 4, 14);
        var lumps = g.Noise(NoiseKind.Fbm, Cells(0.29), 4, 15);
        var height = g.Levels(Sum(g, (form, 0.76), (g.Noise(NoiseKind.Fbm, 2, 2, 16), 0.06), (folds, 0.085), (lumps, 0.045), (grain, 0.035),
            (g.Constant(1), -0.0225)), 0, 1);

        var colour = Shades(g, height, ground.Skin, 0.15f, 0.65f, 1.15f, 1.5f);
        colour = Shade(g, colour, its, isPlain ? 0.88 : 0.72, isPlain ? 1.12 : 1.28);
        colour = g.Blend(BlendMode.Lerp, colour, Shade(g, colour, ropes, 0.75, 1.25), roped);
        colour = Shade(g, colour, g.Levels(grain, 0.3, 0.7), 0.72, 1.28);
        colour = Shade(g, colour, g.Levels(lumps, 0.35, 0.65), 0.75, 1.25);

        // Where the glassy skin is still on it is pale and a little blue.
        var glass = g.Levels(g.Noise(NoiseKind.Fbm, across + 4, 5, 17), 0.46, 0.58);
        colour = g.Blend(BlendMode.Lerp, colour, g.Blend(BlendMode.Multiply, colour, Flat(g, new float3(1.4f, 1.44f, 1.52f))), glass, opacity: isPlain ? 0.2 : 0.3);
        var rust = g.Blend(BlendMode.Multiply, g.Levels(g.Noise(NoiseKind.Fbm, across * 4, 4, 18), 0.67 - (0.12 * ground.Rust), 0.77 - (0.12 * ground.Rust)), g.Levels(form, 0.35, 0.75, 1, 0));
        colour = g.Blend(BlendMode.Lerp, colour, g.Map(grain, [Stop(0.2, new float3(0.020f, 0.013f, 0.010f)), Stop(0.8, new float3(0.085f, 0.045f, 0.030f))]), rust, opacity: 0.6);
        // On some lobes there are several, on most none.
        var held = g.Blend(BlendMode.Multiply, g.Levels(form, 0.3, 0.55), g.Levels(g.Waves(its, 5), 0.72 - (0.7 * ground.Lichen), 0.82 - (0.7 * ground.Lichen)));
        var lichen = Crusts(g, grain, ground.Lichen, tile, across + 2, held, 19, isPlain);
        colour = g.Blend(BlendMode.Lerp, colour, g.Map(grain, [Stop(0.3, CrustDark), Stop(0.7, CrustLight)]), lichen, opacity: 0.75);
        var roughness = g.Blend(BlendMode.Lerp, g.Blend(BlendMode.Lerp, g.Constant(0.88), g.Constant(0.8), glass), g.Constant(0.95), lichen);
        return Built(g, colour, height, height, roughness, (isPlain ? 0.55 : 1) * ground.DepthMetres / tile, 0.125 * ground.LobeMetres / tile, isPlain, even: isPlain ? 1 : 0.35);
    }

    private static TextureGraph Rubble(RubbleGround ground, bool isPlain)
    {
        var g = new TextureGraphBuilder();
        var tile = ground.TileMetres;
        int Cells(double metres) => Math.Clamp((int)Math.Round(tile / metres), 1, 512);
        var grain = g.Noise(NoiseKind.Fbm, Cells(0.7 * ground.Smallest), 4, 1);

        // Three sizes, each lying over the next smaller, and what is between the smallest. Where few are large the smaller ones make the relief.
        var even = 1 - ground.Coarse;
        var stones = g.Levels(g.Noise(NoiseKind.Fbm, Cells(1.5 * ground.Smallest), 3, 2), 0, 1, 0, 0.06);
        var numbers = g.Constant(0);
        ReadOnlySpan<(double Width, double Cover, double Top)> sizes =
        [
            (ground.Largest, 3 * ground.Coarse, 1), (Math.Sqrt(ground.Largest * ground.Smallest), 2.6, 0.72 + (0.26 * even)), (ground.Smallest, 1.9, 0.5 + (0.3 * even)),
        ];
        for (var k = 0; k < sizes.Length; k++)
        {
            var radius = 0.5 * sizes[k].Width / tile;
            var options = new SplatOptions
            {
                Shape = SplatShape.Stone, Size = radius, SizeJitter = 0.55, Stretch = 1.3, HeightJitter = 0.5, Rounded = ground.Rounded, Seed = (uint)(3 + k),

                // A stone is 0.7 of the widest on average, and as it is longer than wide and cut off at its sides, that comes out even.
                Count = Math.Min(65_536, (int)Math.Round(sizes[k].Cover / (Math.PI * 0.5 * radius * radius))),
            };
            var tops = g.Levels(g.Splat(options), 0, 1, 0, sizes[k].Top);
            var above = g.Levels(g.Blend(BlendMode.Subtract, tops, stones), 0, 1e-5);
            numbers = g.Blend(BlendMode.Lerp, numbers, g.Splat(options with { Output = SplatOutput.Number }), above);
            stones = g.Blend(BlendMode.Max, stones, tops);
        }

        // Lumps and holes, on the stones alone.
        var on = g.Levels(stones, 0.05, 0.2);
        var holes = g.Levels(g.Worley(WorleyKind.F1, Cells(0.4 * ground.Smallest), 6), 0.08, 0.42, 1, 0);
        holes = g.Blend(BlendMode.Multiply, holes, g.Levels(g.Noise(NoiseKind.Fbm, Cells(3 * ground.Smallest), 3, 12), 0.47, 0.62));
        var lumps = g.Noise(NoiseKind.Ridged, Cells(2 * ground.Smallest), 4, 7);
        var rough = g.Blend(BlendMode.Multiply, Sum(g, (g.Constant(1), -0.35), (grain, 0.22), (holes, -0.13), (lumps, 0.30)), on);
        var height = g.Levels(Sum(g, (stones, 0.74), (g.Noise(NoiseKind.Fbm, 3, 3, 8), 0.26), (rough, ground.Roughness)), 0, 1);

        var other = g.Levels(Sum(g, (numbers, 1), (g.Noise(NoiseKind.Fbm, 4, 3, 9), 0.5)), 1.22 - ground.OtherShare, 1.28 - ground.OtherShare);
        var colour = g.Blend(BlendMode.Lerp, Shades(g, height, ground.Stone, 0.08f, 0.55f, 1.2f, 2.4f), Shades(g, height, ground.Other, 0.08f, 0.55f, 1.2f, 2.4f), other);

        // Each stone a shade of its own.
        colour = Shade(g, colour, g.Waves(numbers, 7), 0.5, 1.5);
        colour = Shade(g, colour, g.Levels(grain, 0.25, 0.75), 1 - (0.25 + (0.3 * ground.Roughness)), 1 + 0.25 + (0.3 * ground.Roughness));
        colour = Shade(g, colour, holes, 1, 1 - (0.55 * ground.Roughness));
        var lichen = Lichen(g, grain, ground.Lichen, 3, Cells(1.7 * ground.Smallest), g.Levels(height, 0.32, 0.6), 10, isPlain);
        colour = Grown(g, colour, grain, lichen);
        return Built(g, colour, height, height, g.Blend(BlendMode.Lerp, g.Constant(0.78 + (0.14 * ground.Roughness)), g.Constant(0.95), lichen), ground.DepthMetres / tile, 0.25 * ground.Largest / tile, isPlain);
    }

    // Stones one beside the other on dust or sand, which lies a little higher here and there.
    private static TextureGraph Paved(RubbleGround ground, bool isPlain)
    {
        var g = new TextureGraphBuilder();
        var tile = ground.TileMetres;
        int Cells(double metres) => Math.Clamp((int)Math.Round(tile / metres), 1, 512);
        var options = new PackOptions
        {
            Largest = ground.Largest / tile, Smallest = ground.Smallest / tile, Cover = Math.Min(0.75, 1 - ground.FineShare), Falloff = Math.Max(0.2, 2.5 * (1 - ground.Coarse)), Stretch = ground.Longer,
            Rounded = ground.Rounded, HeightJitter = ground.Buried, Seed = 3,
        };

        // Bent a little, so that no side is as straight as if it were cut.
        var broken = g.Noise(NoiseKind.Fbm, Cells(1.3 * ground.Smallest), 2, 16);
        var bent = 0.33 * ground.Smallest / tile * ground.Smallest / tile;
        var stones = g.Warp(g.Pack(options), broken, bent);
        var numbers = g.Warp(g.Pack(options with { Output = SplatOutput.Number }), broken, bent);
        var grain = g.Noise(NoiseKind.Fbm, Cells(0.7 * ground.Smallest), 4, 1);
        var grit = g.Noise(NoiseKind.Fbm, Cells(0.4 * ground.Smallest), 2, 14);
        var soil = g.Noise(NoiseKind.Fbm, Cells(2 * ground.Largest), 4, 15);
        var high = g.Levels(g.Noise(NoiseKind.Fbm, Cells(5 * ground.Largest), 3, 13), 0.42, 0.72, 0, 0.1);
        var bare = g.Levels(g.Blend(BlendMode.Subtract, stones, high), 0.02, 0.07);

        // Rough faces: grains, and edges of what broke off.
        var face = Sum(g, (g.Constant(-0.75), 0.45), (grain, 0.5), (g.Noise(NoiseKind.Ridged, Cells(2.5 * ground.Smallest), 3, 17), 0.35));
        var height = g.Blend(BlendMode.Lerp, Sum(g, (g.Constant(0.11), 1), (soil, 0.08), (high, 0.3), (grit, 0.04)),
            g.Levels(Sum(g, (stones, 0.83), (g.Constant(0.17), 1), (g.Blend(BlendMode.Multiply, face, g.Levels(stones, 0, 1, 0.2, 1)), ground.Roughness)), 0, 1), bare);

        var other = g.Levels(Sum(g, (numbers, 1), (g.Noise(NoiseKind.Fbm, 4, 3, 9), 0.4)), 1.17 - ground.OtherShare, 1.23 - ground.OtherShare);
        var colour = g.Blend(BlendMode.Lerp, Flat(g, ground.Stone), Flat(g, ground.Other), other);
        colour = Shade(g, colour, g.Waves(numbers, 7), 0.4, 1.6);
        colour = Shade(g, colour, g.Levels(grain, 0.25, 0.75), 0.72, 1.28);
        var lichen = Lichen(g, grain, ground.Lichen, 3, Cells(1.7 * ground.Smallest), g.Levels(stones, 0.2, 0.5), 10, isPlain);
        colour = Grown(g, colour, grain, lichen);
        var dust = Shade(g, Shade(g, Flat(g, ground.Fine), g.Levels(grit, 0.2, 0.8), 0.68, 1.32), g.Levels(soil, 0.3, 0.7), 0.9, 1.1);
        colour = g.Blend(BlendMode.Lerp, dust, colour, bare);
        if (isPlain)
        {
            // Where no hexagons hide the repeat, a place with more dust or paler stones than others would come back in rows. So it is darkened, and one with less lifted.
            var tone = g.Blur(g.Blend(BlendMode.Lerp, g.Constant(1), g.Levels(g.Waves(numbers, 7), 0, 1, 0.12, 0.44), bare), 0.07);
            colour = Shade(g, colour, g.Levels(tone, 0.4, 0.7), 1.32, 0.78);
        }

        return Built(g, colour, height, height, g.Constant(0.85), ground.DepthMetres / tile, 0.2 * ground.Largest / tile, isPlain, deepest: 0.5, deepestPlain: 0.3);
    }

    // smooth: the height that is lit. The gaps' darkness is in the colour too, as sunlight reaches into every gap where nothing casts a shadow: half of it
    // beside the occlusion map, all of it without one. deepest: how bright the deepest gap is of what it would be in the open. even: how far places that
    // are dark over a tenth of the tile are lifted, and bright ones lowered.
    private static TextureGraph Built(TextureGraphBuilder g, TextureNode colour, TextureNode height, TextureNode smooth, TextureNode roughness, double depth, double reach, bool isPlain, double deepest = 0.3, double deepestPlain = 0.1, double even = 0)
    {
        var open = g.HeightToAO(height, Math.Clamp(reach, 0.002, 0.25), depth);
        var shaded = Shade(g, colour, g.Levels(open, 0.35, 0.9), isPlain ? deepestPlain : deepest, 1);
        if (even > 0)
        {
            var tone = g.Blur(g.Blend(BlendMode.Multiply, g.Levels(height, 0.1, 0.75, 0.35, 1), g.Levels(open, 0.35, 0.9, 0.25, 1)), 0.07);
            shaded = Shade(g, shaded, g.Levels(tone, 0.48, 0.9), 1 + (0.42 * even), 1 - (0.26 * even));
        }

        return g.Build(new MaterialChannels(shaded, g.HeightToNormal(smooth, depth), height, roughness, isPlain ? g.Constant(1) : open, g.Constant(0)));
    }

    private static TextureNode Sum(TextureGraphBuilder g, params ReadOnlySpan<(TextureNode Node, double Share)> parts)
    {
        var sum = g.Constant(0);
        foreach (var (node, share) in parts)
        {
            sum = g.Blend(share < 0 ? BlendMode.Subtract : BlendMode.Add, sum, node, opacity: Math.Abs(share));
        }

        return sum;
    }

    // A colour by height: so many times as bright in the gaps, low down, high up and on the tops.
    private static TextureNode Shades(TextureGraphBuilder g, TextureNode height, float3 colour, float gap, float low, float high, float top) =>
        g.Map(height, [Stop(0, colour * gap), Stop(0.28, colour * low), Stop(0.6, colour * high), Stop(1, colour * top)]);

    // So many times as bright where the tile is 0 and where it is 1.
    private static TextureNode Shade(TextureGraphBuilder g, TextureNode colour, TextureNode by, double least, double most) =>
        g.Blend(BlendMode.Multiply, colour, g.Levels(by, 0, 1, least, most));

    private static TextureNode Flat(TextureGraphBuilder g, float3 colour) => g.Map(g.Constant(0), [Stop(0, colour), Stop(1, colour)]);

    // Crusts with a crisp rim, in groups, only where there is light and air.
    private static TextureNode Lichen(TextureGraphBuilder g, TextureNode grain, double share, int groups, int crusts, TextureNode where, uint seed, bool isEven)
    {
        if (share <= 0)
        {
            return g.Constant(0);
        }

        var crust = g.Levels(g.Warp(g.Noise(NoiseKind.Fbm, crusts, 4, seed), grain, 0.004), 0.60 - (0.12 * share), 0.63 - (0.12 * share));
        return g.Blend(BlendMode.Multiply, g.Blend(BlendMode.Multiply, crust, g.Levels(g.Noise(NoiseKind.Fbm, groups, 4, seed + 1), 0.42, 0.56, isEven ? 0.4 : 0, isEven ? 0.6 : 1)), where);
    }

    // Round crusts of 2 to 8 centimetres that crumble at the rim, in groups.
    private static TextureNode Crusts(TextureGraphBuilder g, TextureNode grain, double share, double tile, int groups, TextureNode where, uint seed, bool isEven)
    {
        if (share <= 0)
        {
            return g.Constant(0);
        }

        var stamps = new SplatOptions { Shape = SplatShape.Disc, Count = Math.Min(65_536, (int)Math.Round(20 * tile * tile)), Size = 0.082 / tile, SizeJitter = 0.78, HeightJitter = 0.45, Seed = seed };
        var crusts = g.Levels(g.Warp(g.Splat(stamps), g.Noise(NoiseKind.Fbm, (int)Math.Round(22 * tile), 3, seed + 1), 0.0035 / (tile * tile)), 0.05, 0.14);
        var group = Sum(g, (g.Noise(NoiseKind.Fbm, groups, 4, seed + 2), 1), (g.Noise(NoiseKind.Fbm, groups * 3, 3, seed + 3), 0.25), (g.Constant(1), -0.125));
        return g.Blend(BlendMode.Multiply, g.Blend(BlendMode.Multiply, crusts, g.Levels(group, 0.52 - (0.3 * share), 0.57 - (0.3 * share), isEven ? 0.25 : 0, isEven ? 0.45 : 1)), where);
    }

    private static TextureNode Grown(TextureGraphBuilder g, TextureNode colour, TextureNode grain, TextureNode lichen) =>
        g.Blend(BlendMode.Lerp, colour, g.Map(grain, [Stop(0.25, LichenDark), Stop(0.75, LichenLight)]), lichen, opacity: 0.75);

    private static ColourStop Stop(double at, float3 colour) => new(at, colour.X, colour.Y, colour.Z);

    private static void Range(double value, double least, double most, string name)
    {
        if (!(value >= least && value <= most))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} is from {least} to {most} here.");
        }
    }

    private static void Colour(float3 value, string name)
    {
        if (!(value is { X: >= 0 and <= 1, Y: >= 0 and <= 1, Z: >= 0 and <= 1 }))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} is a linear colour, each part from 0 to 1.");
        }
    }
}
