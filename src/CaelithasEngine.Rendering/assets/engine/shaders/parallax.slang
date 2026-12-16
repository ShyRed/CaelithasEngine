// Parallax occlusion mapping (Tatarchuk 2006), shared by mesh.slang and terrain.slang: a linear search down the eye ray
// through a height map, then the intersection between the last two samples. docs/design/materials.md ("Parallax")
// gives the reasons. Include after materials.slang.

// Steps along the ray: the most at a grazing view, a quarter of that looking straight down (Tatarchuk's lerp by n·v).
// The View's most (RenderingSettings.ParallaxSteps) is at most ParallaxMaxSteps.
static const float ParallaxMaxSteps = 32.0;
// The height map's mip level over which the effect fades out, by its texels per pixel: full up to level 2, none from 3.
static const float ParallaxFadeLevel = 2.0;
// The distance in metres over which it fades out, and is off beyond.
static const float ParallaxFadeStart = 12.0;
static const float ParallaxFadeEnd = 15.0;
// The eye ray's slope is limited to this n·v, so a grazing ray does not shift the texture across the whole surface.
static const float ParallaxMinNoV = 0.15;

// How much of the effect a pixel gets: 1 near and finely sampled, 0 once the height map's level 3 or the fade's end
// is reached. size: the height map's texels along u and v; dx, dy: the coordinates' derivatives in repeats.
float parallaxFade(float2 size, float2 dx, float2 dy, float distance)
{
    float2 x = dx * size;
    float2 y = dy * size;
    float level = 0.5 * log2(max(max(dot(x, x), dot(y, y)), 1e-12));
    float byLevel = saturate(ParallaxFadeLevel + 1.0 - level);
    float byDistance = saturate((ParallaxFadeEnd - distance) / (ParallaxFadeEnd - ParallaxFadeStart));
    return byLevel * byDistance;
}

// The step count for the eye's slope over the surface, n·v, with at most most steps.
float parallaxSteps(float noV, float most)
{
    return round(lerp(most, most * 0.25, saturate(noV)));
}

// The coordinates where the eye ray meets the height map: uv moved by up to shift, which is the move at the map's
// full depth (height 0). The map's height is in R, 1 at the surface. slot: a bindless texture, never NoTexture: the
// caller passes 0 and steps 0 for none. Gradients come from the unshifted coordinates, as the loop's own would not be
// defined and the shift jumps between steps. No depth is written: shadows, decals and the Hi-Z pyramid see the
// undisplaced surface.
float2 parallaxShifted(uint slot, float2 uv, float2 dx, float2 dy, float2 shift, float steps)
{
    if (steps < 1.0)
    {
        return uv;
    }

    Sampler2D map = textures[NonUniformResourceIndex(slot)];
    float layer = 1.0 / steps;
    float2 step = shift * layer;
    float2 at = uv;
    float depth = 0.0;
    float gap = 1.0 - map.SampleGrad(at, dx, dy).r;
    float2 before = at;
    float beforeGap = gap;
    for (int i = 0; i < int(ParallaxMaxSteps); i++)
    {
        // gap: how far the map's surface lies below the ray at this step; at or above it, the ray has gone in.
        if (float(i) >= steps || gap <= depth)
        {
            break;
        }

        before = at;
        beforeGap = gap - depth;
        at += step;
        depth += layer;
        gap = 1.0 - map.SampleGrad(at, dx, dy).r;
    }

    // Between the last step above the surface and the first at or below it, where the two gaps' line crosses zero.
    float after = gap - depth;
    float t = beforeGap / max(beforeGap - after, 1e-6);
    return after >= 0.0 ? at : lerp(before, at, saturate(t));
}
