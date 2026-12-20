// Shared by atmosphere.slang and sky-objects.slang (CaelithasEngine.Rendering.Atmospheres.AtmospherePass): the
// records, push constants and bindings of the Atmosphere's pipeline layout, and the lookups both read. Units: metres;
// luminance leaves the passes pre-exposed (cd/m² times Exposure.Scale) and below FP16's maximum.
// Bruneton's transmittance mapping: BSD-3-Clause, (c) 2017 Eric Bruneton; see the notices shipped with
// CaelithasEngine.Procedural.

#include "sky-light.slang"

static const float Pi = 3.14159265358979;
static const uint TransmittanceWidth = 256;
static const uint TransmittanceHeight = 64;
static const uint TransmittanceSteps = 40;
static const uint MultiScatteringSize = 32;
static const uint MultiScatteringSteps = 20;
static const uint DirectionsPerAxis = 8;
static const uint SkyViewWidth = 192;
static const uint SkyViewHeight = 108;
static const uint SkyViewSteps = 30;
static const uint AerialSlices = 32;
static const uint AerialSteps = 2;
static const float AerialDistance = 128000.0;   // 32 slices of 4 km, squared towards the viewer
static const uint MaxViews = 8;                 // per-View tables are tiled: sky-view down, froxels across
static const uint SkyMips = 8;                  // the sky radiance image's mips: 192 x 108 down to 1 x 1

// One record in the frame slot's ring: an Atmosphere's medium, plus a View's camera when it is a View's record.
struct Atmosphere
{
    float4 rayleigh;        // xyz: scattering per metre at the ground; w: scale height in metres
    float4 mie;             // xyz: scattering per metre; w: scale height
    float4 mieAbsorption;   // xyz: absorption per metre; w: phase g
    float4 absorber;        // xyz: absorption per metre at the layer's peak
    float4 absorberLayer;   // x: peak altitude; y: half width (a tent)
    float4 groundAlbedo;    // xyz
    float4 radii;           // x: ground radius; y: top radius; z: the viewer's altitude above the ground
    float4 sun;             // x: the sun's zenith cosine at the viewer; y: its illuminance in lux times the exposure; z: the largest channel written (32768: room to blend below FP16's 65504)
    float4 localX;          // the viewer's local axes in the camera frame's axes: x towards the sun's azimuth
    float4 localY;
    float4 localZ;          // straight up
    float4 view0;           // rows of the rotation-only view matrix: frame axes to view axes
    float4 view1;
    float4 view2;
    float4 projection;      // x = f / aspect, y = f, z = near
    float4 area;            // the View's viewport: offset xy and size zw in pixels
    float4 ambient;         // rgb: the sun's and the moon's light on level ground over pi, after transmittance and
                            // pre-exposed; w: the night floor's radiance, pre-exposed (AtmospherePass.Prepare)
};

// A star or Glow Tile as GalaxySky writes it (CaelithasEngine.Universe.Galaxy.SkyObject): a direction along the
// Galaxy's axes, then log10 lux as a half in the low 16 bits, the colour index, and the kind.
struct Star
{
    float3 direction;
    uint packed;
};

// Sky Objects per View, in the frame slot's sky buffer (AtmospherePass.SkyRecord): everything is pre-exposed.
struct Sky
{
    float4* colours;        // 64 blackbody colours of unit luminance (BlackbodyColour), rgb
    Star* stars;
    uint starCount;
    float time;             // seconds, for twinkling; wraps every 600
    uint pad0;
    uint pad1;
    float4 sunDisc;         // x: sin of the sun's angular radius; y: its cos; z: 1 to draw it
    float4 sunCentre;       // rgb: the disc centre's luminance per channel, pre-exposed
    float4 limb;            // rgb: limb darkening exponents, I(mu) = I(1) mu^a
    float4 moon;            // xyz: unit direction to the moon in local axes; w: sin of its angular radius (0: no moon)
    float4 moonLight;       // x: sunlit scale; y: earthshine scale (both pre-exposed luminance per mu0 / (mu0 + mu)); z: cos of its angular radius
    float4 galaxyX;         // rows of the turn from Galaxy axes to local axes
    float4 galaxyY;
    float4 galaxyZ;
    float4 light;           // x: starlight multiplier; y: glow multiplier times GlowUnit (cd/m² per glow texel unit); z: twinkle at the zenith
    float4 visibility;      // Hecht's star threshold, c (1 + sqrt(k B))² lux: x, y: c and k at night; z, w: by day
    float4 sunSplat;        // rgb: the sun's whole illuminance, pre-exposed, for the splat of a sun under 3 pixels in radius
    float4 moonSplat;       // rgb: the moon's whole illuminance (sunlit and earthshine), pre-exposed, likewise
};

