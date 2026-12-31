using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Helms;

// The outer side of a helm: rings round an upright axis, each half an oval ahead and half another behind. Along it counts −1 at the brim's edge, 0 at the rim, 1 where it is
// widest and 2 at the crown; around it counts radians from ahead to the wearer's left.
[Deterministic]
internal sealed class HelmForm
{
    // Where between rim and widest place the neck is narrowest, as a share of the way down.
    private const double Neck = 0.66;

    // How far to either side the ridge falls off, in metres; and how far back the crown lies, as a share of the depth.
    private const double KeelWidth = 0.016;
    private const double Back = 0.05;

    // The bend from bowl to brim: how far down and how far out it takes, in metres.
    private const double Bend = 0.012;

    // How far off the rim and off an opening something has to lie to be unseen, in metres.
    private const float Unseen = 0.02f;

    // How far below the rim it still presses in what is thick, in metres.
    private const double Pressed = 0.012;

    private readonly HelmRecipe _helm;
    private readonly double _widest;

    // The dome is an arc about a point that lies so far off the axis on the other side, and it ends where it meets the axis.
    private readonly double _off;
    private readonly double _arc;
    private readonly Fbm _dents;

    public HelmForm(in HelmRecipe helm)
    {
        _helm = helm;

        // At the brow, above any slit; on a hat a little over its rim.
        _widest = Math.Max(Math.Max(0.02, (helm.Slit?.Height ?? 0) + (4 * helm.Edge)), -helm.Below + (0.2 * (helm.Above + helm.Below)));
        _off = helm.Peak;
        _arc = DetMath.Atan2(Math.Sqrt(1 + (2 * _off)), _off);
        _dents = new Fbm(helm.Seed.Derive("beaten"), octaves: 2, frequency: 22, amplitude: 1);
    }

    // The height of the rim: it falls evenly from front to back, so the helm stands on a table.
    public double Rim(double around) => -_helm.Below - (_helm.Drop * 0.5 * (1 - DetMath.Cos(around)));

    // Where along it a height in front is, below the widest place.
    public float Along(double height) => (float)((height + _helm.Below) / (_widest + _helm.Below));

    // Where round it a place so far to the side is, in front.
    public float Around(double aside, double along)
    {
        var share = Math.Clamp(aside / Reach(along).Side, -0.99, 0.99);
        return (float)DetMath.Atan2(share, Math.Sqrt(1 - (share * share)));
    }

    // How far the skin is from the axis ahead, behind and to a side, and how far back the ring lies.
    private (double Ahead, double Behind, double Side, double Aft) Reach(double along)
    {
        var (deep, side) = (_helm.Depth / 2.0, _helm.Width / 2.0);
        if (along >= 1)
        {
            var round = Dome(along - 1).Round;
            return (deep * round, deep * round, side * round, Back * _helm.Depth * (1 - round));
        }

        var down = 1 - Math.Max(along, 0);

        // In to the neck, and most of the way out again to the rim.
        var drawn = down < Neck ? ShapeMaths.Smooth(down / Neck) : 1 - (0.85 * Square((down - Neck) / (1 - Neck)));
        return (deep * (1 + (_helm.Chin * ShapeMaths.Smooth(down))), deep * (1 - (_helm.Nape * drawn)), side * (1 - (0.6 * _helm.Nape * drawn)), 0);
    }

    // How wide and how high the dome is at a share of the way up it, each as a share of its most.
    private (double Round, double Rise) Dome(double share)
    {
        var angle = Math.Clamp(share, 0, 1) * _arc;
        return (share >= 1 ? 0 : ((1 + _off) * DetMath.Cos(angle)) - _off, DetMath.Sin(angle) / DetMath.Sin(_arc));
    }

