using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;
using static CaelithasEngine.Procedural.Tests.Grass.GrassFieldTests;

namespace CaelithasEngine.Procedural.Tests.Grass;

/// <summary>The Grass Field of a Node: thinner under crowns, bare at trunks and rocks, seamless between Nodes, allocation-free.</summary>
public sealed class GrassFieldTests
{
    // The Scatter tests' small hilly body: level 12, 77 m Nodes.
    internal static readonly TerrainSurface Ground = new TerrainGenerator().Generate(
        new TerrainRecipe { Seed = Seed.From(5), Radius = 200_000, BaseHeight = 400, ContinentWavelength = 200_000, DetailWavelength = 3_000, DetailHeight = 200, DetailOctaves = 8 },
        new GenContext(new GenScratch(0)));

    // A body of 2 km: level 5, 98 m Nodes whose lattice bends a few percent across one, where frames differ most.
    private static readonly TerrainSurface Small = new TerrainGenerator().Generate(
        new TerrainRecipe { Seed = Seed.From(6), Radius = 2_000, BaseHeight = 300, ContinentWavelength = 2_000, ContinentHeight = 40, DetailWavelength = 300, DetailHeight = 30, DetailOctaves = 6 },
        new GenContext(new GenScratch(0)));

    // Patches of 3 × 3 Nodes: inside a face, across a face edge, around a cube corner, and on the small body with
    // crowns wider than one and a half tree spacings.
    public static TheoryData<string> Patches => ["interior", "edge", "corner", "small"];

    // Across Seeds: shade only ever lowers the density, and to under half within 0.6 of a tree's crown radius; open
    // ground keeps all of it; no grass and no flower stands within a footprint, as a bilinear read sees it; kind weights
    // sum to 1; litter lies thick deep under the trees' crowns, and none where no crown shades. A Recipe's scattered
    // kind takes the flowers outside drifts and changes nothing else.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Build_AnySeed_ThinsUnderCrownsAndBaresFootprints(int seed)
    {
        var scatter = Scatter(seed, out var grass);
        var open = new GrassFieldGenerator().Generate(Field(seed) with { Layers = [.. Field(seed).Layers.Select(l => l with { Opacity = 0 })] }, Context);
        var ground = new ScatterGround();
        ground.Build(Ground, Centre("interior"));
        var placed = new ScatterChunk(scatter);
        scatter.Place(ground, placed);
        var shaded = new GrassField();
        var unshaded = new GrassField();
        grass.Build(ground, placed, shaded);
        open.Build(ground, placed, unshaded);
        var buttercups = new GrassField();
        new GrassFieldGenerator().Generate(Field(seed) with { ScatteredKind = 1 }, Context).Build(ground, placed, buttercups);
        var recipe = grass.Recipe;
        var driftMiddle = (int)(255 * (recipe.ScatteredFlowers + (0.5f * (recipe.DriftFlowers - recipe.ScatteredFlowers)))) + 1;
        var turned = 0;

        var layers = grass.Recipe.Layers;
        var instances = Instances(placed);
        var points = TexelPoints(ground);
        double under = 0, underOpen = 0;
        var underCount = 0;
        var bareCount = 0;
        double litterUnder = 0;
        var litterFree = 0;
        for (var t = 0; t < points.Length; t++)
        {
            var a = shaded.Texels[t];
            var b = unshaded.Texels[t];
            var c = buttercups.Texels[t];
            Assert.True(c.DensityByte == a.DensityByte && c.FlowersByte == a.FlowersByte && c.Weights == a.Weights && c.LitterByte == a.LitterByte, $"The scattered kind changed texel {t} beyond its flower kind.");
            Assert.True(a.FlowersByte < driftMiddle || c.FlowerKind == a.FlowerKind, $"Texel {t} in a drift's middle (flowers {a.FlowersByte}) changed its kind.");
            turned += a.FlowersByte > 0 && a.FlowerKind != 1 && c.FlowerKind == 1 ? 1 : 0;
            Assert.True(a.DensityByte <= b.DensityByte, $"Shade raised texel {t}'s density from {b.DensityByte} to {a.DensityByte}.");
            Assert.Equal(255u, (a.Weights & 0xFF) + ((a.Weights >> 8) & 0xFF) + ((a.Weights >> 16) & 0xFF) + (a.Weights >> 24));

            var shadedHere = false;
            var deep = false;
            foreach (var (layer, position, scale) in instances)
            {
                var shape = layers[layer];
                var d = Horizontal(points[t], position);
                if (d < (shape.Footprint * scale) + shaded.TexelSize)
                {
                    Assert.True(a.DensityByte == 0 && a.FlowersByte == 0, $"Texel {t} is {d:0.00} m from a layer-{layer} instance of scale {scale}, inside its footprint, but has density {a.DensityByte} and flowers {a.FlowersByte}.");
                    bareCount++;
                }

                shadedHere |= shape.Opacity > 0 && d < (shape.Crown * scale) + grass.Recipe.CrownSoftness;
                deep |= layer == 0 && d < 0.6 * shape.Crown * scale;
            }


            if (!shadedHere)
            {
                Assert.Equal(b.DensityByte, a.DensityByte);
                Assert.True(a.LitterByte == 0, $"No crown shades texel {t}, but it has litter {a.LitterByte}.");
                litterFree++;
            }

            if (deep)
            {
                under += a.DensityByte;
                underOpen += b.DensityByte;
                litterUnder += a.Litter;
                underCount++;
            }
        }

        Assert.True(bareCount > 100, $"Only {bareCount} texels lie in footprints.");
        Assert.True(underCount > 1_000 && underOpen > 0, $"Only {underCount} texels lie deep under crowns.");
        Assert.True(under < 0.5 * underOpen, $"Under crowns the density is {under / underOpen:P0} of the open's; expected under 50 %.");
        Assert.True(litterUnder > 0.8 * underCount, $"Deep under crowns the litter averages {litterUnder / underCount:0.00}; expected over 0.8.");
        Assert.True(litterFree > 0, "Crowns shade every texel.");
        Assert.True(turned > 100, $"Only {turned} scattered flowers took the scattered kind.");
    }