// One View's clouds this Frame (AtmospherePass.CloudRecord), in the frame slot's cloud ring: Views follow one another.
// Positions are in the View's local axes (atmosphere->localX/Y/Z: z up), relative to its camera, in metres.
struct CloudView
{
    float4 last0;           // rows of the turn from this Frame's local axes into the last Frame's view axes
    float4 last1;
    float4 last2;
    float4 lastProjection;  // x = f / aspect, y = f of the last Frame; z: 1 while the history holds this View; w: 1 to trace every pixel
    float4 move;            // xyz: the camera's move since the last Frame less the wind's advance, local axes; w: buffer scale (1/3)
    float4 noiseX;          // xyz: the noise's first horizontal axis in local axes; w: the camera along it, wrapped, metres
    float4 noiseY;          // xyz: the second; w: the camera along it
    float4 layer;           // x: base altitude; y: top altitude, metres; z: coverage; w: type
    float4 medium;          // x: extinction per metre; y: this Frame's Bayer index 0 to 15; z: Exposure.Scale now over last Frame's; w: 1 to draw clouds
    float4 light;           // xyz: unit direction to the light that casts the shadows (the sun or the moon), local axes; w: 1 for the moon
    float4 lightColour;     // rgb: the moon's illuminance, pre-exposed, when it casts (the sun's comes from the transmittance table);
                            // w: whole 16-Frame cycles the camera has held still, -1 while it moves or the history restarts
    int4 area;              // the View's area of the cloud buffer, inside its tile: offset xy, size zw, in buffer pixels
    int4 scene;             // the View's area of the Scene Target the buffer follows: offset xy, size zw, in pixels
    int4 tile;              // xy: where the View's tile starts in the cloud images (each View has its own, down them);
                            // z: 1 to trace the pixels a slow turn uncovers, 0 on a fast one; w: 1 while the camera
                            // turns or moves, when the history is clamped to the Frame's traced pixels
    float4 flat;            // x: 1 for the flat layer (CloudQuality.Flat), drawn here, 0 for the volumetric buffer; y: the
                            // flat layer's altitude, metres; z: the angle one Scene Target pixel spans, radians
};

[[vk::push_constant]] cbuffer Push
{
    Atmosphere* atmosphere; // this body's or this View's record
    Atmosphere* views;      // the first View's record: Views follow one another
    uint view;              // this View's index: its tile in the per-View tables
    uint viewCount;
    Sky* sky;               // the first View's Sky Objects record: Views follow one another
    AmbientLight* ambientOut; // the first View's sky light, which the sky-ambient pass writes: Views follow one another
    uint mip;               // the sky radiance mip skyMipMain writes
    uint pad;
    CloudView* clouds;      // the first View's clouds: Views follow one another
};

[[vk::binding(0, 0)]] [format("rgba32f")] RWTexture2D<float4> transmittanceOut;
[[vk::binding(1, 0)]] [format("rgba16f")] RWTexture2D<float4> multiScatteringOut;
[[vk::binding(2, 0)]] Sampler2D<float4> transmittanceTable;
[[vk::binding(3, 0)]] Sampler2D<float4> multiScatteringTable;
[[vk::binding(4, 0)]] [format("rgba16f")] RWTexture2D<float4> skyViewOut;
[[vk::binding(5, 0)]] [format("rgba16f")] RWTexture3D<float4> aerialOut;
[[vk::binding(6, 0)]] Sampler2D<float4> skyViewTable;
[[vk::binding(7, 0)]] Sampler3D<float4> aerialTable;
[[vk::binding(8, 0)]] Sampler2D<float> depthTarget;
[[vk::binding(9, 0)]] SamplerCube<float4> glowTable;   // Glow Tiles in GlowUnit cd/m², rgb
[[vk::binding(10, 0)]] [format("rgba16f")] RWTexture2DArray<float4> skyMipOut[SkyMips]; // the sky radiance image, a view per mip
[[vk::binding(11, 0)]] Sampler2DArray<float4> skyMips;  // the same, every mip, read with Load

