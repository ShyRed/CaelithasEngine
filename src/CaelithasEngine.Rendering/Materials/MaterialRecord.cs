using System.Runtime.InteropServices;
using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Materials;

// materials.slang's MaterialRecord: one Material in the material table, 64 bytes, byte for byte as the shader reads it.
// Texture slots are 16-bit indices into the bindless set, NoTexture for none or not resident yet.
[StructLayout(LayoutKind.Sequential, Size = Bytes)]
internal readonly struct MaterialRecord
{
    public const int Bytes = 64;
    public const uint NoTexture = 0xFFFF;
    public const uint AlphaModeBits = 0x3;
    public const uint DoubleSidedBit = 0x4;
    public const uint FoliageBit = 0x8;
    public const uint HigherHexagonBit = 0x10000;
    public const uint ThinBit = 0x20000;
    public const int CutoffShift = 16;
    public const int HeightScaleShift = 4;
    public const uint HeightScaleBits = 0xFFF;
    public const float HeightScaleUnit = 1f / 16384;

    public readonly float4 BaseColor;
    public readonly float4 Emissive;      // xyz: cd/m²; w: normal scale
    public readonly uint BaseColorNormal; // base colour slot | normal slot << 16
    public readonly uint MetallicRoughnessOcclusion;
    public readonly uint EmissiveHeight;
    public readonly uint TextureScale;    // two halves: u, v
    public readonly float Metallic;
    public readonly float Roughness;
    public readonly float Occlusion;
    public readonly uint Flags;           // alpha mode, double-sided, foliage, height scale from bit 4, alpha cutoff as unorm16 from bit 16, whose last two bits are HigherHexagonBit and ThinBit

    public MaterialRecord(Material material, uint baseColor, uint normal, uint metallicRoughness, uint occlusion, uint emissive, uint height)
    {
        BaseColor = material.BaseColor;
        Emissive = new float4(material.Emissive, material.NormalScale);
        BaseColorNormal = baseColor | (normal << 16);
        MetallicRoughnessOcclusion = metallicRoughness | (occlusion << 16);
        EmissiveHeight = emissive | (height << 16);
        TextureScale = BitConverter.HalfToUInt16Bits((Half)material.TextureScale.X) | ((uint)BitConverter.HalfToUInt16Bits((Half)material.TextureScale.Y) << 16);
        Metallic = Math.Clamp(material.Metallic, 0f, 1f);
        Roughness = Math.Clamp(material.Roughness, 0f, 1f);
        Occlusion = Math.Clamp(material.OcclusionStrength, 0f, 1f);
        var cutoff = (uint)MathF.Round(Math.Clamp(material.AlphaCutoff, 0f, 1f) * 65535f) & ~3u;
        var heightScale = height == NoTexture ? 0 : HeightScaleOf(material);
        Flags = ((uint)material.AlphaMode & AlphaModeBits) | (material.DoubleSided ? DoubleSidedBit : 0) | (material.Foliage ? FoliageBit : 0) | (heightScale << HeightScaleShift) | (cutoff << CutoffShift) | (material.HexJoin == HexJoin.Higher ? HigherHexagonBit : 0) | (material.Thin ? ThinBit : 0);
    }

    // The material's height scale in the record's units, 0 for none; NaN and negatives turn parallax off.
    public static uint HeightScaleOf(Material material) =>
        material.HeightScale > 0 ? (uint)MathF.Round(Math.Min(material.HeightScale / HeightScaleUnit, HeightScaleBits)) : 0;

    // Field by field, without boxing.
    public bool Same(in MaterialRecord other) =>
        BaseColor.Equals(other.BaseColor) && Emissive.Equals(other.Emissive) && BaseColorNormal == other.BaseColorNormal
        && MetallicRoughnessOcclusion == other.MetallicRoughnessOcclusion && EmissiveHeight == other.EmissiveHeight && TextureScale == other.TextureScale
        && Metallic.Equals(other.Metallic) && Roughness.Equals(other.Roughness) && Occlusion.Equals(other.Occlusion) && Flags == other.Flags;
}
