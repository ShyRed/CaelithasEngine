using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Galaxy;

/// <summary>A <see cref="GalaxyShape"/> in Sector units (one Sector edge is 1): star density, its bounds over a box, and dust.</summary>
/// <remarks>Densities are stars per cubic Sector. Pure: every value comes from the shape and <see cref="DetMath"/>.</remarks>
[Deterministic]
internal sealed class GalaxyModel
{
    private const double Edge = UniversePosition.SectorEdge;

    private readonly double _density;
    private readonly double _sunRadius;
    private readonly double _thinShare;
    private readonly double _thinLength;
    private readonly double _thinHeight;
    private readonly double _thickShare;
    private readonly double _thickLength;
    private readonly double _thickHeight;
    private readonly double _bulge;
    private readonly double _bulgeRadius;
    private readonly double _bulgeHeight;
    private readonly int _arms;
    private readonly double _armWind;
    private readonly double _armContrast;
    private readonly double _armPhase;
    private readonly double _lnSunRadius;
    private readonly double _radius;
    private readonly double _dust;
    private readonly double _dustHeight;
    private readonly double _dustLength;

    public GalaxyModel(in GalaxyShape shape)
    {
        shape.Validate();
        _density = shape.LocalDensity * Edge * Edge * Edge;
        _sunRadius = shape.SunRadius / Edge;
        _thickShare = shape.ThickDiscShare;
        _thinShare = 1 - _thickShare;
        _thinLength = shape.ThinDiscScaleLength / Edge;
        _thinHeight = shape.ThinDiscScaleHeight / Edge;
        _thickLength = shape.ThickDiscScaleLength / Edge;
        _thickHeight = shape.ThickDiscScaleHeight / Edge;
        _bulgeRadius = shape.BulgeScaleRadius / Edge;
        _bulgeHeight = shape.BulgeScaleHeight / Edge;

        // The discs integrate to 4π L² h exp(R0/L) each, the bulge to 8π a² c; share the bulge's stars by that.
        var disc = (_thinShare * 4 * Math.PI * _thinLength * _thinLength * _thinHeight * DetMath.Exp(_sunRadius / _thinLength))
            + (_thickShare * 4 * Math.PI * _thickLength * _thickLength * _thickHeight * DetMath.Exp(_sunRadius / _thickLength));
        _bulge = shape.BulgeShare * disc / (8 * Math.PI * _bulgeRadius * _bulgeRadius * _bulgeHeight);
        TotalStars = _density * disc * (1 + shape.BulgeShare);

        _arms = shape.ArmCount;
        _armContrast = _arms > 0 ? shape.ArmContrast : 0;
        _armWind = _arms > 0 ? _arms * DetMath.Cos(shape.ArmPitch) / DetMath.Sin(shape.ArmPitch) : 0;
        _armPhase = shape.ArmPhase;
        _lnSunRadius = DetMath.Log(_sunRadius);
        _radius = shape.Radius / Edge;
        _dust = shape.Extinction * Edge;
        _dustHeight = shape.DustScaleHeight / Edge;
        _dustLength = shape.DustScaleLength / Edge;

        // Every Tier's densest Block, at the centre, must draw far fewer candidates than a Block can index.
        Bounds(-0.5, -0.5, -0.5, 0.5, 0.5, 0.5, out var peak, out _);
        for (var tier = 0; tier < StarTiers.Count; tier++)
        {
            var size = (double)(1 << StarTiers.BlockLevel(tier));
            if (peak * size * size * size * StarTiers.Share(tier) > MaxBlockMean)
            {
                throw new ArgumentOutOfRangeException(nameof(shape), shape.LocalDensity, "The local density is too high: a Sector Block would hold more stars than a Star Id can index.");
            }
        }
    }

    /// <summary>The most stars a Sector Block may expect: an eighth of what a Star Id can index, so a Poisson draw never reaches it.</summary>
    public const double MaxBlockMean = StarTiers.MaxStarsPerBlock / 8.0;

    /// <summary>About how many stars the Galaxy holds: its discs and bulge, untruncated and without arms.</summary>
    public double TotalStars { get; }

    /// <summary>The Galaxy's edge, in Sectors.</summary>
    public double Radius => _radius;

    /// <summary>The dust's scale height, in Sectors.</summary>
    public double DustHeight => _dustHeight;

    /// <summary>Stars per cubic Sector at a point.</summary>
    public double Density(double x, double y, double z)
    {
        var r2 = (x * x) + (y * y);
        var az = Math.Abs(z);
        if (r2 > _radius * _radius || az > _radius)
        {
            return 0;
        }

        var r = Math.Sqrt(r2);
        var disc = Disc(r, az);
        if (_armContrast > 0 && disc > 0)
        {
            disc *= 1 + (_armContrast * Arm(x, y, r));
        }

        return _density * (disc + Bulge(r, az));
    }