// Set 1, the clouds (AtmospherePass.Clouds.cs, clouds.slang): one set per history parity. The sky composite, the sky
// objects and the trace read this Frame's cloud buffer through 0 and 1; clouds.slang declares the rest.
[[vk::binding(0, 1)]] Sampler2D<float4> cloudsTable;    // rgb: the clouds' pre-exposed luminance; a: the sky's transmittance through them
[[vk::binding(1, 1)]] Sampler2D<float> cloudsDistance;  // the transmittance-weighted distance to the clouds, metres
[[vk::binding(17, 1)]] Sampler2D<float4> flatTable;     // the flat layer's field over one weather tile: x the weather's coverage,
                                                        // yzw the shape volume at one height in three octaves; mipped, trilinear, repeat

// Where the Scene Target's pixel falls in the cloud buffer, in buffer pixels: buffer pixel q covers Scene Target pixels
// 3q to 3q + 2, its centre at 3q + 1.5. Clamped into the View's area, lo to hi (texel centres), so no tap reads the
// next View's tile.
float2 cloudsPoint(CloudView c, float2 pixel, out float2 lo, out float2 hi)
{
    lo = float2(c.area.xy) + 0.5;
    hi = float2(c.area.xy + c.area.zw) - 0.5;
    return clamp((pixel * c.move.w) + float2(c.tile.xy), lo, hi);
}

// The clouds over the Scene Target's pixel, one bilinear tap of the cloud buffer, and their distance; transmittance 1
// and no light where the View draws none. For the sky objects, which read the transmittance at a point, and to decide
// whether a surface pixel needs cloudsSharpAt.
float4 cloudsAt(float2 pixel, out float distance)
{
    CloudView c = clouds[view];
    if (c.medium.w == 0.0)
    {
        distance = 0.0;
        return float4(0.0, 0.0, 0.0, 1.0);
    }

    if (c.flat.x > 0.0)
    {
        return flatCloudsAtPixel(c, pixel, distance);
    }

    uint width;
    uint height;
    cloudsTable.GetDimensions(width, height);
    float2 lo;
    float2 hi;
    float2 uv = cloudsPoint(c, pixel, lo, hi) / float2(width, height);
    distance = cloudsDistance.SampleLevel(uv, 0);
    return cloudsTable.SampleLevel(uv, 0);
}

// The clouds over the Scene Target's pixel, upsampled from the cloud buffer by Catmull-Rom from five bilinear taps
// (Jimenez 2016), clamped to the 2 x 2 texels around the point so the lobes never ring around a bright rim
// (docs/research/nature-cumulus-cauliflower.md): one bilinear tap magnifies the buffer's near-binary edges 3 times
// into stair-steps (#249). The distance stays one bilinear tap.
float4 cloudsSharpAt(float2 pixel, out float distance)
{
    CloudView c = clouds[view];
    if (c.medium.w == 0.0)
    {
        distance = 0.0;
        return float4(0.0, 0.0, 0.0, 1.0);
    }

    if (c.flat.x > 0.0)
    {
        return flatCloudsAtPixel(c, pixel, distance);
    }

    uint width;
    uint height;
    cloudsTable.GetDimensions(width, height);
    float2 size = float2(width, height);
    float2 lo;
    float2 hi;
    float2 at = cloudsPoint(c, pixel, lo, hi);
    distance = cloudsDistance.SampleLevel(at / size, 0);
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
    float4 sum = (cloudsTable.SampleLevel(float2(tc12.x, tc0.y), 0) * (w12.x * w0.y))
        + (cloudsTable.SampleLevel(float2(tc0.x, tc12.y), 0) * (w0.x * w12.y))
        + (cloudsTable.SampleLevel(tc12, 0) * (w12.x * w12.y))
        + (cloudsTable.SampleLevel(float2(tc3.x, tc12.y), 0) * (w3.x * w12.y))
        + (cloudsTable.SampleLevel(float2(tc12.x, tc3.y), 0) * (w12.x * w3.y));
    float total = (w12.x * w0.y) + (w0.x * w12.y) + (w12.x * w12.y) + (w3.x * w12.y) + (w12.x * w3.y);
    float4 value = sum / total;

    float2 near = clamp(centre, lo, hi);
    float2 far = clamp(centre + 1.0, lo, hi);
    float4 a = cloudsTable.SampleLevel(near / size, 0);
    float4 b = cloudsTable.SampleLevel(float2(far.x, near.y) / size, 0);
    float4 d = cloudsTable.SampleLevel(float2(near.x, far.y) / size, 0);
    float4 e = cloudsTable.SampleLevel(far / size, 0);
    return clamp(value, min(min(a, b), min(d, e)), max(max(a, b), max(d, e)));
}

