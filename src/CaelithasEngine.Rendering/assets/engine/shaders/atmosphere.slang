// The Atmosphere (CaelithasEngine.Rendering.Atmospheres.AtmospherePass): Hillaire 2020's tables on the GPU, then the
// sky and aerial perspective over the drawn scene. Every table follows CaelithasEngine.Procedural's
// AtmosphereReference, which documents each layout, parametrisation and unit; the GPU tables are tested against it.
// The table parametrisations follow Hillaire's reference code (MIT, (c) 2020 Epic Games, Inc.) and Bruneton's
// transmittance mapping (BSD-3-Clause, (c) 2017 Eric Bruneton); see the notices shipped with CaelithasEngine.Procedural.
//
// Units: metres. Geometry near the ground is written in altitude form, (r - b)(r + b) rather than r² - b², because a
// float radius only resolves half a metre. Luminance leaves this file pre-exposed (cd/m² times Exposure.Scale) and
// clamped below FP16's maximum.

#include "atmosphere-common.slang"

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

// The altitude a distance t along a ray from altitude h at zenith cosine mu, and its radius.
float altitudeAt(float h, float mu, float t, out float radius)
{
    float r = ground() + h;
    float grown = t * (t + (2.0 * r * mu));
    radius = sqrt(max(0.0, (r * r) + grown));
    return ((h * ((2.0 * ground()) + h)) + grown) / (radius + ground());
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

// How far an eye at altitude h has left the air it looks down on: 0 near the ground, 1 from a third of the air's thickness
// up, 30 km on Earth. The Aerial Perspective's slices start at the eye and reach 128 km, so from up there they hold
// nothing of the air over the ground, and coarse rings of it on the way (AtmosphereReference.FromHigh).
float fromHigh(float h)
{
    return smoothstep(0.15, 0.3, h / thickness());
}

// Marches to the ground or the top; returns whether it met the ground. dense: how far a ray to the ground takes its fine
// steps at the ground's end, where the air is, and not at its start.
bool march(inout Ray ray, uint steps, float dense = 0.0)
{
    float toGround = distanceToGround(ray.h, ray.mu);
    bool hitsGround = toGround >= 0.0;
    float length = hitsGround ? toGround : distanceToTop(ray.h, ray.mu);
    for (uint s = 0; s < steps; s++)
    {
        float t;
        float dt;
        segmentOf(length, s, steps, t, dt);
        if (dense > 0.0 && hitsGround)
        {
            float back;
            float backStep;
            segmentOf(length, steps - 1 - s, steps, back, backStep);
            t = lerp(t, length - back, dense);
            dt = lerp(dt, backStep, dense);
        }

        ray.scatter(t, dt);
    }

    return hitsGround;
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
        march(ray, SkyViewSteps, fromHigh(h));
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
            march(ray, SkyViewSteps, 1.0);
            luminance = ray.luminance;
        }
    }

    skyViewOut[uint2(id.x, (view * SkyViewHeight) + id.y)] = float4(safe(luminance), 1.0);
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

// The Aerial Perspective from the camera to a distance along the View's ray through uv: in-scattered light, pre-exposed,
// and the mean transmittance.
float4 aerialAt(float2 uv, float distance)
{
    float w = sqrt(distance / AerialDistance);
    float first = 0.5 / AerialSlices;
    // Linear in distance, as the light a short path adds is: the first slice's centre is 128 km / 32² / 4 = 31 m.
    float fade = saturate(distance / (AerialDistance * first * first));
    float3 froxel = float3((view + clamp(uv.x, first, 1.0 - first)) / MaxViews, uv.y, max(w, first));
    float4 aerial = aerialTable.SampleLevel(froxel, 0);

    // Nearer than the first slice's centre, fade from clear air at the camera to that slice's value.
    return float4(aerial.rgb * fade, 1.0 - ((1.0 - aerial.a) * fade));
}

// The haze over a surface a distance along a local direction, for an eye high up: the sky-view table's light, which is the
// whole way down to the ground, less what the surface's own height cuts off, by its share of the way's extinction (as
// clouds.slang's behindAir), and the mean transmittance from the surface to the eye.
float4 hazeFromHigh(float3 direction, float distance)
{
    float h = atmosphere->radii.z;
    float r = ground() + h;
    float radius;
    float altitude = clamp(altitudeAt(h, direction.z, distance, radius), 0.0, thickness());
    float3 above = h < thickness() ? max(transmittanceToSun(h, -direction.z), 1e-6) : float3(1.0);
    float3 through = saturate(transmittanceToSun(altitude, -((r * direction.z) + distance) / radius) / above);
    float toGround = distanceToGround(h, direction.z);
    float3 share = float3(1.0);
    if (toGround >= 0.0)
    {
        float3 whole = saturate(transmittanceToSun(0.0, -((r * direction.z) + toGround) / ground()) / above);
        share = saturate((1.0 - through) / max(1.0 - whole, 1e-6));
    }

    return float4(skyViewAt(direction) * share, safeTransmittance(dot(through, float3(1.0 / 3.0))));
}

