// The flat cloud layer (CloudQuality.Flat, #266, docs/design/clouds-and-weather-look.md): the Low and Medium presets'
// clouds, traced at half the Scene Target's size, one pixel in 16 a Frame, one in 4 on a turn
// (AtmospherePass.FlatClouds.cs). Included by clouds.slang.
// - Its field is the volumetric layer's own clouds, each column of them kept as two heights, where it starts and where it
//   ends (clouds.slang's flatMain), over one weather tile. The clouds stand where the volumetric ones do.
// - A ray from below meets flat bases and lit sides, as it does under a real cumulus, which one shell with a pattern on it
//   never shows: it marches the slab between the two heights and tests how much of each step's rise lies inside the
//   column there. The field also holds how far the nearest cloud is, so a ray crosses clear sky in a step or two.
// - The light is the volumetric layer's: the sun or the moon through four samples of the field towards it, the same phase
//   and scattering octaves, and the View's sky light from above and below.

static const uint FlatSteps = 28;           // along the ray, at most: few rays take more than ten
static const float FlatFirstStep = 45.0;    // metres: the shortest step, near the View: a longer one jumps a thin lobe, in rows
static const float FlatNear = 127.0;        // the farthest cloud the field tells, in its texels
static const uint FlatRefinements = 2;      // halvings of the step a cloud was met in, so its skin is not the steps'
static const uint FlatReaches = 4;          // samples towards the light
static const float FlatReach[4] = { 45.0, 150.0, 420.0, 1100.0 }; // metres
static const float FlatVisit = 0.25;        // a visited pixel's weight in its history: the steps' offsets average out over a few
static const float FlatCovered = 65504.0;   // the distance of a buffer texel none reads: beyond every cloud's
static const float FlatOpaque = 0.04;       // the march stops below this transmittance
static const float FlatDome = 1.25;         // how full a column's dome is
static const float FlatDiffusion = 0.11;    // how fast a cloud's depth dims the light that diffuses down through it
static const float FlatFoot = 60.0;         // metres above a column's bottom in which its density rises: bases stay flat

// The field at a point of the noise's plane, metres: x, y: the column's bottom and top, 0 to 1 from the layer's base to
// its top, equal where there is no cloud; z: how far into the cloud the column stands, 0 at its rim to about 0.5; w: how
// far the nearest cloud's column is at least, metres. size: the width to average over, metres.
float4 flatColumn(CloudView c, float2 n, float size)
{
    float texel = WeatherTile / c.flat.z;
    float wide = max(size / texel, 1.0);
    float4 column = flatTable.SampleLevel(n / WeatherTile, log2(wide));
    return float4(column.xyz, ((column.w * FlatNear) - (2.0 * wide)) * texel);
}

// How deep the billows cut at a noise point, from the volumetric layer's detail volume by its own rule (clouds.slang's
// erodedDensity): wisps at a cloud's base, billows with folded creases above, deeper towards the layer's top. They fade to
// their mean where a pixel is wider than they are, as the volume has no mips.
float flatErosion(float2 n, float y, float depth, float size)
{
    float detail = detailTable.SampleLevel(float3(n, y * depth) / DetailTile, 0);
    detail = lerp(detail, 0.5, saturate((size - 15.0) / 30.0));
    float folded = abs((abs((2.0 * detail) - 1.0) * 2.0) - 1.0);
    float billowy = lerp(1.0 - detail, folded * folded, FoldShare);
    return lerp(detail, billowy, saturate(y * 8.0)) * lerp(Erosion * 0.7, Erosion * 1.4, saturate(y));
}

// The volumetric layer's density before its erosion as the column tells it, over a rise of 2 half around height y: a dome
// under its top, a flat foot at its bottom.
float flatProfile(float4 column, float y, float half, float depth)
{
    float low = max(column.x, y - half);
    float high = min(column.y, y + half);
    float h = (0.5 * (low + high) - column.x) / max(column.y - column.x, 1e-3);
    float dome = saturate(FlatDome * (1.0 - (h * h))) * saturate((h * (column.y - column.x) * depth / FlatFoot) + 0.4);
    return high > low ? column.z * dome * saturate((high - low) / (2.0 * half)) : 0.0;
}

