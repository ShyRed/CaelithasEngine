using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Views;

// The depth pre-pass's thin G-buffer (docs/design/views-and-depth.md#depth-pre-pass): beside the depth target, a normal
// target and a material target, which every surface the Views draw writes once per pixel before shading. shading.slang's
// PrepassOut and prepassOf write them; this is their CPU mirror. Both are integer formats, so a multisampled pre-pass
// resolves them to sample 0, as it does the stencil: Vulkan allows only an average for a normalised one.
internal readonly record struct ThinGBuffer(GraphResource Normals, GraphResource Materials)
{
    // The normal in view axes, octahedral, each half of the pair a unorm16: EncodeNormal.
    public const VkFormat NormalFormat = VkFormat.R16G16UInt;

    // x: perceptual roughness in 255ths; y: the material byte, Surface's bits.
    public const VkFormat MaterialFormat = VkFormat.R8G8UInt;

    // The material byte: bits 0 and 1 the Shading Preset's Index, bits 2 to 4 what drew the pixel (Surface), bit 5 set
    // where the surface sways in the wind, bit 6 inside a Detail Level fade. 0 where nothing drew.
    public const int SurfaceShift = 2;
    public const int PresetMask = 3;
    public const int SwaysBit = 1 << 5;
    public const int FadingBit = 1 << 6;

    // shading.slang's octahedralUnorm: a unit vector as its octahedral pair, the upper half kept and the lower folded
    // over its edges, each in [0, 65535].
    public static uint2 EncodeNormal(float3 n)
    {
        var sum = MathF.Max(MathF.Abs(n.X) + MathF.Abs(n.Y) + MathF.Abs(n.Z), 1e-12f);
        var (x, y, z) = (n.X / sum, n.Y / sum, n.Z / sum);
        if (z < 0)
        {
            (x, y) = ((1 - MathF.Abs(y)) * (x >= 0 ? 1 : -1), (1 - MathF.Abs(x)) * (y >= 0 ? 1 : -1));
        }

        return new uint2(Unorm16(x), Unorm16(y));
    }

    // The unit vector an encoded pair stands for.
    public static float3 DecodeNormal(uint2 packed)
    {
        var x = (packed.X / 65535f * 2) - 1;
        var y = (packed.Y / 65535f * 2) - 1;
        var z = 1 - MathF.Abs(x) - MathF.Abs(y);
        if (z < 0)
        {
            (x, y) = ((1 - MathF.Abs(y)) * (x >= 0 ? 1 : -1), (1 - MathF.Abs(x)) * (y >= 0 ? 1 : -1));
        }

        var length = MathF.Sqrt((x * x) + (y * y) + (z * z));
        return new float3(x / length, y / length, z / length);
    }

    // The material byte of a surface drawn with a preset.
    public static int MaterialByte(Surface surface, int preset, bool sways = false, bool fading = false) =>
        preset | ((int)surface << SurfaceShift) | (sways ? SwaysBit : 0) | (fading ? FadingBit : 0);

    private static uint Unorm16(float v) => (uint)MathF.Round(Math.Clamp((v * 0.5f) + 0.5f, 0, 1) * 65535);
}

// What drew a pixel of the thin G-buffer, shading.slang's Surface constants.
internal enum Surface
{
    None,
    Solid,
    Cutout,
    Terrain,
    Impostor,
    Outline,
}