// The sky and aerial perspective over the drawn scene, two full-screen triangles per View in its viewport. The Scene
// Target's alpha is the share of the pixel a surface covers (Renderer.ClearColor): 1 or 0, or between at an edge under
// MSAA, where depth is the nearest sample's, the surface's. The haze blends src * dst.alpha + dst * src.alpha: a surface
// keeps its light times the mean transmittance and gains its share of the in-scattered light. The sky then blends
// src * (1 - dst.alpha) + dst into the rest.
[shader("vertex")]
float4 compositeVertex(uint vertex : SV_VertexID) : SV_Position
{
    float2 corner = float2(float((vertex << 1) & 2), float(vertex & 2));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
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
        // No surface: no haze, and the pixel kept for the sky.
        return float4(0.0, 0.0, 0.0, 1.0);
    }

    // Depth is near / distance along the view axis; the ray's length per unit of that axis turns it into distance.
    float distance = (a.projection.z / depth) * length(ray);
    float4 aerial = aerialAt(uv, distance);
    float high = fromHigh(a.radii.z);
    if (high > 0.0)
    {
        aerial = lerp(aerial, hazeFromHigh(normalize(viewToLocal(ray)), distance), high);
    }

    float cloudDistance;
    float4 clouds = cloudsAt(position.xy, cloudDistance);
    if (clouds.a >= 1.0 || cloudDistance >= distance)
    {
        return aerial;
    }

    // Only where clouds hide the surface: the sharp upsample's nine taps on cloud edges over far terrain alone.
    clouds = cloudsSharpAt(position.xy, cloudDistance);

    // Clouds nearer than the surface, as on a far ridge: they hide it and the air behind them, and the air in front of
    // them adds its light and dims theirs.
    float4 front = aerialAt(uv, cloudDistance);
    return float4(safe((aerial.rgb * clouds.a) + (front.rgb * (1.0 - clouds.a)) + (clouds.rgb * front.a)), aerial.a * clouds.a);
}

[shader("fragment")]
float4 compositeSkyFragment(float4 position : SV_Position) : SV_Target
{
    if (coveredByLaterView(position.xy))
    {
        return float4(0.0);
    }

    Atmosphere a = *atmosphere;
    float2 uv = (position.xy - a.area.xy) / a.area.zw;
    float3 sky = skyViewAt(normalize(viewToLocal(viewRay(uv))));
    float distance;
    float4 clouds = cloudsSharpAt(position.xy, distance);
    if (clouds.a >= 1.0)
    {
        return float4(sky, 1.0);
    }

    // The clouds hide the sky behind them, not the air in front: its light still adds, and it dims theirs.
    float4 aerial = aerialAt(uv, distance);
    return float4(safe((sky * clouds.a) + (aerial.rgb * (1.0 - clouds.a)) + (clouds.rgb * aerial.a)), 1.0);
}

// The sky's light on surfaces (docs/design/sky-ambient.md), after every View's sky-view table: SkyIrradiance is the
// CPU mirror. One workgroup per View projects its table onto L2 spherical harmonics from SkyAmbientDirections
// equal-area directions over the upper hemisphere (a Fibonacci lattice), each read bilinearly from the table; adds the
// ground below the horizon as one colour, which the sky and the direct light on level ground light; and the night's
// isotropic floor. The table is mirrored across the sun's vertical plane, so the harmonics odd in local y are 0.
static const uint SkyAmbientThreads = 64;
static const uint SkyAmbientDirections = 2048;

groupshared float3 skyAmbientSums[SkyAmbientThreads][9];

// Lattice point i of SkyAmbientDirections, each the centre of an equal share of the upper hemisphere.
float3 skyAmbientDirection(uint i)
{
    float z = 1.0 - ((float(i) + 0.5) / float(SkyAmbientDirections));
    float r = sqrt(max(0.0, 1.0 - (z * z)));
    float phi = float(i) * GoldenAngle;
    return float3(r * cos(phi), r * sin(phi), z);
}

