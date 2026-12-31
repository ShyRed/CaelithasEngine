using CaelithasEngine.Procedural.Bark;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Leaves;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>
/// The built-in templates' graphs. Colours are sRGB as picked, converted to linear; strengths in tile widths. A change
/// here changes the material Generators' output: bump <see cref="MaterialGenerator.Version"/> and the goldens with it.
/// </summary>
internal static class MaterialTemplates
{
    // The leaf atlas: 2 × 2 cells aligned to the cell size, each leaf inside a gutter of 1/64 of its cell, so box mips
    // 0 to 3 never mix cells (docs/research/material-generators.md section 9).
    private const int LeafCells = 2;
    private const double LeafGutter = 1.0 / 64;

    public static TextureGraph Graph(MaterialTemplate template) => template switch
    {
        MaterialTemplate.Bark => Bark(),
        MaterialTemplate.Leaf => Leaf(),
        MaterialTemplate.Rock => Rock(),
        MaterialTemplate.Moss => Moss(),
        MaterialTemplate.Soil => Soil(),
        MaterialTemplate.Grass => Grass(),
        MaterialTemplate.Twig => Twig(),
        MaterialTemplate.Needles => Needles(),
        MaterialTemplate.FieldStone => FieldStone(),
        MaterialTemplate.SplitWood => SplitWood(),
        MaterialTemplate.SawnWood => SawnWood(),
        MaterialTemplate.Charcoal => Charcoal(),
        MaterialTemplate.Cloth => Cloth(),
        MaterialTemplate.Fur => Fur(),
        MaterialTemplate.Clay => Clay(),
        MaterialTemplate.GreyWood => GreyWood(),
        MaterialTemplate.Wool => Wool(),
        MaterialTemplate.Leather => Leather(),
        MaterialTemplate.Ash => Ash(),
        MaterialTemplate.AshenCoal => AshenCoal(),
        MaterialTemplate.Embers => Embers(),
        MaterialTemplate.Metal => Metal(),
        MaterialTemplate.Quilted => Quilted(),
        MaterialTemplate.SleekFur => SleekFur(),
        MaterialTemplate.Hair => Hair(),
        MaterialTemplate.WornWood => WornWood(),
        _ => throw new ArgumentOutOfRangeException(nameof(template), template, "Pick a MaterialTemplate: Bark, Leaf, Rock, Moss, Soil, Grass, Twig, Needles, FieldStone, SplitWood, SawnWood, Charcoal, Cloth, Fur, Clay, GreyWood, Wool, Leather, Ash, AshenCoal, Embers, Metal, Quilted, SleekFur, WornWood or Hair."),
    };

    // A Leaf Generator atlas as a material: its upper face, coverage, relief and roughness. The lower face,
    // thickness and transmittance stay in the LeafBundle, for a bake or a shader that reads them.
    public static TextureGraph Leaves(in LeafRecipe leaves)
    {
        var g = new TextureGraphBuilder();
        var height = g.Leaves(leaves, LeafChannel.Height);
        return g.Build(new MaterialChannels(
            g.Leaves(leaves, LeafChannel.Albedo), g.Leaves(leaves, LeafChannel.Normal), height, g.Leaves(leaves, LeafChannel.Roughness),
            g.HeightToAO(height, 0.01, 0.005), g.Constant(0), g.Leaves(leaves, LeafChannel.Coverage)));
    }

    // A Flower Head Generator atlas as a material: its albedo and coverage, flat, fairly rough and unoccluded; heads
    // and fallen leaves are a few pixels across where the grass draws them.
    public static TextureGraph FlowerHeads(in FlowerHeadRecipe heads)
    {
        var g = new TextureGraphBuilder();
        var flat = g.Constant(0.5);
        return g.Build(new MaterialChannels(
            g.FlowerHeads(heads, LeafChannel.Albedo), g.HeightToNormal(flat, 0), flat, g.Constant(0.6),
            g.Constant(1), g.Constant(0), g.FlowerHeads(heads, LeafChannel.Coverage)));
    }

    // A Twig Generator's baked Leaf Cluster atlas as a material: its front, coverage, relief, roughness and the occlusion
    // where its leaves overlap. Thickness and transmittance stay in the TwigBundle, for a shader that reads them.
    public static TextureGraph Twigs(in TwigRecipe twigs)
    {
        var g = new TextureGraphBuilder();
        return g.Build(new MaterialChannels(
            g.Twigs(twigs, TwigChannel.Albedo), g.Twigs(twigs, TwigChannel.Normal), g.Twigs(twigs, TwigChannel.Height), g.Twigs(twigs, TwigChannel.Roughness),
            g.Twigs(twigs, TwigChannel.Occlusion), g.Constant(0), g.Twigs(twigs, TwigChannel.Coverage)));
    }

    // A Bark Generator tile as a material: albedo, relief and roughness, with occlusion from the relief at its true
    // depth. The moss and lichen masks stay in the BarkBundle, for a shader that varies them by height and aspect.
    public static TextureGraph Bark(in BarkRecipe bark)
    {
        var g = new TextureGraphBuilder();
        var height = g.Bark(bark, BarkChannel.Height);
        var (top, bottom) = BarkRaster.Relief(bark);
        var rise = (top - bottom) / bark.TileMetres;
        var reach = Math.Min(0.25, 0.5 * bark.FurrowSpacing.Old / bark.TileMetres);
        return g.Build(new MaterialChannels(
            g.Bark(bark, BarkChannel.Albedo), g.Bark(bark, BarkChannel.Normal), height, g.Bark(bark, BarkChannel.Roughness),
            g.HeightToAO(height, reach, rise), g.Constant(0)));
    }

