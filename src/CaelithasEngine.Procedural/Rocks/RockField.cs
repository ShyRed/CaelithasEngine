using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Rocks;

/// <summary>
/// A rock's signed distance field, negative inside, in metres: a rounded box blended towards an ellipsoid, moved by
/// fBm, chipped by planar fractures and grooved by strata. Immutable; sampling allocates nothing.
/// </summary>
/// <remarks>
/// Only <c>+ − × ÷</c>, square roots, floor and <c>DetMath</c> are used (ADR 0006). The field is close to a distance,
/// not exact: noise and strata stretch it, so the mesher snaps along its gradient instead of trusting its value.
/// </remarks>
[Deterministic]
internal sealed class RockField : IShapeField
{
    private const int MaxFractures = 8;

    // How far a fracture cuts in, as a share of the rock's reach along its normal: from 0.6 to 0.9.
    private const double CutNearest = 0.6;
    private const double CutRange = 0.3;

    private readonly double _hx;
    private readonly double _hy;
    private readonly double _hz;
    private readonly double _radius;
    private readonly double _roundness;
    private readonly double _amplitude;
    private readonly Fbm _noise;
    private readonly double[] _cuts; // nx, ny, nz, offset per fracture
    private readonly int _fractures;
    private readonly double _bevel;
    private readonly int _strata;
    private readonly double _tx;
    private readonly double _ty;
    private readonly double _tz;
    private readonly double _thickness;
    private readonly double _strataOffset;
    private readonly double _strataDepth;
    private readonly ulong _strataSalt;

    /// <summary>The field of a Recipe, calmed for a grid that could not resolve it.</summary>
    /// <param name="recipe">The Recipe.</param>
    /// <param name="calm">0 for the full field; each step drops an octave of noise and halves the strata's relief, and
    /// from 2 on only one octave is left and the strata are colour only. Each step past 2 halves the noise.</param>
    public RockField(in RockRecipe recipe, int calm = 0)
    {
        _hx = recipe.Size.X * 0.5;
        _hy = recipe.Size.Y * 0.5;
        _hz = recipe.Size.Z * 0.5;
        var smallest = Math.Min(_hx, Math.Min(_hy, _hz));
        Smallest = smallest;
        Largest = Math.Max(_hx, Math.Max(_hy, _hz));
        _roundness = recipe.Roundness;
        _radius = smallest * (0.1 + (0.4 * recipe.Roundness));

        var octaves = Math.Max(1, (recipe.Shape == RockShape.Pebble ? 3 : 4) - (calm >= 2 ? 3 : calm));
        _noise = new Fbm(recipe.Seed.At(2), octaves, frequency: 1.2 / smallest, amplitude: 1);
        _amplitude = recipe.Roughness * smallest * 0.3 / (1 << Math.Max(0, calm - 2));

        _fractures = recipe.Fractures;
        _cuts = new double[MaxFractures * 4];
        _bevel = smallest * 0.05;
        var fractures = recipe.Seed.At(3);
        for (var i = 0; i < _fractures; i++)
        {
            var seed = fractures.At((ulong)i);
            var (nx, ny, nz) = Direction(seed.At(0).ToUnitDouble(), seed.At(1).ToUnitDouble());
            _cuts[i * 4] = nx;
            _cuts[(i * 4) + 1] = ny;
            _cuts[(i * 4) + 2] = nz;
            _cuts[(i * 4) + 3] = Reach(nx, ny, nz) * (CutNearest + (CutRange * seed.At(2).ToUnitDouble()));
        }

        _strata = recipe.Strata;
        if (_strata > 0)
        {
            // Tilted from +Y by up to StrataTilt, towards a direction picked by the strata's own Seed.
            var strata = recipe.StrataSeed;
            var tilt = recipe.StrataTilt * strata.At(0).ToUnitDouble();
            var turn = 2 * Math.PI * strata.At(1).ToUnitDouble();
            var sin = DetMath.Sin(tilt);
            (_tx, _ty, _tz) = (sin * DetMath.Cos(turn), DetMath.Cos(tilt), sin * DetMath.Sin(turn));
            _thickness = 2 * _hy / _strata;
            _strataOffset = strata.At(2).ToUnitDouble();
            _strataDepth = calm >= 2 ? 0 : smallest * 0.08 / (1 << calm);
            _strataSalt = strata.At(3).Value;
        }

        // The surface lies within the box, pushed out by at most the noise's bound: strata and fractures only cut in.
        Reach0 = _amplitude * _noise.Bound;
    }

    /// <summary>The smallest half extent, in metres.</summary>
    public double Smallest { get; }

    /// <summary>The largest half extent, in metres.</summary>
    public double Largest { get; }

    /// <summary>How far past the half extents the surface may reach.</summary>
    public double Reach0 { get; }

    /// <summary>The half extents.</summary>
    public (double X, double Y, double Z) HalfExtents => (_hx, _hy, _hz);

    /// <summary>A box that holds the rock.</summary>
    public (Vector3 Min, Vector3 Max) Bounds
    {
        get
        {
            var reach = new Vector3((float)(_hx + Reach0), (float)(_hy + Reach0), (float)(_hz + Reach0));
            return (-reach, reach);
        }
    }

