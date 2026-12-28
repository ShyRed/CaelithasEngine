using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A number on the way to a height: alone (<see cref="Height"/>), or with its two slopes (<see cref="Sloped"/>). One formula written for
/// it gives the same height to the bit either way, and what is not asked for costs nothing.</summary>
internal interface ISloped<T>
    where T : struct, ISloped<T>
{
    double Value { get; }

    static abstract T operator +(T a, T b);

    static abstract T operator +(T a, double b);

    static abstract T operator -(T a, T b);

    static abstract T operator -(double a, T b);

    static abstract T operator *(T a, T b);

    static abstract T operator *(T a, double b);

    static abstract T operator /(T a, T b);

    /// <summary>A number with its slopes to the east and to the north, per radian.</summary>
    static abstract T Of(double value, double east = 0, double north = 0);

    static abstract T Root(T a);

    static abstract T Power(T a, double power);

    static abstract T Noise(in NoiseKey key, T x, T y, T z);

    static abstract T Sample(Fbm noise, double3 place, double3 east, double3 north);
}

/// <summary>A height alone.</summary>
[Deterministic]
internal readonly record struct Height(double Value) : ISloped<Height>
{
    public static Height operator +(Height a, Height b) => new(a.Value + b.Value);

    public static Height operator +(Height a, double b) => new(a.Value + b);

    public static Height operator -(Height a, Height b) => new(a.Value - b.Value);

    public static Height operator -(double a, Height b) => new(a - b.Value);

    public static Height operator *(Height a, Height b) => new(a.Value * b.Value);

    public static Height operator *(Height a, double b) => new(a.Value * b);

    public static Height operator /(Height a, Height b) => new(a.Value / b.Value);

    public static Height Of(double value, double east = 0, double north = 0) => new(value);

    public static Height Root(Height a) => new(Math.Sqrt(a.Value));

    public static Height Power(Height a, double power) => new(DetMath.Pow(a.Value, power));

    public static Height Noise(in NoiseKey key, Height x, Height y, Height z) => new(GradientNoise.Sample(key, new double3(x.Value, y.Value, z.Value)));

    public static Height Sample(Fbm noise, double3 place, double3 east, double3 north) => new(noise.Sample(place));
}

/// <summary>A height and how it changes to the east and to the north, per radian.</summary>
[Deterministic]
internal readonly record struct Sloped(double Value, double East, double North) : ISloped<Sloped>
{
    public static Sloped operator +(Sloped a, Sloped b) => new(a.Value + b.Value, a.East + b.East, a.North + b.North);

    public static Sloped operator +(Sloped a, double b) => new(a.Value + b, a.East, a.North);

    public static Sloped operator -(Sloped a, Sloped b) => new(a.Value - b.Value, a.East - b.East, a.North - b.North);

    public static Sloped operator -(double a, Sloped b) => new(a - b.Value, -b.East, -b.North);

    public static Sloped operator *(Sloped a, Sloped b) => new(a.Value * b.Value, (a.East * b.Value) + (a.Value * b.East), (a.North * b.Value) + (a.Value * b.North));

    public static Sloped operator *(Sloped a, double b) => new(a.Value * b, a.East * b, a.North * b);

    public static Sloped operator /(Sloped a, Sloped b)
    {
        var value = a.Value / b.Value;
        return new Sloped(value, (a.East - (value * b.East)) / b.Value, (a.North - (value * b.North)) / b.Value);
    }

    public static Sloped Of(double value, double east = 0, double north = 0) => new(value, east, north);

    public static Sloped Root(Sloped a)
    {
        var root = Math.Sqrt(a.Value);
        var half = root > 0 ? 0.5 / root : 0;
        return new Sloped(root, a.East * half, a.North * half);
    }

    public static Sloped Power(Sloped a, double power)
    {
        var value = DetMath.Pow(a.Value, power);
        var slope = a.Value > 0 ? power * value / a.Value : 0;
        return new Sloped(value, slope * a.East, slope * a.North);
    }

    public static Sloped Noise(in NoiseKey key, Sloped x, Sloped y, Sloped z)
    {
        var value = GradientNoise.Sample(key, new double3(x.Value, y.Value, z.Value), out var by);
        return new Sloped(value, (by.X * x.East) + (by.Y * y.East) + (by.Z * z.East), (by.X * x.North) + (by.Y * y.North) + (by.Z * z.North));
    }

    public static Sloped Sample(Fbm noise, double3 place, double3 east, double3 north)
    {
        var value = noise.Sample(place, out var by);
        return new Sloped(value, double3.Dot(by, east), double3.Dot(by, north));
    }
}
