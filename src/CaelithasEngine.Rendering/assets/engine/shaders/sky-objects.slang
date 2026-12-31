// Sky Objects (CaelithasEngine.Rendering.Atmospheres.AtmospherePass, "sky objects"): the sun disc, the moon, the
// galaxy glow and the stars, added over the sky where no surface was drawn. Each is light outside the Atmosphere times
// its transmittance along the view ray, pre-exposed; the sky composite has already added the in-scatter in front of
// them. The maths has CPU twins: SkyObjectLight (sun, moon, star visibility) and StarSplat (the splat), which the
// tests check (docs/design/atmosphere-and-sky.md, "Sky Objects"; docs/research/sky-objects.md).

#include "atmosphere-common.slang"

static const float SplatPeak = 1.0;         // a star's brightest pixel, in Scene Target units, before its splat grows
static const float MinSigma = 0.8;          // StarSplat.MinSigma
static const float MaxSigma = 2.5;          // StarSplat.MaxSigma
static const float TwinklePeriod = 600.0;   // seconds: Sky.time wraps here (AtmospherePass.TwinklePeriod)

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

// NaN as 0 and infinity as a finite value, as safe() does, so a scale never multiplies infinity by 0.
float3 finite(float3 light)
{
    float3 v = float3(isnan(light.x) ? 0.0 : light.x, isnan(light.y) ? 0.0 : light.y, isnan(light.z) ? 0.0 : light.z);
    return clamp(v, float3(0.0), float3(3.0e38));
}

// Scales light so that the sky behind it plus its brightest pixel, `peak` of it, stays within the largest value
// written, keeping its hue.
float3 capped(float3 light, float3 direction, float peak)
{
    float3 v = finite(light);
    float3 behind = skyViewAt(direction);
    float room = max(0.0, atmosphere->sun.z - max(behind.x, max(behind.y, behind.z)));
    float brightest = max(v.x, max(v.y, v.z)) * peak;
    return v * min(1.0, room / max(brightest, 1e-30));
}

// A local direction in view axes.
float3 localToView(float3 local)
{
    Atmosphere a = *atmosphere;
    float3 frame = (local.x * a.localX.xyz) + (local.y * a.localY.xyz) + (local.z * a.localZ.xyz);
    return float3(dot(a.view0.xyz, frame), dot(a.view1.xyz, frame), dot(a.view2.xyz, frame));
}

// A pixel's angular height in a local direction: 2 cos²(off axis) / (projection.y · height).
float pixelAt(float3 local)
{
    float3 v = localToView(local);
    float c = v.z * v.z / max(dot(v, v), 1e-30);
    return 2.0 * c / (atmosphere->projection.y * atmosphere->area.w);
}

// How much of a disc of angular radius `radius` is drawn as a disc where a pixel is `pixel` wide (StarSplat.DiscWeight):
// none below a radius of 2 pixels, where the star pipeline draws it as a splat with all its light, all above 3,
// blending between.
float discWeight(float radius, float pixel)
{
    return saturate((radius / pixel) - 2.0);
}

// The ramp over one pixel at a disc's edge counts its area 1 + 1 / (12 rho²) times over, rho its radius in pixels: the
// light it draws is divided by that (StarSplat.WriteDisc).
float discArea(float radius, float pixel)
{
    float rho = radius / pixel;
    return 1.0 + (1.0 / (12.0 * max(rho * rho, 1e-6)));
}

// Every Sky is read through its pointer: AMD's compiler gets a whole struct with addresses in one load wrong (docs/plans/amd-safe-shaders.md, rule 3).

