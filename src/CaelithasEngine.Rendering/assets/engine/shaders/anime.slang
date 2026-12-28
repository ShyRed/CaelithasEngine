// The Anime Shading Preset (ShadingPreset.Anime), linked into mesh.slang as its ShadingModel: a lit and a shaded tone
// split by a feathered step on half-Lambert, a cool shade tint, a binary highlight, a rim, flat sky ambient and a hard
// shadow threshold. Constants and reasons: docs/design/shading-presets.md and docs/research/shading-presets.md.

import shading;

// Where a surface turns from lit to shaded, in half-Lambert (n·l / 2 + 1 / 2): 0.5 at the terminator for a threshold
// of 1, as Arc System Works' per-vertex threshold (Guilty Gear Xrd); a threshold of 0 shades it all.
static const float AnimeFeather = 0.01;
static const float AnimeLocalFeather = 0.03;
// The shaded tone as a fraction of the lit one, per channel: darker and cooler. Flat ambient adds to it.
static const float3 AnimeShade = float3(0.42, 0.45, 0.57);
// The highlight: a disc of n·h whose radius grows with roughness, white on a dielectric, base colour on a metal; none
// past AnimeSpecularRoughness, and none where SurfaceData.highlight is 0, as on grass.
static const float AnimeSpecularMin = 0.08;
static const float AnimeSpecularMax = 0.45;
static const float AnimeSpecularRoughness = 0.7;
static const float AnimeSpecularWhite = 0.9;
// The rim: where 1 - n·v passes AnimeRimStart, in the light's colour, showing a little on the shaded side too; scaled
// by SurfaceData.rim, so ground and grass, seen at grazing angles throughout, take none.
static const float AnimeRimStart = 0.7;
static const float AnimeRimStrength = 0.35;
// A leaf lit from behind: a flat tone of its transmission colour, this bright, where the light's term passes the edge.
static const float AnimeTransmit = 0.35;
static const float AnimeTransmitEdge = 0.133;
// A metal's base colour darkens its tones by this much, so its highlight carries it.
static const float AnimeMetalDarken = 0.4;

// A step from 0 to 1 as x passes edge, at least a pixel wide so it never aliases.
float featheredStep(float edge, float feather, float x)
{
    float width = max(feather, fwidth(x));
    return smoothstep(edge - width, edge + width, x);
}

float3 animeAlbedo(SurfaceData s)
{
    return s.baseColor * (1.0 - (AnimeMetalDarken * s.metallic));
}

struct Anime : IShadingModel
{
    static float3 shade(SurfaceData s, LightSample light, float2* dfg)
    {
        float noL = dot(s.normal, light.toLight);
        float visible = light.visibility;
        float lit = featheredStep(1.5 - s.threshold, AnimeFeather, (noL * 0.5) + 0.5) * visible;
        float3 albedo = animeAlbedo(s);
        float3 tone = albedo * lerp(AnimeShade, float3(1.0), lit);

        float3 halfway = s.toEye + light.toLight;
        float noH = saturate(dot(s.normal, halfway * rsqrt(max(dot(halfway, halfway), 1e-12))));
        float radius = lerp(AnimeSpecularMin, AnimeSpecularMax, s.perceptualRoughness);
        float highlight = featheredStep(cos(radius), 0.002, noH) * lit * s.highlight
            * (1.0 - smoothstep(AnimeSpecularRoughness - 0.1, AnimeSpecularRoughness, s.perceptualRoughness));
        float3 specular = lerp(float3(AnimeSpecularWhite), s.baseColor, s.metallic) * highlight;

        float rim = featheredStep(AnimeRimStart, AnimeFeather, 1.0 - saturate(dot(s.normal, s.toEye)))
            * saturate(noL + 0.25) * visible * AnimeRimStrength * s.rim;
        return (tone + specular + (rim * ((albedo * 0.5) + 0.5))) * light.color;
    }

    // Flat: the sky's mean over every way a surface could face, so a toon tone stays one colour across a form.
    static float3 ambient(SurfaceData s, AmbientSample ambient, float2* dfg)
    {
        return animeAlbedo(s) * ambient.average * (s.occlusion * ambient.visibility * ambient.canopy);
    }

    static float shadow(float visibility, SurfaceData s)
    {
        return smoothstep(0.4, 0.6, visibility);
    }

    // Light through a leaf as one flat tone: on where Photoreal's term passes a fifth of its peak.
    static float3 transmitted(SurfaceData s, LightSample light)
    {
        float through = featheredStep(AnimeTransmitEdge, AnimeFeather, foliageTransmission(s, light.toLight)) * light.visibility;
        return s.transmission * (AnimeTransmit * through) * light.color;
    }

    // The lit tone alone, with the same step at a fixed softness: a fire's far side stays the night's, not a shaded tone
    // of the fire's colour.
    static float3 local(SurfaceData s, LightSample light)
    {
        float edge = 1.5 - s.threshold;
        float lit = smoothstep(edge - AnimeLocalFeather, edge + AnimeLocalFeather, (dot(s.normal, light.toLight) * 0.5) + 0.5);
        float through = step(AnimeTransmitEdge, foliageTransmission(s, light.toLight));
        return ((animeAlbedo(s) * lit) + (s.transmission * (AnimeTransmit * through))) * light.color * light.visibility;
    }
};

export struct ShadingModel : IShadingModel = Anime;