// The density with the billows cut out of it at height y, and its thin dense skin above the wisps of the base
// (erodedDensity's).
float flatEroded(float profile, float erosion, float y)
{
    return pow(saturate((profile - erosion) / (1.0 - erosion) * Core), lerp(1.0, Shaper, saturate((y - 0.1) * 10.0)));
}

// The point a distance t along a direction, in the noise's plane.
float2 flatPoint(CloudView c, float3 direction, float t)
{
    return float2(dot(direction, c.noiseX.xyz), dot(direction, c.noiseY.xyz)) * t + float2(c.noiseX.w, c.noiseY.w);
}

// The light a cloud's skin sends along the ray that enters it at a distance: the sun's or the moon's through the field
// towards it, and the sky's and the ground's.
float3 flatLight(CloudView c, float3 direction, float enter, float fine, float cosTheta, float3 towards, float depth)
{
    Atmosphere a = *atmosphere;
    float3 light = c.light.xyz;
    float extinction = c.medium.x;

    // Half a mean free path in.
    float skin = enter + (0.5 / max(extinction, 1e-4));
    float2 p = flatPoint(c, direction, skin);
    float radius;
    float altitude = altitudeAlong(direction.z, skin, radius);
    float up = (altitude - c.layer.x) / depth;
    float sunCosZenith = (dot(direction * skin, light) + ((ground() + a.radii.z) * light.z)) / radius;
    bool set = sunCosZenith < 0.0 && radius * sqrt(max(0.0, 1.0 - (sunCosZenith * sunCosZenith))) <= ground();
    float3 sunlight = set ? float3(0.0) : (c.light.w > 0.0 ? c.lightColour.rgb : transmittanceToSun(altitude, sunCosZenith) * a.sun.y);

    float shade = 0.0;
    float reached = 0.0;
    for (uint r = 0; r < FlatReaches; r++)
    {
        float reach = FlatReach[r];
        float2 q = p + (towards.xy * reach);
        float height = up + (towards.z * reach);
        float solid = flatProfile(flatColumn(c, q, max(fine, 0.25 * reach)), height, max(0.25 * reach / depth, 0.01), depth);
        // The billows shade one another over the first two reaches; farther, their mean does.
        solid = flatEroded(solid, r < 2 ? flatErosion(q, height, depth, fine) : 0.25, height);
        shade += solid * (reach - reached);
        reached = reach;
    }

    float scattered = 0.0;
    float ka = extinction;
    float kb = 1.0;
    float kg = 1.0;
    for (uint o = 0; o < Octaves; o++)
    {
        scattered += kb * phase(cosTheta, kg) * exp(-shade * ka);
        ka *= OctaveExtinction;
        kb *= OctaveLight;
        kg *= OctavePhase;
    }

    // The sky's light comes down through the cloud above as a diffusing layer lets it, 1 / (1 + 0.75 (1 - g) tau), g 0.85:
    // a base is darkest under the thickest part, and thin parts glow. The ground's comes from below.
    float4 above = flatColumn(c, p, 0.0);
    float through = 1.0 / (1.0 + (FlatDiffusion * extinction * above.z * max(above.y - up, 0.0) * depth));
    AmbientLight ambient = ambientOut[view];
    float3 sky = shWhite(ambient.sh, float3(0.0, 0.0, 1.0));
    float3 below = shWhite(ambient.sh, float3(0.0, 0.0, -1.0));
    float3 around = lerp(below, sky, saturate(up)) * lerp(0.5, 1.0, saturate(up)) * (0.35 + (0.65 * through));
    return (sunlight * scattered) + around;
}

