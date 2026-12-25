// The clouds (CaelithasEngine.Rendering.Atmospheres.AtmospherePass, AtmospherePass.Clouds.cs): the low volumetric layer
// of docs/design/clouds-and-weather-look.md, in a buffer a third of the Scene Target's width and height, with its own
// history (docs/research/nature-cumulus.md).
// - traceMain marches one pixel of each 4 x 4 block a Frame, in Bayer order, into the trace image; or, on a Frame whose
//   history restarts, every pixel straight into the cloud buffer.
// - reprojectMain fills the cloud buffer: every pixel but the block's traced one from last Frame's buffer, reprojected by
//   the camera's move and turn and the wind's advance at the clouds' distance; where that lands outside last Frame's
//   View, the pixel is traced itself. While the camera moves the traced pixel is written whole, so an error heals in 16
//   Frames; while it holds still, each visit's ray takes another of its 3 x 3 Scene Target pixels and blends in at
//   1 / min(k + 1, 9), so the texel converges to their average over 144 Frames (#249).
// - skyCloudsTraceMain refreshes one direction in 8 of each View's sky-light lattice a Frame, kept in skyCloudSamples
//   across Frames, and skyCloudsMain sums them into the View's sky light after the trace phases have read the clear one.
// - shadowMain traces the clouds' shadow map, a Beer shadow map in the noise's axes that every lit surface reads
//   (AtmospherePass.CloudShadows.cs, ambient.slang's cloudShadowAt).
// The sky composite (atmosphere.slang) upsamples the buffer behind every surface, inside the Aerial Perspective.
// Units: metres; luminance pre-exposed, as the sky's.

#include "atmosphere-common.slang"
#include "clouds-common.slang"

[[vk::binding(5, 1)]] Sampler3D<float> shapeTable;      // linear, repeat
[[vk::binding(6, 1)]] Sampler3D<float> detailTable;     // linear, repeat
[[vk::binding(7, 1)]] Sampler2D<float2> weatherTable;   // linear, repeat
[[vk::binding(8, 1)]] [format("rgba16f")] RWTexture2D<float4> traceOut;
[[vk::binding(9, 1)]] [format("r16f")] RWTexture2D<float> traceDistanceOut;
[[vk::binding(10, 1)]] Sampler2D<float4> historyTable;  // last Frame's cloud buffer, linear, clamped
[[vk::binding(11, 1)]] Sampler2D<float> historyDistance;
[[vk::binding(12, 1)]] [format("rgba16f")] RWTexture2D<float4> cloudsOut;  // this Frame's, which bindings 0 and 1 read
[[vk::binding(13, 1)]] [format("r16f")] RWTexture2D<float> cloudsDistanceOut;
[[vk::binding(14, 1)]] RWStructuredBuffer<float> sunThroughOut;  // per View: the clouds' transmittance towards the sun, for the glare and a low sun's light (ambient.slang)

// The clouds' shadow map (N10b, docs/design/clouds-and-weather-look.md): a Beer shadow map (Hillaire 2020) of the layer
// along the light that casts the shadows, on the plane of the layer's base, in the noise's own axes, so the wind moves
// the shadows without a new trace. Each texel holds, along the light's ray up from the base: x the distance to the
// densest point nearest the light, where the light first meets cloud; y the mean extinction below it; z the most
// optical depth; w the visits blended in. Addressed as a ring: window texel r is at (r + ring) mod the side. Receivers
// read it through ambient.slang's cloudShadowAt.
[[vk::binding(15, 1)]] [format("rgba16f")] RWTexture2D<float4> cloudShadowOut;

// One dispatch of the shadow map's trace (AtmospherePass.ShadowJob): thread (i, j) traces window texel rect.xy + step.x *
// (i, j) + step.yz, if i < rect.z and j < rect.w.
struct ShadowJob
{
    int4 rect;      // xy: the first window texel; zw: threads across and down
    int4 step;      // x: texels between threads; yz: the offset within that stride; w: 1 to write each texel whole
    int4 ring;      // x: the window's side in texels; yz: where window texel 0 is in the image
    int4 tile;      // xy: window texel 0's index in the weather noise's tile, along its two axes; z: texels per tile; w: the visit, for the jitter
    float4 light;   // xyz: unit direction to the light in the noise's axes (u, v, up), its up part at least sin 6 degrees; w: texel size, metres
    float4 layer;   // as CloudView.layer
    float4 medium;  // x: extinction per metre
};

[[vk::binding(16, 1)]] StructuredBuffer<ShadowJob> shadowJobs;

// The flat layer's field, its columns over one weather tile: trilinear, repeat; and its mip 0, which flatMain writes.
[[vk::binding(18, 1)]] Sampler2D<float4> flatTable;
[[vk::binding(19, 1)]] [format("rgba8")] RWTexture2D<float4> flatOut;

#include "clouds-flat.slang"


static const float ShapeTile = 4800.0;      // metres per repeat of the 128³ shape volume
static const uint MostSteps = 64;           // at the horizon
static const uint FewestSteps = 24;         // at the zenith
static const float Opaque = 0.02;           // the march stops below this transmittance
static const float FineStep = 50.0;         // metres between samples inside a cloud
static const uint EmptyRun = 6;             // clear fine samples before the march steps coarsely again
static const uint MostIterations = 160;     // samples a ray may take, coarse and fine

// The cauliflower (docs/research/nature-cumulus-cauliflower.md, #249).
static const float MaskBelow = 0.05;        // the weather patch's mask grades from 1 - coverage - MaskBelow ...
static const float MaskAbove = 0.35;        // ... to 1 - coverage + MaskAbove, so it reaches 1 only towards a patch's middle
static const float ProfileCap = 0.85;       // the most of the shape the profile keeps below overcast: at 1 clouds were boxes
static const float CoverageWidening = 1.3;  // widens the threshold where the coverage is partial; tuned to the Gpu coverage test
static const float VerticalStretch = 2.0;   // how much faster the shape varies with height than across