// Bruneton's rule: texel i of n holds unit value i / (n - 1).
float fromUnit(float x, float n) { return (0.5 / n) + (x * (1.0 - (1.0 / n))); }
float toUnit(float u, float n) { return (u - (0.5 / n)) / (1.0 - (1.0 / n)); }

float ground() { return atmosphere->radii.x; }
float top() { return atmosphere->radii.y; }
float thickness() { return atmosphere->radii.y - atmosphere->radii.x; }

// The distance from altitude h along a ray of zenith cosine mu to where it leaves the top, from inside.
float distanceToTop(float h, float mu)
{
    float r = ground() + h;
    float inside = (thickness() - h) * (top() + r);
    return max(0.0, (-r * mu) + sqrt(max(0.0, (r * r * mu * mu) + inside)));
}

// Where a ray from altitude h at zenith cosine mu meets the ground; -1 when it misses.
float distanceToGround(float h, float mu)
{
    float r = ground() + h;
    float rho2 = h * ((2.0 * ground()) + h);
    float discriminant = (r * r * mu * mu) - rho2;
    if (mu >= 0.0 || discriminant < 0.0)
    {
        return -1.0;
    }

    // rho2 / (-r mu + sqrt(disc)) is the nearer root without cancelling.
    return rho2 / max((-r * mu) + sqrt(discriminant), 1e-6);
}

// The sun in local axes, from its zenith cosine: local x points at its azimuth.
float3 sunAt(float sunCosZenith)
{
    return float3(sqrt(max(0.0, 1.0 - (sunCosZenith * sunCosZenith))), 0.0, sunCosZenith);
}

float2 transmittanceUv(float h, float mu)
{
    float b = ground();
    float horizon = sqrt(thickness() * (top() + b));
    float rho = sqrt(max(0.0, h * ((2.0 * b) + h)));
    float d = distanceToTop(h, mu);
    float dMin = thickness() - h;
    float dMax = rho + horizon;
    return float2(fromUnit(saturate((d - dMin) / max(dMax - dMin, 1e-3)), TransmittanceWidth), fromUnit(saturate(rho / horizon), TransmittanceHeight));
}

// Bilinear by hand, as AtmosphereReference.SampleTransmittance does: Vulkan does not require linear filtering of
// RGBA32F, and lavapipe offering it would hide a device without it (docs/research/sky-rendering.md).
float3 transmittanceToSun(float h, float sunCosZenith)
{
    float2 uv = transmittanceUv(h, sunCosZenith);
    float2 texel = clamp((uv * float2(TransmittanceWidth, TransmittanceHeight)) - 0.5, float2(0.0), float2(TransmittanceWidth - 1, TransmittanceHeight - 1));
    int2 low = int2(floor(texel));
    int2 high = min(low + 1, int2(TransmittanceWidth - 1, TransmittanceHeight - 1));
    float2 f = texel - float2(low);
    float3 upper = lerp(transmittanceTable.Load(int3(low, 0)).rgb, transmittanceTable.Load(int3(high.x, low.y, 0)).rgb, f.x);
    float3 lower = lerp(transmittanceTable.Load(int3(low.x, high.y, 0)).rgb, transmittanceTable.Load(int3(high, 0)).rgb, f.x);
    return lerp(upper, lower, f.y);
}

// A value safe to write into FP16: scaled down to the largest value written, keeping its hue. NaN becomes 0 and
// infinity a finite value first, so the scale never multiplies infinity by 0 and an infinite channel ends at the cap.
float3 safe(float3 value)
{
    float3 v = float3(isnan(value.x) ? 0.0 : value.x, isnan(value.y) ? 0.0 : value.y, isnan(value.z) ? 0.0 : value.z);
    v = clamp(v, float3(0.0), float3(3.0e38));
    float brightest = max(v.x, max(v.y, v.z));
    return v * min(1.0, atmosphere->sun.z / max(brightest, 1e-30));
}

