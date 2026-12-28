using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Grass;

/// <summary>
/// One Surface's grass: builds the <see cref="GrassField"/> of a Node from its ground and its placed CPU Scatter, so
/// the renderer knows where grass grows, how dense and tall it is, which kinds grow there, and where flowers drift.
/// </summary>
/// <remarks>
/// <para>
/// A texel's density is the product of four shares. The <b>ground</b>: the terrain's rule weights, so grass grows where
/// the ground shows its Flat and Slope layers, never on steep rock, the shore, snow or the sea floor. The <b>light</b>
/// under the crowns: each crown stops its layer's opacity of the daylight inside its radius, fading over
/// <see cref="GrassFieldRecipe.CrownSoftness"/> at its rim, overlapping crowns multiplying, and density follows the
/// light from <see cref="GrassFieldRecipe.LightFloor"/> to <see cref="GrassFieldRecipe.LightFull"/>. The
/// <b>moisture</b>: wet and dry patches from noise, wetter in hollows and drier on rises; dry ground carries less cover.
/// And the <b>footprints</b>: bare at trunks and rocks, coming back over their fade. The kinds of grass are weighed by
/// how close the light and moisture are to each kind's optimum (Deussen et al. 1998's niches, without the simulation),
/// and the height is their weighted height varied by noise. Flowers grow in drifts, where a noise passes the rank
/// that leaves <see cref="GrassFieldRecipe.DriftCover"/> of the ground inside, and only in sun.
/// </para>
/// <para>
/// Everything is read from Gameplay Output: the Surface Chunk's heights, normals and points, and the CPU Scatter's
/// instances, the Node's own and those around it (<see cref="ScatterChunk.Around"/>), never from a View. A texel on a
/// Node's edge sits on a ground point the neighbouring Node shares and reads the same crowns, footprints and noise, so
/// two fields agree along their edge up to float rounding. Distances are seen from above each instance, square to its
/// own up, so they do not depend on the Node.
/// Immutable: <see cref="Build"/> may run on many threads at once, each with its own field, and allocates nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var grass = new GrassFieldGenerator().Generate(recipe, context);
/// var scatter = forest.WithMargin(grass.MarginFor(forest));
/// var placed = new ScatterChunk(scatter);
/// var field = new GrassField();
/// ground.Build(surface, node);
/// scatter.Place(ground, placed);
/// grass.Build(ground, placed, field);
/// </code>
/// </example>
[VisualOutput]
public sealed class SurfaceGrass
{
    /// <summary>Surface Chunk quads between two noise points.</summary>
    internal const int NoiseStep = 2;

    /// <summary>Noise points along a side.</summary>
    internal const int NoiseSide = (SurfaceChunk.Quads / NoiseStep) + 1;

    private const int Side = GrassField.Side;
    private const int Coarse = SurfaceChunk.Samples;
    private const int RankSamples = 2048;
    private const int LightSteps = 256;

    // Room for float rounding, the texel pad and the location's slack past every crown and footprint, in metres.
    private const double MarginSlack = 2;

    private readonly Fbm _moisture;
    private readonly Fbm _height;
    private readonly Fbm _drift;
    private readonly Fbm _flower;
    private readonly double[] _moistureRanks;
    private readonly double[] _heightRanks;
    private readonly double[] _driftRanks;
    private readonly double[] _flowerRanks;
    private readonly float[] _lightCurve = new float[LightSteps + 1];
    private readonly GrassKind[] _kinds;
    private readonly GrassFieldLayer[] _layers;
    private readonly float[] _flowerLimits;
    private GrassStrip[] _strips = [];

    internal SurfaceGrass(in GrassFieldRecipe recipe)
    {
        Recipe = recipe;
        var seed = recipe.Seed;
        _moisture = new Fbm(seed.Derive("moisture"), 3, 1.0 / recipe.MoistureScale, 1);
        _height = new Fbm(seed.Derive("height"), 2, 1.0 / recipe.HeightScale, 1);
        _drift = new Fbm(seed.Derive("drift"), 3, 1.0 / recipe.DriftScale, 1);
        _flower = new Fbm(seed.Derive("flower"), 2, 1.0 / (1.5 * recipe.DriftScale), 1);
        _moistureRanks = Ranks(_moisture, recipe.MoistureScale);
        _heightRanks = Ranks(_height, recipe.HeightScale);
        _driftRanks = Ranks(_drift, recipe.DriftScale);
        _flowerRanks = Ranks(_flower, 1.5 * recipe.DriftScale);
        for (var k = 0; k <= LightSteps; k++)
        {
            var light = (float)k / LightSteps;
            var t = Math.Clamp((light - recipe.LightFloor) / (recipe.LightFull - recipe.LightFloor), 0, 1);
            _lightCurve[k] = MathF.Pow(t, recipe.LightExponent);
        }

        _kinds = [.. recipe.Kinds];
        _layers = recipe.Layers.IsDefault ? [] : [.. recipe.Layers];
        var flowers = recipe.FlowerKinds.IsDefault ? [] : recipe.FlowerKinds;
        _flowerLimits = new float[flowers.Length];
        var total = 0f;
        foreach (var weight in flowers)
        {
            total += weight;
        }

        var sum = 0f;
        for (var k = 0; k < flowers.Length; k++)
        {
            sum += flowers[k];
            _flowerLimits[k] = k == flowers.Length - 1 ? 2 : sum / total;
        }
    }

