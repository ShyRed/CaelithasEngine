// The Atmosphere (CaelithasEngine.Rendering.Atmospheres.AtmospherePass): Hillaire 2020's tables on the GPU, then the
// sky and aerial perspective over the drawn scene. Every table follows CaelithasEngine.Procedural's
// AtmosphereReference, which documents each layout, parametrisation and unit; the GPU tables are tested against it.
// The table parametrisations follow Hillaire's reference code (MIT, (c) 2020 Epic Games, Inc.) and Bruneton's
// transmittance mapping (BSD-3-Clause, (c) 2017 Eric Bruneton); see the notices shipped with CaelithasEngine.Procedural.
//
// Units: metres. Geometry near the ground is written in altitude form, (r - b)(r + b) rather than r² - b², because a
// float radius only resolves half a metre. Luminance leaves this file pre-exposed (cd/m² times Exposure.Scale) and
// clamped below FP16's maximum.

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
};

[[vk::push_constant]] cbuffer Push
{
    Atmosphere* atmosphere; // this body's or this View's record
    Atmosphere* views;      // the first View's record: Views follow one another
    uint view;              // this View's index: its tile in the per-View tables
    uint viewCount;
    uint pad0;
    uint pad1;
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

// Bruneton's rule: texel i of n holds unit value i / (n - 1).
float fromUnit(float x, float n) { return (0.5 / n) + (x * (1.0 - (1.0 / n))); }
float toUnit(float u, float n) { return (u - (0.5 / n)) / (1.0 - (1.0 / n)); }

float ground() { return atmosphere->radii.x; }
float top() { return atmosphere->radii.y; }
float thickness() { return atmosphere->radii.y - atmosphere->radii.x; }

struct Medium
{
    float3 rayleigh;
    float3 mie;
    float3 scattering;
    float3 extinction;
};

Medium mediumAt(float altitude)
{
    Atmosphere a = *atmosphere;
    float h = max(altitude, 0.0);
    float rayleighDensity = exp(-h / a.rayleigh.w);
    float mieDensity = exp(-h / a.mie.w);
    float absorberDensity = max(0.0, 1.0 - (abs(h - a.absorberLayer.x) / a.absorberLayer.y));
    Medium m;
    m.rayleigh = a.rayleigh.xyz * rayleighDensity;
    m.mie = a.mie.xyz * mieDensity;
    m.scattering = m.rayleigh + m.mie;
    m.extinction = m.rayleigh + m.mie + (a.mieAbsorption.xyz * mieDensity) + (a.absorber.xyz * absorberDensity);
    return m;
}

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

// The altitude a distance t along a ray from altitude h at zenith cosine mu, and its radius.
float altitudeAt(float h, float mu, float t, out float radius)
{
    float r = ground() + h;
    float grown = t * (t + (2.0 * r * mu));
    radius = sqrt(max(0.0, (r * r) + grown));
    return ((h * ((2.0 * ground()) + h)) + grown) / (radius + ground());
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

float3 multiScatteringAt(float h, float sunCosZenith)
{
    float2 uv = float2(fromUnit(saturate((sunCosZenith * 0.5) + 0.5), MultiScatteringSize), fromUnit(saturate(h / thickness()), MultiScatteringSize));
    return multiScatteringTable.SampleLevel(uv, 0).rgb;
}

float cornetteShanks(float g, float cosTheta)
{
    float g2 = g * g;
    float k = 3.0 / (8.0 * Pi) * (1.0 - g2) / (2.0 + g2);
    float denominator = 1.0 + g2 - (2.0 * g * cosTheta);
    return k * (1.0 + (cosTheta * cosTheta)) / (denominator * sqrt(denominator));
}

float3 overSegment(float3 source, float3 extinction, float3 segment, float dt)
{
    return float3(
        extinction.x > 0.0 ? (source.x - (source.x * segment.x)) / extinction.x : source.x * dt,
        extinction.y > 0.0 ? (source.y - (source.y * segment.y)) / extinction.y : source.y * dt,
        extinction.z > 0.0 ? (source.z - (source.z * segment.z)) / extinction.z : source.z * dt);
}

// One ray through the Atmosphere, as AtmosphereReference's Ray: from altitude h at zenith cosine mu, in local axes
// whose z is up at the ray's start and whose x-z half-plane holds the sun.
struct Ray
{
    float h;
    float mu;
    float3 start;           // the start in local axes, z = radius
    float3 direction;
    float3 sun;
    float rayleighPhase;
    float miePhase;
    bool isotropic;
    float illuminance;
    float3 luminance;
    float3 fraction;
    float3 throughput;

    [mutating]
    void scatter(float t, float dt)
    {
        float radius;
        float altitude = altitudeAt(h, mu, t, radius);
        Medium m = mediumAt(altitude);
        float3 segment = exp(-m.extinction * dt);
        float sunCosZenith = (dot(start, sun) + (t * dot(direction, sun))) / radius;
        float3 phaseTimesScattering = isotropic
            ? m.scattering / (4.0 * Pi)
            : (m.rayleigh * rayleighPhase) + (m.mie * miePhase);
        bool shadow = sunCosZenith < 0.0 && radius * sqrt(max(0.0, 1.0 - (sunCosZenith * sunCosZenith))) <= ground();
        float3 direct = shadow ? float3(0.0) : transmittanceToSun(altitude, sunCosZenith) * phaseTimesScattering;
        // The multi-scattering table's own march (isotropic) adds no multiple term: it is the table being built.
        float3 multiple = isotropic ? float3(0.0) : multiScatteringAt(altitude, sunCosZenith) * m.scattering;
        float3 source = (direct + multiple) * illuminance;
        luminance += throughput * overSegment(source, m.extinction, segment, dt);
        fraction += throughput * overSegment(m.scattering, m.extinction, segment, dt);
        throughput *= segment;
    }
};

Ray startRay(float h, float3 direction, float3 sun, bool isotropic, float illuminance)
{
    Ray ray;
    ray.h = h;
    ray.mu = direction.z;
    ray.start = float3(0.0, 0.0, ground() + h);
    ray.direction = direction;
    ray.sun = sun;
    float cosTheta = dot(sun, direction);
    ray.rayleighPhase = 3.0 / (16.0 * Pi) * (1.0 + (cosTheta * cosTheta));
    ray.miePhase = cornetteShanks(atmosphere->mieAbsorption.w, cosTheta);
    ray.isotropic = isotropic;
    ray.illuminance = illuminance;
    ray.luminance = float3(0.0);
    ray.fraction = float3(0.0);
    ray.throughput = float3(1.0);
    return ray;
}

// Segment s of n along a ray of the given length: ends at length (s / n)², sampled at its middle.
void segmentOf(float length, uint s, uint n, out float t, out float dt)
{
    float start = float(s) / float(n);
    float end = float(s + 1) / float(n);
    float t0 = length * start * start;
    float t1 = length * end * end;
    t = 0.5 * (t0 + t1);
    dt = t1 - t0;
}

// Marches to the ground or the top; returns whether it met the ground.
bool march(inout Ray ray, uint steps)
{
    float toGround = distanceToGround(ray.h, ray.mu);
    bool hitsGround = toGround >= 0.0;
    float length = hitsGround ? toGround : distanceToTop(ray.h, ray.mu);
    for (uint s = 0; s < steps; s++)
    {
        float t;
        float dt;
        segmentOf(length, s, steps, t, dt);
        ray.scatter(t, dt);
    }

    return hitsGround;
}

float3 sunAt(float sunCosZenith)
{
    return float3(sqrt(max(0.0, 1.0 - (sunCosZenith * sunCosZenith))), 0.0, sunCosZenith);
}

// Transmittance, 256 x 64: from a point to the top, Bruneton's mapping.
[shader("compute")]
[numthreads(8, 8, 1)]
void transmittanceMain(uint3 id : SV_DispatchThreadID)
{
    float b = ground();
    float horizon = sqrt(thickness() * (top() + b));
    float rho = horizon * toUnit((id.y + 0.5) / TransmittanceHeight, TransmittanceHeight);
    float h = (rho * rho) / (sqrt((rho * rho) + (b * b)) + b);
    float r = b + h;
    float dMin = thickness() - h;
    float dMax = rho + horizon;
    float d = dMin + (toUnit((id.x + 0.5) / TransmittanceWidth, TransmittanceWidth) * (dMax - dMin));
    float mu = d == 0.0 ? 1.0 : clamp(((horizon * horizon) - (rho * rho) - (d * d)) / (2.0 * r * d), -1.0, 1.0);

    float length = distanceToTop(h, mu);
    float3 depth = float3(0.0);
    for (uint s = 0; s < TransmittanceSteps; s++)
    {
        float t;
        float dt;
        segmentOf(length, s, TransmittanceSteps, t, dt);
        float radius;
        depth += mediumAt(altitudeAt(h, mu, t, radius)).extinction * dt;
    }

    transmittanceOut[id.xy] = float4(exp(-depth), 1.0);
}

// Multi-scattering, 32 x 32: Psi_ms per lux of sun, 64 directions of 20 segments, the ground bouncing light once.
[shader("compute")]
[numthreads(8, 8, 1)]
void multiScatteringMain(uint3 id : SV_DispatchThreadID)
{
    float h = toUnit((id.y + 0.5) / MultiScatteringSize, MultiScatteringSize) * thickness();
    float sunCosZenith = (2.0 * toUnit((id.x + 0.5) / MultiScatteringSize, MultiScatteringSize)) - 1.0;
    float3 sun = sunAt(sunCosZenith);
    float3 secondOrder = float3(0.0);
    float3 transfer = float3(0.0);
    for (uint i = 0; i < DirectionsPerAxis; i++)
    {
        float theta = 2.0 * Pi * (i + 0.5) / DirectionsPerAxis;
        for (uint j = 0; j < DirectionsPerAxis; j++)
        {
            float cosPhi = 1.0 - (2.0 * (j + 0.5) / DirectionsPerAxis);
            float sinPhi = sqrt(max(0.0, 1.0 - (cosPhi * cosPhi)));
            float3 direction = float3(cos(theta) * sinPhi, sin(theta) * sinPhi, cosPhi);
            Ray ray = startRay(h, direction, sun, true, 1.0);
            if (march(ray, MultiScatteringSteps))
            {
                // Sunlight reaching the ground, reflected evenly (Lambert) towards the start.
                float toGround = distanceToGround(h, ray.mu);
                float3 point = ray.start + (direction * toGround);
                float groundCos = dot(point, sun) / ground();
                float3 lit = transmittanceToSun(0.0, groundCos) * (max(0.0, groundCos) / Pi);
                ray.luminance += ray.throughput * lit * atmosphere->groundAlbedo.xyz;
            }

            secondOrder += ray.luminance;
            transfer += ray.fraction;
        }
    }

    secondOrder /= float(DirectionsPerAxis * DirectionsPerAxis);
    transfer /= float(DirectionsPerAxis * DirectionsPerAxis);
    multiScatteringOut[id.xy] = float4(secondOrder / (1.0 - min(transfer, float3(0.999))), 1.0);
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

// A transmittance safe to write and blend with: NaN becomes 1 (clear air), anything else 0 to 1.
float safeTransmittance(float t)
{
    return isnan(t) ? 1.0 : saturate(t);
}

// Sky-view, 192 x 108 per View: sky luminance for the View's altitude and sun, pre-exposed. Tile `view`, downwards.
[shader("compute")]
[numthreads(8, 8, 1)]
void skyViewMain(uint3 id : SV_DispatchThreadID)
{
    if (id.y >= SkyViewHeight)
    {
        return;
    }

    float h = atmosphere->radii.z;
    float b = ground();
    float r = b + h;
    float beta = acos(clamp(sqrt(max(0.0, h * ((2.0 * b) + h))) / r, -1.0, 1.0));
    float zenithHorizonAngle = Pi - beta;
    float y = toUnit((id.y + 0.5) / SkyViewHeight, SkyViewHeight);
    float zenith;
    if (y < 0.5)
    {
        float below = 1.0 - (2.0 * y);
        zenith = zenithHorizonAngle * (1.0 - (below * below));
    }
    else
    {
        float coord = (2.0 * y) - 1.0;
        zenith = zenithHorizonAngle + (beta * coord * coord);
    }

    float x = toUnit((id.x + 0.5) / SkyViewWidth, SkyViewWidth);
    float cosAzimuth = 1.0 - (2.0 * x * x);
    float sinZenith = sin(zenith);
    float3 direction = float3(sinZenith * cosAzimuth, sinZenith * sqrt(max(0.0, 1.0 - (cosAzimuth * cosAzimuth))), cos(zenith));
    float3 luminance = float3(0.0);
    if (h <= thickness())
    {
        Ray ray = startRay(h, direction, sunAt(atmosphere->sun.x), false, atmosphere->sun.y);
        march(ray, SkyViewSteps);
        luminance = ray.luminance;
    }
    else
    {
        // Above the top: start where the ray enters, or see nothing.
        float discriminant = (r * r * ((direction.z * direction.z) - 1.0)) + (top() * top());
        if (direction.z < 0.0 && discriminant >= 0.0)
        {
            float t0 = (-r * direction.z) - sqrt(discriminant);
            float3 entry = float3(0.0, 0.0, r) + (direction * t0);
            float3 up = normalize(entry);
            float3 sun = sunAt(atmosphere->sun.x);

            // The local axes at the entry: z up there, the sun's azimuth on x.
            float3 sunFlat = sun - (up * dot(sun, up));
            float3 xAxis = dot(sunFlat, sunFlat) > 1e-12 ? normalize(sunFlat) : normalize(cross(up, float3(0.0, 1.0, 0.0)));
            float3 yAxis = cross(up, xAxis);
            Ray ray = startRay(thickness(), float3(dot(direction, xAxis), dot(direction, yAxis), dot(direction, up)), sunAt(dot(sun, up)), false, atmosphere->sun.y);
            march(ray, SkyViewSteps);
            luminance = ray.luminance;
        }
    }

    skyViewOut[uint2(id.x, (view * SkyViewHeight) + id.y)] = float4(safe(luminance), 1.0);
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

float aerialSliceDistance(uint k)
{
    float w = (k + 0.5) / AerialSlices;
    return AerialDistance * w * w;
}

// Aerial perspective, 32³ per View: one thread per column marches all 32 slices, each from the last, as
// AtmosphereReference.AerialPerspective does. Tile `view`, across.
[shader("compute")]
[numthreads(8, 8, 1)]
void aerialMain(uint3 id : SV_DispatchThreadID)
{
    float3 direction = normalize(viewToLocal(viewRay((float2(id.xy) + 0.5) / AerialSlices)));
    float h = atmosphere->radii.z;
    Ray ray = startRay(h, direction, sunAt(atmosphere->sun.x), false, atmosphere->sun.y);
    float toGround = distanceToGround(h, direction.z);
    float ground = toGround >= 0.0 ? toGround : 3.0e38;
    float start = 0.0;
    for (uint k = 0; k < AerialSlices; k++)
    {
        float end = min(aerialSliceDistance(k), ground);
        float dt = (end - start) / AerialSteps;
        for (uint s = 0; s < AerialSteps && dt > 0.0; s++)
        {
            float t = start + ((s + 0.5) * dt);
            float radius;
            if (altitudeAt(h, direction.z, t, radius) <= thickness())
            {
                ray.scatter(t, dt);
            }
        }

        start = max(start, end);
        float transmittance = (ray.throughput.x + ray.throughput.y + ray.throughput.z) / 3.0;
        aerialOut[uint3((view * AerialSlices) + id.x, id.y, k)] = float4(safe(ray.luminance), safeTransmittance(transmittance));
    }
}

// The sky and aerial perspective over the drawn scene, one full-screen triangle per View in its viewport. Blending is
// src + dst * src.alpha: the sky replaces what is there (alpha 0); a surface keeps its light times the mean
// transmittance and gains the in-scattered light.
[shader("vertex")]
float4 compositeVertex(uint vertex : SV_VertexID) : SV_Position
{
    float2 corner = float2(float((vertex << 1) & 2), float(vertex & 2));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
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

[shader("fragment")]
float4 compositeFragment(float4 position : SV_Position) : SV_Target
{
    if (coveredByLaterView(position.xy))
    {
        // Leaves the pixel as it is (src + dst * 1); discard would need the demote-to-helper device feature.
        return float4(0.0, 0.0, 0.0, 1.0);
    }

    Atmosphere a = *atmosphere;
    float2 uv = (position.xy - a.area.xy) / a.area.zw;
    float3 ray = viewRay(uv);
    float depth = depthTarget.Load(int3(int2(position.xy), 0));
    if (depth == 0.0)
    {
        float3 direction = normalize(viewToLocal(ray));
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
        float2 table = float2(fromUnit(x, SkyViewWidth), (view + fromUnit(y, SkyViewHeight)) / MaxViews);
        return float4(skyViewTable.SampleLevel(table, 0).rgb, 0.0);
    }

    // Depth is near / distance along the view axis; the ray's length per unit of that axis turns it into distance.
    float distance = (a.projection.z / depth) * length(ray);
    float w = sqrt(distance / AerialDistance);
    float first = 0.5 / AerialSlices;
    // Linear in distance, as the light a short path adds is: the first slice's centre is 128 km / 32² / 4 = 31 m.
    float fade = saturate(distance / (AerialDistance * first * first));
    float3 froxel = float3((view + clamp(uv.x, first, 1.0 - first)) / MaxViews, uv.y, max(w, first));
    float4 aerial = aerialTable.SampleLevel(froxel, 0);

    // Nearer than the first slice's centre, fade from clear air at the camera to that slice's value.
    return float4(aerial.rgb * fade, 1.0 - ((1.0 - aerial.a) * fade));
}