    /// <summary>The field at a point: negative inside.</summary>
    public double Distance(double x, double y, double z)
    {
        // A box rounded by _radius, blended towards the ellipsoid in the same box.
        var (ax, ay, az) = (Math.Abs(x), Math.Abs(y), Math.Abs(z));
        var (qx, qy, qz) = (ax - (_hx - _radius), ay - (_hy - _radius), az - (_hz - _radius));
        var (ox, oy, oz) = (Math.Max(qx, 0), Math.Max(qy, 0), Math.Max(qz, 0));
        var box = Math.Sqrt((ox * ox) + (oy * oy) + (oz * oz)) + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0) - _radius;

        // Quilez's ellipsoid bound: k0 (k0 − 1) / k1, with k0 = |p / h| and k1 = |p / h²|.
        var (ex, ey, ez) = (x / _hx, y / _hy, z / _hz);
        var k0 = Math.Sqrt((ex * ex) + (ey * ey) + (ez * ez));
        var (fx, fy, fz) = (ex / _hx, ey / _hy, ez / _hz);
        var k1 = Math.Sqrt((fx * fx) + (fy * fy) + (fz * fz));
        var ellipsoid = k1 > 0 ? k0 * (k0 - 1) / k1 : -Smallest;
        var d = box + (_roundness * (ellipsoid - box));

        d += _amplitude * _noise.Sample(new double3(x, y, z));

        for (var i = 0; i < _fractures; i++)
        {
            var cut = (_cuts[i * 4] * x) + (_cuts[(i * 4) + 1] * y) + (_cuts[(i * 4) + 2] * z) - _cuts[(i * 4) + 3];
            d = SmoothMax(d, cut, _bevel);
        }

        if (_strata > 0)
        {
            // Each band is recessed by its own amount, blended into the next over the last quarter of the band, with a
            // groove where bands meet.
            var u = Band(x, y, z);
            var layer = Math.Floor(u);
            var f = u - layer;
            var here = Recess((long)layer);
            var next = Recess((long)layer + 1);
            var blend = SmoothStep((f - 0.75) * 4);
            var edge = Math.Max(0, 1 - (Math.Min(f, 1 - f) * 4));
            d += _strataDepth * ((0.6 * (here + ((next - here) * blend))) + (0.4 * edge * edge));
        }

        return d;
    }

    /// <summary>The strata band a point lies in, as a byte for a vertex colour; 0 without strata.</summary>
    public byte Layer(double x, double y, double z) =>
        _strata > 0 ? (byte)(Hash((long)Math.Floor(Band(x, y, z)) ^ 0x5bd1e995L) >> 56) : (byte)0;

    /// <summary>Where a line from the rock's middle leaves it, in metres from the middle.</summary>
    /// <remarks>
    /// Fractures can take 40% off the half extent, so whoever wants a stone to touch another asks here. It is right to a thousandth
    /// of the way to the box: the middle is always inside, as no fracture cuts deeper.
    /// </remarks>
    /// <param name="x">The line's unit direction.</param>
    /// <param name="y">The line's unit direction.</param>
    /// <param name="z">The line's unit direction.</param>
    public double Exit(double x, double y, double z)
    {
        var (inside, outside) = (0.0, Math.Sqrt((_hx * _hx) + (_hy * _hy) + (_hz * _hz)) + Reach0);
        for (var i = 0; i < 11; i++)
        {
            var middle = (inside + outside) / 2;
            (inside, outside) = Distance(x * middle, y * middle, z * middle) < 0 ? (middle, outside) : (inside, middle);
        }

        return inside;
    }

    // A direction uniform on the sphere from two unit numbers.
    private static (double X, double Y, double Z) Direction(double u, double v)
    {
        var z = (2 * u) - 1;
        var r = Math.Sqrt(Math.Max(0, 1 - (z * z)));
        var turn = 2 * Math.PI * v;
        return (r * DetMath.Cos(turn), r * DetMath.Sin(turn), z);
    }

    // Polynomial smooth maximum (Quilez): max(a, b) plus a bevel of width k where they meet.
    private static double SmoothMax(double a, double b, double k)
    {
        var h = Math.Max(k - Math.Abs(a - b), 0) / k;
        return Math.Max(a, b) + (h * h * k * 0.25);
    }

    private static double SmoothStep(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - (2 * t));
    }

    // How far the rock reaches along a unit direction: a box's support blended towards an ellipsoid's.
    private double Reach(double nx, double ny, double nz)
    {
        var box = (Math.Abs(nx) * _hx) + (Math.Abs(ny) * _hy) + (Math.Abs(nz) * _hz);
        var (sx, sy, sz) = (nx * _hx, ny * _hy, nz * _hz);
        var ellipsoid = Math.Sqrt((sx * sx) + (sy * sy) + (sz * sz));
        return box + (_roundness * (ellipsoid - box));
    }

    private double Band(double x, double y, double z) => ((((_tx * x) + (_ty * y) + (_tz * z)) + _hy) / _thickness) + _strataOffset;

    private double Recess(long layer) => (Hash(layer) >> 11) * (1.0 / (1UL << 53));

    private ulong Hash(long layer) => Seed.From(_strataSalt).At((ulong)layer).Value;
}