// The View's ray through pixel uv (0 to 1 across its area), in view axes, not normalised: z = -1.
float3 viewRay(float2 uv)
{
    float2 ndc = (uv * 2.0) - 1.0;
    float4 projection = atmosphere->projection;
    return float3(ndc.x / projection.x, -ndc.y / projection.y, -1.0);
}

float3 viewToLocal(float3 v)
{
    Atmosphere a = *atmosphere;
    float3 frame = (v.x * a.view0.xyz) + (v.y * a.view1.xyz) + (v.z * a.view2.xyz);
    return float3(dot(frame, a.localX.xyz), dot(frame, a.localY.xyz), dot(frame, a.localZ.xyz));
}

bool coveredByLaterView(float2 pixel)
{
    for (uint i = view + 1; i < viewCount; i++)
    {
        float4 area = views[i].area;
        if (all(pixel >= area.xy) && all(pixel < area.xy + area.zw))
        {
            return true;
        }
    }

    return false;
}

// The sky-view table's coordinates of a local direction from the View's altitude, 0 to 1 across its tile.
float2 skyViewCoordinates(float3 direction)
{
    Atmosphere a = *atmosphere;
    float h = a.radii.z;
    float b = a.radii.x;
    float r = b + h;
    float beta = acos(clamp(sqrt(max(0.0, h * ((2.0 * b) + h))) / r, -1.0, 1.0));
    float zenithHorizonAngle = Pi - beta;
    float zenith = acos(clamp(direction.z, -1.0, 1.0));
    float y = zenith < zenithHorizonAngle
        ? 0.5 * (1.0 - sqrt(max(0.0, 1.0 - (zenith / zenithHorizonAngle))))
        : 0.5 + (0.5 * sqrt(min(1.0, (zenith - zenithHorizonAngle) / beta)));
    float flat = length(direction.xy);
    float cosAzimuth = flat > 1e-6 ? direction.x / flat : 1.0;
    float x = sqrt(saturate(0.5 - (0.5 * cosAzimuth)));
    return float2(fromUnit(x, SkyViewWidth), fromUnit(y, SkyViewHeight));
}

// The sky-view table's luminance in a local direction from the View's altitude, pre-exposed: the sky behind
// everything, as the composite draws it.
float3 skyViewAt(float3 direction)
{
    float2 tile = skyViewCoordinates(direction);
    return skyViewTable.SampleLevel(float2(tile.x, (view + tile.y) / MaxViews), 0).rgb;
}

static const float GoldenAngle = 2.39996322972865332;

// The View's sky-view table at a local direction, bilinear by hand, for the atmosphere and clouds passes, which hold it
// as a storage image.
float3 skyViewLoad(float3 direction)
{
    float2 texel = (skyViewCoordinates(direction) * float2(SkyViewWidth, SkyViewHeight)) - 0.5;
    float2 low = floor(texel);
    float2 f = texel - low;
    int2 a = clamp(int2(low), int2(0), int2(SkyViewWidth - 1, SkyViewHeight - 1));
    int2 b = clamp(int2(low) + 1, int2(0), int2(SkyViewWidth - 1, SkyViewHeight - 1));
    uint row = view * SkyViewHeight;
    float3 top = lerp(skyViewOut[uint2(a.x, row + a.y)].rgb, skyViewOut[uint2(b.x, row + a.y)].rgb, f.x);
    float3 bottom = lerp(skyViewOut[uint2(a.x, row + b.y)].rgb, skyViewOut[uint2(b.x, row + b.y)].rgb, f.x);
    return lerp(top, bottom, f.y);
}

// The basis without its constants, in sky-light.slang's order, and each band's A_l / pi times Y_lm's constant squared.
void skyAmbientBasis(float3 d, out float basis[9])
{
    basis[0] = 1.0;
    basis[1] = d.y;
    basis[2] = d.z;
    basis[3] = d.x;
    basis[4] = d.x * d.y;
    basis[5] = d.y * d.z;
    basis[6] = (3.0 * d.z * d.z) - 1.0;
    basis[7] = d.x * d.z;
    basis[8] = (d.x * d.x) - (d.y * d.y);
}

static const float SkyAmbientBand[9] = {
    0.0795774715, 0.1591549431, 0.1591549431, 0.1591549431, 0.2984155183, 0.2984155183, 0.0248679597, 0.2984155183, 0.0746038796 };

