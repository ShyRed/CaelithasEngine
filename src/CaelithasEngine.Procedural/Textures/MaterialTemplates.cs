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
        MaterialTemplate.Fur => Fur(),
        _ => throw new ArgumentOutOfRangeException(nameof(template), template, "Pick a MaterialTemplate: Bark, Leaf, Rock, Moss, Soil, Grass, Twig, Needles, FieldStone or Fur."),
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