    // #158: the bare ground around a trunk is ragged, not a disc. Around a trunk with no other instance near, texels at
    // about the same distance from it (one 10 cm ring) keep shares of their grass a third of the full cover apart or
    // more; a disc keeps them within about 0.15. Only the band between the footprint and its fade changes.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Build_AnySeed_RaggedBareRims(int seed)
    {
        var scatter = Scatter(seed, out var grass);
        var unbared = new GrassFieldGenerator().Generate(Field(seed) with { Layers = [.. Field(seed).Layers.Select(l => l with { Footprint = 0 })] }, Context);
        var ground = new ScatterGround();
        ground.Build(Ground, Centre("interior"));
        var placed = new ScatterChunk(scatter);
        scatter.Place(ground, placed);
        var bared = new GrassField();
        var open = new GrassField();
        grass.Build(ground, placed, bared);
        unbared.Build(ground, placed, open);

        var layers = grass.Recipe.Layers;
        var instances = Instances(placed);
        var points = TexelPoints(ground);
        var lone = 0;
        var ragged = 0;
        foreach (var (layer, position, scale) in instances)
        {
            var reach = (layers[layer].Footprint + layers[layer].Fade) * scale;
            if (layer != 0 || instances.Any(o => o.Position != position && Horizontal(position, o.Position) < reach + ((layers[o.Layer].Footprint + layers[o.Layer].Fade) * o.Scale) + 1))
            {
                continue;
            }

            // The share each texel keeps, binned by its distance in 10 cm rings, about eight texels each in the band.
            var rings = new Dictionary<int, (double Low, double High, int Count)>();
            for (var t = 0; t < points.Length; t++)
            {
                var d = Horizontal(points[t], position);
                if (d > reach + 1 || open.Texels[t].DensityByte < 64)
                {
                    continue;
                }

                var share = bared.Texels[t].DensityByte / (double)open.Texels[t].DensityByte;
                var ring = (int)(d / 0.1);
                var (low, high, count) = rings.GetValueOrDefault(ring, (1.0, 0.0, 0));
                rings[ring] = (Math.Min(low, share), Math.Max(high, share), count + 1);
            }

            if (rings.Values.Count(r => r.Count >= 6) < 4)
            {
                continue;
            }

            lone++;
            ragged += rings.Values.Any(r => r.Count >= 6 && r.High - r.Low >= 1 / 3.0) ? 1 : 0;
        }

        Assert.True(lone >= 3, $"Only {lone} lone trunks lie in the Node.");
        Assert.True(ragged >= 0.8 * lone, $"{ragged} of {lone} lone trunks have a ragged rim; expected at least 80 %.");
    }