static const uint Bayer[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

// The pixel of a 4 x 4 block whose Bayer value is index.
int2 bayerPixel(uint index)
{
    for (uint i = 0; i < 16; i++)
    {
        if (Bayer[i] == index)
        {
            return int2(int(i & 3), int(i >> 2));
        }
    }

    return int2(0, 0);
}

// The buffer pixel block b of the View traces this Frame, kept inside the View's area at its right and bottom edges.
int2 tracedPixel(CloudView c, int2 block)
{
    int2 local = min((block * 4) + bayerPixel(uint(c.medium.y)), c.area.zw - 1);
    return c.area.xy + local;
}

// The View's ray through buffer pixel q, in local axes, unit length: through the Scene Target pixel at its centre, or
// offset by `offset` Scene Target pixels from it.
float3 rayOf(CloudView c, int2 q, float2 offset = float2(0.0))
{
    float divisor = 1.0 / c.move.w;
    float2 uv = ((float2(q - c.tile.xy) * divisor) + (0.5 * divisor) + offset - float2(c.scene.xy)) / float2(c.scene.zw);
    return normalize(viewToLocal(viewRay(uv)));
}

// The sub-pixel offset a traced buffer pixel's ray takes on visit k of a still camera (#249, E2): one of the centres of
// its 3 x 3 Scene Target pixels, all nine in nine visits, in an order scrambled per 4 x 4 block so the View's edges do
// not step together; the centre while the camera moves (k < 0).
float2 visitOffset(int2 block, float k)
{
    if (k < 0.0)
    {
        return float2(0.0);
    }

    uint scramble = (uint(block.x) * 73856093u) ^ (uint(block.y) * 19349663u);
    uint o = (uint(k) + (scramble % 9u)) % 9u;
    // A Latin square: each aligned run of three visits covers every row and every column once, so a texel's partial sums stay
    // near its average where a raster order swung a 3-of-9 edge texel between 0.22 and 0.46 (the review of N10c).
    return float2(float(o % 3u), float((o + (o / 3u)) % 3u)) - 1.0;
}

// The weight visit k of a traced pixel takes in the history: 1, 1/2, ... 1/9, then 1/9, so a still texel holds the box
// average of its nine sub-pixel rays; 1 while the camera moves.
float visitWeight(float k)
{
    return k < 0.0 ? 1.0 : 1.0 / min(k + 1.0, 9.0);
}

float remap(float v, float low, float high, float toLow, float toHigh)
{
    return toLow + (saturate((v - low) / max(high - low, 1e-5)) * (toHigh - toLow));
}

// Where the ray meets the layer's middle altitude, within its span: the distance a clear pixel reprojects at, so the
// wind carries clouds into it.
float middleDistance(CloudView c, float3 direction, float2 span)
{
    float2 hits = shellHits(atmosphere->radii.z, direction.z, 0.5 * (c.layer.x + c.layer.y));
    float t = hits.y > 0.0 ? (hits.x > 0.0 ? hits.x : hits.y) : span.x;
    return clamp(t, span.x, span.y);
}

// The base density at noise point n (the noise's two horizontal axes in metres, then the altitude) of a layer
// (CloudView.layer), and the height in the layer: what baseDensity reads, for the shadow map too, which marches in the
// noise's own axes.
float densityAt(float4 layer, float3 n, out float y)
{
    float alt = n.z;
    y = (alt - layer.x) / max(layer.y - layer.x, 1.0);
    if (y <= 0.0 || y >= 1.0)
    {
        return 0.0;
    }

    float2 weather = weatherTable.SampleLevel(n.xy / WeatherTile, 0);
    // About `coverage` of the ground has the weather's r above 1 - coverage. The mask grades over a wide band of r, so
    // it reaches 1 only towards a patch's middle: a near-binary mask cut each cloud as its patch's outline extruded
    // between two flat heights, a box (#249, E0). The shape leaves part of each patch clear, so the threshold is widened
    // where the coverage is partial, to cover what the Recipe asks for seen from below (the Gpu coverage test).
    float coverage = layer.z + (CoverageWidening * layer.z * (1.0 - layer.z));
    float overcast = pow(layer.z, 4.0);
    float local = lerp(smoothstep(1.0 - coverage - MaskBelow, 1.0 - coverage + MaskAbove, weather.x), 1.0, overcast) * smoothstep(0.0, 0.05, layer.z);

    // Flat bases, domed tops: the type sets how high a cloud may grow, humilis to a third of the layer, congestus to all,
    // and the mask scales it, so tops rise towards a patch's middle and fall to its rim. The profile shapes the
    // threshold, and never reaches 1, so the shape volume carves every cloud through, not only at its rim; the density
    // rises with height (Schneider 2017), so the tops read hardest, where a cumulus's cauliflower is.
    float type = saturate(layer.w * (0.6 + (0.8 * weather.y)));
    float tallest = max(lerp(0.3, 1.0, type) * sqrt(local), 0.02);
    // A dome: the threshold rises all the way up, so sides lean in and tops round off instead of standing as walls
    // under a flat lid; overcast keeps N10a's flat-topped slab.
    float h = saturate(y / tallest);
    float profile = smoothstep(0.0, 0.08, y) * lerp(saturate(1.0 - (h * h)), smoothstep(1.0, 0.4, h), overcast);
    // The shape varies faster with height than across, so a cloud a third of a cell tall still has lobes up its sides.
    float shape = shapeTable.SampleLevel(float3(n.xy, n.z * VerticalStretch) / ShapeTile, 0);
    // Overcast closes the holes: the cap rises to 1 as the coverage does.
    float cap = lerp(ProfileCap, 1.0, overcast);
    float shaped = cap * local * profile;
    return remap(shape, 1.0 - shaped, 1.0, 0.0, 1.0) * local * lerp(0.5, 1.0, saturate(y / tallest));
}

// The base density at a point p (local axes, from the camera) at altitude alt, before erosion: the weather's coverage
// and type, the type's height profile and the shape volume; and the noise point and the height in the layer, for
// the erosion. 0 outside the layer and the weather's patches.
float baseDensity(CloudView c, float3 p, float alt, out float3 n, out float y)
{
    n = float3(dot(p, c.noiseX.xyz) + c.noiseX.w, dot(p, c.noiseY.xyz) + c.noiseY.w, alt);
    return densityAt(c.layer, n, y);
}

// A base density eroded by the detail volume: wispy at the base, billowed higher up (Schneider 2015), then dense cores,
// so a cloud's edge is a thin skin as a cumulus's is, not a haze.
float erodedDensity(float d, float3 n, float y)
{
    float detail = detailTable.SampleLevel(n / DetailTile, 0);
    // Billowy above the base: the inverted detail, part folded so each cell's border becomes a crease. Folded only in
    // part, since the finest octave's 50 m cells match FineStep and a full fold there shimmers.
    float folded = abs((abs((2.0 * detail) - 1.0) * 2.0) - 1.0);
    float billowy = lerp(1.0 - detail, folded * folded, FoldShare);
    float erosion = lerp(detail, billowy, saturate(y * 8.0));
    // Deeper towards the top, where the cauliflower's lobes stand out against the sky.
    float depth = lerp(Erosion * 0.7, Erosion * 1.4, saturate(y));
    float density = saturate(remap(d, erosion * depth, 1.0, 0.0, 1.0) * Core);
    // A thin, dense skin above the wisp band, so outlines read crisp; the wisps at the base keep their ramp.
    return pow(density, lerp(1.0, Shaper, saturate((y - 0.1) * 10.0)));
}

// The density without erosion, for the light's cone samples.
float coarseDensity(CloudView c, float3 p, float alt)
{
    float3 n;
    float y;
    return saturate(baseDensity(c, p, alt, n, y) * Core);
}

// The optical depth towards the sun from p: six cone samples, the first 10 m out so a billow shades its neighbour, then
// one far one (Schneider 2015), without erosion.
float sunDepth(CloudView c, float3 p, float3 sun, float mu, float t)
{
    static const float Reach[7] = { 10.0, 40.0, 100.0, 200.0, 360.0, 640.0, 1600.0 };
    float depth = 0.0;
    float last = 0.0;
    float extinction = c.medium.x;
    for (uint i = 0; i < 7; i++)
    {
        float3 q = p + (sun * Reach[i]);
        float r = length(float3(q.xy, q.z + ground() + atmosphere->radii.z));
        float alt = r - ground();
        depth += coarseDensity(c, q, alt) * extinction * (Reach[i] - last);
        last = Reach[i];
    }

    return depth;
}

// One ray through the layer: pre-exposed luminance and transmittance, and the transmittance-weighted distance (the
// layer's entry where it is clear, 0 where the ray misses the layer).
float4 trace(CloudView c, float3 direction, float jitter, out float distance)
{
    float2 span = layerSpan(c.layer.x, c.layer.y, direction);
    distance = span.x < span.y ? middleDistance(c, direction, span) : 0.0;
    // No early return on an empty span: the march runs no step there, and llvmpipe crashed on the return (#250).

    Atmosphere a = *atmosphere;
    AmbientLight light = ambientOut[view];
    float3 sky = shWhite(light.sh, float3(0.0, 0.0, 1.0));
    float3 below = shWhite(light.sh, float3(0.0, 0.0, -1.0));
    float3 sun = c.light.xyz;
    bool moon = c.light.w > 0.0;
    float cosTheta = dot(direction, sun);
    float extinction = c.medium.x;
    uint steps = uint(lerp(float(MostSteps), float(FewestSteps), saturate(abs(direction.z))));
    float coarse = (span.y - span.x) / float(steps);
    float fine = min(coarse, FineStep);
    float3 luminance = float3(0.0);
    float transmittance = 1.0;
    float weighted = 0.0;
    float weight = 0.0;

    // Coarse steps of shape only through clear air; at the first cloud, a step back and fine steps (Schneider 2015),
    // so the sunlit skin, about 1 / extinction deep, is sampled; back to coarse after EmptyRun clear fine samples.
    float t = span.x + (jitter * coarse);
    float marched = span.x;     // the march has integrated up to here: a step back never goes before it
    bool inCloud = false;
    uint empty = 0;
    for (uint s = 0; s < MostIterations && t < span.y; s++)
    {
        float radius;
        float alt = altitudeAlong(direction.z, t, radius);
        float3 p = direction * t;
        float dt = inCloud ? fine : coarse;
        float3 n;
        float height;
        float base = baseDensity(c, p, alt, n, height);
        if (base <= 0.0)
        {
            if (inCloud && ++empty >= EmptyRun)
            {
                inCloud = false;
            }

            t += dt;
            continue;
        }

        if (!inCloud)
        {
            inCloud = true;
            empty = 0;
            t = max(marched, t - coarse + fine);
            continue;
        }

        empty = 0;
        t += dt;
        marched = t;
        float density = erodedDensity(base, n, height) * saturate((FadeEnd - t) / (FadeEnd - FadeStart));
        if (density <= 0.0)
        {
            continue;
        }

        float sigma = density * extinction;
        float y = saturate((alt - c.layer.x) / max(c.layer.y - c.layer.x, 1.0));
        float sunCosZenith = (dot(p, sun) + ((ground() + a.radii.z) * sun.z)) / radius;
        bool shadow = sunCosZenith < 0.0 && radius * sqrt(max(0.0, 1.0 - (sunCosZenith * sunCosZenith))) <= ground();
        float3 sunlight = shadow ? float3(0.0) : (moon ? c.lightColour.rgb : transmittanceToSun(alt, sunCosZenith) * a.sun.y);
        float depth = sunDepth(c, p, sun, direction.z, t);
        float scattered = 0.0;
        float ka = 1.0;
        float kb = 1.0;
        float kg = 1.0;
        for (uint o = 0; o < Octaves; o++)
        {
            scattered += kb * phase(cosTheta, kg) * exp(-depth * ka);
            ka *= OctaveExtinction;
            kb *= OctaveLight;
            kg *= OctavePhase;
        }

        // The sky's light from above at the top, the ground's from below at the base, as a white surface would show them.
        float3 ambient = lerp(below, sky, y) * lerp(0.5, 1.0, y);
        // More sky light where the cloud is thin, at its edges and between lobes, less in its core.
        ambient *= 0.35 + (0.65 * sqrt(saturate(1.0 - base)));
        float3 source = sigma * ((sunlight * scattered) + ambient);
        float segment = exp(-sigma * dt);
        luminance += transmittance * ((source - (source * segment)) / sigma);
        weighted += t * transmittance * (1.0 - segment);
        weight += transmittance * (1.0 - segment);
        transmittance *= segment;
        if (transmittance < Opaque)
        {
            transmittance = 0.0;
            break;
        }
    }

    if (weight > 0.0)
    {
        distance = weighted / weight;
    }

    return seenFromHigh(c, float4(safe(luminance), transmittance));
}

// The trace: per View, one thread per 4 x 4 block of its area, or per pixel when the history restarts.
[shader("compute")]
[numthreads(8, 8, 1)]
void traceMain(uint3 id : SV_DispatchThreadID)
{
    CloudView c = clouds[view];
    bool every = c.lastProjection.w > 0.0;
    int2 q;
    if (every)
    {
        if (any(int2(id.xy) >= c.area.zw))
        {
            return;
        }

        q = c.area.xy + int2(id.xy);
    }
    else
    {
        if (any(int2(id.xy) * 4 >= c.area.zw))
        {
            return;
        }

        q = tracedPixel(c, int2(id.xy));
    }

    // A fresh history traces through texel centres, as the goldens hold; a still camera's visits walk the sub-pixel
    // offsets, and their march jitter moves on each visit too, so the blend averages the step noise as well.
    float k = every ? -1.0 : c.lightColour.w;
    float2 offset = visitOffset(int2(id.xy), k);
    float frame = every ? 0.0 : c.medium.y + (16.0 * max(k, 0.0));
    float distance;
    float4 result = trace(c, rayOf(c, q, offset), gradientNoiseAt(float2(q), frame), distance);
    if (every)
    {
        cloudsOut[q] = result;
        cloudsDistanceOut[q] = distance;
    }
    else
    {
        traceOut[q] = result;
        traceDistanceOut[q] = distance;
    }
}

// Catmull-Rom from five bilinear taps (Jimenez 2016), at a point in buffer pixels, every tap kept inside the View's
// area (lo to hi, texel centres) so none reads the next View's tile; never negative.
float4 historyAt(float2 at, float2 size, float2 lo, float2 hi)
{
    float2 centre = floor(at - 0.5) + 0.5;
    float2 f = at - centre;
    float2 w0 = f * (-0.5 + (f * (1.0 - (0.5 * f))));
    float2 w1 = 1.0 + (f * f * (-2.5 + (1.5 * f)));
    float2 w2 = f * (0.5 + (f * (2.0 - (1.5 * f))));
    float2 w3 = f * f * (-0.5 + (0.5 * f));
    float2 w12 = w1 + w2;
    float2 tc0 = clamp(centre - 1.0, lo, hi) / size;
    float2 tc3 = clamp(centre + 2.0, lo, hi) / size;
    float2 tc12 = clamp(centre + (w2 / w12), lo, hi) / size;
    float4 sum = (historyTable.SampleLevel(float2(tc12.x, tc0.y), 0) * (w12.x * w0.y))
        + (historyTable.SampleLevel(float2(tc0.x, tc12.y), 0) * (w0.x * w12.y))
        + (historyTable.SampleLevel(tc12, 0) * (w12.x * w12.y))
        + (historyTable.SampleLevel(float2(tc3.x, tc12.y), 0) * (w3.x * w12.y))
        + (historyTable.SampleLevel(float2(tc12.x, tc3.y), 0) * (w12.x * w3.y));
    float total = (w12.x * w0.y) + (w0.x * w12.y) + (w12.x * w12.y) + (w3.x * w12.y) + (w12.x * w3.y);
    float4 value = sum / total;

    // Within the 2 x 2 texels around the point, so the lobes never ring around a bright rim and compound.
    float2 near = clamp(centre, lo, hi);
    float2 far = clamp(centre + 1.0, lo, hi);
    float4 a = historyTable.SampleLevel(near / size, 0);
    float4 b = historyTable.SampleLevel(float2(far.x, near.y) / size, 0);
    float4 d = historyTable.SampleLevel(float2(near.x, far.y) / size, 0);
    float4 e = historyTable.SampleLevel(far / size, 0);
    return clamp(value, min(min(a, b), min(d, e)), max(max(a, b), max(d, e)));
}

// The reprojection: per View, one thread per pixel of its area of the cloud buffer.
[shader("compute")]
[numthreads(8, 8, 1)]
void reprojectMain(uint3 id : SV_DispatchThreadID)
{
    CloudView c = clouds[view];
    if (any(int2(id.xy) >= c.area.zw))
    {
        return;
    }

    int2 q = c.area.xy + int2(id.xy);
    int2 traced = tracedPixel(c, int2(id.xy) / 4);
    float4 fresh = traceOut[traced];
    float freshDistance = traceDistanceOut[traced];
    float weight = visitWeight(c.lightColour.w);
    bool isTraced = all(q == traced);
    if (c.lastProjection.z == 0.0 || (isTraced && weight >= 1.0))
    {
        cloudsOut[q] = fresh;
        cloudsDistanceOut[q] = freshDistance;
        return;
    }

    // The clouds' point along this pixel's ray: at the block's traced distance where it found cloud, else where the
    // ray enters the layer. No layer, no clouds.
    float3 direction = rayOf(c, q);
    float2 span = layerSpan(c.layer.x, c.layer.y, direction);
    if (span.x >= span.y)
    {
        cloudsOut[q] = float4(0.0, 0.0, 0.0, 1.0);
        cloudsDistanceOut[q] = 0.0;
        return;
    }

    float distance = fresh.a < 0.999 ? clamp(freshDistance, span.x, span.y) : middleDistance(c, direction, span);
    float3 p = (direction * distance) + c.move.xyz;
    float3 last = float3(dot(c.last0.xyz, p), dot(c.last1.xyz, p), dot(c.last2.xyz, p));
    float2 uv = float2(-1.0);
    if (last.z < -1.0)
    {
        float2 ndc = float2(last.x / -last.z * c.lastProjection.x, -(last.y / -last.z) * c.lastProjection.y);
        uv = (ndc * 0.5) + 0.5;
    }

    if (any(uv < 0.0) || any(uv > 1.0))
    {
        // Sky the last Frame did not see, as a pan or a turn uncovers it at the screen's edge: traced by edgeMain, since the
        // block's one traced pixel stands out as streaks and blocks there. A slow pan uncovers a strip a pixel or two
        // wide a Frame; on a turn too fast for that (tile.z 0) the block's pixel serves, as motion hides it.
        if (c.tile.z == 0)
        {
            cloudsOut[q] = fresh;
            cloudsDistanceOut[q] = freshDistance;
            return;
        }

        // Marked for edgeMain, which traces it: a second march here would double this shader's size, which llvmpipe
        // fails to compile (#250).
        cloudsOut[q] = float4(0.0, 0.0, 0.0, -1.0);
        cloudsDistanceOut[q] = 0.0;
        return;
    }

    uint width;
    uint height;
    historyTable.GetDimensions(width, height);
    float2 size = float2(width, height);
    float2 at = clamp(((float2(c.scene.xy) + (uv * float2(c.scene.zw))) * c.move.w) + float2(c.tile.xy), float2(c.area.xy) + 0.5, float2(c.area.xy + c.area.zw) - 0.5);
    float4 history = historyAt(at, size, float2(c.area.xy) + 0.5, float2(c.area.xy + c.area.zw) - 0.5);
    history.rgb *= c.medium.z;

    // While the camera turns or moves, within the range of this Frame's traced pixels in the 3 x 3 blocks around: they
    // are the clouds as they are now, so history the trace no longer finds, a ghost, clears in a Frame instead of
    // feeding its neighbours, which the one pixel in 16 traced could not outweigh. A still camera keeps its history
    // whole: there the range would follow the Bayer order and make edges flicker, and no ghost arises.
    if (c.tile.w == 0)
    {
        // Still: the traced pixel blends into its history (E2), every other pixel keeps it.
        float lastDistance = historyDistance.SampleLevel(at / size, 0);
        cloudsOut[q] = isTraced ? lerp(history, fresh, weight) : history;
        cloudsDistanceOut[q] = isTraced ? lerp(lastDistance, freshDistance, weight) : lastDistance;
        return;
    }

    int2 block = int2(id.xy) / 4;
    int2 blocks = (c.area.zw + 3) / 4;
    float4 least = float4(3.0e38);
    float4 most = float4(-3.0e38);
    for (int j = -1; j <= 1; j++)
    {
        for (int i = -1; i <= 1; i++)
        {
            float4 sample = traceOut[tracedPixel(c, clamp(block + int2(i, j), int2(0), blocks - 1))];
            least = min(least, sample);
            most = max(most, sample);
        }
    }

    // Transmittance first, then the light scaled by the opacity that is left, so the pair stays one the trace could
    // give: no light without the cloud that scatters it.
    float t = clamp(history.a, least.a, most.a);
    float3 light = history.rgb * ((1.0 - t) / max(1.0 - history.a, 1e-3));
    cloudsOut[q] = float4(clamp(light, least.rgb, most.rgb), t);
    // The kept distance is from the last Frame's eye: this Frame's is nearer or farther by what the move changed along the
    // ray. Without it a fast descent's clouds seem to lie behind the ground, and the composite leaves them out.
    cloudsDistanceOut[q] = max(historyDistance.SampleLevel(at / size, 0) + distance - length(p), 0.0);
}

// The clouds' transmittance along a View's ray to the sun's centre, which the glare multiplies its visible share by:
// one thread, dispatched once per View.
[shader("compute")]
[numthreads(1, 1, 1)]
void sunMain(uint3 id : SV_DispatchThreadID)
{
    CloudView c = clouds[view];
    float through = 1.0;
    if (c.medium.w > 0.0)
    {
        float distance;
        // The flat layer's own, so the glare goes where the drawn cloud covers the disc.
        through = c.flat.w > 0.0
            ? flatClouds(c, sunAt(atmosphere->sun.x), 0.0, 0.5, FadeEnd, false, distance).a
            : trace(c, sunAt(atmosphere->sun.x), 0.5, distance).a;
    }

    sunThroughOut[view] = through;
}

// The pixels reprojectMain marked as uncovered (transmittance -1), traced: per View, one thread per pixel of its area.
[shader("compute")]
[numthreads(8, 8, 1)]
void edgeMain(uint3 id : SV_DispatchThreadID)
{
    CloudView c = clouds[view];
    if (any(int2(id.xy) >= c.area.zw))
    {
        return;
    }

    int2 q = c.area.xy + int2(id.xy);
    if (cloudsOut[q].a >= 0.0)
    {
        return;
    }

    float distance;
    cloudsOut[q] = trace(c, rayOf(c, q), gradientNoiseAt(float2(q), c.medium.y), distance);
    cloudsDistanceOut[q] = distance;
}

static const float ShadowStep = 125.0;      // the longest step of the shadow map's march, metres: a low sun's long slant takes more
static const uint ShadowSteps = 48;         // the most steps
static const uint FewestShadowSteps = 8;
static const float ShadowVisits = 16.0;     // a refreshed texel blends in at 1 / min(k + 1, 16)

// A hash of a texel to [0, 1), for its march's jitter.
float texelHash(int2 texel)
{
    uint h = (uint(texel.x) * 73856093u) ^ (uint(texel.y) * 19349663u);
    h = (h ^ (h >> 13)) * 0x5bd1e995u;
    return float((h ^ (h >> 15)) & 0xffffu) / 65536.0;
}

// The shadow map's trace: per job (the push constant's view), one thread per texel it names. Each marches the coarse
// density up the light's ray from the layer's base to its top, and blends what it finds into the texel at
// 1 / min(k + 1, 16) of its visits, or writes it whole on a fresh trace, so the march's jitter averages out. A step
// count, not early exits: llvmpipe crashed on divergent returns before a march (#250).
[shader("compute")]
[numthreads(8, 8, 1)]
void shadowMain(uint3 id : SV_DispatchThreadID)
{
    ShadowJob job = shadowJobs[view];
    bool inside = all(int2(id.xy) < job.rect.zw);
    int side = job.ring.x;
    int2 window = job.rect.xy + (int2(id.xy) * job.step.x) + job.step.yz;
    int2 texel = (window + job.ring.yz) % side;
    int2 tiled = (job.tile.xy + window) % job.tile.z;
    float2 start = (float2(tiled) + 0.5) * job.light.w;

    float3 light = job.light.xyz;
    float span = (job.layer.y - job.layer.x) / light.z;
    uint steps = clamp(uint(ceil(span / ShadowStep)), FewestShadowSteps, ShadowSteps);
    float dt = span / float(steps);
    float4 last = cloudShadowOut[texel];
    float k = job.step.w > 0 ? 0.0 : last.w;
    float jitter = frac(texelHash(tiled) + (k * 0.618034));
    float depth = 0.0;
    float front = -1.0;
    float back = 3.0e38;
    for (uint i = 0; i < ShadowSteps; i++)
    {
        float t = (float(i) + jitter) * dt;
        float3 n = float3(start + (light.xy * t), job.layer.x + (light.z * t));
        float y;
        // A thin dense skin, the visible clouds' Shaper twice over and without their erosion, so a rim's optical depth
        // rises as fast as the outline that casts it: the shadow's edge measures under 50 m on the ground (N10b).
        float d = i < steps ? pow(saturate(densityAt(job.layer, n, y) * Core), Shaper * Shaper) : 0.0;
        depth += d * job.medium.x * dt;
        bool solid = d > 0.0;
        front = solid ? t : front;
        back = solid ? min(back, t) : back;
    }

    float mean = depth / max(front - back + dt, dt);
    float4 fresh = float4(max(front, 0.0), front < 0.0 ? 0.0 : mean, depth, 1.0);
    float weight = 1.0 / min(k + 1.0, ShadowVisits);
    float4 blended = float4(lerp(last.xyz, fresh.xyz, weight), min(k + 1.0, ShadowVisits));
    if (inside)
    {
        cloudShadowOut[texel] = blended;
    }
}

static const uint FlatSlices = 40;          // heights of a column flatMain reads
static const float FlatSolid = 0.03;        // the density before erosion a column's cloud starts and ends at
static const float FlatNone = 0.02;         // both heights of a clear column: near the base, so a cloud's rim tapers to it
static const float FlatFuller = 1.25;       // the march's few steps miss lobes that the volumetric one meets: tuned to the Gpu coverage test
static const float FlatWarp = 260.0;        // metres a rim is pushed about at most, so outlines are ragged, not the density's curves
static const float FlatWarpTile = 960.0;    // over this many metres a repeat of the detail volume: the weather tile is a multiple
static const float FlatBase = 0.35;         // how much of the noise in a cloud's bottom it keeps: bases are flat

// The flat layer's field (clouds-flat.slang), when the Seed's noise volumes or the Recipe change: per texel of one weather
// tile, the heights between which the volumetric layer's column there holds cloud, and its densest point, before the
// detail volume's erosion, which the draw cuts itself. So the flat clouds stand where the volumetric ones do. The skin
// lies between two slices where the density crosses FlatSolid, so tops do not step by a slice. The detail volume, at a few
// times its size, pushes whole columns about: varied with height, a ray up through a rim would meet the outermost lobe of
// many, and the outline would be smooth again. The mips follow by blits
// (AtmospherePass.BakeFlatField).
[shader("compute")]
[numthreads(8, 8, 1)]
void flatMain(uint3 id : SV_DispatchThreadID)
{
    CloudView c = clouds[view];
    float2 at = (float2(id.xy) + 0.5) * (WeatherTile / c.flat.z);
    float2 push = float2(detailTable.SampleLevel(float3(at / FlatWarpTile, 0.13), 0), detailTable.SampleLevel(float3(at / FlatWarpTile, 0.63), 0));
    at += (push - 0.5) * (2.0 * FlatWarp);
    float rise = (c.flat.x - c.layer.x) / float(FlatSlices);
    float depth = max(c.layer.y - c.layer.x, 1.0);
    float bottom = -1.0;
    float top = -1.0;
    float last = 0.0;
    float most = 0.0;
    for (uint i = 0; i <= FlatSlices; i++)
    {
        float y;
        float density = i < FlatSlices ? densityAt(c.layer, float3(at, c.layer.x + (float(i) * rise)), y) : 0.0;
        float cross = float(i) - 1.0 + ((FlatSolid - last) / (abs(density - last) < 1e-4 ? 1.0 : density - last));
        bool enters = last < FlatSolid && density >= FlatSolid;
        bool leaves = last >= FlatSolid && density < FlatSolid;
        bottom = enters && bottom < 0.0 ? max(cross, 0.0) : bottom;
        top = leaves ? cross : top;
        last = density;
        most = max(most, density);
    }

    float2 column = bottom < 0.0 ? float2(FlatNone) : float2(bottom * FlatBase, top) * (rise / depth);
    flatOut[int2(id.xy)] = float4(saturate(column), bottom < 0.0 ? 0.0 : saturate(most * FlatFuller), bottom < 0.0 ? 1.0 : 0.0);
}

static const uint FlatLine = 1024;          // the field's most texels a side: a line of it fits a workgroup's memory

groupshared float flatLine[FlatLine];

// How far each column's nearest cloud is, over FlatNear texels, into the field's w after flatMain: first along each row
// (pad 0), then the least of the rows' along each column (pad 1). A workgroup owns a line, so none reads what another
// writes. The tile repeats.
[shader("compute")]
[numthreads(128, 1, 1)]
void flatNearMain(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint3 thread : SV_GroupThreadID)
{
    uint side;
    uint height;
    flatOut.GetDimensions(side, height);
    bool rows = pad == 0;
    for (uint i = thread.x; i < side; i += 128)
    {
        flatLine[i] = flatOut[rows ? int2(i, group.y) : int2(group.y, i)].w;
    }

    GroupMemoryBarrierWithGroupSync();
    for (uint i = thread.x; i < side; i += 128)
    {
        float least = 1.0;
        for (int k = -int(FlatNear); k <= int(FlatNear); k++)
        {
            float other = flatLine[uint(int(i) + k + int(side)) % side];
            float along = float(abs(k)) / FlatNear;
            least = min(least, rows ? (other == 0.0 ? along : 1.0) : sqrt((other * other) + (along * along)));
        }

        int2 texel = rows ? int2(i, group.y) : int2(group.y, i);
        flatOut[texel] = float4(flatOut[texel].xyz, least);
    }
}

// The buffer pixel of a block that this Frame's flat ray passes through, inside the View's area: one of 16, or of 4 on a
// turn, the diagonals first.
int2 flatPixel(CloudView c, int2 block)
{
    int turn = int(c.medium.y) & 3;
    int2 local = c.tile.z == 2 ? (block * 2) + int2(turn & 1, (turn & 1) ^ (turn >> 1)) : (block * 4) + bayerPixel(uint(c.medium.y));
    return c.area.xy + min(local, c.area.zw - 1);
}

// The flat layer's rays, in the sky pass once the surfaces are drawn, per View over its area of the cloud buffer: one pixel
// of each block a Frame; every pixel (pad 1) when the history restarts. A block has 4 x 4 pixels, or 2 x 2 while the camera
// turns, so the sky a turn uncovers is whole in 4 Frames and is carried over from Frame to Frame less often. A ray
// marches where its block, a pixel wider, shows sky or a surface behind the clouds; a texel behind nearer surfaces holds
// FlatCovered, no history. flatKeepMain then fills the rest of each block.
[shader("compute")]
[numthreads(8, 8, 1)]
void flatTraceMain(uint3 id : SV_DispatchThreadID)
{
    CloudView c = clouds[view];
    bool every = pad > 0;
    int2 local = int2(id.xy);
    int2 block = every ? local : local * c.tile.z;
    bool within = all(block < c.area.zw);
    int2 q = every ? c.area.xy + local : flatPixel(c, local);
    Atmosphere a = *atmosphere;

    // The farthest surface over the block's Scene Target pixels and two more all around, which the upsample's near taps
    // reach.
    uint width;
    uint height;
    depthTarget.GetDimensions(width, height);
    float2 size = float2(width, height);
    float2 lo = a.area.xy + 1.0;
    float2 hi = a.area.xy + a.area.zw - 1.0;
    float2 corner = (float2(c.area.xy + block - c.tile.xy) / c.move.w) - 1.0;
    int across = every ? 3 : c.tile.z + 2;
    float farthest = 1.0;
    for (int y = 0; y < across; y++)
    {
        for (int x = 0; x < across; x++)
        {
            float4 four = depthTarget.Gather(clamp(corner + (2.0 * float2(x, y)), lo, hi) / size);
            farthest = min(farthest, min(min(four.x, four.y), min(four.z, four.w)));
        }
    }

    // A visit's ray passes through its own point of the pixel, in the plastic ratio's order, and its steps start elsewhere, in
    // the golden ratio's: blended over the visits, outlines and steps smooth out.
    float visit = c.flat.w - 1.0;
    float2 point = frac(0.5 + (visit * float2(0.7548776662, 0.5698402910)));
    float2 pixel = (float2(q - c.tile.xy) + point) / c.move.w;
    float3 ray = viewRay((pixel - a.area.xy) / a.area.zw);
    float3 direction = normalize(viewToLocal(ray));
    float surface = farthest > 0.0 ? (a.projection.z / farthest) * length(ray) : FadeEnd;
    bool covered = farthest > 0.0 && surface <= layerSpan(c.layer.x, c.flat.x, direction).x;
    float jitter = frac(gradientNoiseAt(float2(q), 0.0) + (visit * 0.618034));
    float distance;
    float4 cloud = flatClouds(c, direction, c.flat.y, jitter, within ? surface : 0.0, true, distance);

    // The air in front of the clouds hides them and adds its light, once a ray here rather than once a pixel drawn.
    float4 air = aerialAt((pixel - a.area.xy) / a.area.zw, distance);
    cloud.rgb = safe((air.rgb * (1.0 - cloud.a)) + (cloud.rgb * air.a));
    if (within)
    {
        cloudsOut[q] = cloud;
        cloudsDistanceOut[q] = covered ? FlatCovered : min(distance, FadeEnd);
    }
}

// Last Frame's flat clouds at a place in its buffer, in pixels, from the texels that saw any, and how far they were. False
// where none did: a covered texel holds no clouds and FlatCovered, which must not bleed in along a silhouette.
bool flatHistoryAt(float2 at, float2 size, float2 lo, float2 hi, out float4 cloud, out float distance)
{
    float2 centre = floor(at - 0.5) + 0.5;
    float2 f = at - centre;

    // The four texels around their shared corner, in Gather's order.
    float4 away = historyDistance.Gather((centre + 0.5) / size);
    float4 weights = float4((1.0 - f.x) * f.y, f.x * f.y, f.x * (1.0 - f.y), (1.0 - f.x) * (1.0 - f.y));
    float4 seen = select(away <= FadeEnd, weights, float4(0.0));
    float total = dot(seen, float4(1.0));
    distance = dot(seen, away) / max(total, 1e-4);
    float2 near = clamp(centre, lo, hi);
    float2 far = clamp(centre + 1.0, lo, hi);
    cloud = total > 0.999 ? historyAt(at, size, lo, hi)
        : ((historyTable.SampleLevel(float2(near.x, far.y) / size, 0) * seen.x) + (historyTable.SampleLevel(far / size, 0) * seen.y)
            + (historyTable.SampleLevel(float2(far.x, near.y) / size, 0) * seen.z) + (historyTable.SampleLevel(near / size, 0) * seen.w)) / max(total, 1e-4);
    return total > 0.1;
}

// The rest of each block, and what the visited pixel blends into: last Frame's clouds along the same ray, less the wind's
// advance; where last Frame saw none, as at the edge of a turn or behind a leaf that swayed off, between the four blocks'
// rays around, those that saw any.
[shader("compute")]
[numthreads(8, 8, 1)]
void flatKeepMain(uint3 id : SV_DispatchThreadID)
{
    CloudView c = clouds[view];
    int2 local = int2(id.xy);
    int2 q = c.area.xy + local;
    int2 traced = flatPixel(c, local / c.tile.z);
    bool visited = all(q == traced);
    float now = cloudsDistanceOut[traced];
    if (any(local >= c.area.zw) || (visited && now > FadeEnd))
    {
        return;
    }

    if (now > FadeEnd)
    {
        // No pixel of the block shows sky.
        cloudsOut[q] = float4(0.0, 0.0, 0.0, 1.0);
        cloudsDistanceOut[q] = FlatCovered;
        return;
    }

    // Where the clouds at the traced ray's distance were last Frame.
    float2 centre = (float2(q - c.tile.xy) + 0.5) / c.move.w;
    float3 ray = viewRay((centre - float2(c.scene.xy)) / float2(c.scene.zw));
    float4 here = float4(centre, 1.0, length(ray) / max(now, 1.0));
    float3 last = float3(dot(c.last0, here), dot(c.last1, here), dot(c.last2, here));
    float2 pixel = last.xy / max(last.z, 1e-3);
    bool saw = last.z > 1e-3 && all(pixel > float2(c.scene.xy)) && all(pixel < float2(c.scene.xy + c.scene.zw));
    uint width;
    uint height;
    historyTable.GetDimensions(width, height);
    float2 size = float2(width, height);
    float2 lo = float2(c.area.xy) + 0.5;
    float2 hi = float2(c.area.xy + c.area.zw) - 0.5;
    float2 at = clamp((pixel * c.move.w) + float2(c.tile.xy), lo, hi);
    float4 history;
    float distance;
    if (flatHistoryAt(at, size, lo, hi, history, distance) && saw)
    {
        history.rgb *= c.medium.z;
        cloudsOut[q] = visited ? lerp(history, cloudsOut[q], FlatVisit) : history;

        // The kept distance is from the last Frame's eye: where this ray is as far from there. The visited pixel's is new.
        float along = dot(normalize(viewToLocal(ray)), c.move.xyz);
        float from = sqrt(max((along * along) + (distance * distance) - dot(c.move.xyz, c.move.xyz), 0.0)) - along;
        cloudsDistanceOut[q] = visited ? now : clamp(from, 0.0, FadeEnd);
        return;
    }

    if (visited)
    {
        return;
    }

    float2 grid = float2(q - flatPixel(c, int2(0))) / float(c.tile.z);
    int2 corner = int2(floor(grid));
    float2 f = grid - float2(corner);
    int2 blocks = (c.area.zw + c.tile.z - 1) / c.tile.z;
    float4 sum = float4(0.0);
    float2 far = float2(0.0);
    for (int i = 0; i < 4; i++)
    {
        int2 step = int2(i & 1, i >> 1);
        int2 texel = flatPixel(c, clamp(corner + step, int2(0), blocks - 1));
        float away = cloudsDistanceOut[texel];
        float weight = away <= FadeEnd ? (step.x > 0 ? f.x : 1.0 - f.x) * (step.y > 0 ? f.y : 1.0 - f.y) + 1e-3 : 0.0;
        sum += cloudsOut[texel] * weight;
        far += float2(away, 1.0) * weight;
    }

    cloudsOut[q] = far.y > 0.0 ? sum / far.y : float4(0.0, 0.0, 0.0, 1.0);
    cloudsDistanceOut[q] = far.y > 0.0 ? far.x / far.y : FlatCovered;
}

static const uint SkyCloudDirections = 128;

groupshared float3 skyCloudSums[SkyCloudDirections][9];
groupshared float2 skyCloudThrough[SkyCloudDirections];

// Per View and direction of the sky light's lattice: rgb the clouds' change to the clear sky's radiance, a their
// transmittance (skyCloudsTraceMain), kept across Frames. After every View's, the same again as seen through the air in
// front of the clouds (behindAir), which only the reflections' bands take: the harmonics leave that air out.
[[vk::binding(17, 1)]] RWStructuredBuffer<float4> skyCloudSamples;

static const uint SkySteps = 24;           // the sky light's march: fixed steps through the layer, no fine ones
static const float SkyReach[3] = { 40.0, 200.0, 1000.0 }; // and three cone samples towards the light, not seven

// The clouds along a direction for the sky light, which L2 harmonics blur: trace()'s density and light, marched in
// SkySteps even steps with three cone samples, a few times cheaper; the sky-light test holds it to the cloud base the
// View shows. Fixed steps and selects, no early exit (#250).
float4 traceSky(CloudView c, float3 direction, out float distance)
{
    float2 span = layerSpan(c.layer.x, c.layer.y, direction);
    float2 seen = float2(0.0, 0.0);
    Atmosphere a = *atmosphere;
    AmbientLight light = ambientOut[view];
    float3 sky = shWhite(light.sh, float3(0.0, 0.0, 1.0));
    float3 below = shWhite(light.sh, float3(0.0, 0.0, -1.0));
    float3 sun = c.light.xyz;
    bool moon = c.light.w > 0.0;
    float cosTheta = dot(direction, sun);
    float extinction = c.medium.x;
    float dt = max(span.y - span.x, 0.0) / float(SkySteps);
    float3 luminance = float3(0.0);
    float transmittance = 1.0;
    for (uint s = 0; s < SkySteps; s++)
    {
        float t = span.x + ((float(s) + 0.5) * dt);
        float radius;
        float alt = altitudeAlong(direction.z, t, radius);
        float3 p = direction * t;
        float3 n;
        float height;
        float base = baseDensity(c, p, alt, n, height);
        float density = base > 0.0 ? erodedDensity(base, n, height) * saturate((FadeEnd - t) / (FadeEnd - FadeStart)) : 0.0;
        float sigma = max(density * extinction, 1e-6);
        float y = saturate((alt - c.layer.x) / max(c.layer.y - c.layer.x, 1.0));
        float sunCosZenith = (dot(p, sun) + ((ground() + a.radii.z) * sun.z)) / radius;
        bool shadow = sunCosZenith < 0.0 && radius * sqrt(max(0.0, 1.0 - (sunCosZenith * sunCosZenith))) <= ground();
        float3 sunlight = shadow ? float3(0.0) : (moon ? c.lightColour.rgb : transmittanceToSun(alt, sunCosZenith) * a.sun.y);
        float depth = 0.0;
        float last = 0.0;
        for (uint k = 0; k < 3; k++)
        {
            float3 q = p + (sun * SkyReach[k]);
            float r = length(float3(q.xy, q.z + ground() + a.radii.z));
            depth += coarseDensity(c, q, r - ground()) * extinction * (SkyReach[k] - last);
            last = SkyReach[k];
        }

        float scattered = 0.0;
        float ka = 1.0;
        float kb = 1.0;
        float kg = 1.0;
        for (uint o = 0; o < Octaves; o++)
        {
            scattered += kb * phase(cosTheta, kg) * exp(-depth * ka);
            ka *= OctaveExtinction;
            kb *= OctaveLight;
            kg *= OctavePhase;
        }

        float3 ambient = lerp(below, sky, y) * lerp(0.5, 1.0, y) * (0.35 + (0.65 * sqrt(saturate(1.0 - base))));
        float3 source = sigma * ((sunlight * scattered) + ambient);
        float segment = exp(-sigma * dt);
        luminance += density > 0.0 ? transmittance * ((source - (source * segment)) / sigma) : float3(0.0);
        seen += density > 0.0 ? float2(t, 1.0) * (transmittance * (1.0 - segment)) : float2(0.0, 0.0);
        transmittance *= density > 0.0 ? segment : 1.0;
    }

    distance = seen.x / max(seen.y, 1e-6);
    return seenFromHigh(c, float4(safe(luminance), transmittance));
}

// Clouds a distance along a direction as they look from the camera, with the air between: what it lets through of their
// light, and its own light in front of them, the share of the clear sky's that its share of the whole path's extinction
// gives. rgb: their change to the clear sky's radiance. The drawn clouds take both from the Aerial Perspective, which
// covers only what a View shows.
float3 behindAir(float4 cloud, float3 clear, float3 direction, float distance)
{
    float h = atmosphere->radii.z;
    float radius;
    float alt = altitudeAlong(direction.z, distance, radius);
    float3 whole = transmittanceToSun(h, direction.z);
    float3 beyond = transmittanceToSun(alt, ((direction.z * (ground() + h)) + distance) / radius);
    float3 front = saturate(whole / max(beyond, 1e-6));
    float3 air = clear * saturate((1.0 - front) / max(1.0 - whole, 1e-6));
    return (cloud.rgb * dot(front, float3(1.0 / 3.0))) - ((1.0 - cloud.a) * (clear - air));
}

// A direction of the sky light's lattice: point i of SkyCloudDirections over the upper hemisphere, equal areas.
float3 skyCloudDirection(uint i)
{
    float z = 1.0 - ((float(i) + 0.5) / float(SkyCloudDirections));
    float r = sqrt(max(0.0, 1.0 - (z * z)));
    float phi = float(i) * GoldenAngle;
    return float3(r * cos(phi), r * sin(phi), z);
}

// The clouds in the View's sky light, first half (N10b, docs/design/sky-ambient.md): one thread per direction of a
// 128-point lattice over the upper hemisphere that this Frame refreshes, in workgroups of 16. Each traces the clouds
// there as a pixel would and keeps, per View and direction, how they change the clear sky's radiance (their own light
// less what they hide of it) and their transmittance. The sky light changes slowly, so a Frame refreshes one direction
// in 8 (the push constant's mip is which, its pad 8), every one of them when the View's history restarts or the sun
// jumps (pad 1).
[shader("compute")]
[numthreads(16, 1, 1)]
void skyCloudsTraceMain(uint3 id : SV_DispatchThreadID)
{
    CloudView c = clouds[view];
    uint i = (id.x * pad) + mip;
    float3 d = skyCloudDirection(i);
    float distance;
    float4 cloud = traceSky(c, d, distance);
    float3 clear = skyViewLoad(d);
    skyCloudSamples[(view * SkyCloudDirections) + i] = float4(cloud.rgb - ((1.0 - cloud.a) * clear), cloud.a);
    skyCloudSamples[((MaxViews + view) * SkyCloudDirections) + i] = float4(behindAir(cloud, clear, d, distance), cloud.a);
}

// Adds every thread's sums into thread 0's, for skyCloudsMain.
void sumSkyClouds(uint t)
{
    for (uint stride = SkyCloudDirections / 2; stride > 0; stride /= 2)
    {
        if (t < stride)
        {
            for (uint j = 0; j < 9; j++)
            {
                skyCloudSums[t][j] += skyCloudSums[t + stride][j];
            }

            skyCloudThrough[t] += skyCloudThrough[t + stride];
        }

        GroupMemoryBarrierWithGroupSync();
    }
}

// The second half: one workgroup per View, one thread per direction, projects the kept changes as the atmosphere
// pass's skyAmbientMain projects the sky and adds them to the View's AmbientLight, which the trace phases read clear
// before this. The ground below the horizon follows: its direct light dims by the clouds' mean transmittance over the
// sky, cosine-weighted, and its sky light by the change. sh[0].w, the exposure's open light, stays the clear sky's (#248).
[shader("compute")]
[numthreads(128, 1, 1)]
void skyCloudsMain(uint3 thread : SV_GroupThreadID)
{
    uint t = thread.x;
    float3 d = skyCloudDirection(t);
    // A direction this Frame did not refresh was traced pre-exposed for an earlier Frame: rescaled by the exposure's
    // change, as the clouds' history is, and kept so. On a Frame that refreshes none, mip is pad, which no direction has.
    float4 kept = skyCloudSamples[(view * SkyCloudDirections) + t];
    if (pad > 1u && (t % pad) != mip)
    {
        kept.rgb *= clouds[view].medium.z;
        skyCloudSamples[(view * SkyCloudDirections) + t] = kept;
        skyCloudSamples[((MaxViews + view) * SkyCloudDirections) + t].rgb *= clouds[view].medium.z;
    }

    float3 change = kept.rgb;
    float4 cloud = float4(0.0, 0.0, 0.0, kept.a);
    float z = d.z;
    float basis[9];
    skyAmbientBasis(d, basis);
    for (uint j = 0; j < 9; j++)
    {
        skyCloudSums[t][j] = change * basis[j];
    }

    skyCloudThrough[t] = float2(cloud.a * z, z);
    GroupMemoryBarrierWithGroupSync();
    sumSkyClouds(t);
    if (t == 0)
    {
        Atmosphere a = *atmosphere;
        float solidAngle = 2.0 * Pi / float(SkyCloudDirections);
        float3 sh[9];
        for (uint j = 0; j < 9; j++)
        {
            sh[j] = skyCloudSums[0][j] * (SkyAmbientBand[j] * solidAngle);
        }

        float through = skyCloudThrough[0].x / max(skyCloudThrough[0].y, 1e-6);
        float3 ground = a.groundAlbedo.xyz * ((a.ambient.rgb * (through - 1.0)) + sh[0] + sh[2] + (2.0 * sh[6]));
        sh[0] += 0.5 * ground;
        sh[2] -= 0.5 * ground;
        AmbientLight light = ambientOut[view];
        for (uint j = 0; j < 9; j++)
        {
            float3 sum = light.sh[j].rgb + sh[j];
            float3 kept = float3(isnan(sum.x) ? 0.0 : sum.x, isnan(sum.y) ? 0.0 : sum.y, isnan(sum.z) ? 0.0 : sum.z);
            light.sh[j].rgb = clamp(kept, float3(-a.sun.z), float3(a.sun.z));
        }

        light.ground.rgb = max(light.ground.rgb + ground, float3(0.0));
        ambientOut[view] = light;
    }

    // Again by height and side, for reflections, which harmonics blur too much: each band's mean, and its first turn
    // around the horizon.
    GroupMemoryBarrierWithGroupSync();
    float2 side = d.xy / max(length(d.xy), 1e-4);
    for (uint band = 0; band < SkyBands; band++)
    {
        float3 share = skyCloudSamples[((MaxViews + view) * SkyCloudDirections) + t].rgb * (skyBand(band, z) / (SkyBandMean[band] * float(SkyCloudDirections)));
        skyCloudSums[t][band * 3u] = share;
        skyCloudSums[t][(band * 3u) + 1u] = share * (2.0 * side.x);
        skyCloudSums[t][(band * 3u) + 2u] = share * (2.0 * side.y);
    }

    GroupMemoryBarrierWithGroupSync();
    sumSkyClouds(t);
    if (t == 0)
    {
        float most = atmosphere->sun.z;
        for (uint j = 0; j < SkyBands * 3; j++)
        {
            float3 sum = skyCloudSums[0][j];
            float3 kept = float3(isnan(sum.x) ? 0.0 : sum.x, isnan(sum.y) ? 0.0 : sum.y, isnan(sum.z) ? 0.0 : sum.z);
            ambientOut[view].clouds[j] = float4(clamp(kept, float3(-most), float3(most)), 0.0);
        }
    }
}
