using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Views;

// The depth pre-pass's thin G-buffer (docs/design/depth-prepass.md): beside the depth target, a normal target, a
// material target and a motion target, which every surface the Views draw writes once per pixel before shading.
// shading.slang's PrepassOut, prepassOf and motionOf write them; this is their CPU mirror. A multisampled pre-pass
// resolves the integer ones to sample 0, as it does the stencil: Vulkan allows nothing else for them. Motion, a float
// target, can only average its samples; TAA, its reader, turns MSAA off.
internal readonly record struct ThinGBuffer(GraphResource Normals, GraphResource Materials, GraphResource Motion)
{
    // The pre-pass's colour attachments, in this order: normal, material, motion.
    public const int Targets = 3;

    // The normal in view axes, octahedral, each half of the pair a unorm16: EncodeNormal.
    public const VkFormat NormalFormat = VkFormat.R16G16UInt;

    // x: perceptual roughness in 255ths; y: the material byte, Surface's bits.
    public const VkFormat MaterialFormat = VkFormat.R8G8UInt;

    // Where the pixel's surface was on the last Frame's screen less where it is, in widths and heights of its View, +y
    // down: MotionOf. 0 where nothing drew, which a reader reprojects by the camera alone.
    public const VkFormat MotionFormat = VkFormat.R16G16SFloat;

    // The most a pixel's motion holds, either way: shading.slang's MotionLargest.
    public const float MotionLargest = 64;

    // The material byte: bits 0 and 1 the Shading Preset's Index, bits 2 to 4 what drew the pixel (Surface), bit 5 set
    // where the surface sways in the wind, bit 6 inside a Detail Level fade, bit 7 where it is thin (Material.Thin). 0 where nothing drew.
    public const int SurfaceShift = 2;
    public const int PresetMask = 3;
    public const int SwaysBit = 1 << 5;
    public const int FadingBit = 1 << 6;
    public const int ThinBit = 1 << 7;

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

    // A surface's motion from its clip position's x, y and w in this Frame and the last, as shading.slang's motionOf in
    // float; the target then rounds it to half.
    public static float2 MotionOf(float3 now, float3 before)
    {
        var x = ((before.X / MathF.Max(before.Z, 1e-6f)) - (now.X / MathF.Max(now.Z, 1e-6f))) * 0.5f;
        var y = ((before.Y / MathF.Max(before.Z, 1e-6f)) - (now.Y / MathF.Max(now.Z, 1e-6f))) * 0.5f;
        return new float2(Math.Clamp(float.IsNaN(x) ? 0 : x, -MotionLargest, MotionLargest), Math.Clamp(float.IsNaN(y) ? 0 : y, -MotionLargest, MotionLargest));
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
    Water,
}