    // Nothing grows on a strip, such as a wall's, its rim is a ragged ramp, the grass beside it stands taller, and past it
    // the field is the one without it.
    [Fact]
    public void Build_AroundAStrip_BaresItAndLetsItsVergeGrow()
    {
        var scatter = Scatter(6, out var grass);
        var ground = new ScatterGround();
        ground.Build(Ground, Centre("interior"));
        var placed = new ScatterChunk(scatter);
        scatter.Place(ground, placed);
        var points = TexelPoints(ground);
        var strip = new GrassStrip(points[(100 * GrassField.Side) + 100], points[(120 * GrassField.Side) + 130], HalfWidth: 1, Fade: 1.5f) { Verge = 1.5f, VergeHeight = 2 };
        var (without, with) = (new GrassField(), new GrassField());
        grass.Build(ground, placed, without);
        grass.Around([strip]).Build(ground, placed, with);
        int inside = 0, rim = 0, taller = 0;
        for (var t = 0; t < points.Length; t++)
        {
            var (length, along) = (Horizontal(strip.From, strip.To), Along(strip, points[t]));
            var d = Horizontal(strip.From + ((strip.To - strip.From) * Math.Clamp(along / length, 0, 1)), points[t]);
            var (density, before) = (with[t % GrassField.Side, t / GrassField.Side].DensityByte, without[t % GrassField.Side, t / GrassField.Side].DensityByte);
            inside += d < 0.98 ? 1 : 0;
            Assert.True(d >= 0.98 || density == 0, $"{density} grows {d} m from the middle of a strip 1 m wide to each side.");
            var (height, tall) = (without[t % GrassField.Side, t / GrassField.Side].HeightByte, with[t % GrassField.Side, t / GrassField.Side].HeightByte);
            Assert.True(d <= 2.52 || (density == before && tall == height), $"The strip changed the grass {d} m away.");
            Assert.InRange(tall, height - 1, (2 * height) + 1);
            taller += d is > 1.1 and < 1.6 && tall > 1.4 * height ? 1 : 0;
            rim += d is > 1.1 and < 2.2 && density > 0 && density < before ? 1 : 0;
        }

        Assert.True(inside > 50 && rim > 50 && taller > 50, $"{inside} texels lie on the strip, {rim} on its rim, and {taller} hold taller grass.");

        static double Along(in GrassStrip strip, double3 p)
        {
            var way = strip.To - strip.From;
            return double3.Dot(p - strip.From, way) / Length(way);
        }
    }