// The turn from local axes to the Galaxy's.
float3 toGalaxy(float3 local)
{
    Sky* s = &sky[view];
    return (local.x * s->galaxyX.xyz) + (local.y * s->galaxyY.xyz) + (local.z * s->galaxyZ.xyz);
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
float3 moonAt(float3 direction, float3 sun, Sky* s)
{
    float3 m = s->moon.xyz;
    float sinRadius = s->moon.w;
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
    float lit = (s->moonLight.x * mu0 / (mu0 + mu)) + (s->moonLight.y * earth / (earth + mu));
    return float3(lit);
}

[shader("vertex")]
float4 skyObjectsVertex(uint vertex : SV_VertexID) : SV_Position
{
    float2 corner = float2(float((vertex << 1) & 2), float(vertex & 2));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

// The glow, the sun and the moon, one full-screen triangle per View. Blending adds the colour by the share of the pixel
// no surface covers, 1 minus the Scene Target's alpha, and keeps alpha (AtmospherePass's SkyBlend.Behind).
[shader("fragment")]
float4 skyObjectsFragment(float4 position : SV_Position) : SV_Target
{
    if (coveredByLaterView(position.xy))
    {
        return float4(0.0);
    }

    Atmosphere a = *atmosphere;
    Sky* s = &sky[view];
    float2 uv = (position.xy - a.area.xy) / a.area.zw;
    float3 ray = viewRay(uv);
    float3 direction = normalize(viewToLocal(ray));
    float behind;
    float3 transmittance = transmittanceToSpace(direction) * cloudsAt(position.xy, behind).a;
    if (all(transmittance <= 0.0))
    {
        return float4(0.0);
    }

    // A pixel's angular size where the ray leaves the view axis.
    float pixel = 2.0 / (a.projection.y * a.area.w * dot(ray, ray));

    float3 light = glowTable.SampleLevel(toGalaxy(direction), 0).rgb * (s->light.y * a.sun.w);
    float3 sun = sunAt(a.sun.x);
    if (s->sunDisc.z > 0.0)
    {
        float3 across = cross(sun, direction);
        float sinTheta = length(across);
        float cosTheta = dot(sun, direction);
        float radius = asin(s->sunDisc.x);
        float at = pixelAt(sun);
        float cover = coverage(sinTheta, cosTheta, radius, pixel) * discWeight(radius, at);
        if (cover > 0.0)
        {
            float r = min(sinTheta / s->sunDisc.x, 1.0);
            float mu = sqrt(max(0.0, 1.0 - (r * r)));
            light += s->sunCentre.rgb * pow(max(mu, 1e-3), s->limb.rgb) * (cover / discArea(radius, at));
        }
    }

    if (s->moon.w > 0.0)
    {
        float3 across = cross(s->moon.xyz, direction);
        float sinTheta = length(across);
        float radius = asin(s->moon.w);
        float at = pixelAt(s->moon.xyz);
        float cover = coverage(sinTheta, dot(s->moon.xyz, direction), radius, pixel) * discWeight(radius, at);
        if (cover > 0.0)
        {
            // The moon hides what is behind it: the glow, the sun in an eclipse.
            light = lerp(light, moonAt(direction, sun, s) / discArea(radius, at), cover);
        }
    }

    return float4(capped(light * transmittance, direction, 1.0), 0.0);
}

// What one star gives the fragments of its splat.
struct StarOut
{
    float4 position : SV_Position;
    nointerpolation float2 centre : CENTRE;     // the star in pixels
    nointerpolation float2 splat : SPLAT;       // x: 1 / (sigma sqrt 2); y: the block's normalisation
    nointerpolation float4 light : LIGHT;       // rgb: pre-exposed luminance of the whole star in one pixel; w: 1 if the moon hides it
};

// The star's visibility against the background luminance behind it, in cd/m²: 0 below Hecht's contrast threshold,
// 1 above, blending the night and day branches over a decade about 4.71e-3 cd/m² (SkyObjectLight.StarVisibility).
float visibility(float illuminance, float background, Sky* s)
{
    float b = max(background, 0.0);
    float night = log10(s->visibility.x * pow(1.0 + sqrt(s->visibility.y * b), 2.0));
    float day = log10(s->visibility.z * pow(1.0 + sqrt(s->visibility.w * b), 2.0));
    float branch = saturate(log10(max(b, 1e-30) / 4.71e-3) + 0.5);
    float x = log10(max(illuminance, 1e-30)) - lerp(night, day, branch);
    return smoothstep(-0.3, 0.5, x);
}

// Scintillation: mean 1, swinging by up to the amplitude, faster and stronger towards the horizon.
float twinkle(uint index, float cosZenith, Sky* s)
{
    if (s->light.z <= 0.0)
    {
        return 1.0;
    }

    // Young's sec(z)^1.5 growth, held at 2.5 times the zenith's (docs/research/sky-objects.md, section 2), and at most
    // 1, so the light never goes below 0 and its mean stays 1.
    float airmass = 1.0 / max(cosZenith, 0.05);
    float amplitude = min(s->light.z * min(pow(airmass, 1.5), 2.5), 1.0);
    float seed = float((index * 2654435761u) >> 8) / 16777216.0;
    // Whole cycles per TwinklePeriod, so the waves run on unbroken when the clock wraps.
    float t = s->time;
    float slow = floor((6.0 + (5.0 * seed)) * TwinklePeriod) / TwinklePeriod;
    float fast = floor((13.0 + (7.0 * frac(seed * 7.0))) * TwinklePeriod) / TwinklePeriod;
    float wave = (0.6 * sin((2.0 * Pi) * ((t * slow) + seed))) + (0.4 * sin((2.0 * Pi) * ((t * fast) + (seed * 3.0))));
    return 1.0 + (amplitude * wave);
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

// One star, or the sun or the moon while its radius is under 3 pixels: a quad over the block of pixels its Gaussian
// covers, snapped to pixel edges (StarSplat.Write). Instances past the stars are the sun, then the moon.
[shader("vertex")]
StarOut starVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    StarOut o;
    o.position = float4(2.0, 2.0, 0.0, 1.0);    // off screen: nothing drawn
    o.centre = float2(0.0);
    o.splat = float2(1.0);
    o.light = float4(0.0);

    Atmosphere a = *atmosphere;
    Sky* s = &sky[view];
    bool isStar = instance < s->starCount;
    float3 local;
    float3 total;                               // the whole object's pre-exposed illuminance, before transmittance
    float radius = 0.0;                         // a disc's angular radius
    uint colour = 0u;
    float logFlux = 0.0;
    if (isStar)
    {
        Star star = s->stars[instance];
        float3 g = star.direction;
        local = float3(dot(s->galaxyX.xyz, g), dot(s->galaxyY.xyz, g), dot(s->galaxyZ.xyz, g));
        logFlux = halfToFloat(star.packed & 0xFFFFu);
        colour = (star.packed >> 16) & 0xFFu;
        total = s->colours[colour].rgb * (pow(10.0, logFlux) * s->light.x * a.sun.w);
    }
    else if (instance == s->starCount)
    {
        local = sunAt(a.sun.x);
        radius = asin(s->sunDisc.x);
        total = s->sunSplat.rgb;
    }
    else
    {
        if (s->moon.w <= 0.0)
        {
            return o;
        }

        local = s->moon.xyz;
        radius = asin(s->moon.w);
        total = s->moonSplat.rgb;
    }

    float3 v = localToView(local);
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

    // The clouds over the object's centre hide it as much as they hide the sky there.
    float hidden;
    float2 centrePixel = a.area.xy + (((ndc * 0.5) + 0.5) * a.area.zw);
    float3 transmittance = transmittanceToSpace(local) * cloudsAt(centrePixel, hidden).a;
    if (all(transmittance <= 0.0))
    {
        return o;
    }

    float least = MinSigma;
    if (isStar)
    {
        // The star's lux at the observer, after extinction, against the sky behind it in cd/m²: the sky-view and the
        // glow, unexposed.
        float3 luminance = float3(0.2126, 0.7152, 0.0722);
        float illuminance = pow(10.0, logFlux) * s->light.x * dot(transmittance, luminance);
        float3 behind = (skyViewAt(local) / max(a.sun.w, 1e-30)) + (glowTable.SampleLevel(toGalaxy(local), 0).rgb * s->light.y);
        float seen = visibility(illuminance, dot(behind, luminance), s) * twinkle(instance, local.z, s);
        if (seen <= 0.0)
        {
            return o;
        }

        total *= seen;
    }
    else
    {
        // The disc pass draws the rest; the Gaussian is the PSF widened by the disc's own spread, ρ / 2 per axis.
        float rho = radius / pixelAt(local);
        float share = 1.0 - saturate(rho - 2.0);
        if (share <= 0.0)
        {
            return o;
        }

        total *= share;
        least = sqrt((MinSigma * MinSigma) + (0.25 * rho * rho));
    }

    // A pixel's solid angle there: its tangent-plane size times cos³ of the angle off the axis.
    float cosOff = 1.0 / sqrt(1.0 + dot(tangent, tangent));
    float solidAngle = (4.0 / (a.projection.x * a.area.z * a.projection.y * a.area.w)) * cosOff * cosOff * cosOff;
    float3 light = finite(total * transmittance / solidAngle);
    float brightest = max(light.x, max(light.y, light.z));

    // Grows the splat until its peak, about light / (2 pi sigma²), is SplatPeak; then caps that peak, not the star's
    // light in one pixel, so a bright star keeps its light as it spreads.
    float sigma = clamp(max(least, sqrt(brightest / (2.0 * Pi * SplatPeak))), MinSigma, MaxSigma);
    light = capped(light, local, min(1.0, 1.0 / (2.0 * Pi * sigma * sigma)));
    int block = int(ceil(3.0 * sigma));
    float2 pixel = a.area.xy + (((ndc * 0.5) + 0.5) * a.area.zw);
    float2 low = floor(pixel) - float(block);
    float2 high = floor(pixel) + float(block + 1);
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
    o.light = float4(light, instance <= s->starCount ? 1.0 : 0.0);
    return o;
}

[shader("fragment")]
float4 starFragment(StarOut i) : SV_Target
{
    float2 p = floor(i.position.xy);
    if (coveredByLaterView(i.position.xy))
    {
        return float4(0.0);
    }

    Sky* s = &sky[view];
    if (s->moon.w > 0.0 && i.light.w > 0.0)
    {
        // Behind the moon.
        Atmosphere a = *atmosphere;
        float3 direction = normalize(viewToLocal(viewRay((i.position.xy - a.area.xy) / a.area.zw)));
        if (dot(s->moon.xyz, direction) > s->moonLight.z)
        {
            return float4(0.0);
        }
    }

    float shareX = cumulative(p.x + 1.0, i.centre.x, i.splat.x) - cumulative(p.x, i.centre.x, i.splat.x);
    float shareY = cumulative(p.y + 1.0, i.centre.y, i.splat.x) - cumulative(p.y, i.centre.y, i.splat.x);
    return float4(i.light.rgb * (shareX * shareY * i.splat.y), 0.0);
}
