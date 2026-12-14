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
        _ => throw new ArgumentOutOfRangeException(nameof(template), template, "Pick a MaterialTemplate: Bark, Leaf, Rock, Moss, Soil or Grass."),
    };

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
