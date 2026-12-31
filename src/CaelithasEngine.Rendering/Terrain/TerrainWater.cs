using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Terrain;

// water.slang's TerrainWater, 320 bytes: one terrain's liquid in one View, all 0 for none. The ripples are plane waves
// fixed in the body's axes, so they have no seam and no pole; each wave's phase at the eye is worked out here in double,
// so the shader adds only what lies between the eye and the point.
[StructLayout(LayoutKind.Sequential)]
internal struct TerrainWater : IAddressRecord
{
    // The cells after which the foam's noise repeats: a power of two, as TerrainLook.Period.
    public const int FoamPeriod = 1024;

    public const int WaveCount = 16;
    public const uint NoRow = uint.MaxValue;

    private const double Gravity = 9.81;
    private const double Shortest = 0.12;     // metres
    private const double Longest = 7;
    private const double FoamCell = 0.8;      // metres
    private const double SwashPeriod = 7;     // seconds
    private const double RippleDrift = 2.2;   // cells of 0.2 m a second: the pace of ripples a decimetre long
    private const double RipplePeriod = 4 * FoamPeriod;

    // Cox and Munk's slope variance at a light breeze of 3 m/s, 0.003 + 0.00512 U, of which water.slang never shows
    // FinestVariance as shape. A wave of slope s has s² / 2, and leaning out of the level surface by any angle takes
    // 7/15 of it, averaged over all ways it can point.
    private const double SlopeVariance = 0.018;
    private const double FinestVariance = 0.004;

    private static readonly (double3 Vector, double Speed, double Start)[] _waves = MakeWaves();

    public ulong Depths;
    public ulong Lines;
    public ulong Thirds;
    public uint ShoreRow;
    public float Slope;
    public float4 Foam;
    public float4 Sward;
    public float4 Swash;
    public WaveRows Waves;

    // Of a terrain without liquid, whose Nodes no liquid's pipeline draws. pool: its Tile Pool, which has more bytes a sample than depths and lines, so
    // any index of theirs lies in it. The thirds are asked first for where a slot's own begin, and zeros say that it has none.
    public static TerrainWater None(ulong pool, ulong zeros) => new() { Depths = pool, Lines = pool, Thirds = zeros, ShoreRow = NoRow };

    // The liquid of a terrain whose depths and river lines the Tile Pool keeps at these addresses, for an eye in body axes. seconds: the
    // ripples' clock.
    [HotPath]
    public static TerrainWater Of(ulong depths, ulong lines, ulong thirds, uint shoreRow, float4 sward, double3 eye, double seconds)
    {
        const double cells = 1 / FoamCell;
        var water = new TerrainWater
        {
            Depths = depths,
            Lines = lines,
            Thirds = thirds,
            ShoreRow = shoreRow,
            Slope = (float)Math.Sqrt(2 * (SlopeVariance - FinestVariance) / (WaveCount * (8.0 / 15))),
            Foam = new float4((float)Wrap(eye.X * cells, FoamPeriod), (float)Wrap(eye.Y * cells, FoamPeriod), (float)Wrap(eye.Z * cells, FoamPeriod), (float)cells),
            Sward = sward,
            Swash = new float4(
                (float)Math.Sin(Wrap(seconds, SwashPeriod) * (Math.Tau / SwashPeriod)),
                (float)Wrap(seconds * RippleDrift * 0.48, RipplePeriod),
                (float)Wrap(seconds * RippleDrift * 0.64, RipplePeriod),
                (float)Wrap(seconds * RippleDrift * 0.60, RipplePeriod)),
        };
        for (var i = 0; i < WaveCount; i++)
        {
            ref readonly var wave = ref _waves[i];
            var phase = double3.Dot(wave.Vector, eye) - Wrap(wave.Speed * seconds, Math.Tau) + wave.Start;
            water.Waves[i] = new float4((float)wave.Vector.X, (float)wave.Vector.Y, (float)wave.Vector.Z, (float)Wrap(phase, Math.Tau));
        }

        return water;
    }

    private static double Wrap(double value, double period) => value - (Math.Floor(value / period) * period);

    // Lengths spread evenly in octaves; ways spread evenly over the sphere, taken in an order that gives waves of like
    // length unlike ways.
    private static (double3, double, double)[] MakeWaves()
    {
        var waves = new (double3, double, double)[WaveCount];
        for (var i = 0; i < WaveCount; i++)
        {
            var length = Shortest * Math.Pow(Longest / Shortest, i / (double)(WaveCount - 1));
            var number = Math.Tau / length;
            var way = i * 7 % WaveCount;
            var z = 1 - (((2 * way) + 1) / (double)WaveCount);
            var across = Math.Sqrt(1 - (z * z));
            var turn = way * Math.PI * (3 - Math.Sqrt(5));

            // As the shader reads it: a float's rounding, times the eye's distance from the body's centre, would shift the
            // phase by many waves.
            var vector = new double3((float)(across * Math.Cos(turn) * number), (float)(across * Math.Sin(turn) * number), (float)(z * number));
            waves[i] = (vector, Math.Sqrt(Gravity * number), i * 2.399963);
        }

        return waves;
    }

    [InlineArray(WaveCount)]
    public struct WaveRows
    {
        private float4 _first;
    }

    public readonly string? WrongAddress(ulong zeros) =>
        GpuDevice.IsNull(Depths) ? nameof(Depths) :
        GpuDevice.IsNull(Lines) ? nameof(Lines) :
        GpuDevice.IsNull(Thirds) ? nameof(Thirds) : null;
}
