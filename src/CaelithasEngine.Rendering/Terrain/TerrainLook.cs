using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Rendering.Terrain;

// terrain.slang's TerrainLook, 1,456 bytes: one terrain's far field (TerrainFarField) in one View, all 0 for none, and how much
// of a step was still to come when each cascade drew its casters (TerrainDraw.KeepShadowSteps), and what its Surface Classes look like from far. The
// static members mirror the shader's farPoint, farField and farTint for the CPU tests.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct TerrainLook
{
    // The cells after which the coarsest octave repeats: a power of two, so the shader's wrap is a mask. A finer octave
    // of m cells a cell repeats after m times as many; only a whole m keeps it continuous where the origin wraps.
    public const int Period = 1024;

    // Where the patches are full, in times where they begin (TerrainFarField.PatchesFrom): 280 m from 128.
    private const double PatchesFull = 280.0 / 128;

    // farField's contrast: gradient noise rarely passes 0.5.
    private const float Contrast = 3.2f;

    public float4 Origin { get; private init; }      // xyz: the eye in cells, less whole periods; w: cells per metre

    public float4 Tint { get; private init; }        // rgb: ln(dry / wet) / 2; w: ln(1 + brightness)

    public float4 Patches { get; private init; }     // x: where they start, metres; y: where they are full; z: 1 where they vary bare ground too; w: 1 with a far field

    public float4 Forest { get; private init; }      // rgb: its crowns' colour; w: 1 with a forest

    public float4 ForestRange { get; private init; } // x, y: the heights it grows between; z: its steepest slope's cosine; w: the trees' reach

    public uint4 KindKey { get; private init; }      // the noise fields: the kind, the brightness, the forest's stands and crowns

    public uint4 LightKey { get; private init; }

    public uint4 ForestKey { get; private init; }

    public float4 ShadowsToCome { get; init; }

    public float2 Textures { get; init; } // x: 1 where a step swaps its ground's textures out of focus rather than dissolve them; y: the ground patterns' material

    public uint2 LightTiles { get; init; } // the address its Light Tiles start at, low half first: never as floats, whose bits a driver may change

    public ClassColours ClassColours { get; init; } // by the class's number, packed; for Nodes so large that four don't do (ClassGrounds.Of)

    public float4 Patterns { get; init; } // xyz: the eye in tiles of the ground patterns, less whole periods; w: tiles per metre, 0 without them (PatternsOf)

    public ClassLooks ClassLooks { get; init; } // by the class's number: how it is wooded, weathered and overgrown (ClassGrounds)

    [HotPath]
    public static TerrainLook Of(TerrainFarField? far, double3 eye)
    {
        if (far is null)
        {
            return default;
        }

        var cellsPerMetre = 1 / far.PatchSize;
        var forest = far.Forest;
        return new TerrainLook
        {
            Origin = new float4(OriginOf(eye, cellsPerMetre), (float)cellsPerMetre),
            Tint = new float4(TintOf(far), MathF.Log(1 + far.Brightness)),
            Patches = new float4((float)far.PatchesFrom, (float)(far.PatchesFrom * PatchesFull), far.VariesBareGround ? 1 : 0, 1),
            Forest = forest is null ? default : new float4(forest.Colour, 1),
            ForestRange = forest is null ? default : new float4(Finite(forest.MinAltitude), Finite(forest.MaxAltitude), (float)Math.Cos(forest.MaxSlope), (float)forest.Reach),
            KindKey = KeyOf(far, 1),
            LightKey = KeyOf(far, 2),
            ForestKey = KeyOf(far, 3),
        };
    }

    // The eye in cells along the body's axes, less whole periods, in double, as TerrainDraw.TextureOrigin.
    public static float3 OriginOf(double3 eye, double cellsPerMetre)
    {
        return new float3((float)Remainder(eye.X * cellsPerMetre), (float)Remainder(eye.Y * cellsPerMetre), (float)Remainder(eye.Z * cellsPerMetre));

        static double Remainder(double value) => value - (Math.Floor(value / Period) * Period);
    }

    // Where the eye is in a pattern's tiles, by its own size and not the far field's, which differs with the Graphics Quality.
    public static float4 PatternsOf(double3 eye, double metres)
    {
        const int Period = ClassGrounds.PatternPeriod;
        return new float4((float)Remainder(eye.X / metres), (float)Remainder(eye.Y / metres), (float)Remainder(eye.Z / metres), (float)(1 / metres));

        static double Remainder(double value) => value - (Math.Floor(value / Period) * Period);
    }

    // farField: two octaves of a field at a point in cells, from -1 to 1, none faded by its footprint.
    public static float FieldAt(uint4 key, float3 point)
    {
        var coarse = FloatNoise.Gradient(new NoiseKey(key.X, key.Y, key.Z), point, new uint3(Period, Period, Period), out _);
        var fine = FloatNoise.Gradient(new NoiseKey(key.Y, key.Z, key.X), point * 2, new uint3(2 * Period, 2 * Period, 2 * Period), out _);
        var sum = (coarse + (0.5f * fine)) * Contrast;
        return sum / MathF.Sqrt(1 + (sum * sum));
    }

    // farTint: what the sward's colour is multiplied by where the kind and the brightness fields hold these values.
    public float3 TintAt(float kind, float light) =>
        new(
            MathF.Exp((Tint.X * kind) + (Tint.W * light)),
            MathF.Exp((Tint.Y * kind) + (Tint.W * light)),
            MathF.Exp((Tint.Z * kind) + (Tint.W * light)));

    // No limit as a height no ground reaches: a smoothstep between infinite edges is NaN.
    private static float Finite(double altitude) => (float)Math.Clamp(altitude, -1e7, 1e7);

    private static float3 TintOf(TerrainFarField far) => new(
        0.5f * MathF.Log(far.Dry.X / far.Wet.X), 0.5f * MathF.Log(far.Dry.Y / far.Wet.Y), 0.5f * MathF.Log(far.Dry.Z / far.Wet.Z));

    private static uint4 KeyOf(TerrainFarField far, ulong field)
    {
        var key = NoiseKey.From(far.Seed.At(field));
        return new uint4(key.X, key.Y, key.Z, 0);
    }
}

// 64 packed colours (ClassGrounds.Pack).
[InlineArray(16)]
internal struct ClassColours : IEquatable<ClassColours>
{
    private uint4 _first;

    public readonly bool Equals(ClassColours other) => ((ReadOnlySpan<uint4>)this).SequenceEqual(other);

    public override readonly bool Equals(object? obj) => obj is ClassColours other && Equals(other);

    public override readonly int GetHashCode() => this[0].GetHashCode();
}

// 64 rows, one for each class (ClassGrounds.Liven).
[InlineArray(64)]
internal struct ClassLooks : IEquatable<ClassLooks>
{
    private uint4 _first;

    public readonly bool Equals(ClassLooks other) => ((ReadOnlySpan<uint4>)this).SequenceEqual(other);

    public override readonly bool Equals(object? obj) => obj is ClassLooks other && Equals(other);

    public override readonly int GetHashCode() => this[0].GetHashCode();
}
