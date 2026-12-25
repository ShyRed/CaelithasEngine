// Shared by the clouds pass (clouds.slang) and the flat layer (clouds-flat.slang): the layer's shell, the clouds' phase
// function and the fades. Units: metres.

static const float DetailTile = 400.0;      // of the 32³ detail volume
static const float WeatherTile = 38400.0;   // of the 256² weather noise: a multiple of both, the noise origin's wrap
static const float FadeStart = 30000.0;     // clouds fade out between these distances, where the march is coarse and
static const float FadeEnd = 60000.0;       // the Aerial Perspective hides them
static const float Erosion = 0.5;           // how deep the detail volume erodes a cloud's edge (Schneider 2015: 0.2 to 0.5)
static const float Core = 3.0;              // density scale: the shape's remap peaks near a third
static const float Shaper = 0.4;            // the eroded density's power above the wisp band, for a thin dense skin (Nubis³)
static const float FoldShare = 0.5;         // how much of the billowy erosion is the folded detail (Nubis³'s ridge fold)
static const float ForwardG = 0.8;
static const float BackG = -0.3;
static const float ForwardShare = 0.7;
static const uint Octaves = 4;              // multiple scattering (Hillaire 2016): each octave scales the extinction
static const float OctaveExtinction = 0.25; // by a, the light by b and the phase's g by c, a <= b; without them the
static const float OctaveLight = 0.75;      // inside of a cumulus goes black, where the real one is lit by its many
static const float OctavePhase = 0.5;       // orders of scattering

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

// The stretch of the ray inside the layer: start in x, end in y; x >= y for none.
float2 layerSpan(float bottom, float top, float3 direction)
{
    // Selects, not early returns: llvmpipe crashed on this shader with divergent returns before the march (#250).
    float h = atmosphere->radii.z;
    float mu = direction.z;
    float2 lower = shellHits(h, mu, bottom);
    float2 upper = shellHits(h, mu, top);
    bool below = h < bottom;
    bool inside = !below && h <= top;
    bool missed = below ? distanceToGround(h, mu) >= 0.0 : (!inside && upper.x < 0.0);
    float start = below ? lower.y : (inside ? 0.0 : upper.x);
    float end = below ? upper.y : (lower.x > 0.0 ? lower.x : upper.y);
    return missed ? float2(1.0, 0.0) : float2(start, min(end, FadeEnd));
}

// The altitude a distance t along the ray, and its radius.
float altitudeAlong(float mu, float t, out float radius)
{
    float h = atmosphere->radii.z;
    float r = ground() + h;
    float grown = t * (t + (2.0 * r * mu));
    radius = sqrt(max(0.0, (r * r) + grown));
    return ((h * ((2.0 * ground()) + h)) + grown) / (radius + ground());
}

float henyeyGreenstein(float g, float cosTheta)
{
    float g2 = g * g;
    float denominator = 1.0 + g2 - (2.0 * g * cosTheta);
    return (1.0 - g2) / (4.0 * Pi * denominator * sqrt(denominator));
}

float phase(float cosTheta, float scale)
{
    return lerp(henyeyGreenstein(BackG * scale, cosTheta), henyeyGreenstein(ForwardG * scale, cosTheta), ForwardShare);
}

// Interleaved gradient noise (Jimenez 2014), stepped by the Frame counter.
float gradientNoiseAt(float2 pixel, float frame)
{
    float2 at = pixel + (5.588238 * frame);
    return frac(52.9829189 * frac((0.06711056 * at.x) + (0.00583715 * at.y)));
}

// A ray's clouds, faded out for an eye high above the layer (CloudRecord.Medium.W), where the march ends short of it.
float4 seenFromHigh(CloudView c, float4 cloud)
{
    // Whole to the bit where it does not fade.
    return c.medium.w >= 1.0 ? cloud : float4(cloud.rgb * c.medium.w, lerp(1.0, cloud.a, c.medium.w));
}
