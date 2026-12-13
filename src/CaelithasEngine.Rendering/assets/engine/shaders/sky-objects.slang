// Sky Objects (CaelithasEngine.Rendering.Atmospheres.AtmospherePass, "sky objects"): the sun disc, the moon, the
// galaxy glow and the stars, added over the sky where no surface was drawn. Each is light outside the Atmosphere times
// its transmittance along the view ray, pre-exposed; the sky composite has already added the in-scatter in front of
// them. The maths has CPU twins: SkyObjectLight (sun, moon, star visibility) and StarSplat (the splat), which the
// tests check (docs/design/atmosphere-and-sky.md, "Sky Objects"; docs/research/sky-objects.md).

#include "atmosphere-common.slang"

static const float SplatPeak = 1.0;         // a star's brightest pixel, in Scene Target units, before its splat grows
static const float MinSigma = 0.8;          // StarSplat.MinSigma
static const float MaxSigma = 2.5;          // StarSplat.MaxSigma

// The transmittance from the View along a local direction to space: 0 where the ground is in the way.
float3 transmittanceToSpace(float3 direction)
{
    float h = atmosphere->radii.z;
    if (h <= thickness())
    {
        return distanceToGround(h, direction.z) >= 0.0 ? float3(0.0) : transmittanceToSun(h, direction.z);
    }

    // Above the top: clear if the ray misses the Atmosphere, else the whole chord, read from where it enters.
    float r = ground() + h;
    float discriminant = (r * r * ((direction.z * direction.z) - 1.0)) + (top() * top());
    if (direction.z >= 0.0 || discriminant < 0.0)
    {
        return float3(1.0);
    }

    float t = (-r * direction.z) - sqrt(discriminant);
    float3 entry = float3(0.0, 0.0, r) + (direction * t);
    float mu = dot(direction, entry) / top();
    return distanceToGround(thickness(), mu) >= 0.0 ? float3(0.0) : transmittanceToSun(thickness(), mu);
}

// Scales light so that the sky behind it plus the light stays within the largest value written, keeping its hue.
float3 capped(float3 light, float3 direction)
{
    float3 behind = skyViewAt(direction);
    float room = max(0.0, atmosphere->sun.z - max(behind.x, max(behind.y, behind.z)));
    float brightest = max(light.x, max(light.y, light.z));
    return light * min(1.0, room / max(brightest, 1e-30));
}

// The turn from local axes to the Galaxy's.
float3 toGalaxy(float3 local)
{
    Sky s = sky[view];
    return (local.x * s.galaxyX.xyz) + (local.y * s.galaxyY.xyz) + (local.z * s.galaxyZ.xyz);
}

// How much of a pixel the disc of angular radius `radius` covers, sinTheta from its centre, the pixel `pixel` wide.
float coverage(float sinTheta, float cosTheta, float radius, float pixel)
{
    if (cosTheta <= 0.0)
    {
        return 0.0;
    }

    return saturate(((radius - asin(min(sinTheta, 1.0))) / pixel) + 0.5);
}

// The moon's luminance in a direction inside its disc, pre-exposed: Lommel-Seeliger, mu0 / (mu0 + mu), from the sun
// and from the home body (earthshine), each scaled on the CPU (SkyObjectLight.MoonLuminance).
float3 moonAt(float3 direction, float3 sun, Sky s)
{
    float3 m = s.moon.xyz;
    float sinRadius = s.moon.w;
    // The sphere of radius sin(radius) at unit distance, met along the direction: the normal without cancellation.
    float3 across = cross(m, direction);
    float sin2 = dot(across, across);
    float cosTheta = dot(m, direction);
    float q = sqrt(max(0.0, (sinRadius * sinRadius) - sin2));
    float3 perpendicular = cross(across, m);
    float3 normal = ((-(sin2 + (q * cosTheta)) * m) + ((cosTheta - q) * perpendicular)) / sinRadius;
    normal = normalize(normal);
    float mu = max(dot(normal, -direction), 1e-4);
    float mu0 = max(dot(normal, sun), 0.0);
    float earth = max(dot(normal, -m), 0.0);
    float lit = (s.moonLight.x * mu0 / (mu0 + mu)) + (s.moonLight.y * earth / (earth + mu));
    return float3(lit);
}

