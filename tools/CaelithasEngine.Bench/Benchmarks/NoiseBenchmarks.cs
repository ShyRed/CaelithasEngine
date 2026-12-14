using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One noise sample with its gradient, over 1,024 points within ±64 cells, per kind: <c>Noise.Gradient</c>,
/// <c>Noise.Fbm4</c> and <c>Noise.Ridged4</c> (4 octaves), <c>Noise.Warp</c> (four gradient samples), <c>Noise.Worley</c>
/// (F1² and F2², 27 cells), and <c>Noise.GradientFloat</c> for the float twin of gradient noise. Times are per sample.
/// </summary>
internal sealed class NoiseSample(string kind) : Benchmark
{
    private const int Points = 1024;

    private readonly NoiseKey _key = NoiseKey.From(Seed.From(1));
    private readonly Fbm _fbm = new(Seed.From(2), 4, frequency: 1, amplitude: 1);
    private readonly DomainWarp _warp = new(Seed.From(3), 0.75);
    private double3[] _points = [];
    private double _sum;

    public override string Name => "Noise." + kind;

    public override int OperationsPerInvoke => Points;

    public static Benchmark[] All() =>
        [new NoiseSample("Gradient"), new NoiseSample("GradientFloat"), new NoiseSample("Fbm4"), new NoiseSample("Ridged4"), new NoiseSample("Warp"), new NoiseSample("Worley")];

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        _points = new double3[Points];
        for (var i = 0; i < Points; i++)
        {
            _points[i] = new double3((random.NextDouble() - 0.5) * 128, (random.NextDouble() - 0.5) * 128, (random.NextDouble() - 0.5) * 128);
        }
    }

    public override void Invoke()
    {
        var sum = 0.0;
        var points = _points;
        switch (kind)
        {
            case "Gradient":
                foreach (var p in points)
                {
                    sum += GradientNoise.Sample(_key, p, out var g) + g.X;
                }

                break;
            case "GradientFloat":
                foreach (var p in points)
                {
                    sum += FloatNoise.Gradient(_key, new float3((float)p.X, (float)p.Y, (float)p.Z), out var g) + g.X;
                }

                break;
            case "Fbm4":
                foreach (var p in points)
                {
                    sum += _fbm.Sample(p, out var g) + g.X;
                }

                break;
            case "Ridged4":
                foreach (var p in points)
                {
                    sum += _fbm.Ridged(p, out var g) + g.X;
                }

                break;
            case "Warp":
                foreach (var p in points)
                {
                    sum += _warp.Sample(p, out var g) + g.X;
                }

                break;
            default:
                foreach (var p in points)
                {
                    sum += WorleyNoise.Sample(_key, p).Y;
                }

                break;
        }

        _sum = sum; // kept, so the JIT cannot drop the calls
    }
}