    /// <summary>The highest and lowest density inside a box, in stars per cubic Sector.</summary>
    public void Bounds(double x0, double y0, double z0, double x1, double y1, double z1, out double upper, out double lower)
    {
        var nx = Nearest(x0, x1);
        var ny = Nearest(y0, y1);
        var rMin = Math.Sqrt((nx * nx) + (ny * ny));
        var zMin = Nearest(z0, z1);
        if (rMin > _radius || zMin > _radius)
        {
            upper = 0;
            lower = 0;
            return;
        }

        var fx = Math.Max(Math.Abs(x0), Math.Abs(x1));
        var fy = Math.Max(Math.Abs(y0), Math.Abs(y1));
        var rMax = Math.Sqrt((fx * fx) + (fy * fy));
        var zMax = Math.Max(Math.Abs(z0), Math.Abs(z1));
        upper = _density * ((Disc(rMin, zMin) * (1 + _armContrast)) + Bulge(rMin, zMin));
        lower = rMax > _radius || zMax > _radius ? 0 : _density * ((Disc(rMax, zMax) * (1 - _armContrast)) + Bulge(rMax, zMax));
    }

    /// <summary>Visual magnitudes of extinction per Sector at a point.</summary>
    public double Dust(double x, double y, double z)
    {
        var r2 = (x * x) + (y * y);
        var az = Math.Abs(z);
        return r2 > _radius * _radius || az > _radius ? 0 : _dust * DetMath.Exp(((_sunRadius - Math.Sqrt(r2)) / _dustLength) - (az / _dustHeight));
    }

    /// <summary>
    /// Extinction, in visual magnitudes, from an observer to a point <paramref name="distance"/> Sectors away at height
    /// <paramref name="z1"/>: the dust layer's height profile integrated exactly along the line, its radial profile taken
    /// at the observer.
    /// </summary>
    /// <param name="midplane">Magnitudes per Sector in the plane at the observer's radius: <see cref="MidplaneDust"/>.</param>
    /// <param name="z0">The observer's height, in Sectors.</param>
    /// <param name="atObserver"><see cref="DustProfile"/> at the observer.</param>
    /// <param name="z1">The point's height, in Sectors.</param>
    /// <param name="atStar"><see cref="DustProfile"/> at the point.</param>
    /// <param name="distance">To the point, in Sectors.</param>
    public double Extinction(double midplane, double z0, double atObserver, double z1, double atStar, double distance)
    {
        var dz = Math.Abs(z1 - z0);
        double column;
        if (dz < 1e-3 * _dustHeight)
        {
            column = distance * DetMath.Exp(-Math.Abs((z0 + z1) / 2) / _dustHeight);
        }
        else
        {
            var across = (z0 >= 0) != (z1 >= 0);
            column = _dustHeight * distance / dz * (across ? 2 - atObserver - atStar : Math.Abs(atObserver - atStar));
        }

        return midplane * column;
    }

    /// <summary><c>exp(−|z|/h)</c>: the dust layer's density at height <paramref name="z"/>, relative to the plane.</summary>
    public double DustProfile(double z) => DetMath.Exp(-Math.Abs(z) / _dustHeight);

    /// <summary>Magnitudes per Sector in the plane at cylindrical radius <paramref name="r"/>.</summary>
    public double MidplaneDust(double r) => r > _radius ? 0 : _dust * DetMath.Exp((_sunRadius - r) / _dustLength);

    private double Disc(double r, double az) =>
        (_thinShare * DetMath.Exp(((_sunRadius - r) / _thinLength) - (az / _thinHeight)))
        + (_thickShare * DetMath.Exp(((_sunRadius - r) / _thickLength) - (az / _thickHeight)));

    private double Bulge(double r, double az)
    {
        if (_bulge == 0)
        {
            return 0;
        }

        var u = r / _bulgeRadius;
        var w = az / _bulgeHeight;
        return _bulge * DetMath.Exp(-Math.Sqrt((u * u) + (w * w)));
    }

    // cos(n φ − wind ln(R/R0) − phase), with R kept off the axis.
    private double Arm(double x, double y, double r)
    {
        var phi = DetMath.Atan2(y, x);
        var lnR = DetMath.Log(Math.Max(r, 1e-3 * _sunRadius)) - _lnSunRadius;
        return DetMath.Cos((_arms * phi) - (_armWind * lnR) - _armPhase);
    }

    // The coordinate in [a, b] nearest 0, in magnitude.
    private static double Nearest(double a, double b) => a > 0 ? a : b < 0 ? -b : 0;
}