    /// <summary>The Recipe it was made from.</summary>
    public GrassFieldRecipe Recipe { get; }

    /// <summary>The same grass around things that are long, such as walls: its fields differ only beside them.</summary>
    /// <param name="strips">The strips, in place of any given before.</param>
    /// <returns>The new grass; this one is left as it is.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A strip is longer than 16 m, or its sizes lie outside their ranges.</exception>
    public SurfaceGrass Around(ReadOnlySpan<GrassStrip> strips)
    {
        foreach (ref readonly var strip in strips)
        {
            var along = strip.To - strip.From;
            if (!(strip.HalfWidth is > 0 and <= 16 && strip.Fade is >= 0 and <= 16 && strip.Verge is >= 0 and <= 16 && strip.VergeHeight is >= 1 and <= 4 && float.IsFinite(strip.Start) && Dot(along, along) <= 256))
            {
                throw new ArgumentOutOfRangeException(nameof(strips), strip, "A strip is at most 16 m long, its half width above 0 to 16 m, its fade and verge 0 to 16 m its verge 1 to 4 times as tall, and its start finite.");
            }
        }

        var grass = (SurfaceGrass)MemberwiseClone();
        grass._strips = strips.ToArray();
        return grass;
    }

    /// <summary>
    /// The margin a Scatter needs before its placements can build a field: past the Node's edges, every crown and
    /// footprint that reaches into it, at its layer's largest scale.
    /// </summary>
    /// <param name="scatter">The Scatter whose CPU layers the Recipe's <see cref="GrassFieldRecipe.Layers"/> describe.</param>
    /// <returns>Metres for <see cref="SurfaceScatter.WithMargin"/>; 0 when no layer shades or bares the ground.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scatter"/> is null.</exception>
    public double MarginFor(SurfaceScatter scatter)
    {
        ArgumentNullException.ThrowIfNull(scatter);
        var margin = 0.0;
        var layers = scatter.Recipe.Layers;
        var count = Math.Min(_layers.Length, scatter.CpuLayers);
        for (var l = 0; l < count; l++)
        {
            var layer = _layers[l];
            var scale = layers[l].MaxScale;
            if (layer.Crown > 0 && layer.Opacity > 0)
            {
                margin = Math.Max(margin, (layer.Crown * scale) + (0.5 * Recipe.CrownSoftness));
            }

            if (layer.Footprint > 0)
            {
                margin = Math.Max(margin, (layer.Footprint + layer.Fade) * scale);
            }
        }

        return margin > 0 ? margin + MarginSlack : 0;
    }

    /// <summary>Builds <paramref name="ground"/>'s centre Node's field into <paramref name="output"/>.</summary>
    /// <param name="ground">The ground around a Node, as <paramref name="placed"/> was placed on.</param>
    /// <param name="placed">The Node's CPU Scatter, placed with at least <see cref="MarginFor"/>'s margin.</param>
    /// <param name="output">The field to write; every texel is written.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The ground was not built, <paramref name="placed"/> holds another Node, or
    /// its Scatter's margin is below <see cref="MarginFor"/>.</exception>
    [HotPath]
    public void Build(ScatterGround ground, ScatterChunk placed, GrassField output)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(output);
        if (ground.Surface is null || placed.Node != ground.Node)
        {
            throw new ArgumentException("Expected the Scatter placed on the ground's centre Node.", nameof(placed));
        }

        var scatter = placed.Scatter;
        var needed = MarginFor(scatter);
        if (scatter.Margin < needed)
        {
            throw new ArgumentException($"The Scatter's margin is {scatter.Margin} m; the field needs {needed} m: place with SurfaceScatter.WithMargin.", nameof(placed));
        }

        var centre = ground.Chunk(4)!;
        output.Node = ground.Node;
        var up = placed.Up;
        var east = placed.East;
        var north = new double3((up.Y * east.Z) - (up.Z * east.Y), (up.Z * east.X) - (up.X * east.Z), (up.X * east.Y) - (up.Y * east.X));
        Chart(centre, placed.Origin, east, north, up, output);
        Across(ground, centre, output);
        Terrain(ground, centre, output);

        // How far past a footprint the field stays bare, so a bilinear read anywhere inside it is 0: the longest texel
        // diagonal anywhere on the Surface (the lattice's largest stretch, across a cell skewed to 60 degrees at a cube
        // corner), the same on every Node so neighbours agree at the rim. About 0.57 m on Earth.
        var pad = (float)(Math.Sqrt(3) * CubeSphere.FaceStretch * scatter.Radius / (1L << scatter.Level) / (Side - 1));
        NoisePoints(centre, output);