// The flat clouds along a direction (local axes) from the View: pre-exposed luminance and transmittance, and their
// transmittance-weighted distance. Clear past `farthest`, the surface behind which nothing shows. pixel: the angle the ray
// stands for; jitter: how much of its steps the march takes, 0 to 1. lit: false for the transmittance alone. No early
// return: llvmpipe crashed on divergent ones before a march (#250).
float4 flatClouds(CloudView c, float3 direction, float pixel, float jitter, float farthest, bool lit, out float distance)
{
    float bottom = c.layer.x;
    float depth = max(c.layer.y - c.layer.x, 1.0);
    float2 span = layerSpan(bottom, c.flat.x, direction);
    float last = min(span.y, farthest);
    float extinction = c.medium.x;
    float3 light = c.light.xyz;
    float3 towards = float3(dot(light, c.noiseX.xyz), dot(light, c.noiseY.xyz), light.z / depth);
    float across = max(length(direction.xy), 1e-3);
    float transmittance = 1.0;
    float t = span.x;
    float2 skin = float2(span.x);   // from the last clear sample to the first inside, of the cloud that covers most
    float2 met = float2(span.x);    // the same of the cloud the ray is in
    float most = 0.0;
    float covers = 0.0;
    float radius;
    for (uint i = 0; i < FlatSteps && transmittance > FlatOpaque && t < last; i++)
    {
        // At least so long that the steps left cross most of what is left.
        float dt = max(FlatFirstStep + (0.018 * t), (span.y - t) / (2.5 * float(FlatSteps - i)));
        float fine = t * pixel;
        float middle = t + (jitter * dt);
        float y = (altitudeAlong(direction.z, middle, radius) - bottom) / depth;
        float2 n = flatPoint(c, direction, middle);
        float4 column = flatColumn(c, n, max(fine, 0.35 * dt * across));
        float profile = flatProfile(column, y, max(0.5 * dt * abs(direction.z) / depth, 0.012), depth);
        float inside = profile > 0.0 ? flatEroded(profile, flatErosion(n, y, depth, fine), y) : 0.0;

        // Clear air: on to where the nearest column may start.
        met = inside > 0.0 ? float2(met.x, covers > 0.0 ? met.y : middle) : float2(middle);
        float segment = exp(-extinction * inside * dt * saturate((FadeEnd - middle) / (FadeEnd - FadeStart)));
        covers = inside > 0.0 ? covers + (transmittance * (1.0 - segment)) : 0.0;
        skin = covers > most ? met : skin;
        most = max(most, covers);
        transmittance *= segment;
        t = inside > 0.0 ? t + dt : max(t + dt, middle + (column.w / across));
    }

    // Where the ray enters that cloud, by halving the way from the last clear sample: the shaded point follows the cloud's
    // skin, not the steps. Lit once, after the march: a GPU runs its rays in groups, and in the loop one ray or another of a
    // group would be at its cloud in nearly every step.
    float3 luminance = float3(0.0);
    distance = skin.y;
    if (lit && transmittance < 1.0)
    {
        float fine = skin.y * pixel;
        for (uint r = 0; r < FlatRefinements; r++)
        {
            float between = 0.5 * (skin.x + skin.y);
            float at = (altitudeAlong(direction.z, between, radius) - bottom) / depth;
            float2 q = flatPoint(c, direction, between);
            bool hit = flatEroded(flatProfile(flatColumn(c, q, fine), at, 0.005, depth), flatErosion(q, at, depth, fine), at) > 0.0;
            skin = hit ? float2(skin.x, between) : float2(between, skin.y);
        }

        distance = skin.y;
        luminance = flatLight(c, direction, distance, fine, dot(direction, light), towards, depth);
    }

    // What is left behind the last step shown is under FlatOpaque: taken as covered.
    float through = saturate((transmittance - FlatOpaque) / (1.0 - FlatOpaque));
    return seenFromHigh(c, float4(safe(luminance * (1.0 - through)), through));
}