    // Two Nodes' fields hold the same texels where they meet, except within 40 m of a cube corner, past which no Node
    // sees all its neighbours' trees; footprints and a strip, and their ragged rims, cross the edges.
    [Theory]
    [MemberData(nameof(Patches))]
    public void Build_NeighbouringNodes_AgreeOnSharedEdges(string patch)
    {
        var body = patch == "small" ? Small : Ground;
        var scatter = Scatter(4, out var grass, body, crown: patch == "small" ? 7 : 3.5f);
        var ground = new ScatterGround();
        var placed = new ScatterChunk(scatter);
        var field = new GrassField();
        var edges = new Dictionary<(long, long, long), (NodeId Node, GrassFieldTexel Texel)>();
        var compared = 0;
        var bare = 0;
        var around = new ScatterGround();
        around.Build(body, Centre(patch));
        Assert.True(around.TryGetChunk(0, 0, out var middle));
        var edge = middle.Points[SurfaceChunk.IndexOf(SurfaceChunk.Quads, SurfaceChunk.Quads / 2)];
        var way = edge - middle.Points[SurfaceChunk.IndexOf(SurfaceChunk.Quads - 1, SurfaceChunk.Quads / 2)];
        way *= 5 / Length(way);
        grass = grass.Around([new GrassStrip(edge - way, edge + way, HalfWidth: 1, Fade: 1) { Verge = 2, VergeHeight = 2 }]);
        foreach (var node in Patch(patch))
        {
            ground.Build(body, node);
            scatter.Place(ground, placed);
            grass.Build(ground, placed, field);
            var points = TexelPoints(ground);
            for (var k = 0; k < GrassField.Side; k++)
            {
                var sides = new[] { (0, k), (GrassField.Side - 1, k), (k, 0), (k, GrassField.Side - 1) };
                foreach (var (i, j) in sides)
                {
                    var p = points[(j * GrassField.Side) + i];
                    if (Tests.Scatter.ScatterTests.NearCubeCorner(around, p, 40))
                    {
                        continue;
                    }

                    var key = ((long)Math.Round(p.X * 1_000), (long)Math.Round(p.Y * 1_000), (long)Math.Round(p.Z * 1_000));
                    var texel = field[i, j];
                    if (!edges.TryGetValue(key, out var other))
                    {
                        edges[key] = (node, texel);
                        continue;
                    }

                    if (other.Node == node)
                    {
                        continue;
                    }

                    compared++;
                    var o = other.Texel;
                    var where = $"at {p} between {other.Node} and {node}";
                    Assert.True(Math.Abs(texel.DensityByte - o.DensityByte) <= 2, $"Density {texel.DensityByte} against {o.DensityByte} {where}.");
                    Assert.True(Math.Abs(texel.HeightByte - o.HeightByte) <= 2, $"Height {texel.HeightByte} against {o.HeightByte} {where}.");
                    Assert.True(Math.Abs(texel.FlowersByte - o.FlowersByte) <= 2, $"Flowers {texel.FlowersByte} against {o.FlowersByte} {where}.");
                    Assert.True(Math.Abs(texel.LitterByte - o.LitterByte) <= 2, $"Litter {texel.LitterByte} against {o.LitterByte} {where}.");
                    bare += texel.DensityByte == 0 && o.DensityByte == 0 ? 1 : 0;
                    // The largest weight takes the bytes' rounding, up to 2, and two near-equal kinds may trade it.
                    for (var kind = 0; kind < GrassFieldTexel.Kinds; kind++)
                    {
                        Assert.True(Math.Abs(texel.Weight(kind) - o.Weight(kind)) <= 4.5f / 255, $"Kind {kind}'s weight {texel.Weight(kind)} against {o.Weight(kind)} {where}.");
                    }
                }
            }
        }

        Assert.True(compared > 300, $"Only {compared} edge texels were shared.");
        Assert.True(bare > 0, "No footprint, and so no ragged rim, crosses a shared edge.");
    }

    private static readonly GenContext Context = new(new GenScratch(0));

    // Trees with gaps between them, bushes and rocks; the field's layers shade and bare them.
    internal static SurfaceScatter Scatter(int seed, out SurfaceGrass grass, TerrainSurface? body = null, float crown = 3.5f)
    {
        var forest = new ScatterRecipe(Seed.From((ulong)seed), (body ?? Ground).Radius,
        [
            new ScatterLayer("trees", 4) { Density = 0.25, MaxSlope = 35, MinAltitude = 0, MinScale = 0.8f, MaxScale = 1.2f },
            new ScatterLayer("bushes", 1.5) { Density = 0.1, Clearance = 1, MaxSlope = 40 },
            new ScatterLayer("rocks", 3) { Density = 0.075, Clearance = 1.5, MinScale = 0.5f, MaxScale = 2 },
        ]);
        var scatter = new ScatterGenerator().Generate(forest, Context);
        grass = new GrassFieldGenerator().Generate(Field(seed, crown), Context);
        return scatter.WithMargin(grass.MarginFor(scatter));
    }

    private static GrassFieldRecipe Field(int seed, float crown = 3.5f) => new()
    {
        Seed = Seed.From((ulong)seed + 100),
        Layers = [new(Footprint: 0.5f, Fade: 1, Crown: crown, Opacity: 0.9f), new(0.3f, 0.5f, 1, 0.6f), new(0.6f, 0.6f, 0, 0)],
    };