[shader("compute")]
[numthreads(64, 1, 1)]
void skyAmbientMain(uint3 thread : SV_GroupThreadID)
{
    uint t = thread.x;
    float3 sums[9];
    for (uint j = 0; j < 9; j++)
    {
        sums[j] = float3(0.0);
    }

    for (uint k = 0; k < SkyAmbientDirections / SkyAmbientThreads; k++)
    {
        float3 d = skyAmbientDirection(t + (k * SkyAmbientThreads));
        float3 radiance = skyViewLoad(d);
        float basis[9];
        skyAmbientBasis(d, basis);
        for (uint j = 0; j < 9; j++)
        {
            sums[j] += radiance * basis[j];
        }
    }

    for (uint j = 0; j < 9; j++)
    {
        skyAmbientSums[t][j] = sums[j];
    }

    GroupMemoryBarrierWithGroupSync();
    for (uint stride = SkyAmbientThreads / 2; stride > 0; stride /= 2)
    {
        if (t < stride)
        {
            for (uint j = 0; j < 9; j++)
            {
                skyAmbientSums[t][j] += skyAmbientSums[t + stride][j];
            }
        }

        GroupMemoryBarrierWithGroupSync();
    }

    if (t != 0)
    {
        return;
    }

    Atmosphere a = *atmosphere;
    float solidAngle = 2.0 * Pi / float(SkyAmbientDirections);
    float3 sh[9];
    for (uint j = 0; j < 9; j++)
    {
        sh[j] = skyAmbientSums[0][j] * (SkyAmbientBand[j] * solidAngle);
    }

    sh[1] = float3(0.0);
    sh[4] = float3(0.0);
    sh[5] = float3(0.0);

    // The ground: Lambertian, lit by the direct light on level ground and by the sky above it, which a white surface
    // facing up shows as sh0 + sh2 + 2 sh6. Constant below the horizon, its harmonics are exactly 0.5 L (1 - z).
    float3 open = a.ambient.rgb + max(sh[0] + sh[2] + (2.0 * sh[6]), float3(0.0));
    float3 ground = a.groundAlbedo.xyz * open;
    sh[0] += (0.5 * ground) + a.ambient.w;
    sh[2] -= 0.5 * ground;

    float h = a.radii.z;
    float b = a.radii.x;
    float beta = acos(clamp(sqrt(max(0.0, h * ((2.0 * b) + h))) / (b + h), -1.0, 1.0));
    AmbientLight light;
    for (uint j = 0; j < 9; j++)
    {
        // A coefficient may be negative: NaN becomes 0 and the rest stays within the light's cap either way.
        float3 c = float3(isnan(sh[j].x) ? 0.0 : sh[j].x, isnan(sh[j].y) ? 0.0 : sh[j].y, isnan(sh[j].z) ? 0.0 : sh[j].z);
        light.sh[j] = float4(clamp(c, float3(-a.sun.z), float3(a.sun.z)), 0.0);
    }

    light.sh[0].w = clamp(dot(safe(open), float3(0.2126, 0.7152, 0.0722)), 0.0, a.sun.z);
    light.ground = float4(safe(ground), 1.0);
    light.horizon = float4(Pi - beta, beta, float(view), float(SkyMips - 1));
    for (uint k = 0; k < SkyBands * 3; k++)
    {
        light.clouds[k] = float4(0.0); // the clouds pass adds them
    }

    ambientOut[view] = light;
}

// The sky radiance image, one mip of every View's layer (z): mip 0 copies the View's sky-view tile, each further mip
// averages the four texels of the one above it, as far as they exist. The image is clamped where sampled, which the
// table's mirror at the edges and its poles at the top and bottom make right.
[shader("compute")]
[numthreads(8, 8, 1)]
void skyMipMain(uint3 id : SV_DispatchThreadID)
{
    uint width = max(1u, SkyViewWidth >> mip);
    uint height = max(1u, SkyViewHeight >> mip);
    if (id.x >= width || id.y >= height)
    {
        return;
    }

    uint layer = id.z;
    float4 value;
    if (mip == 0)
    {
        value = float4(skyViewOut[uint2(id.x, (layer * SkyViewHeight) + id.y)].rgb, 1.0);
    }
    else
    {
        int2 above = int2(max(1u, SkyViewWidth >> (mip - 1)), max(1u, SkyViewHeight >> (mip - 1)));
        int2 corner = int2(id.xy) * 2;
        float3 sum = float3(0.0);
        for (int i = 0; i < 4; i++)
        {
            int2 t = min(corner + int2(i & 1, i >> 1), above - 1);
            sum += skyMips.Load(int4(t, int(layer), int(mip) - 1)).rgb;
        }

        value = float4(sum * 0.25, 1.0);
    }

    skyMipOut[mip][uint3(id.xy, layer)] = value;
}
