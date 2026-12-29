using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Views;

// The CPU mirror of wind.slang: a Foliage vertex moved by the Wind from its Wind Word, in the mesh's axes with +y up,
// and the most the wind can move one, which the cull grows a Foliage mesh's sphere by. The constants are the shader's.
internal static class FoliageWind
{
    public const float Period = 64;
    public const float MainBend = 0.03f;
    public const float MaxLean = 0.5f;
    public const float BranchSway = 0.04f;
    public const float Flutter = 0.03f;

    // Speed over this is strength 1; strength stops growing at 3.
    public const float SpeedUnit = 10;
    public const float MaxStrength = 3;

    // Stiffness under this sways as this does: no tree is ten times as limp as the default.
    public const float MinStiffness = 0.1f;

    // The waves' cycles per period.
    public const float GustA = 3;
    public const float GustB = 5;
    public const float Trunk = 20;
    public const float BranchBig = 64;
    public const float BranchSmall = 96;
    public const float Bob = 80;
    public const float Leaf = 224;

    private const float Tau = MathF.PI * 2;

    // A Wind's speed in m/s as the shader's strength.
    public static float Strength(float speed) => float.IsFinite(speed) ? Math.Clamp(speed / SpeedUnit, 0, MaxStrength) : 0;

    // A mesh's WindStiffness as the shader's response: 0 does not move.
    public static float Response(float stiffness) => stiffness > 0 && float.IsFinite(stiffness) ? 1 / MathF.Max(stiffness, MinStiffness) : 0;

    // windMargin.
    [HotPath]
    public static float Margin(float strength, float gusts, float response, float height)
    {
        var gust = 1 + gusts;
        var lean = MathF.Min(MainBend * response * strength * strength * gust, MaxLean);
        return (2 * lean * height) + (response * gust * ((1.05f * BranchSway * strength * height) + (Flutter * strength)));
    }

    // windGust: the gusts' factor on the mean wind, 1 +- gusts.
    [HotPath]
    public static float Gust(float gusts, float time, float phase) => 1 + (gusts * 0.5f * (Wave(GustA, time, phase) + Wave(GustB, time, 0.37f + (2 * phase))));

    // windPoseOf and windMoved in one: direction unit and horizontal, word (lever, phase, flutter, size) in [0, 1], time in [0, Period).
    public static float3 Displaced(float3 p, float3 n, float4 word, float3 direction, float strength, float gusts, float time, float phase, float response, float height)
    {
        var drive = strength * response;
        if (drive <= 0)
        {
            return p;
        }

        var gust = Gust(gusts, time, phase);
        height = MathF.Max(height, 1e-3f);
        var lean = MathF.Min(MainBend * response * (strength * strength) * gust, MaxLean) * (0.875f + (0.125f * Wave(Trunk, time, phase)));
        var y = MathF.Max(p.Y, 0) / height;
        var bent = p + (direction * (lean * y * y * height));
        var reach = Length(p);
        bent *= reach / MathF.Max(Length(bent), 1e-6f);

        var lever = word.X * word.X;
        var limbPhase = word.Y + phase;
        var small = Wave(BranchSmall, time, limbPhase);
        var sway = small + ((Wave(BranchBig, time, limbPhase) - small) * word.W);
        var bob = Wave(Bob, time, (1.3f * word.Y) + phase);
        var limb = lever * BranchSway * drive * gust * word.W * height;
        var branch = ((direction * (0.5f + (0.5f * sway))) + (new float3(0, 0.3f, 0) * bob)) * limb;

        var leafPhase = (3 * word.Y) + phase + (0.25f * (p.X + p.Y + p.Z));
        var flutter = n * (word.Z * Flutter * drive * gust * Wave(Leaf, time, leafPhase));
        return bent + branch + flutter;
    }

    // mesh.slang's windPhase: an instance's own phase in [0, 1), instances.slang's scatterRoll of its position's bits
    // plus a hash of its slot in the instance pool.
    public static float Phase(float3 position, uint slot)
    {
        var h = BitConverter.SingleToUInt32Bits(position.X) * 0x9E3779B1u;
        h ^= BitConverter.SingleToUInt32Bits(position.Y) * 0x85EBCA77u;
        h ^= BitConverter.SingleToUInt32Bits(position.Z) * 0xC2B2AE3Du;
        h ^= h >> 15;
        h *= 0x2C1B3C6Du;
        h ^= h >> 13;
        var s = slot * 0x9E3779B1u;
        s ^= s >> 16;
        s *= 0x85EBCA6Bu;
        s ^= s >> 13;
        var phase = ((h >> 8) * (1f / 16777216f)) + ((s >> 8) * (1f / 16777216f));
        return phase - MathF.Floor(phase);
    }

    private static float Wave(float cycles, float time, float phase)
    {
        var turns = (cycles * time / Period) + phase;
        return MathF.Sin(Tau * (turns - MathF.Floor(turns)));
    }

    private static float Length(float3 v) => MathF.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));
}