    // Every CPU instance the Node knows of: its own and those around it, by layer, at their ground points.
    private static List<(int Layer, double3 Position, float Scale)> Instances(ScatterChunk placed)
    {
        var all = new List<(int, double3, float)>();
        for (var layer = 0; layer < placed.Scatter.CpuLayers; layer++)
        {
            foreach (var instance in placed.Layer(layer).ToArray().Concat(placed.Around(layer).ToArray()))
            {
                all.Add((layer, placed.Origin + new double3(instance.Position.X, instance.Position.Y, instance.Position.Z), instance.Scale));
            }
        }

        return all;
    }

    // Each texel's ground point: lattice point (i, j) / 4 of the centre chunk, on its triangles.
    private static double3[] TexelPoints(ScatterGround ground)
    {
        Assert.True(ground.TryGetChunk(0, 0, out var chunk));
        var points = new double3[GrassField.Side * GrassField.Side];
        for (var j = 0; j < GrassField.Side; j++)
        {
            for (var i = 0; i < GrassField.Side; i++)
            {
                var qi = Math.Min(i / GrassField.TexelsPerQuad, SurfaceChunk.Quads - 1);
                var qj = Math.Min(j / GrassField.TexelsPerQuad, SurfaceChunk.Quads - 1);
                var tx = (i - (qi * GrassField.TexelsPerQuad)) / (double)GrassField.TexelsPerQuad;
                var ty = (j - (qj * GrassField.TexelsPerQuad)) / (double)GrassField.TexelsPerQuad;
                var p00 = chunk.Points[SurfaceChunk.IndexOf(qi, qj)];
                var p10 = chunk.Points[SurfaceChunk.IndexOf(qi + 1, qj)];
                var p01 = chunk.Points[SurfaceChunk.IndexOf(qi, qj + 1)];
                var p11 = chunk.Points[SurfaceChunk.IndexOf(qi + 1, qj + 1)];
                points[(j * GrassField.Side) + i] = tx >= ty
                    ? p00 + ((p10 - p00) * tx) + ((p11 - p10) * ty)
                    : p00 + ((p11 - p01) * tx) + ((p01 - p00) * ty);
            }
        }

        return points;
    }

    // The distance between two ground points seen from above: square to the first's up.
    private static double Horizontal(double3 a, double3 b)
    {
        var up = a / Length(a);
        var d = b - a;
        var along = (d.X * up.X) + (d.Y * up.Y) + (d.Z * up.Z);
        return Length(d - (up * along));
    }

    private static double Length(double3 v) => Math.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));

    internal static NodeId Centre(string patch)
    {
        var last = (1 << 12) - 1;
        return patch switch
        {
            "interior" => new NodeId(2, 12, 3_000, 1_000),
            "edge" => new NodeId(1, 12, last, 1_500),
            "small" => new NodeId(2, 5, 16, 16),
            _ => new NodeId(4, 12, 0, last),
        };
    }

    private static List<NodeId> Patch(string patch)
    {
        var nodes = new List<NodeId>();
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (ScatterGround.TryGetNeighbour(Centre(patch), dx, dy, out var node))
                {
                    nodes.Add(node);
                }
            }
        }

        return nodes;
    }
}

/// <summary>A Grass Field is built without allocating, measured alone so other tests' allocations do not count.</summary>
[Collection(SerialTests.Name)]
public sealed class GrassFieldAllocationTests
{
    // Built for every Node a camera passes, on a Generation thread.
    [Fact]
    public void Build_PlacedNode_AllocatesNothing()
    {
        var scatter = GrassFieldTests.Scatter(5, out var grass);
        var ground = new ScatterGround();
        ground.Build(Ground, Centre("corner"));
        var placed = new ScatterChunk(scatter);
        var field = new GrassField();
        scatter.Place(ground, placed);

        Allocations.AssertNone(() => grass.Build(ground, placed, field), runs: 5);

        Assert.Equal(Centre("corner"), field.Node);
        Assert.Contains(field.Texels.ToArray(), texel => texel.DensityByte > 0);
    }
}