    public Vector3 At(float along, float around)
    {
        var (sin, cos) = (DetMath.Sin(around), DetMath.Cos(around));
        var (ahead, behind, side, aft) = Reach(along);
        var (x, z) = (side * sin, (cos >= 0 ? ahead : behind) * cos);
        double y;
        var (outX, outY, outZ) = (sin * ahead, 0.0, cos * side);
        var flat = Math.Sqrt((outX * outX) + (outZ * outZ));
        (outX, outZ) = flat > 1e-12 ? (outX / flat, outZ / flat) : (0, 0);

        // Which way is out of the bowl, near enough, and how much of the ridge there is.
        var keel = Square(Math.Max(1 - Square(x / KeelWidth), 0)) * _helm.Keel;
        if (along > 1)
        {
            var angle = Math.Clamp((double)along - 1, 0, 1) * _arc;
            y = _widest + ((_helm.Above - _widest) * Dome(along - 1).Rise);
            (outX, outY, outZ) = (outX * DetMath.Cos(angle), DetMath.Sin(angle), outZ * DetMath.Cos(angle));
        }
        else
        {
            y = Rim(around);
            y += (_widest - y) * Math.Max(along, 0);
        }

        // The brow falls to either side, and the face with it, less and less away from the slit.
        if (_helm.Slit is { Fall: > 0 } slit && cos > 0)
        {
            var (low, high) = (Along(-slit.Height / 2), Along(slit.Height / 2));
            var near = along < low ? ShapeMaths.Smooth(along / low) : along > high ? ShapeMaths.Smooth(1 - ((along - high) / 0.6)) : 1;
            y -= slit.Fall * near * Math.Min(Square(2 * x / slit.Width), 1.6) * ShapeMaths.Smooth(cos / 0.4);
        }

        var beaten = keel;
        if (_helm.Uneven > 0)
        {
            beaten += _helm.Uneven * _dents.Sample(new double3(x, y, z));
        }

        (x, y, z) = (x + (outX * beaten), y + (outY * beaten), z + (outZ * beaten) - aft);
        if (along < 0 && _helm.Brim > 0)
        {
            var (out_, fall) = Brim(-along);
            (x, y, z) = (x + (outX * out_), y - fall, z + (outZ * out_));
        }

        return new Vector3((float)x, (float)y, (float)z);
    }

    // How far below the origin the lowest edge is, a rolled one too.
    public float Foot => (float)(_helm.Below + Math.Max(_helm.Drop, 0) + (_helm.Brim > 0 ? Brim(1).Down : 0)) + _helm.Edge;

    // How far out and down the brim is at a share of its width: round a bend, then straight.
    private (double Out, double Down) Brim(double share)
    {
        var (sin, cos) = (DetMath.Sin(_helm.BrimFall), DetMath.Cos(_helm.BrimFall));
        var way = share * _helm.Brim / cos;
        if (way >= 2 * Bend)
        {
            var straight = way - Bend;
            return (cos * straight, Bend + (sin * straight));
        }

        // A parabola that leaves the bowl downwards and ends the way the brim falls.
        var t = way / (2 * Bend);
        return (Bend * cos * t * t, Bend * ((2 * t * (1 - t)) + (t * t * (1 + sin))));
    }

    // Whether nobody sees what lies at a place: inside the metal, off the rim, and not behind an open face. beyond: how far outside the metal still counts, for what the helm presses in, such as
    // the cloth of a hood.
    public bool Hides(Vector3 at, float beyond = 0)
    {
        var (y, z) = ((double)at.Y, (double)at.Z);
        if (y >= _helm.Above - _helm.Thickness + beyond)
        {
            return false;
        }

        double along;
        if (y >= _helm.Above)
        {
            along = 2 - 1e-3;
        }
        else if (y > _widest)
        {
            // How high the dome is grows with how far up it one is; halved until it is near enough.
            var (low, high) = (1.0, 2.0);
            for (var i = 0; i < 24; i++)
            {
                along = (low + high) / 2;
                var here = _widest + ((_helm.Above - _widest) * Dome(along - 1).Rise);
                (low, high) = here < y ? (along, high) : (low, along);
            }

            along = low;
        }
        else
        {
            along = (y + _helm.Below) / (_widest + _helm.Below);
        }

        var (ahead, behind, side, aft) = Reach(along);
        z += aft;
        var deep = z >= 0 ? ahead : behind;
        var (dx, dz) = (at.X / Math.Max(side - _helm.Thickness + beyond, 1e-6), z / Math.Max(deep - _helm.Thickness + beyond, 1e-6));
        if ((dx * dx) + (dz * dz) >= 1)
        {
            return false;
        }

        // The rim falls towards the back. One looks in under it a little way, and what is pressed in ends where it does.
        var share = Math.Clamp(0.5 * (1 - (z / Math.Max(deep, 1e-6))), 0, 1);
        var (sx, sz) = (at.X / Math.Max(side - _helm.Thickness, 1e-6), z / Math.Max(deep - _helm.Thickness, 1e-6));
        if (y < -_helm.Below - (_helm.Drop * share) + ((sx * sx) + (sz * sz) < 1 ? Unseen : -Pressed))
        {
            return false;
        }

        var gap = Gap;
        return gap <= 0 || z < 0 || Math.Abs(at.X) > gap + Unseen || y > (_helm.Slit?.Height / 2) + Unseen;
    }

    // How far to either side the open part of the face reaches, in metres; 0 for a closed one.
    public double Gap => _helm.Slit is { } slit ? (1 - _helm.Closed) * slit.Width / 2 : 0;

    private static double Square(double x) => x * x;
}