// The low cloud layer's constants and helpers, for the clouds pass (clouds.slang) and the flat layer below.
static const float ShapeTile = 4800.0;      // metres per repeat of the 128³ shape volume
static const float WeatherTile = 38400.0;   // of the 256² weather noise: a multiple of both, the noise origin's wrap
static const float FadeStart = 30000.0;     // clouds fade out between these distances, where the march is coarse and
static const float FadeEnd = 60000.0;       // the Aerial Perspective hides them
static const float Core = 3.0;              // density scale: the shape's remap peaks near a third
static const float MaskBelow = 0.05;        // the weather patch's mask grades from 1 - coverage - MaskBelow ...
static const float MaskAbove = 0.35;        // ... to 1 - coverage + MaskAbove, so it reaches 1 only towards a patch's middle
static const float ProfileCap = 0.85;       // the most of the shape the profile keeps below overcast: at 1 clouds were boxes
static const float CoverageWidening = 1.3;  // widens the threshold where the coverage is partial; tuned to the Gpu coverage test
static const float VerticalStretch = 2.0;   // how much faster the shape varies with height than across

float remap(float v, float low, float high, float toLow, float toHigh)
{
    return toLow + (saturate((v - low) / max(high - low, 1e-5)) * (toHigh - toLow));
}

// Where a ray from the View's altitude h, zenith cosine mu, meets the sphere at altitude alt: the near root in x and
// the far one in y, both -1 when it misses. In altitude form, as atmosphere.slang, for float radii.
float2 shellHits(float h, float mu, float alt)
{
    float r = ground() + h;
    float b = r * mu;
    float c = (h - alt) * ((2.0 * ground()) + h + alt);
    float discriminant = (b * b) - c;
    if (discriminant < 0.0)
    {
        return float2(-1.0);
    }

    float s = sqrt(discriminant);
    return float2(-b - s, -b + s);
}

// The flat layer (CloudQuality.Flat, N10b): one shell at c.flat.y, its density from the baked field, read at the mip
// its footprint asks for, so the horizon does not alias (#249). Its thickness follows the type, as the volumetric
// layer's tops do; it is lit by the light that casts the shadows through a slab's self-shadow and a forward lobe, and by
// the sky above.
static const float FlatThickness = 0.5;     // the share of the layer a flat cloud stands for, at type 1; a third of it at 0
static const float FlatTexels = 1024.0;     // the field's side over one weather tile
static const float FlatSliceAltitude = 1500.0; // where the bake reads the shape volume
static const float FlatWidening = 2.0;
static const float FlatOvercast = 8.0;
static const float FlatG = 0.85;
static const float FlatCap = 0.65;          // as ProfileCap, lower: the shape carves lobes and gaps into a patch's middle, not a filled blob
static const float FlatSkin = 0.5;
static const float FlatErosion = 0.55;      // how deep the finer octaves eat into a flat cloud's body at its rim
static const float FlatWarp = 400.0;        // metres the finer octaves bend the outline by         // the density's power at the outline: a crisp skin, the thin rims kept wispy by the opacity's ramp           // the mean forward scattering of a cloud droplet, for the two-stream transmission      // the coverage's power at which a flat layer closes into overcast: later than a volumetric one's 4     // as CoverageWidening, for a flat cloud, which no height carves: tuned to the Gpu coverage test

// A flat cloud from the field: x its opacity's density, crisp at the skin and wispy where thin, as densityAt grades a
// cloud at its middle height with the shape's three octaves as lobes; y the share of the cloud's thickness the column
// holds there, deeper in its cores, so the light follows the shape.
float2 flatDensity(float4 layer, float4 field)
{
    float coverage = layer.z + (FlatWidening * layer.z * (1.0 - layer.z));
    float overcast = pow(layer.z, FlatOvercast);
    float local = lerp(smoothstep(1.0 - coverage - MaskBelow, 1.0 - coverage + MaskAbove, field.x), 1.0, overcast) * smoothstep(0.0, 0.05, layer.z);
    float cap = lerp(FlatCap, 1.0, overcast);
    // The coarse octave sets each cloud's body; the finer two then eat into it as the volumetric layer's detail erodes
    // its edges, cutting the thin rims into lobes and wisps while the cores, dense well past the erosion, stay whole.
    float body = remap(field.y, 1.0 - (cap * local), 1.0, 0.0, 1.0) * local;
    float fine = dot(field.zw, float2(0.6, 0.4));
    float raw = remap(body, fine * FlatErosion, 1.0, 0.0, 1.0) * saturate(body * 4.0);
    float density = saturate(raw * Core);
    return float2(pow(density, FlatSkin), saturate(raw * 2.5));
}

