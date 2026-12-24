using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;

namespace WBakeCost;

/// <summary>What the spike's body is made from.</summary>
internal sealed record Body(ulong Seed, double OceanShare)
{
    public double Radius { get; init; } = 6_371_000;
}

/// <summary>Stage 1: plates with noise. Every cell on its own: height before any erosion, and uplift.</summary>
[Deterministic]
internal sealed class Plates
{
    internal const int Count = 24;
    private const double BlendWidth = 0.05;
    private const double BeltWidth = 0.12;

    private readonly double3[] _centre = new double3[Count];
    private readonly double3[] _spin = new double3[Count];
    private readonly bool[] _continent = new bool[Count];
    private readonly Fractal _warpX, _warpY, _warpZ, _ground, _ridge;

    public Plates(Body body, int n)
    {
        var seed = Seed.From(body.Seed).Derive("plates");
        for (var p = 0; p < Count; p++)
        {
            _centre[p] = OnSphere(seed.At((ulong)p).Derive("centre"));
            var axis = OnSphere(seed.At((ulong)p).Derive("axis"));
            _spin[p] = axis * (0.4 + (0.6 * seed.At((ulong)p).Derive("speed").ToUnitDouble()));
            _continent[p] = seed.At((ulong)p).Derive("kind").ToUnitDouble() < 0.4;
        }

        // Octaves down to a wavelength of about two cells: finer ones would only alias.
        var octaves = 1;
        while (1.6 * (1 << octaves) * (Math.PI / 2) < n / 2.0)
        {
            octaves++;
        }

        Octaves = octaves;
        _warpX = new Fractal(seed.Derive("warp-x"), 2.2, 3);
        _warpY = new Fractal(seed.Derive("warp-y"), 2.2, 3);
        _warpZ = new Fractal(seed.Derive("warp-z"), 2.2, 3);
        _ground = new Fractal(seed.Derive("ground"), 1.6, octaves);
        _ridge = new Fractal(seed.Derive("ridge"), 6.4, Math.Max(1, octaves - 2));
    }

    public int Octaves { get; }

    public void Run(Grid grid, Team team, double[] height, double[] uplift) =>
        team.For(grid.Cells, 512, (from, to) =>
        {
            Span<double> dots = stackalloc double[Count];
            for (var c = from; c < to; c++)
            {
                height[c] = Sample(grid.Direction[c], dots, out uplift[c]);
            }
        });

    /// <summary>Height before erosion, and uplift, at any direction.</summary>
    /// <param name="direction">Unit length.</param>
    /// <param name="dots">Room for <see cref="Count"/> numbers.</param>
    /// <param name="uplift">Metres a year.</param>
    internal double Sample(double3 direction, Span<double> dots, out double uplift)
    {
        var q = direction + (new double3(_warpX.Sample(direction), _warpY.Sample(direction), _warpZ.Sample(direction)) * 0.22);
        q *= 1 / Math.Sqrt(Grid.Dot(q, q));
        var home = 0;
        for (var p = 0; p < Count; p++)
        {
            dots[p] = Grid.Dot(q, _centre[p]);
            if (dots[p] > dots[home])
            {
                home = p;
            }
        }

        // Every plate near enough counts, not only the second nearest, so nothing jumps where three plates meet.
        double weights = 0, level = 0, belt = 0;
        for (var p = 0; p < Count; p++)
        {
            var apart = _centre[home] - _centre[p];
            var gap = p == home ? 0 : (dots[home] - dots[p]) / Math.Sqrt(Grid.Dot(apart, apart));
            if (gap < BlendWidth)
            {
                var w = 1 - (gap / BlendWidth);
                w = w * w * (3 - (2 * w));
                weights += w;
                level += w * (_continent[p] ? 400.0 : -4200.0);
            }

            if (p != home && gap < BeltWidth)
            {
                var relative = Grid.Cross(_spin[home] - _spin[p], q);
                var closing = -Grid.Dot(relative, apart) / Math.Sqrt(Grid.Dot(apart, apart));
                var fade = 1 - ((gap / BeltWidth) * (gap / BeltWidth));
                var strength = (_continent[home], _continent[p]) switch
                {
                    (true, true) => 1.0,
                    (true, false) => 0.8,
                    (false, true) => closing > 0 ? -0.4 : 0.2,
                    _ => 0.4,
                };
                belt += closing * strength * fade * fade;
            }
        }

        var noise = _ground.Sample(direction);
        var ridged = 1 - Math.Abs(_ridge.Sample(direction) * 1.6);
        var rise = Math.Min(1.2, Math.Max(0, belt));
        uplift = 4e-5 + (4e-4 * rise);
        return (level / weights) + (1500 * noise) + (rise * 3500 * ridged) + (Math.Max(-1, Math.Min(0, belt)) * 1200);
    }

    // Uniform on the sphere by rejection: no trigonometry, and a fixed bound on the tries.
    private static double3 OnSphere(Seed seed)
    {
        for (ulong k = 0; k < 64; k++)
        {
            var x = (2 * seed.At(3 * k).ToUnitDouble()) - 1;
            var y = (2 * seed.At((3 * k) + 1).ToUnitDouble()) - 1;
            var z = (2 * seed.At((3 * k) + 2).ToUnitDouble()) - 1;
            var square = (x * x) + (y * y) + (z * z);
            if (square is > 0.01 and < 1)
            {
                return new double3(x, y, z) * (1 / Math.Sqrt(square));
            }
        }

        return new double3(0, 0, 1);
    }

    /// <summary>Octaves of <see cref="GradientNoise"/>: lacunarity 2, gain ½, each with its own key and offset, as
    /// today's terrain.</summary>
    [Deterministic]
    private sealed class Fractal
    {
        private readonly NoiseKey[] _keys;
        private readonly double3[] _offsets;
        private readonly double _frequency;

        public Fractal(Seed seed, double frequency, int octaves)
        {
            _frequency = frequency;
            _keys = new NoiseKey[octaves];
            _offsets = new double3[octaves];
            for (var o = 0; o < octaves; o++)
            {
                var octave = seed.At((ulong)o);
                _keys[o] = NoiseKey.From(octave);
                _offsets[o] = new double3(octave.At(1).ToUnitDouble(), octave.At(2).ToUnitDouble(), octave.At(3).ToUnitDouble());
            }
        }

        public double Sample(double3 point)
        {
            double sum = 0, amplitude = 1, frequency = _frequency;
            for (var o = 0; o < _keys.Length; o++)
            {
                sum += amplitude * GradientNoise.Sample(_keys[o], (point * frequency) + _offsets[o]);
                amplitude *= 0.5;
                frequency *= 2;
            }

            return sum;
        }
    }
}