[shader("vertex")]
float4 skyObjectsVertex(uint vertex : SV_VertexID) : SV_Position
{
    float2 corner = float2(float((vertex << 1) & 2), float(vertex & 2));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

// The glow, the sun and the moon, one full-screen triangle per View. Blending adds the colour and keeps alpha.
[shader("fragment")]
float4 skyObjectsFragment(float4 position : SV_Position) : SV_Target
{
    if (coveredByLaterView(position.xy) || depthTarget.Load(int3(int2(position.xy), 0)) != 0.0)
    {
        return float4(0.0);
    }

    Atmosphere a = *atmosphere;
    Sky s = sky[view];
    float2 uv = (position.xy - a.area.xy) / a.area.zw;
    float3 ray = viewRay(uv);
    float3 direction = normalize(viewToLocal(ray));
    float3 transmittance = transmittanceToSpace(direction);
    if (all(transmittance <= 0.0))
    {
        return float4(0.0);
    }

    // A pixel's angular size where the ray leaves the view axis.
    float pixel = 2.0 / (a.projection.y * a.area.w * dot(ray, ray));

    float3 light = glowTable.SampleLevel(toGalaxy(direction), 0).rgb * (s.light.y * a.sun.w);
    float3 sun = sunAt(a.sun.x);
    if (s.sunDisc.z > 0.0)
    {
        float3 across = cross(sun, direction);
        float sinTheta = length(across);
        float cosTheta = dot(sun, direction);
        float cover = coverage(sinTheta, cosTheta, asin(s.sunDisc.x), pixel);
        if (cover > 0.0)
        {
            float r = min(sinTheta / s.sunDisc.x, 1.0);
            float mu = sqrt(max(0.0, 1.0 - (r * r)));
            light += s.sunCentre.rgb * pow(max(mu, 1e-3), s.limb.rgb) * cover;
        }
    }

    if (s.moon.w > 0.0)
    {
        float3 across = cross(s.moon.xyz, direction);
        float sinTheta = length(across);
        float cover = coverage(sinTheta, dot(s.moon.xyz, direction), asin(s.moon.w), pixel);
        if (cover > 0.0)
        {
            // The moon hides what is behind it: the glow, the sun in an eclipse.
            light = lerp(light, moonAt(direction, sun, s), cover);
        }
    }

    return float4(capped(light * transmittance, direction), 0.0);
}

// What one star gives the fragments of its splat.
struct StarOut
{
    float4 position : SV_Position;
    nointerpolation float2 centre : CENTRE;     // the star in pixels
    nointerpolation float2 splat : SPLAT;       // x: 1 / (sigma sqrt 2); y: the block's normalisation
    nointerpolation float3 light : LIGHT;       // pre-exposed luminance of the whole star in one pixel
};

// The star's visibility against the background luminance behind it, in cd/m²: 0 below Hecht's contrast threshold,
// 1 above, blending the night and day branches over a decade about 4.71e-3 cd/m² (SkyObjectLight.StarVisibility).
float visibility(float illuminance, float background, Sky s)
{
    float b = max(background, 0.0);
    float night = log10(s.visibility.x * pow(1.0 + sqrt(s.visibility.y * b), 2.0));
    float day = log10(s.visibility.z * pow(1.0 + sqrt(s.visibility.w * b), 2.0));
    float branch = saturate(log10(max(b, 1e-30) / 4.71e-3) + 0.5);
    float x = log10(max(illuminance, 1e-30)) - lerp(night, day, branch);
    return smoothstep(-0.3, 0.5, x);
}

// Scintillation: mean 1, swinging by up to the amplitude, faster and stronger towards the horizon.
float twinkle(uint index, float cosZenith, Sky s)
{
    if (s.light.z <= 0.0)
    {
        return 1.0;
    }

    // Young's sec(z)^1.5 growth, held at 2.5 times the zenith's (docs/research/sky-objects.md, section 2).
    float airmass = 1.0 / max(cosZenith, 0.05);
    float amplitude = s.light.z * min(pow(airmass, 1.5), 2.5);
    float seed = float((index * 2654435761u) >> 8) / 16777216.0;
    float t = s.time;
    float wave = (0.6 * sin((2.0 * Pi) * ((t * (6.0 + (5.0 * seed))) + seed))) + (0.4 * sin((2.0 * Pi) * ((t * (13.0 + (7.0 * frac(seed * 7.0)))) + (seed * 3.0))));
    return max(0.0, 1.0 + (amplitude * wave));
}

// A half float's value from its bits, without 16-bit types (the device enables neither shaderFloat16 nor shaderInt16).
float halfToFloat(uint bits)
{
    uint exponent = (bits >> 10) & 0x1Fu;
    uint mantissa = bits & 0x3FFu;
    float sign = (bits & 0x8000u) != 0u ? -1.0 : 1.0;
    if (exponent == 0u)
    {
        return sign * float(mantissa) * 5.9604645e-8;
    }

    if (exponent == 31u)
    {
        return mantissa == 0u ? sign * 3.0e38 : 0.0;
    }

    return asfloat(((bits & 0x8000u) << 16) | ((exponent + 112u) << 23) | (mantissa << 13));
}

float erf(float x)
{
    float a = abs(x);
    float t = 1.0 / (1.0 + (0.3275911 * a));
    float poly = t * (0.254829592 + (t * (-0.284496736 + (t * (1.421413741 + (t * (-1.453152027 + (t * 1.061405429))))))));
    float y = 1.0 - (poly * exp(-a * a));
    return x < 0.0 ? -y : y;
}

float cumulative(float edge, float centre, float scale) { return 0.5 * erf((edge - centre) * scale); }

// One star: a quad over the block of pixels its Gaussian covers, snapped to pixel edges (StarSplat.Write).
[shader("vertex")]
StarOut starVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    StarOut o;
    o.position = float4(2.0, 2.0, 0.0, 1.0);    // off screen: nothing drawn
    o.centre = float2(0.0);
    o.splat = float2(1.0);
    o.light = float3(0.0);

    Atmosphere a = *atmosphere;
    Sky s = sky[view];
    Star star = s.stars[instance];
    float3 g = star.direction;
    float3 local = float3(dot(s.galaxyX.xyz, g), dot(s.galaxyY.xyz, g), dot(s.galaxyZ.xyz, g));
    float3 frame = (local.x * a.localX.xyz) + (local.y * a.localY.xyz) + (local.z * a.localZ.xyz);
    float3 v = float3(dot(a.view0.xyz, frame), dot(a.view1.xyz, frame), dot(a.view2.xyz, frame));
    if (v.z >= -1e-4)
    {
        return o;
    }

    float2 tangent = float2(v.x, v.y) / -v.z;
    float2 ndc = float2(tangent.x * a.projection.x, -tangent.y * a.projection.y);
    if (any(abs(ndc) > 1.1))
    {
        return o;
    }

    float3 transmittance = transmittanceToSpace(local);
    if (all(transmittance <= 0.0))
    {
        return o;
    }

    float logFlux = halfToFloat(star.packed & 0xFFFFu);
    uint colour = (star.packed >> 16) & 0xFFu;
    // The star's lux, and the sky behind it in cd/m²: the sky-view and the glow, unexposed.
    float illuminance = pow(10.0, logFlux) * s.light.x;
    float3 behind = (skyViewAt(local) / max(a.sun.w, 1e-30)) + (glowTable.SampleLevel(toGalaxy(local), 0).rgb * s.light.y);
    float seen = visibility(illuminance, dot(behind, float3(0.2126, 0.7152, 0.0722)), s) * twinkle(instance, local.z, s);
    if (seen <= 0.0)
    {
        return o;
    }

    // A pixel's solid angle there: its tangent-plane size times cos³ of the angle off the axis.
    float cosOff = 1.0 / sqrt(1.0 + dot(tangent, tangent));
    float solidAngle = (4.0 / (a.projection.x * a.area.z * a.projection.y * a.area.w)) * cosOff * cosOff * cosOff;
    float3 light = s.colours[colour].rgb * transmittance * (illuminance * a.sun.w * seen / solidAngle);
    light = capped(light, local);
    float brightest = max(light.x, max(light.y, light.z));

    // Grows the splat until its peak, about light / (2 pi sigma²), is SplatPeak.
    float sigma = clamp(sqrt(brightest / (2.0 * Pi * SplatPeak)), MinSigma, MaxSigma);
    int radius = int(ceil(3.0 * sigma));
    float2 pixel = a.area.xy + (((ndc * 0.5) + 0.5) * a.area.zw);
    float2 low = floor(pixel) - float(radius);
    float2 high = floor(pixel) + float(radius + 1);
    float scale = 1.0 / (sigma * sqrt(2.0));
    float totalX = cumulative(high.x, pixel.x, scale) - cumulative(low.x, pixel.x, scale);
    float totalY = cumulative(high.y, pixel.y, scale) - cumulative(low.y, pixel.y, scale);

    uint corner = vertex % 6u;
    bool right = corner == 1u || corner == 2u || corner == 4u;
    bool bottom = corner == 2u || corner == 4u || corner == 5u;
    float2 at = float2(right ? high.x : low.x, bottom ? high.y : low.y);
    float2 clip = (((at - a.area.xy) / a.area.zw) * 2.0) - 1.0;
    o.position = float4(clip, 0.0, 1.0);
    o.centre = pixel;
    o.splat = float2(scale, 1.0 / (totalX * totalY));
    o.light = light;
    return o;
}

[shader("fragment")]
float4 starFragment(StarOut i) : SV_Target
{
    float2 p = floor(i.position.xy);
    if (coveredByLaterView(i.position.xy) || depthTarget.Load(int3(int2(p), 0)) != 0.0)
    {
        return float4(0.0);
    }

    Sky s = sky[view];
    if (s.moon.w > 0.0)
    {
        // Behind the moon.
        Atmosphere a = *atmosphere;
        float3 direction = normalize(viewToLocal(viewRay((i.position.xy - a.area.xy) / a.area.zw)));
        if (dot(s.moon.xyz, direction) > s.moonLight.z)
        {
            return float4(0.0);
        }
    }

    float shareX = cumulative(p.x + 1.0, i.centre.x, i.splat.x) - cumulative(p.x, i.centre.x, i.splat.x);
    float shareY = cumulative(p.y + 1.0, i.centre.y, i.splat.x) - cumulative(p.y, i.centre.y, i.splat.x);
    return float4(i.light * (shareX * shareY * i.splat.y), 0.0);
}
