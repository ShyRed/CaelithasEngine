// The Photoreal Shading Preset (ShadingPreset.Photoreal): brdf.slang's GGX and Lambert, linked into mesh.slang as its
// ShadingModel (docs/design/shading-presets.md). CaelithasEngine.Rendering.Materials.Brdf is the CPU mirror.

import shading;

struct Photoreal : IShadingModel
{
    static float3 shade(SurfaceData s, LightSample light, float2* dfg)
    {
        return photorealDirect(s, light.toLight, light.color * light.visibility, dfg);
    }

    static float3 ambient(SurfaceData s, AmbientSample ambient, float2* dfg)
    {
        return photorealAmbient(s, ambient, dfg);
    }

    static float shadow(float visibility, SurfaceData s)
    {
        return visibility;
    }

    static float3 transmitted(SurfaceData s, LightSample light)
    {
        return s.transmission * (foliageTransmission(s, light.toLight) * light.visibility) * light.color;
    }

    static float3 local(SurfaceData s, LightSample light)
    {
        return photorealLocal(s, light.toLight, light.color * light.visibility) + transmitted(s, light);
    }
};

export struct ShadingModel : IShadingModel = Photoreal;