// How thick a flat cloud is, metres, by the layer's type.
float flatThickness(CloudView c)
{
    return (c.layer.y - c.layer.x) * FlatThickness * lerp(0.35, 1.0, c.layer.w);
}

// The field at a point of the noise plane, at a footprint of `footprint` metres.
// The field at a point of the noise plane, at a footprint of `footprint` metres. The finer octaves at the point warp
// where the coverage and the coarse octave are read, so a cloud's silhouette bends into lobes instead of tracing the
// coarse noise's smooth contour; both taps take the footprint's mip, so far away the warp averages out, not aliases.
float4 flatFieldAt(float2 n, float footprint)
{
    float lod = log2(max(footprint * FlatTexels / WeatherTile, 1.0));
    float4 here = flatTable.SampleLevel(n / WeatherTile, lod);
    float2 warp = (here.zw - 0.5) * FlatWarp;
    float4 bent = flatTable.SampleLevel((n + warp) / WeatherTile, lod);
    return float4(bent.xy, here.zw);
}

// The flat clouds along a direction (local axes) from the View: pre-exposed luminance and transmittance, and the
// distance to the shell; clear where the ray misses it or runs past FadeEnd. footprint: the angle the ray stands for.
float4 flatClouds(CloudView c, float3 direction, float footprint, out float distance)
{
    Atmosphere a = *atmosphere;
    float h = a.radii.z;
    float altitude = c.flat.y;
    float2 hits = shellHits(h, direction.z, altitude);
    float t = h < altitude ? hits.y : hits.x;
    bool hit = t > 0.0 && (h < altitude ? direction.z > 0.0 : true);
    distance = hit ? t : 0.0;
    float3 p = direction * max(t, 0.0);
    float2 n = float2(dot(p, c.noiseX.xyz) + c.noiseX.w, dot(p, c.noiseY.xyz) + c.noiseY.w);
    float slant = max(abs(direction.z), 0.05);
    float2 cloud = flatDensity(c.layer, flatFieldAt(n, max(t, 1.0) * footprint / slant));
    float fade = saturate((FadeEnd - t) / (FadeEnd - FadeStart));
    float d = cloud.x * fade;
    float thick = flatThickness(c);
    float column = cloud.y * fade * c.medium.x * thick;
    float depth = column / slant;
    float through = hit ? lerp(1.0, exp(-depth), smoothstep(0.0, 0.5, d)) : 1.0;

    // Light: what the slab lets through of the light that casts the shadows, diffusely as two-stream theory has it for
    // a forward-scattering cloud, so thick middles darken and thin edges stay bright; a forward lobe the single
    // scattering keeps near the light; and the sky's light from above.
    float3 light = c.light.xyz;
    bool moon = c.light.w > 0.0;
    float radius = ground() + h;
    float sunCosZenith = (dot(p, light) + (radius * light.z)) / max(length(float3(p.xy, p.z + radius)), 1.0);
    float3 sunlight = moon ? c.lightColour.rgb : transmittanceToSun(altitude, sunCosZenith) * a.sun.y;
    float cosTheta = dot(direction, light);
    float g2 = 0.36;
    float forward = (1.0 - g2) / (4.0 * Pi * pow(1.0 + g2 - (1.2 * cosTheta), 1.5));
    float sunDepth = column / max(light.z, 0.1);
    float diffuse = 1.0 / (1.0 + (0.75 * (1.0 - FlatG) * sunDepth));
    AmbientLight sky = ambientOut[view];
    float3 above = shWhite(sky.sh, float3(0.0, 0.0, 1.0));
    float3 shown = (sunlight * ((diffuse / Pi) + (forward * exp(-sunDepth)))) + (0.5 * above);
    return float4(hit ? safe(shown * (1.0 - through)) : float3(0.0), through);
}

// The flat clouds over the Scene Target's pixel, for the composite and the sky objects.
float4 flatCloudsAtPixel(CloudView c, float2 pixel, out float distance)
{
    Atmosphere a = *atmosphere;
    float2 uv = (pixel - a.area.xy) / a.area.zw;
    return flatClouds(c, normalize(viewToLocal(viewRay(uv))), c.flat.z, distance);
}