        output.Light.AsSpan().Fill(1);
        output.Bare.AsSpan().Fill(1);
        var frame = new Frame(placed.Origin, east, north, up);
        var count = Math.Min(_layers.Length, scatter.CpuLayers);
        for (var l = 0; l < count; l++)
        {
            Splat(placed.Layer(l), _layers[l], frame, pad, output);
            Splat(placed.Around(l), _layers[l], frame, pad, output);
        }

        output.Tall.AsSpan().Fill(1);
        foreach (ref readonly var strip in _strips.AsSpan())
        {
            Beside(strip, frame, pad, output);
        }

        Combine(output);
    }

    /// <summary>
    /// Writes each texel's ground point in the Node's frame (east, north, up from its origin) and the field's texel
    /// size, from the chunk's points on its triangles.
    /// </summary>
    private static void Chart(SurfaceChunk centre, double3 origin, double3 east, double3 north, double3 up, GrassField output)
    {
        var points = centre.Points;
        Span<float> sx = output.Ground;
        Span<float> sy = output.Hollow;
        Span<float> sz = stackalloc float[Coarse * Coarse];
        for (var j = 0; j < Coarse; j++)
        {
            for (var i = 0; i < Coarse; i++)
            {
                var p = points[SurfaceChunk.IndexOf(i, j)] - origin;
                sx[(j * Coarse) + i] = (float)Dot(p, east);
                sy[(j * Coarse) + i] = (float)Dot(p, north);
                sz[(j * Coarse) + i] = (float)Dot(p, up);
            }
        }

        // Quad sides, a quarter of each for a texel.
        var side = 0f;
        for (var j = 0; j < Coarse - 1; j++)
        {
            for (var i = 0; i < Coarse - 1; i++)
            {
                var a = (j * Coarse) + i;
                side = MathF.Max(side, Length(sx[a + 1] - sx[a], sy[a + 1] - sy[a]));
                side = MathF.Max(side, Length(sx[a + Coarse] - sx[a], sy[a + Coarse] - sy[a]));
            }
        }

        output.TexelSize = side / GrassField.TexelsPerQuad;

        var x = output.X;
        var y = output.Y;
        var z = output.Z;
        const float Quarter = 1f / GrassField.TexelsPerQuad;
        for (var j = 0; j < Side; j++)
        {
            var qj = Math.Min(j / GrassField.TexelsPerQuad, SurfaceChunk.Quads - 1);
            var ty = (j - (qj * GrassField.TexelsPerQuad)) * Quarter;
            for (var i = 0; i < Side; i++)
            {
                var qi = Math.Min(i / GrassField.TexelsPerQuad, SurfaceChunk.Quads - 1);
                var tx = (i - (qi * GrassField.TexelsPerQuad)) * Quarter;
                var a = (qj * Coarse) + qi;
                x[(j * Side) + i] = Triangle(sx, a, tx, ty);
                y[(j * Side) + i] = Triangle(sy, a, tx, ty);
                z[(j * Side) + i] = Triangle(sz, a, tx, ty);
            }
        }
    }

    /// <summary>A value on the triangle the renderer draws, with the diagonal from (i, j) to (i + 1, j + 1).</summary>
    private static float Triangle(ReadOnlySpan<float> values, int a, float tx, float ty)
    {
        var v00 = values[a];
        var v11 = values[a + Coarse + 1];
        return tx >= ty
            ? v00 + ((values[a + 1] - v00) * tx) + ((v11 - values[a + 1]) * ty)
            : v00 + ((v11 - values[a + Coarse]) * tx) + ((values[a + Coarse] - v00) * ty);
    }

    /// <summary>
    /// The ground one sample past each edge of the centre chunk, from the neighbouring chunk that holds it: the sample
    /// one step inside that chunk from the shared edge. A face edge turns the neighbour's lattice, so its edge is found
    /// by its end points, whose bits two chunks share. Sides: −s, +s, −t, +t.
    /// </summary>
    private static void Across(ScatterGround ground, SurfaceChunk centre, GrassField output)
    {
        const int Last = SurfaceChunk.Quads;
        var points = centre.Points;
        for (var side = 0; side < 4; side++)
        {
            var dx = side switch { 0 => -1, 1 => 1, _ => 0 };
            var dy = side switch { 2 => -1, 3 => 1, _ => 0 };
            var start = points[Edge(side, 0)];
            var end = points[Edge(side, Last)];
            var heights = output.AcrossHeight.AsSpan(side * Coarse, Coarse);
            var across = output.AcrossPoint.AsSpan(side * Coarse, Coarse);
            var found = false;
            if (ground.TryGetChunk(dx, dy, out var neighbour))
            {
                var theirs = neighbour.Points;
                for (var edge = 0; edge < 4 && !found; edge++)
                {
                    var a = theirs[Edge(edge, 0)];
                    var b = theirs[Edge(edge, Last)];
                    var forward = Same(a, start) && Same(b, end);
                    if (!forward && !(Same(a, end) && Same(b, start)))
                    {
                        continue;
                    }

                    found = true;
                    for (var k = 0; k <= Last; k++)
                    {
                        var at = Inward(edge, forward ? k : Last - k);
                        heights[k] = neighbour.Heights[at];
                        across[k] = theirs[at];
                    }
                }
            }

            // Past a cube corner's missing Node, or if no edge matched: the chunk's own border.
            for (var k = 0; k <= Last && !found; k++)
            {
                var at = Outward(side, k);
                heights[k] = centre.Heights[at];
                across[k] = points[at];
            }
        }
    }

    /// <summary>Sample <c>k</c> along a side's edge: −s, +s, −t, +t.</summary>
    private static int Edge(int side, int k) => side switch
    {
        0 => SurfaceChunk.IndexOf(0, k),
        1 => SurfaceChunk.IndexOf(SurfaceChunk.Quads, k),
        2 => SurfaceChunk.IndexOf(k, 0),
        _ => SurfaceChunk.IndexOf(k, SurfaceChunk.Quads),
    };

    /// <summary>The sample one step inside the chunk from a side's edge sample <c>k</c>.</summary>
    private static int Inward(int side, int k) => side switch
    {
        0 => SurfaceChunk.IndexOf(1, k),
        1 => SurfaceChunk.IndexOf(SurfaceChunk.Quads - 1, k),
        2 => SurfaceChunk.IndexOf(k, 1),
        _ => SurfaceChunk.IndexOf(k, SurfaceChunk.Quads - 1),
    };

    /// <summary>The border sample one step outside a side's edge sample <c>k</c>.</summary>
    private static int Outward(int side, int k) => side switch
    {
        0 => SurfaceChunk.IndexOf(-1, k),
        1 => SurfaceChunk.IndexOf(SurfaceChunk.Quads + 1, k),
        2 => SurfaceChunk.IndexOf(k, -1),
        _ => SurfaceChunk.IndexOf(k, SurfaceChunk.Quads + 1),
    };

    /// <summary>Per chunk sample, the terrain's rule weight left to grass and the moisture of its hollow or rise.</summary>
    /// <remarks>The hollow is the height's Laplacian over the samples on either side, at their own distances, with the
    /// neighbouring chunks' samples past the edges: a sample on an edge reads the same five points from either side.
    /// A cube corner, where three Nodes meet and no two read the same points, has none.</remarks>
    private void Terrain(ScatterGround ground, SurfaceChunk centre, GrassField output)
    {
        const int Last = SurfaceChunk.Quads;
        var heights = centre.Heights;
        var normals = centre.Normals;
        var points = centre.Points;
        var acrossHeight = output.AcrossHeight;
        var acrossPoint = output.AcrossPoint;
        var gain = Recipe.HollowGain;
        var groundShare = output.Ground;
        var hollow = output.Hollow;
        for (var j = 0; j < Coarse; j++)
        {
            for (var i = 0; i < Coarse; i++)
            {
                var k = SurfaceChunk.IndexOf(i, j);
                var height = heights[k];
                var p = points[k];
                var n = SurfaceChunk.DecodeNormal(normals[k]);
                var slope = (float)(Dot(n, p) / Math.Sqrt(Dot(p, p)));

                // terrain.slang's rule weights: Steep from a slope cosine of 0.93 to 0.80, Shore below 4 to 40 m, snow
                // above 2,200 to 2,600 m on gentle ground, the sea floor below 0.
                var notSteep = Ramp(0.80f, 0.93f, slope);
                var pastShore = Ramp(4, 40, height);
                var snow = Ramp(2_200, 2_600, height) * Ramp(0.70f, 0.85f, slope);
                groundShare[(j * Coarse) + i] = height > 0 ? notSteep * pastShore * (1 - snow) : 0;

                var west = i > 0 ? SurfaceChunk.IndexOf(i - 1, j) : -1;
                var east = i < Last ? SurfaceChunk.IndexOf(i + 1, j) : -1;
                var south = j > 0 ? SurfaceChunk.IndexOf(i, j - 1) : -1;
                var north = j < Last ? SurfaceChunk.IndexOf(i, j + 1) : -1;
                var laplacian = Second(height, p,
                        west >= 0 ? heights[west] : acrossHeight[j], west >= 0 ? points[west] : acrossPoint[j],
                        east >= 0 ? heights[east] : acrossHeight[Coarse + j], east >= 0 ? points[east] : acrossPoint[Coarse + j])
                    + Second(height, p,
                        south >= 0 ? heights[south] : acrossHeight[(2 * Coarse) + i], south >= 0 ? points[south] : acrossPoint[(2 * Coarse) + i],
                        north >= 0 ? heights[north] : acrossHeight[(3 * Coarse) + i], north >= 0 ? points[north] : acrossPoint[(3 * Coarse) + i]);
                var cubeCorner = (i == 0 || i == Last) && (j == 0 || j == Last) && !ground.TryGetChunk(i == 0 ? -1 : 1, j == 0 ? -1 : 1, out _);
                hollow[(j * Coarse) + i] = cubeCorner ? 0 : (float)(gain * laplacian);
            }
        }
    }

    /// <summary>The moisture, height, drift and flower-kind noise at every second chunk sample, as ranks from 0 to 1.</summary>
    private void NoisePoints(SurfaceChunk centre, GrassField output)
    {
        var points = centre.Points;
        var noise = output.Noise;
        const int Plane = NoiseSide * NoiseSide;
        for (var b = 0; b < NoiseSide; b++)
        {
            for (var a = 0; a < NoiseSide; a++)
            {
                var p = points[SurfaceChunk.IndexOf(a * NoiseStep, b * NoiseStep)];
                var at = (b * NoiseSide) + a;
                noise[at] = Rank(_moistureRanks, _moisture.Sample(p));
                noise[Plane + at] = Rank(_heightRanks, _height.Sample(p));
                noise[(2 * Plane) + at] = Rank(_driftRanks, _drift.Sample(p));
                noise[(3 * Plane) + at] = Rank(_flowerRanks, _flower.Sample(p));
            }
        }
    }

    /// <summary>Shades the light under one layer's crowns and bares its footprints.</summary>
    /// <remarks>Distances are seen from above the instance: square to its own up, the direction of its ground point, so
    /// two Nodes measure the same distance whatever their frames.</remarks>
    private void Splat(ReadOnlySpan<ScatterInstance> instances, in GrassFieldLayer layer, in Frame frame, float pad, GrassField output)
    {
        var shades = layer.Crown > 0 && layer.Opacity > 0;
        if (!shades && !(layer.Footprint > 0))
        {
            return;
        }

        var soft = 0.5f * Recipe.CrownSoftness;
        var x = output.X;
        var y = output.Y;
        var z = output.Z;
        var light = output.Light;
        var bare = output.Bare;

        // The body's polar axis in the Node's axes: the rims' angles are taken from it, the same in every Node.
        var pole = new float3((float)frame.East.Z, (float)frame.North.Z, (float)frame.Up.Z);
        var first = new float3((float)frame.East.X, (float)frame.North.X, (float)frame.Up.X);
        foreach (ref readonly var instance in instances)
        {
            var p = instance.Position;
            var offset = new double3(p.X, p.Y, p.Z);
            var cx = (float)Dot(offset, frame.East);
            var cy = (float)Dot(offset, frame.North);
            var cz = (float)Dot(offset, frame.Up);
            var ground = frame.Origin + offset;
            var vertical = ground * (1 / Math.Sqrt(Dot(ground, ground)));
            var ux = (float)Dot(vertical, frame.East);
            var uy = (float)Dot(vertical, frame.North);
            var uz = (float)Dot(vertical, frame.Up);
            var scale = instance.Scale;
            var crown = layer.Crown * scale;
            var footprint = layer.Footprint > 0 ? (layer.Footprint * scale) + pad : 0;
            // At least the pad of fade, so a footprint's rim is a ramp, never a step.
            var fade = MathF.Max(layer.Fade * scale, pad);
            var reach = MathF.Max(shades ? crown + soft : 0, footprint > 0 ? footprint + fade : 0);
            if (!Locate(output, cx, cy, reach, out var i0, out var i1, out var j0, out var j1))
            {
                continue;
            }

            // #158: the rim is ragged. Around the instance the fade ends between 0.3 and 1 of the way across its band, by
            // two low harmonics of the angle on a phase from the instance's own bits, which every Node sees alike. The pad
            // bounds the band, not the warped ramp: where the fade is the pad alone, as the sample's trees' is, a ramp
            // kept to the pad would be a disc again; neighbouring Nodes still agree on it (the shared-edge test). The
            // ground inside the footprint stays bare and past the band stays whole.
            var (rx, ry, rz) = Reference(ux, uy, uz, pole, first);
            var sx = (uy * rz) - (uz * ry);
            var sy = (uz * rx) - (ux * rz);
            var sz = (ux * ry) - (uy * rx);
            var phase = Mix(instance.Packed);
            var phase2 = (phase & 0xFFFF) * (MathF.Tau / 65536);
            var phase3 = (phase >> 16) * (MathF.Tau / 65536);
            var (sin2, cos2) = MathF.SinCos(phase2);
            var (sin3, cos3) = MathF.SinCos(phase3);

            var reachSquared = reach * reach;
            for (var j = j0; j <= j1; j++)
            {
                for (var i = i0; i <= i1; i++)
                {
                    var t = (j * Side) + i;
                    var dx = x[t] - cx;
                    var dy = y[t] - cy;
                    var dz = z[t] - cz;
                    var along = (dx * ux) + (dy * uy) + (dz * uz);
                    var squared = MathF.Max(0, (dx * dx) + (dy * dy) + (dz * dz) - (along * along));
                    if (squared >= reachSquared)
                    {
                        continue;
                    }

                    var d = MathF.Sqrt(squared);
                    if (shades)
                    {
                        light[t] *= 1 - (layer.Opacity * (1 - Ramp(crown - soft, crown + soft, d)));
                    }

                    if (footprint > 0 && d < footprint + fade)
                    {
                        var band = 1f;
                        if (d >= footprint && d > 0)
                        {
                            var hx = dx - (along * ux);
                            var hy = dy - (along * uy);
                            var hz = dz - (along * uz);
                            var c = ((hx * rx) + (hy * ry) + (hz * rz)) / d;
                            var s = ((hx * sx) + (hy * sy) + (hz * sz)) / d;
                            var c2 = (c * c) - (s * s);
                            var s2 = 2 * c * s;
                            var c3 = c * ((4 * c * c) - 3);
                            var s3 = s * (3 - (4 * s * s));
                            var wave = (0.6f * ((c2 * cos2) + (s2 * sin2))) + (0.4f * ((c3 * cos3) + (s3 * sin3)));
                            band = 0.65f + (0.35f * Math.Clamp(wave, -1, 1));
                        }

                        bare[t] = MathF.Min(bare[t], d < footprint ? 0 : Ramp(footprint, footprint + (fade * band), d));
                    }
                }
            }
        }
    }

    /// <summary>Bares the ground along a strip, with a ragged rim, and lets the grass beside it grow taller.</summary>
    /// <remarks>Distances are seen from above the strip's middle and the rim's waves run along the strip itself, so two
    /// Nodes agree on both.</remarks>
    private static void Beside(in GrassStrip strip, in Frame frame, float pad, GrassField output)
    {
        var middle = (strip.From + strip.To) * 0.5;
        var offset = middle - frame.Origin;
        var (cx, cy, cz) = ((float)Dot(offset, frame.East), (float)Dot(offset, frame.North), (float)Dot(offset, frame.Up));
        var vertical = middle * (1 / Math.Sqrt(Dot(middle, middle)));
        var (ux, uy, uz) = ((float)Dot(vertical, frame.East), (float)Dot(vertical, frame.North), (float)Dot(vertical, frame.Up));
        var line = strip.To - strip.From;
        line -= vertical * Dot(line, vertical);
        var length = Math.Sqrt(Dot(line, line));
        var way = length > 0 ? line * (1 / length) : default;
        var (wx, wy, wz) = ((float)Dot(way, frame.East), (float)Dot(way, frame.North), (float)Dot(way, frame.Up));
        var half = (float)(length * 0.5);
        // Without a footprint's pad, so grass stands close to what lies on the strip; the rim is still a ramp.
        var width = strip.HalfWidth;
        var fade = MathF.Max(strip.Fade, pad);

        // The strip's axis also comes out on the far side of the body.
        if (uz <= 0 || !Locate(output, cx, cy, half + width + MathF.Max(fade, strip.Verge), out var i0, out var i1, out var j0, out var j1))
        {
            return;
        }

        var bare = output.Bare;
        for (var j = j0; j <= j1; j++)
        {
            for (var i = i0; i <= i1; i++)
            {
                var t = (j * Side) + i;
                var (dx, dy, dz) = (output.X[t] - cx, output.Y[t] - cy, output.Z[t] - cz);
                var up = (dx * ux) + (dy * uy) + (dz * uz);
                var along = (dx * wx) + (dy * wy) + (dz * wz);
                var past = MathF.Max(0, MathF.Abs(along) - half);
                var beside = MathF.Sqrt(MathF.Max(0, (dx * dx) + (dy * dy) + (dz * dz) - (up * up) - (along * along)));
                var d = MathF.Sqrt((past * past) + (beside * beside));
                if (d < width + strip.Verge)
                {
                    output.Tall[t] = MathF.Max(output.Tall[t], 1 + ((strip.VergeHeight - 1) * (1 - Ramp(width, width + strip.Verge, d))));
                }

                if (d < width + fade)
                {
                    var at = strip.Start + half + along;
                    var wave = (0.6f * MathF.Sin(at * 2.3f)) + (0.4f * MathF.Sin(at * 6.1f));
                    bare[t] = MathF.Min(bare[t], d < width ? 0 : Ramp(width, width + (fade * (0.65f + (0.35f * wave))), d));
                }
            }
        }
    }

    /// <summary>
    /// The texels within <paramref name="reach"/> metres of a point in the tangent frame, with a pad: the point's texel
    /// coordinates from the texels' own ground points by two Newton steps, then the box the reach spans there.
    /// </summary>
    /// <returns>False when the box misses the field.</returns>
    private static bool Locate(GrassField field, float cx, float cy, float reach, out int i0, out int i1, out int j0, out int j1)
    {
        var x = field.X;
        var y = field.Y;
        var ti = (float)(Side / 2);
        var tj = (float)(Side / 2);
        float m00 = 0, m01 = 0, m10 = 0, m11 = 0;
        for (var step = 0; step < 3; step++)
        {
            var bi = Math.Clamp((int)MathF.Round(ti), 0, Side - 2);
            var bj = Math.Clamp((int)MathF.Round(tj), 0, Side - 2);
            var t = (bj * Side) + bi;
            var a = x[t + 1] - x[t];
            var b = y[t + 1] - y[t];
            var c = x[t + Side] - x[t];
            var d = y[t + Side] - y[t];
            var inverse = 1 / ((a * d) - (b * c));
            (m00, m01, m10, m11) = (d * inverse, -c * inverse, -b * inverse, a * inverse);
            var ex = cx - x[t];
            var ey = cy - y[t];
            ti = bi + (m00 * ex) + (m01 * ey);
            tj = bj + (m10 * ex) + (m11 * ey);
        }

        // The circle's box in texels under the local map, a tenth more and two texels for the map's curvature, which
        // on a small body changes the map by a few percent across a Node.
        var hi = (1.1f * reach * MathF.Sqrt((m00 * m00) + (m01 * m01))) + 2;
        var hj = (1.1f * reach * MathF.Sqrt((m10 * m10) + (m11 * m11))) + 2;
        i0 = (int)MathF.Max(0, MathF.Floor(ti - hi));
        i1 = (int)MathF.Min(Side - 1, MathF.Ceiling(ti + hi));
        j0 = (int)MathF.Max(0, MathF.Floor(tj - hj));
        j1 = (int)MathF.Min(Side - 1, MathF.Ceiling(tj + hj));
        return float.IsFinite(ti) && float.IsFinite(tj) && i0 <= i1 && j0 <= j1;
    }

    /// <summary>Writes every texel from the ground, light, footprints and noise.</summary>
    private void Combine(GrassField output)
    {
        var recipe = Recipe;
        var groundShare = output.Ground;
        var hollow = output.Hollow;
        var noise = output.Noise;
        var light = output.Light;
        var bare = output.Bare;
        var tall = output.Tall;
        var texels = output.Output;
        var litterShade = recipe.LitterShade;
        const int Plane = NoiseSide * NoiseSide;
        const float Quarter = 1f / GrassField.TexelsPerQuad;
        const int PerNoise = GrassField.TexelsPerQuad * NoiseStep;
        const float Eighth = 1f / PerNoise;
        var kinds = _kinds;
        Span<float> weights = stackalloc float[GrassFieldTexel.Kinds];
        var driftStart = 1 - recipe.DriftCover;
        var driftFull = 1 - (0.5f * recipe.DriftCover);
        var hasFlowers = _flowerLimits.Length > 0;
        for (var j = 0; j < Side; j++)
        {
            var qj = Math.Min(j / GrassField.TexelsPerQuad, SurfaceChunk.Quads - 1);
            var ty = (j - (qj * GrassField.TexelsPerQuad)) * Quarter;
            var nj = Math.Min(j / PerNoise, NoiseSide - 2);
            var ny = (j - (nj * PerNoise)) * Eighth;
            for (var i = 0; i < Side; i++)
            {
                var qi = Math.Min(i / GrassField.TexelsPerQuad, SurfaceChunk.Quads - 1);
                var tx = (i - (qi * GrassField.TexelsPerQuad)) * Quarter;
                var ni = Math.Min(i / PerNoise, NoiseSide - 2);
                var nx = (i - (ni * PerNoise)) * Eighth;
                var t = (j * Side) + i;

                var groundHere = Bilinear(groundShare, Coarse, (qj * Coarse) + qi, tx, ty);
                var n = (nj * NoiseSide) + ni;
                var moisture = Math.Clamp(Bilinear(noise, NoiseSide, n, nx, ny) + Bilinear(hollow, Coarse, (qj * Coarse) + qi, tx, ty), 0, 1);
                var heightNoise = Bilinear(noise, NoiseSide, Plane + n, nx, ny);
                var drift = Ramp(driftStart, driftFull, Bilinear(noise, NoiseSide, (2 * Plane) + n, nx, ny));
                var flowerNoise = Bilinear(noise, NoiseSide, (3 * Plane) + n, nx, ny);
                var sun = Math.Clamp(light[t], 0, 1);
                var bareHere = bare[t];

                var cover = recipe.DryCover + ((1 - recipe.DryCover) * MathF.Min(1, 2 * moisture));
                var step = sun * LightSteps;
                var k0 = Math.Min((int)step, LightSteps - 1);
                var curve = _lightCurve[k0] + ((_lightCurve[k0 + 1] - _lightCurve[k0]) * (step - k0));
                var density = groundHere * curve * cover * bareHere;

                // Each kind by how near the light and moisture are to its optimum, a quartic bump of its widths.
                var total = 0f;
                var tallness = 0f;
                for (var k = 0; k < kinds.Length; k++)
                {
                    var kind = kinds[k];
                    var w = (kind.Weight * Bump((sun - kind.Light) / kind.LightWidth) * Bump((moisture - kind.Moisture) / kind.MoistureWidth)) + 1e-6f;
                    weights[k] = w;
                    total += w;
                    tallness += w * kind.Height;
                }

                var height = tallness / total * (1 + (recipe.HeightVariation * ((2 * heightNoise) - 1))) * tall[t];
                var flowers = hasFlowers
                    ? (recipe.ScatteredFlowers + ((recipe.DriftFlowers - recipe.ScatteredFlowers) * drift)) * Ramp(0.3f, 0.7f, sun) * groundHere * bareHere
                    : 0;
                var flowerKind = 0;
                while (flowerKind < _flowerLimits.Length - 1 && flowerNoise >= _flowerLimits[flowerKind])
                {
                    flowerKind++;
                }

                flowerKind = recipe.ScatteredKind >= 0 && drift < 0.5f ? recipe.ScatteredKind : flowerKind;

                texels[t] = new GrassFieldTexel(Byte(density), (byte)Math.Clamp((int)((height / GrassFieldTexel.HeightStep) + 0.5f), 0, 255), Byte(flowers), (byte)flowerKind, Weights(weights[..kinds.Length], total), Byte(Ramp(0.05f, litterShade, 1 - sun)));
            }
        }
    }

    /// <summary>Kind weights in 255ths, summing to 255: the largest takes the rounding.</summary>
    private static uint Weights(ReadOnlySpan<float> weights, float total)
    {
        var packed = 0u;
        var sum = 0;
        var largest = 0;
        for (var k = 0; k < weights.Length; k++)
        {
            var share = (int)((weights[k] / total * 255) + 0.5f);
            sum += share;
            packed |= (uint)share << (8 * k);
            if (weights[k] > weights[largest])
            {
                largest = k;
            }
        }

        var top = (int)((packed >> (8 * largest)) & 0xFF) + (255 - sum);
        return (packed & ~(0xFFu << (8 * largest))) | ((uint)top << (8 * largest));
    }

    private static byte Byte(float share) => (byte)Math.Clamp((int)((share * 255) + 0.5f), 0, 255);

    private static float Bilinear(ReadOnlySpan<float> values, int stride, int a, float tx, float ty)
    {
        var top = values[a] + ((values[a + 1] - values[a]) * tx);
        var bottom = values[a + stride] + ((values[a + stride + 1] - values[a + stride]) * tx);
        return top + ((bottom - top) * ty);
    }

    /// <summary>0 at <paramref name="from"/>, 1 at <paramref name="to"/>, smooth between; a step where they meet.</summary>
    private static float Ramp(float from, float to, float value)
    {
        if (!(to > from))
        {
            return value < from ? 0 : 1;
        }

        var t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - (2 * t));
    }

    private static float Bump(float x)
    {
        var b = 1 - (x * x);
        return b > 0 ? b * b : 0;
    }

    /// <summary>A noise value's rank among the measured samples, from 0 to 1, linear between them.</summary>
    private static float Rank(double[] sorted, double value)
    {
        var lo = 0;
        var hi = sorted.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (sorted[mid] < value)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        if (lo == 0 || lo == sorted.Length)
        {
            return lo == 0 ? 0 : 1;
        }

        var below = sorted[lo - 1];
        var span = sorted[lo] - below;
        var fraction = span > 0 ? (value - below) / span : 0;
        return (float)((lo - 1 + fraction + 0.5) / sorted.Length);
    }

    /// <summary>Samples a noise far apart, more than a wavelength between any two, and sorts them.</summary>
    private static double[] Ranks(Fbm fbm, double wavelength)
    {
        var samples = new double[RankSamples];
        var direction = new double3(0.6, 0.64, 0.48);
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = fbm.Sample(direction * (1.7 * wavelength * (i + 1)));
        }

        Array.Sort(samples);
        return samples;
    }

    /// <summary>The second derivative of height across a sample from its neighbours on either side, at their own
    /// distances; the same whichever neighbour comes first.</summary>
    private static double Second(double height, double3 point, double h1, double3 p1, double h2, double3 p2)
    {
        var q1 = Distance(p1, point);
        var q2 = Distance(p2, point);
        return 2 * (((h1 - height) / q1) + ((h2 - height) / q2)) / (q1 + q2);
    }

    /// <summary>A Node's tangent frame: its origin, and east, north and up there.</summary>
    private readonly record struct Frame(double3 Origin, double3 East, double3 North, double3 Up);

    // A unit axis square to the instance's up: the polar axis laid onto its ground, or within about 8 degrees of a
    // pole, where that grows short, the body's first axis laid onto it.
    private static (float X, float Y, float Z) Reference(float ux, float uy, float uz, float3 pole, float3 first)
    {
        var axis = Flat(ux, uy, uz, pole);
        var length = MathF.Sqrt((axis.X * axis.X) + (axis.Y * axis.Y) + (axis.Z * axis.Z));
        if (!(length > 0.14f))
        {
            axis = Flat(ux, uy, uz, first);
            length = MathF.Sqrt((axis.X * axis.X) + (axis.Y * axis.Y) + (axis.Z * axis.Z));
        }

        return (axis.X / length, axis.Y / length, axis.Z / length);
    }

    private static float3 Flat(float ux, float uy, float uz, float3 axis)
    {
        var along = (axis.X * ux) + (axis.Y * uy) + (axis.Z * uz);
        return new float3(axis.X - (along * ux), axis.Y - (along * uy), axis.Z - (along * uz));
    }

    // A well-mixed hash of an instance's packed variant, turn and scale.
    private static uint Mix(uint value)
    {
        var h = value * 0x9E37_79B1u;
        h ^= h >> 15;
        h *= 0x2C1B_3C6Du;
        h ^= h >> 12;
        h *= 0x297A_2D39u;
        return h ^ (h >> 15);
    }

    private static bool Same(double3 a, double3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Distance(double3 a, double3 b) => Math.Sqrt(Dot(a - b, a - b));

    private static float Length(float x, float y) => MathF.Sqrt((x * x) + (y * y));
}