    private static TextureGraph Bark()
    {
        var g = new TextureGraphBuilder();
        var fibres = g.Noise(NoiseKind.Ridged, cells: 16, octaves: 4, seed: 0, cellsDown: 2);
        var sway = g.Noise(NoiseKind.Fbm, cells: 4, octaves: 3, seed: 1);
        var bent = g.Warp(fibres, sway, 0.006);
        var plates = g.Worley(WorleyKind.Edge, cells: 4, seed: 2);
        var cracks = g.Levels(plates, 0, 0.06, 0.6, 1, LevelsCurve.Smooth);
        var height = g.Blend(BlendMode.Multiply, bent, cracks);
        var colour = g.Map(height,
        [
            ColourStop.FromSrgb(0.1, 38, 28, 22),
            ColourStop.FromSrgb(0.45, 82, 64, 50),
            ColourStop.FromSrgb(0.8, 128, 112, 96),
        ]);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.02), height, g.Levels(height, 0, 1, 0.95, 0.75), g.HeightToAO(height, 0.02, 0.02), g.Constant(0)));
    }

    private static TextureGraph Leaf()
    {
        var g = new TextureGraphBuilder();
        var radius = (0.5 / LeafCells) - (LeafGutter / LeafCells);
        var shape = g.Splat(new SplatOptions
        {
            Shape = SplatShape.Leaf, Grid = LeafCells, Size = radius, SizeJitter = 0.1, RotationJitter = 0, HeightJitter = 0, Seed = 0,
        });
        var alpha = g.Levels(shape, 0, 0.02);
        var veins = g.Levels(g.Worley(WorleyKind.Edge, cells: 24, seed: 1), 0, 0.08, 1, 0, LevelsCurve.Smooth);
        var midrib = g.Levels(shape, 0.85, 1, 0, 1, LevelsCurve.Smooth);
        var lines = g.Blend(BlendMode.Max, veins, midrib, opacity: 1);
        var bulge = g.Levels(shape, 0, 1, 0.3, 0.7);
        var height = g.Blend(BlendMode.Subtract, bulge, lines, opacity: 0.15);
        var tint = g.Noise(NoiseKind.Fbm, cells: 6, octaves: 3, seed: 2);
        var leaf = g.Map(tint, [ColourStop.FromSrgb(0.3, 40, 72, 22), ColourStop.FromSrgb(0.7, 70, 102, 30)]);
        var vein = g.Map(tint, [ColourStop.FromSrgb(0, 110, 130, 60), ColourStop.FromSrgb(1, 130, 140, 70)]);
        var colour = g.Blend(BlendMode.Lerp, leaf, vein, lines, opacity: 0.5);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.005), height, g.Constant(0.55), g.HeightToAO(height, 0.01, 0.005), g.Constant(0), alpha));
    }

    // A broadleaf's Leaf Clusters: twigs of leaves with veins on brown stems.
    private static TextureGraph Twig()
    {
        var g = new TextureGraphBuilder();
        var shape = LeafClusterAtlas(g, SplatShape.Twig, leaves: 12);
        var alpha = g.Levels(shape, 0, 0.02);
        var blade = g.Levels(shape, 0.14, 0.2);
        var veins = g.Levels(g.Worley(WorleyKind.Edge, cells: 48, seed: 1), 0, 0.08, 1, 0, LevelsCurve.Smooth);
        var midrib = g.Levels(shape, 0.88, 1, 0, 1, LevelsCurve.Smooth);
        var lines = g.Blend(BlendMode.Multiply, g.Blend(BlendMode.Max, veins, midrib, opacity: 1), blade);
        var bulge = g.Levels(shape, 0, 1, 0.2, 0.7);
        var height = g.Blend(BlendMode.Subtract, bulge, lines, opacity: 0.15);
        var tint = g.Noise(NoiseKind.Fbm, cells: 12, octaves: 3, seed: 2);
        var leaf = g.Map(tint, [ColourStop.FromSrgb(0.3, 40, 72, 22), ColourStop.FromSrgb(0.7, 74, 104, 30)]);
        var vein = g.Map(tint, [ColourStop.FromSrgb(0, 110, 130, 60), ColourStop.FromSrgb(1, 130, 140, 70)]);
        var stem = g.Map(tint, [ColourStop.FromSrgb(0, 70, 54, 34), ColourStop.FromSrgb(1, 92, 72, 44)]);
        var colour = g.Blend(BlendMode.Lerp, g.Blend(BlendMode.Lerp, stem, leaf, blade), vein, lines, opacity: 0.5);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.004), height, g.Constant(0.55), g.HeightToAO(height, 0.01, 0.005), g.Constant(0), alpha));
    }

    // A conifer's Leaf Clusters: sprays of dark needles on brown shoots.
    private static TextureGraph Needles()
    {
        var g = new TextureGraphBuilder();
        var shape = LeafClusterAtlas(g, SplatShape.Spray, leaves: 11);
        var alpha = g.Levels(shape, 0, 0.02);
        var needle = g.Levels(shape, 0.14, 0.2);
        var height = g.Levels(shape, 0, 1, 0.2, 0.8);
        var tint = g.Noise(NoiseKind.Fbm, cells: 12, octaves: 3, seed: 2);
        var green = g.Map(g.Blend(BlendMode.Multiply, tint, shape), [ColourStop.FromSrgb(0.1, 22, 44, 26), ColourStop.FromSrgb(0.6, 48, 82, 40)]);
        var stem = g.Map(tint, [ColourStop.FromSrgb(0, 66, 48, 30), ColourStop.FromSrgb(1, 88, 66, 40)]);
        var colour = g.Blend(BlendMode.Lerp, stem, green, needle);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.003), height, g.Constant(0.6), g.HeightToAO(height, 0.01, 0.005), g.Constant(0), alpha));
    }

    // A 2 × 2 leaf-cluster atlas in the leaf atlas's cells: one twig or spray in cells 0 to 2, and a fan of three in cell 3,
    // chosen by a mask that is 1 inside cell 3 and falls to 0 within its gutter.
    private static TextureNode LeafClusterAtlas(TextureGraphBuilder g, SplatShape shape, int leaves)
    {
        var radius = (0.5 / LeafCells) - (LeafGutter / LeafCells);
        var single = g.Splat(new SplatOptions
        {
            Shape = shape, Grid = LeafCells, Size = radius, SizeJitter = 0, RotationJitter = 0, HeightJitter = 0, Seed = 0, Leaves = leaves,
        });
        var dense = g.Splat(new SplatOptions
        {
            Shape = shape, Grid = LeafCells, Size = radius, SizeJitter = 0, RotationJitter = 0, HeightJitter = 0, Seed = 3, Leaves = leaves, Fan = 3,
        });
        var across = g.Levels(g.Gradient(GradientKind.Horizontal, 0.75, 0.75, 0.25, 0.25), 0, 0.02);
        var down = g.Levels(g.Gradient(GradientKind.Vertical, 0.75, 0.75, 0.25, 0.25), 0, 0.02);
        return g.Blend(BlendMode.Lerp, single, dense, g.Blend(BlendMode.Multiply, across, down));
    }

    private static TextureGraph Rock()
    {
        var g = new TextureGraphBuilder();
        var body = g.Noise(NoiseKind.Fbm, cells: 3, octaves: 6, seed: 0);
        var sway = g.Noise(NoiseKind.Fbm, cells: 2, octaves: 2, seed: 1);
        var cracks = g.Levels(g.Warp(g.Worley(WorleyKind.Edge, cells: 5, seed: 2), sway, 0.01), 0, 0.08, 0.35, 1, LevelsCurve.Smooth);
        var height = g.Blend(BlendMode.Multiply, g.Levels(body, 0.2, 0.8), cracks);
        var wear = g.Levels(g.Curvature(g.Blur(height, 0.002), 2e-5), 0.52, 0.7);
        var stone = g.Map(height,
        [
            ColourStop.FromSrgb(0, 52, 50, 48),
            ColourStop.FromSrgb(0.5, 104, 100, 94),
            ColourStop.FromSrgb(1, 140, 134, 124),
        ]);
        var worn = g.Map(height, [ColourStop.FromSrgb(0, 150, 146, 138), ColourStop.FromSrgb(1, 180, 176, 168)]);
        var colour = g.Blend(BlendMode.Lerp, stone, worn, wear, opacity: 0.6);
        var roughness = g.Blend(BlendMode.Lerp, g.Constant(0.85), g.Constant(0.6), wear);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.03), height, roughness, g.HeightToAO(height, 0.03, 0.03), g.Constant(0)));
    }

    private static TextureGraph FieldStone()
    {
        var g = new TextureGraphBuilder();
        var body = g.Noise(NoiseKind.Fbm, cells: 8, octaves: 6, seed: 0);
        var grain = g.Noise(NoiseKind.Fbm, cells: 60, octaves: 3, seed: 1);

        // Weathered hollows in some places only: an even net of them reads as a sponge.
        var holes = g.Levels(g.Worley(WorleyKind.F1, cells: 34, seed: 2), 0.02, 0.3, 0.6, 1, LevelsCurve.Smooth);
        var pits = g.Blend(BlendMode.Lerp, g.Constant(1), holes, g.Levels(g.Noise(NoiseKind.Fbm, cells: 6, octaves: 3, seed: 4), 0.52, 0.66));
        var height = g.Blend(BlendMode.Multiply, g.Blend(BlendMode.Lerp, g.Levels(body, 0.28, 0.72), grain, g.Constant(0.3)), pits);
        var stone = g.Map(height,
        [
            ColourStop.FromSrgb(0.1, 84, 80, 74),
            ColourStop.FromSrgb(0.45, 126, 120, 111),
            ColourStop.FromSrgb(0.85, 165, 159, 147),
        ]);
        stone = g.Blend(BlendMode.Lerp, stone, g.Map(height, [ColourStop.FromSrgb(0.1, 92, 72, 52), ColourStop.FromSrgb(0.8, 160, 134, 104)]),
            g.Levels(g.Noise(NoiseKind.Fbm, cells: 4, octaves: 4, seed: 5), 0.45, 0.7), opacity: 0.6);

        // Lichen grows in patches with a crisp, lobed rim and stays off the hollows: much pale grey, a little ochre.
        var patches = g.Warp(g.Noise(NoiseKind.Fbm, cells: 11, octaves: 5, seed: 3), grain, 0.012);
        var lichen = g.Blend(BlendMode.Multiply, g.Levels(patches, 0.58, 0.63), pits);
        var colour = g.Blend(BlendMode.Lerp, stone, g.Map(grain, [ColourStop.FromSrgb(0.2, 164, 166, 148), ColourStop.FromSrgb(0.8, 208, 208, 190)]), lichen, opacity: 0.7);
        colour = g.Blend(BlendMode.Lerp, colour, g.Map(grain, [ColourStop.FromSrgb(0.2, 142, 112, 48), ColourStop.FromSrgb(0.8, 186, 150, 70)]),
            g.Levels(g.Warp(g.Noise(NoiseKind.Fbm, cells: 16, octaves: 4, seed: 6), grain, 0.01), 0.67, 0.71), opacity: 0.7);
        var roughness = g.Blend(BlendMode.Lerp, g.Constant(0.84), g.Constant(0.95), lichen);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.02), height, roughness, g.HeightToAO(height, 0.02, 0.012), g.Constant(0)));
    }

    // One repeat of these is 0.4 m (WoodMaterials.TileMetres), of the sawn end the whole end. Their colours are a photographed stack's and a burning log's.
    private static TextureGraph SplitWood()
    {
        var g = new TextureGraphBuilder();
        var sway = g.Noise(NoiseKind.Fbm, cells: 5, octaves: 2, seed: 1, cellsDown: 2);
        var fibres = g.Warp(g.Noise(NoiseKind.Fbm, cells: 80, octaves: 3, seed: 0, cellsDown: 3), sway, 0.003);
        var bands = g.Warp(g.Noise(NoiseKind.Fbm, cells: 22, octaves: 3, seed: 2, cellsDown: 1), sway, 0.004);
        var cracks = g.Levels(g.Warp(g.Noise(NoiseKind.Ridged, cells: 10, octaves: 2, seed: 3, cellsDown: 2), sway, 0.004), 0.92, 0.99, 1, 0.6, LevelsCurve.Smooth);
        var height = g.Blend(BlendMode.Multiply, g.Blend(BlendMode.Lerp, g.Levels(fibres, 0.2, 0.8), g.Levels(bands, 0.2, 0.8), g.Constant(0.35)), cracks);
        var fresh = g.Map(height, [ColourStop.FromSrgb(0.05, 124, 88, 54), ColourStop.FromSrgb(0.4, 182, 140, 88), ColourStop.FromSrgb(0.8, 214, 176, 120)]);
        var old = g.Map(height, [ColourStop.FromSrgb(0.05, 58, 52, 46), ColourStop.FromSrgb(0.8, 142, 128, 108)]);
        var colour = g.Blend(BlendMode.Lerp, fresh, old, g.Levels(g.Noise(NoiseKind.Fbm, cells: 3, octaves: 4, seed: 4, cellsDown: 2), 0.5, 0.75), opacity: 0.6);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.008), height, g.Constant(0.85), g.HeightToAO(height, 0.01, 0.008), g.Constant(0)));
    }

    // Almost without colour: the sun has bleached it and the rain washed it out. Fibres 2 to 5 mm wide vary its brightness by a quarter within
    // a centimetre, and one part in twenty is cracks: few, thin and short, in groups.
    private static TextureGraph GreyWood()
    {
        var g = new TextureGraphBuilder();
        var sway = g.Noise(NoiseKind.Fbm, cells: 3, octaves: 2, seed: 1, cellsDown: 2);
        var fibres = g.Warp(g.Noise(NoiseKind.Fbm, cells: 128, octaves: 3, seed: 0, cellsDown: 5), sway, 0.005);
        var bands = g.Warp(g.Noise(NoiseKind.Fbm, cells: 26, octaves: 4, seed: 2, cellsDown: 1), sway, 0.006);
        var cracks = g.Blend(
            BlendMode.Max,
            g.Blend(
                BlendMode.Multiply,
                g.Levels(g.Warp(g.Noise(NoiseKind.Ridged, cells: 12, octaves: 1, seed: 3, cellsDown: 1), sway, 0.006), 0.975, 0.99),
                g.Levels(g.Noise(NoiseKind.Fbm, cells: 6, octaves: 3, seed: 7, cellsDown: 3), 0.5, 0.6)),
            g.Blend(
                BlendMode.Multiply,
                g.Levels(g.Warp(g.Noise(NoiseKind.Ridged, cells: 38, octaves: 1, seed: 5, cellsDown: 3), sway, 0.005), 0.955, 0.99),
                g.Levels(g.Noise(NoiseKind.Fbm, cells: 7, octaves: 3, seed: 6, cellsDown: 4), 0.5, 0.62)));
        var wood = g.Blend(BlendMode.Lerp, g.Levels(fibres, 0.26, 0.74), g.Levels(bands, 0.1, 0.9), g.Constant(0.22));
        var height = g.Blend(BlendMode.Lerp, g.Levels(wood, 0, 1, 0.55, 1), g.Constant(0), cracks);
        var colour = g.Map(wood, [ColourStop.FromSrgb(0.1, 84, 79, 76), ColourStop.FromSrgb(0.5, 134, 128, 125), ColourStop.FromSrgb(0.9, 186, 180, 177)]);
        colour = g.Blend(BlendMode.Lerp, colour, g.Map(wood, [ColourStop.FromSrgb(0.1, 98, 84, 68), ColourStop.FromSrgb(0.9, 170, 150, 126)]), g.Levels(g.Noise(NoiseKind.Fbm, cells: 3, octaves: 4, seed: 4, cellsDown: 2), 0.52, 0.72), opacity: 0.6);
        colour = g.Blend(BlendMode.Lerp, colour, g.Constant(0.012), cracks, opacity: 0.88);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.007), height, g.Constant(0.88), g.HeightToAO(height, 0.01, 0.007), g.Constant(0)));
    }

    // Fibres and bands only shade it, so nothing of them is seen from two steps off but a direction. Pores are short grooves, more of them in some bands than in others.
    private static TextureGraph WornWood()
    {
        var g = new TextureGraphBuilder();
        var sway = g.Noise(NoiseKind.Fbm, cells: 2, octaves: 2, seed: 1, cellsDown: 1);
        var fibres = g.Warp(g.Noise(NoiseKind.Fbm, cells: 96, octaves: 3, seed: 0, cellsDown: 3), sway, 0.004);
        var bands = g.Warp(g.Noise(NoiseKind.Fbm, cells: 20, octaves: 3, seed: 2, cellsDown: 1), sway, 0.012);
        var pores = g.Blend(
            BlendMode.Multiply,
            g.Levels(g.Noise(NoiseKind.Fbm, cells: 128, octaves: 2, seed: 3, cellsDown: 14), 0.64, 0.74), g.Levels(bands, 0.45, 0.65));
        var wood = g.Blend(BlendMode.Lerp, g.Levels(bands, 0.2, 0.8), g.Levels(fibres, 0.28, 0.72), g.Constant(0.4));
        var height = g.Blend(BlendMode.Lerp, g.Levels(wood, 0, 1, 0.8, 1), g.Constant(0.3), pores, opacity: 0.7);
        var colour = g.Map(wood, [ColourStop.FromSrgb(0.1, 196, 188, 180), ColourStop.FromSrgb(0.5, 216, 211, 206), ColourStop.FromSrgb(0.9, 232, 230, 228)]);
        colour = g.Blend(BlendMode.Lerp, colour, g.Constant(0.2), pores, opacity: 0.55);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.0012), height, g.Levels(wood, 0, 1, 0.62, 0.5), g.HeightToAO(height, 0.004, 0.003), g.Constant(0)));
    }

    // One end of a trunk, its middle in the tile's: year rings, a few cracks from the middle outwards, and across all of it what the
    // saw tore and its marks.
    private static TextureGraph SawnWood()
    {
        const int Rings = 11;
        var g = new TextureGraphBuilder();
        var sway = g.Noise(NoiseKind.Fbm, cells: 3, octaves: 2, seed: 3);
        var torn = g.Noise(NoiseKind.Fbm, cells: 44, octaves: 3, seed: 0);
        var saw = g.Noise(NoiseKind.Fbm, cells: 2, octaves: 2, seed: 1, cellsDown: 34);

        // From the middle, 1, to the bark, 0. Each year darkens towards its end, and the oldest are darker.
        var years = g.Warp(g.Gradient(GradientKind.Radial), sway, 0.012);
        Span<ColourStop> ramp = stackalloc ColourStop[Rings * 3];
        for (var ring = 0; ring < Rings; ring++)
        {
            var heart = Math.Max(0, (ring - (0.55 * Rings)) / (0.45 * Rings));
            var (r, gr, b) = (218 - (24 * heart), 180 - (38 * heart), 128 - (40 * heart));
            ramp[ring * 3] = Tone((ring + 0.05) / Rings, 0.84);
            ramp[(ring * 3) + 1] = Tone((ring + 0.45) / Rings, 1);
            ramp[(ring * 3) + 2] = Tone((ring + 0.8) / Rings, 0.96);

            ColourStop Tone(double at, double light) => ColourStop.FromSrgb(at, (byte)(r * light), (byte)(gr * light), (byte)(b * light));
        }

        var crack = Crack(g, sway, GradientKind.Horizontal, 0.5, 0.33, 0.006);
        crack = g.Blend(BlendMode.Max, crack, Crack(g, sway, GradientKind.Vertical, 0.62, 0.5, 0.0045));
        crack = g.Blend(BlendMode.Max, crack, Crack(g, sway, GradientKind.Horizontal, 0.5, 0.6, 0.0035));
        var rough = g.Blend(BlendMode.Lerp, g.Levels(torn, 0.25, 0.75), g.Levels(saw, 0.25, 0.75), g.Constant(0.3));
        var height = g.Blend(BlendMode.Multiply, g.Levels(rough, 0, 1, 0.45, 1), g.Levels(crack, 0, 1, 1, 0));
        var colour = g.Blend(BlendMode.Multiply, g.Map(years, ramp), g.Map(rough, [ColourStop.FromSrgb(0.1, 122, 106, 90), ColourStop.FromSrgb(0.5, 226, 220, 212), ColourStop.FromSrgb(0.85, 255, 255, 255)]));

        // Weathered in patches: at some paces' distance a stack's ends differ within by a fifth to a half of their brightness.
        colour = g.Blend(BlendMode.Multiply, colour, g.Map(g.Noise(NoiseKind.Fbm, cells: 5, octaves: 4, seed: 4), [ColourStop.FromSrgb(0.32, 172, 166, 158), ColourStop.FromSrgb(0.56, 255, 255, 255)]));
        colour = g.Blend(BlendMode.Lerp, colour, g.Map(rough, [ColourStop.FromSrgb(0, 34, 24, 16), ColourStop.FromSrgb(1, 58, 42, 28)]), crack, opacity: 0.9);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.024), height, g.Constant(0.92), g.HeightToAO(height, 0.01, 0.014), g.Constant(0)));

        // A thin line through the middle that shows on one side of it, about a place between it and the bark.
        static TextureNode Crack(TextureGraphBuilder g, TextureNode sway, GradientKind kind, double x, double y, double width)
        {
            var line = g.Levels(g.Warp(g.Gradient(kind, scaleX: width, scaleY: width), sway, 0.014), 0, 0.5);
            return g.Blend(BlendMode.Multiply, line, g.Levels(g.Gradient(GradientKind.Radial, x, y, 0.23, 0.23), 0.02, 0.35));
        }
    }

    private static TextureGraph Charcoal()
    {
        var g = new TextureGraphBuilder();
        var blocks = CharBlocks(g);
        var cracks = g.Levels(blocks, 0.03, 0.2, 0, 1, LevelsCurve.Smooth);
        var grain = g.Noise(NoiseKind.Fbm, cells: 80, octaves: 3, seed: 2, cellsDown: 8);
        var height = g.Blend(BlendMode.Multiply, cracks, g.Levels(grain, 0.1, 0.9, 0.55, 1));
        var black = g.Map(height, [ColourStop.FromSrgb(0, 5, 4, 4), ColourStop.FromSrgb(0.6, 22, 21, 21), ColourStop.FromSrgb(1, 36, 35, 36)]);

        // Ash stays on the blocks' rims, in some places more than in others.
        var rims = g.Blend(BlendMode.Multiply, g.Levels(blocks, 0.06, 0.16), g.Levels(blocks, 0.2, 0.36, 1, 0));
        var ash = g.Blend(BlendMode.Multiply, rims, g.Levels(g.Noise(NoiseKind.Fbm, cells: 5, octaves: 4, seed: 3), 0.48, 0.7));
        var colour = g.Blend(BlendMode.Lerp, black, g.Map(grain, [ColourStop.FromSrgb(0.2, 104, 101, 98), ColourStop.FromSrgb(0.8, 158, 155, 152)]), ash, opacity: 0.4);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.01), height, g.Blend(BlendMode.Lerp, g.Constant(0.85), g.Constant(0.95), ash), g.HeightToAO(height, 0.015, 0.02), g.Constant(0)));
    }

    // The blocks char cracks into: 0 in a crack, more towards a block's middle.
    private static TextureNode CharBlocks(TextureGraphBuilder g) =>
        g.Warp(g.Worley(WorleyKind.Edge, cells: 22, seed: 0), g.Noise(NoiseKind.Fbm, cells: 6, octaves: 3, seed: 1), 0.002);

    // Redder than photographs of embers, which show (188, 56, 38) in the middle and (245, 104, 42) where they are bright: the eye at night
    // and the tone curve turn it paler, to about those.
    private static TextureGraph Embers()
    {
        var g = new TextureGraphBuilder();
        var blocks = CharBlocks(g);
        var hot = g.Levels(g.Noise(NoiseKind.Fbm, cells: 6, octaves: 5, seed: 5), 0.36, 0.62);
        var cracks = g.Levels(blocks, 0.05, 0.3, 1, 0, LevelsCurve.Smooth);
        var skin = g.Levels(g.Noise(NoiseKind.Fbm, cells: 40, octaves: 3, seed: 6), 0.25, 0.8, 0.22, 0.65);
        var glow = g.Blend(BlendMode.Multiply, g.Blend(BlendMode.Max, cracks, skin), hot);
        var colour = g.Map(glow, [ColourStop.FromSrgb(0, 0, 0, 0), ColourStop.FromSrgb(0.25, 140, 16, 0), ColourStop.FromSrgb(0.6, 232, 50, 0), ColourStop.FromSrgb(1, 255, 92, 0)]);
        return g.Build(new MaterialChannels(colour, g.HeightToNormal(glow, 0), glow, g.Constant(0.9), g.Constant(1), g.Constant(0)));
    }

    private static TextureGraph AshenCoal()
    {
        var g = new TextureGraphBuilder();
        var blocks = CharBlocks(g);
        var cracks = g.Levels(blocks, 0.02, 0.14, 0, 1, LevelsCurve.Smooth);
        var grain = g.Noise(NoiseKind.Fbm, cells: 60, octaves: 4, seed: 2);
        var height = g.Blend(BlendMode.Multiply, cracks, g.Levels(grain, 0.1, 0.9, 0.6, 1));
        var coat = g.Blend(BlendMode.Multiply, cracks, g.Levels(g.Noise(NoiseKind.Fbm, cells: 7, octaves: 5, seed: 7), 0.34, 0.5));
        var colour = g.Blend(BlendMode.Lerp, g.Map(grain, [ColourStop.FromSrgb(0, 14, 13, 13), ColourStop.FromSrgb(1, 46, 44, 43)]), g.Map(grain, [ColourStop.FromSrgb(0.15, 84, 82, 79), ColourStop.FromSrgb(0.5, 132, 129, 125), ColourStop.FromSrgb(0.85, 172, 169, 164)]), coat);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.01), height, g.Constant(0.95), g.HeightToAO(height, 0.015, 0.02), g.Constant(0)));
    }

    // By day wood ash is about twice as bright as the grass beside it and differs within by half of its brightness.
    private static TextureGraph Ash()
    {
        var g = new TextureGraphBuilder();
        var flakes = g.Warp(g.Worley(WorleyKind.Edge, cells: 26, seed: 0), g.Noise(NoiseKind.Fbm, cells: 12, octaves: 3, seed: 1), 0.02);
        var crumbs = g.Noise(NoiseKind.Fbm, cells: 48, octaves: 4, seed: 2);
        var heaps = g.Noise(NoiseKind.Fbm, cells: 6, octaves: 4, seed: 3);
        var height = g.Blend(BlendMode.Lerp, g.Blend(BlendMode.Multiply, g.Levels(flakes, 0.02, 0.35, 0.3, 1), g.Levels(crumbs, 0.15, 0.85, 0.5, 1)), heaps, g.Constant(0.3));
        var colour = g.Map(height, [ColourStop.FromSrgb(0.22, 52, 50, 48), ColourStop.FromSrgb(0.4, 118, 115, 112), ColourStop.FromSrgb(0.6, 170, 167, 163), ColourStop.FromSrgb(0.8, 214, 212, 208)]);
        var bits = g.Levels(g.Noise(NoiseKind.Fbm, cells: 22, octaves: 3, seed: 4), 0.6, 0.66);
        colour = g.Blend(BlendMode.Lerp, colour, g.Map(crumbs, [ColourStop.FromSrgb(0, 16, 15, 15), ColourStop.FromSrgb(1, 44, 42, 41)]), bits, opacity: 0.9);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.012), height, g.Constant(0.96), g.HeightToAO(height, 0.012, 0.02), g.Constant(0)));
    }

    private static TextureGraph Cloth()
    {
        var g = new TextureGraphBuilder();
        var down = g.Noise(NoiseKind.Fbm, cells: 64, octaves: 2, seed: 0, cellsDown: 9);
        var across = g.Noise(NoiseKind.Fbm, cells: 9, octaves: 2, seed: 1, cellsDown: 64);
        var threads = g.Levels(g.Blend(BlendMode.Max, down, across), 0.42, 0.8);
        var height = g.Blend(BlendMode.Lerp, threads, g.Noise(NoiseKind.Fbm, cells: 6, octaves: 3, seed: 2), g.Constant(0.25));
        var colour = g.Map(height, [ColourStop.FromSrgb(0.1, 104, 90, 70), ColourStop.FromSrgb(0.5, 172, 156, 128), ColourStop.FromSrgb(0.9, 206, 192, 164)]);
        colour = g.Blend(BlendMode.Lerp, colour, g.Map(height, [ColourStop.FromSrgb(0.1, 82, 66, 48), ColourStop.FromSrgb(0.9, 158, 138, 108)]), g.Levels(g.Noise(NoiseKind.Fbm, cells: 3, octaves: 3, seed: 3), 0.5, 0.75), opacity: 0.6);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.0015), height, g.Constant(0.95), g.HeightToAO(height, 0.01, 0.003), g.Constant(0)));
    }

    // Strands 4 mm wide and ten times as long in half a metre, lying together in tufts a few centimetres wide, which show from farther off.
    private static TextureGraph Fur()
    {
        var g = new TextureGraphBuilder();
        var tufts = g.Noise(NoiseKind.Fbm, cells: 7, octaves: 3, seed: 0, cellsDown: 18);
        var strands = g.Warp(g.Noise(NoiseKind.Fbm, cells: 12, octaves: 3, seed: 1, cellsDown: 120), tufts, 0.03);
        var height = g.Blend(BlendMode.Lerp, g.Levels(strands, 0.25, 0.75), g.Levels(tufts, 0.25, 0.75), g.Constant(0.5));
        var colour = g.Map(height, [new ColourStop(0.1, 0.36, 0.35, 0.34), new ColourStop(0.5, 0.7, 0.7, 0.7), new ColourStop(0.9, 1, 1, 1)]);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.008), height, g.Levels(height, 0, 1, 0.9, 0.72), g.HeightToAO(height, 0.02, 0.008), g.Constant(0)));
    }

    // Strands of a millimetre or two in locks of a centimetre. How many are left falls from the root at the top edge to the middle of the tile; a ragged beginning lets one strip lie on another without an edge.
    private static TextureGraph Hair()
    {
        var g = new TextureGraphBuilder();
        var fine = g.Noise(NoiseKind.Fbm, cells: 150, octaves: 2, seed: 1, cellsDown: 1);
        var locks = g.Noise(NoiseKind.Fbm, cells: 24, octaves: 2, seed: 2, cellsDown: 1);
        var strands = g.Blend(BlendMode.Lerp, fine, locks, g.Constant(0.4));
        var left = g.Gradient(GradientKind.Vertical, centreX: 0.5, centreY: 0, scaleX: 1, scaleY: 0.5);
        var dense = g.Blend(BlendMode.Subtract, g.Blend(BlendMode.Add, strands, g.Levels(left, 0, 0.8, -0.22, 0.24)), g.Levels(left, 0.92, 1, 0, 0.4));
        var colour = g.Map(fine, [new ColourStop(0.3, 0.45, 0.41, 0.36), new ColourStop(0.48, 0.78, 0.76, 0.72), new ColourStop(0.68, 1, 1, 1)]);
        colour = g.Blend(BlendMode.Multiply, colour, g.Levels(locks, 0.32, 0.66, 0.58, 1));
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(strands, 0.004), strands, g.Levels(fine, 0.3, 0.7, 0.6, 0.42), g.Levels(strands, 0.25, 0.6, 0.6, 1), g.Constant(0), g.Levels(dense, 0.44, 0.56)));
    }

    // Strands 2 mm wide and some 6 cm long in half a metre, close to the skin. Light shows them, more than their colour does.
    private static TextureGraph SleekFur()
    {
        var g = new TextureGraphBuilder();
        var tufts = g.Noise(NoiseKind.Fbm, cells: 5, octaves: 4, seed: 0, cellsDown: 11);
        var strands = g.Warp(g.Noise(NoiseKind.Fbm, cells: 11, octaves: 3, seed: 1, cellsDown: 170), tufts, 0.025);
        var height = g.Blend(BlendMode.Lerp, g.Levels(strands, 0.28, 0.72), g.Levels(tufts, 0.25, 0.75), g.Constant(0.28));
        var colour = g.Map(height, [new ColourStop(0.12, 0.36, 0.35, 0.34), new ColourStop(0.5, 0.7, 0.7, 0.7), new ColourStop(0.88, 1, 1, 1)]);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.0035), height, g.Levels(height, 0, 1, 0.78, 0.52), g.HeightToAO(height, 0.01, 0.0035), g.Constant(0)));
    }

    // A twill, two threads over and two under, 200 threads to half a metre. A thread is a wave whose low is the gap beside it; what bends the waves makes some
    // threads thick and others thin. Fulling lays fuzz over it. From a few metres off only the patches show, so none of them may stand out: it repeats.
    private static TextureGraph Wool()
    {
        const int Threads = 200;
        var g = new TextureGraphBuilder();
        var uneven = g.Noise(NoiseKind.Fbm, cells: 22, octaves: 3, seed: 0);
        var over = g.Levels(g.Waves(null, across: Threads / 4, down: Threads / 4), 0.35, 0.65);
        var threads = g.Blend(BlendMode.Lerp, g.Waves(uneven, count: 3, across: Threads), g.Waves(uneven, count: 3, down: Threads), over);

        // Spun of locks that took the dye unlike one another: each thread has its own tone, which changes along it.
        var tones = g.Blend(BlendMode.Lerp, g.Noise(NoiseKind.Fbm, cells: Threads, octaves: 1, seed: 4, cellsDown: 12), g.Noise(NoiseKind.Fbm, cells: 12, octaves: 1, seed: 5, cellsDown: Threads), over);
        var fuzz = g.Noise(NoiseKind.Fbm, cells: 150, octaves: 2, seed: 1);
        var patches = g.Blend(BlendMode.Lerp, g.Noise(NoiseKind.Fbm, cells: 6, octaves: 4, seed: 2), g.Noise(NoiseKind.Fbm, cells: 17, octaves: 4, seed: 3), g.Constant(0.5));
        var height = g.Blend(BlendMode.Lerp, g.Blend(BlendMode.Lerp, threads, fuzz, g.Constant(0.5)), patches, g.Constant(0.2));
        var colour = g.Map(height, [new ColourStop(0.15, 0.3, 0.29, 0.28), new ColourStop(0.5, 0.74, 0.73, 0.72), new ColourStop(0.85, 1, 1, 1)]);
        colour = g.Blend(BlendMode.Multiply, colour, g.Levels(tones, 0.25, 0.75, 0.6, 1));
        colour = g.Blend(BlendMode.Multiply, colour, g.Levels(patches, 0.34, 0.66, 0.7, 1));
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.0016), height, g.Levels(patches, 0.36, 0.64, 0.98, 0.84), g.HeightToAO(height, 0.004, 0.0016), g.Constant(0)));
    }

    // Grain of 3 mm between fine lines, creases a few centimetres long, and where it is worn the grain is rubbed flat and pale.
    private static TextureGraph Leather()
    {
        var g = new TextureGraphBuilder();
        var bend = g.Noise(NoiseKind.Fbm, cells: 9, octaves: 4, seed: 0);
        var grain = g.Levels(g.Warp(g.Worley(WorleyKind.F1, cells: 160, seed: 1), bend, 0.004), 0.2, 0.75, 1, 0);
        var creases = g.Levels(g.Warp(g.Noise(NoiseKind.Ridged, cells: 11, octaves: 3, seed: 2), bend, 0.02), 0.78, 0.96);
        var worn = g.Levels(g.Noise(NoiseKind.Fbm, cells: 5, octaves: 5, seed: 3), 0.5, 0.72);
        var height = g.Blend(BlendMode.Lerp, g.Levels(grain, 0, 1, 0.45, 0.75), g.Constant(0.7), worn, opacity: 0.6);
        height = g.Blend(BlendMode.Lerp, height, g.Constant(0.1), creases, opacity: 0.7);
        var colour = g.Map(height, [new ColourStop(0.15, 0.32, 0.3, 0.28), new ColourStop(0.55, 0.62, 0.61, 0.6), new ColourStop(0.75, 0.78, 0.77, 0.76)]);
        colour = g.Blend(BlendMode.Lerp, colour, g.Constant(1), worn, opacity: 0.3);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.0012), height, g.Levels(worn, 0, 1, 0.68, 0.84), g.HeightToAO(height, 0.004, 0.0012), g.Constant(0)));
    }

    // Sixteen tubes to half a metre, round from seam to seam; the light does most of it, and only the seam itself is dark. A stitch every centimetre pulls the cloth into puckers that run out over the tube; the linen itself is
    // a plain weave.
    private static TextureGraph Quilted()
    {
        const int Tubes = 16;
        const int Threads = 250;
        var g = new TextureGraphBuilder();
        var bend = g.Noise(NoiseKind.Fbm, cells: 5, octaves: 3, seed: 0);
        var wave = g.Waves(bend, count: 1, across: Tubes);
        var tubes = g.Levels(wave, 0, 0.8);
        var seams = g.Levels(wave, 0, 0.16, 0.5, 1, LevelsCurve.Smooth);
        var puckers = g.Warp(g.Noise(NoiseKind.Fbm, cells: 24, octaves: 3, seed: 1, cellsDown: 44), bend, 0.02);
        var weave = g.Blend(BlendMode.Lerp, g.Waves(null, across: Threads), g.Waves(null, down: Threads), g.Constant(0.5));
        var worn = g.Noise(NoiseKind.Fbm, cells: 7, octaves: 5, seed: 2);
        var height = g.Blend(BlendMode.Lerp, g.Blend(BlendMode.Lerp, tubes, puckers, g.Levels(tubes, 0, 1, 0.34, 0.14)), weave, g.Constant(0.03));
        var colour = g.Map(height, [new ColourStop(0.1, 0.54, 0.53, 0.52), new ColourStop(0.45, 0.68, 0.67, 0.66), new ColourStop(0.85, 0.76, 0.75, 0.74)]);
        colour = g.Blend(BlendMode.Multiply, colour, seams);
        colour = g.Blend(BlendMode.Multiply, colour, g.Levels(worn, 0.32, 0.68, 0.74, 1));
        colour = g.Blend(BlendMode.Multiply, colour, g.Levels(weave, 0.2, 0.8, 0.86, 1));
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.026), height, g.Constant(0.94), g.HeightToAO(height, 0.02, 0.014), g.Constant(0)));
    }

    // Wiped and handled for years: some patches shine and some are dull under a skin of oxide, which is no bare metal any more. That is what shows from a few metres off. Pits of 1 to 2 mm lie in clusters, dark and no longer bare
    // metal; between them scratches a tenth of a millimetre deep run any way.
    private static TextureGraph Metal()
    {
        var g = new TextureGraphBuilder();
        var patches = g.Blend(BlendMode.Lerp, g.Noise(NoiseKind.Fbm, cells: 5, octaves: 5, seed: 0), g.Noise(NoiseKind.Fbm, cells: 14, octaves: 4, seed: 1), g.Constant(0.4));
        var dull = g.Levels(patches, 0.36, 0.66, 0, 1, LevelsCurve.Smooth);
        var scratches = g.Blend(
            BlendMode.Max, g.Levels(g.Noise(NoiseKind.Fbm, cells: 7, octaves: 2, seed: 2, cellsDown: 190), 0.66, 0.84), g.Levels(g.Noise(NoiseKind.Fbm, cells: 170, octaves: 2, seed: 3, cellsDown: 9), 0.7, 0.86));
        var clusters = g.Levels(g.Noise(NoiseKind.Fbm, cells: 6, octaves: 4, seed: 4), 0.46, 0.68);
        var pits = g.Blend(BlendMode.Multiply, g.Levels(g.Noise(NoiseKind.Fbm, cells: 95, octaves: 3, seed: 5), 0.6, 0.72), clusters);
        var height = g.Blend(BlendMode.Lerp, g.Blend(BlendMode.Lerp, g.Constant(0.8), g.Constant(0.55), scratches, opacity: 0.6), g.Constant(0.1), pits);
        var colour = g.Blend(BlendMode.Lerp, g.Map(dull, [new ColourStop(0, 1, 1, 1), new ColourStop(1, 0.8, 0.79, 0.77)]), g.Constant(0.22), pits, opacity: 0.85);
        var rough = g.Blend(BlendMode.Lerp, g.Levels(dull, 0, 1, 0.46, 0.7), g.Constant(0.72), scratches, opacity: 0.4);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.0008), height, g.Blend(BlendMode.Lerp, rough, g.Constant(0.85), pits), g.HeightToAO(height, 0.004, 0.0008),
            g.Blend(BlendMode.Multiply, g.Levels(dull, 0, 1, 0.8, 0.3), g.Levels(pits, 0, 1, 1, 0.3))));
    }

    // Lines from the wheel 2 to 5 mm apart, pores of 1 to 2 mm, and a pale skin that has come off in ragged patches of every size, more in
    // some places than in others. Together they vary the brightness within a few millimetres by a tenth or more, as on a real jug.
    private static TextureGraph Clay()
    {
        var g = new TextureGraphBuilder();
        var lines = g.Blend(BlendMode.Lerp, g.Noise(NoiseKind.Fbm, cells: 2, octaves: 2, seed: 0, cellsDown: 64), g.Noise(NoiseKind.Fbm, cells: 3, octaves: 2, seed: 1, cellsDown: 150), g.Constant(0.4));
        var grain = g.Noise(NoiseKind.Fbm, cells: 60, octaves: 3, seed: 2);
        var worn = g.Blend(BlendMode.Lerp, g.Noise(NoiseKind.Fbm, cells: 9, octaves: 6, seed: 3, cellsDown: 14), g.Noise(NoiseKind.Fbm, cells: 26, octaves: 5, seed: 6, cellsDown: 44), g.Constant(0.45));
        var skin = g.Levels(g.Blend(BlendMode.Lerp, worn, lines, g.Constant(0.2)), 0.48, 0.54);
        var pores = g.Splat(new SplatOptions { Shape = SplatShape.Disc, Count = 380, Size = 0.005, SizeJitter = 0.7, HeightJitter = 0.6, Stretch = 1.6, Seed = 4 });
        var bare = g.Blend(BlendMode.Lerp, lines, grain, g.Constant(0.5));
        var height = g.Blend(BlendMode.Lerp, g.Blend(BlendMode.Lerp, bare, g.Constant(0.75), g.Levels(skin, 0, 1, 0, 0.5)), g.Constant(0.1), g.Levels(pores, 0, 1, 0, 0.9));
        var colour = g.Map(bare, [new ColourStop(0.2, 0.46, 0.43, 0.4), new ColourStop(0.5, 0.62, 0.6, 0.58), new ColourStop(0.8, 0.78, 0.77, 0.76)]);
        colour = g.Blend(BlendMode.Lerp, colour, g.Map(bare, [new ColourStop(0.2, 0.72, 0.8, 0.86), new ColourStop(0.8, 0.94, 1, 1)]), skin, opacity: 0.8);
        colour = g.Blend(BlendMode.Lerp, colour, g.Constant(0.28), g.Levels(pores, 0.2, 0.9), opacity: 0.6);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.0014), height, g.Levels(skin, 0, 1, 0.62, 0.84), g.HeightToAO(height, 0.006, 0.0014), g.Constant(0)));
    }

    private static TextureGraph Moss()
    {
        var g = new TextureGraphBuilder();
        var fine = g.Noise(NoiseKind.Fbm, cells: 24, octaves: 4, seed: 0);
        var clumps = g.Splat(new SplatOptions { Shape = SplatShape.Disc, Count = 160, Size = 0.06, SizeJitter = 0.6, HeightJitter = 0.4, Seed = 1 });
        var height = g.Blend(BlendMode.Lerp, g.Levels(clumps, 0, 1, 0.2, 0.8), fine, g.Constant(0.4));
        var colour = g.Map(height,
        [
            ColourStop.FromSrgb(0.2, 30, 45, 14),
            ColourStop.FromSrgb(0.55, 62, 92, 26),
            ColourStop.FromSrgb(0.9, 110, 140, 48),
        ]);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.01), height, g.Constant(0.92), g.HeightToAO(height, 0.02, 0.01), g.Constant(0)));
    }

    private static TextureGraph Soil()
    {
        var g = new TextureGraphBuilder();
        var ground = g.Noise(NoiseKind.Fbm, cells: 4, octaves: 6, seed: 0);
        var pebbles = g.Splat(new SplatOptions { Shape = SplatShape.Disc, Count = 160, Size = 0.02, SizeJitter = 0.6, Stretch = 1.4, Seed = 1 });
        var stones = g.Levels(pebbles, 0, 0.3);
        var height = g.Blend(BlendMode.Max, g.Levels(ground, 0.2, 0.8, 0, 0.6), pebbles);
        var earth = g.Map(ground,
        [
            ColourStop.FromSrgb(0.2, 48, 34, 24),
            ColourStop.FromSrgb(0.8, 92, 70, 50),
        ]);
        var stone = g.Map(pebbles, [ColourStop.FromSrgb(0, 96, 90, 82), ColourStop.FromSrgb(1, 140, 132, 120)]);
        var colour = g.Blend(BlendMode.Lerp, earth, stone, stones);
        var roughness = g.Blend(BlendMode.Lerp, g.Constant(0.95), g.Constant(0.7), stones);
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.015), height, roughness, g.HeightToAO(height, 0.02, 0.015), g.Constant(0)));
    }

    private static TextureGraph Grass()
    {
        var g = new TextureGraphBuilder();
        var blades = g.Splat(new SplatOptions { Shape = SplatShape.Blade, Count = 1600, Size = 0.05, SizeJitter = 0.5, Stretch = 1, HeightJitter = 0.6, Seed = 0 });
        var tint = g.Noise(NoiseKind.Fbm, cells: 5, octaves: 3, seed: 1);
        var height = g.Blend(BlendMode.Max, g.Levels(tint, 0, 1, 0, 0.15), blades);
        var green = g.Map(tint,
        [
            ColourStop.FromSrgb(0.3, 46, 78, 24),
            ColourStop.FromSrgb(0.7, 92, 120, 40),
        ]);
        var soil = g.Map(tint, [ColourStop.FromSrgb(0, 34, 28, 18), ColourStop.FromSrgb(1, 48, 40, 26)]);
        var colour = g.Blend(BlendMode.Lerp, soil, green, g.Levels(blades, 0, 0.2));
        return g.Build(new MaterialChannels(
            colour, g.HeightToNormal(height, 0.01), height, g.Constant(0.8), g.HeightToAO(height, 0.02, 0.01), g.Constant(0)));
    }
}
