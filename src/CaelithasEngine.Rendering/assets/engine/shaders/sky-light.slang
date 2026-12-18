// The sky's light on a surface (docs/design/sky-ambient.md): included by instances.slang, which every lit draw reads
// it through, and atmosphere-common.slang, whose sky-ambient pass writes it. SkyIrradiance is the CPU mirror of the
// projection and of shWhite; AmbientLight is ViewPass.AmbientLight byte for byte.

// One View's sky light for one Frame. The Atmosphere's sky-ambient pass writes it on the GPU from the View's sky-view
// table; without an Atmosphere the Views pass writes a flat one from DirectionalLight.Ambient.
struct AmbientLight
{
    // rgb: L2 spherical harmonics of the light around the View, cosine-convolved and over pi, pre-exposed, so that a
    // white Lambertian with unit normal n, in the sky's local axes (z up), shows shWhite(sh, n) (Ramamoorthi and
    // Hanrahan 2001). The sky above the horizon, one ground colour below it, and the night floor in band 0.
    // sh[0].w: the luminance a white Lambertian on open level ground shows, lit by the direct light and the sky above,
    // pre-exposed: auto exposure's open light (ExposurePass); 0 without an Atmosphere. The other w are 0.
    float4 sh[9];
    float4 ground;       // rgb: the ground's radiance below the horizon, pre-exposed; w: 1 while the sky radiance image
                         // holds this View's sky, 0 for none, when the specular sky is the harmonics' too
    float4 horizon;      // x: the horizon's zenith angle in radians; y: pi less it; z: the View's layer in the sky
                         // radiance image; w: its last mip
};

// The harmonics' basis, without its normalisation: the sky-ambient pass folds the band's A_l / pi and Y_lm's constant
// squared into each coefficient (SkyIrradiance.Band).
float3 shWhite(float4 sh[9], float3 n)
{
    float3 e = sh[0].rgb
        + (sh[1].rgb * n.y) + (sh[2].rgb * n.z) + (sh[3].rgb * n.x)
        + (sh[4].rgb * (n.x * n.y)) + (sh[5].rgb * (n.y * n.z)) + (sh[6].rgb * ((3.0 * n.z * n.z) - 1.0))
        + (sh[7].rgb * (n.x * n.z)) + (sh[8].rgb * ((n.x * n.x) - (n.y * n.y)));
    return max(e, float3(0.0));
}
