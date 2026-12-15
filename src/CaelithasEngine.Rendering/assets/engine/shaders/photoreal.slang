// The Photoreal Shading Preset (ShadingPreset.Photoreal): brdf.slang's GGX and Lambert, linked into mesh.slang as its
// ShadingModel (docs/design/shading-presets.md). CaelithasEngine.Rendering.Materials.Brdf is the CPU mirror.

import shading;

struct Photoreal : IShadingModel
{
    static float3 shade(SurfaceData s, LightSample light, float2* dfg)
    {
        return photorealDirect(s, light.toLight, light.color * light.visibility, dfg);
    }

    static float3 ambient(SurfaceData s, float3 ambientColor, float2* dfg)
    {
        return photorealAmbient(s, ambientColor, dfg);
    }

    static float shadow(float visibility, SurfaceData s)
    {
        return visibility;
    }
};

export struct ShadingModel : IShadingModel = Photoreal;
