using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// A ShadowQuality's numbers (docs/design/rendering.md#lighting): how many cascades, their side in texels, how far the
// last reaches, the filter's taps per side (1: one 2 x 2 hardware compare; 2: Castaño's 3 x 3 in four taps; 3: his
// 5 x 5 in nine) and the Detail Level the nearest cascade's casters draw in (the rest draw the mesh's last).
internal readonly record struct ShadowSettings(int Cascades, int Size, double Far, int Taps, int NearLevel)
{
    // Where the first cascade starts, metres from the camera, and the practical split's weight of the logarithmic split.
    public const double Near = 0.5;
    public const double Lambda = 0.8;

    // The last tenth of each cascade blends into the next; the last one's fades out to lit.
    public const float Band = 0.1f;

    public const int MaxCascades = 4;

    // The Detail Level a caster draws in when nothing nearer is asked for: the mesh's last, clamped in the cull.
    public const int LastLevel = 3;

    public static ShadowSettings Of(ShadowQuality quality, bool software)
    {
        var effective = software && quality > ShadowQuality.Minimal ? ShadowQuality.Minimal : quality;
        return effective switch
        {
            ShadowQuality.Off => default,
            ShadowQuality.Minimal => new ShadowSettings(1, 512, 100, 1, LastLevel),
            ShadowQuality.Low => new ShadowSettings(3, 1024, 400, 1, LastLevel),
            ShadowQuality.Medium => new ShadowSettings(4, 2048, 1000, 2, LastLevel),
            _ => new ShadowSettings(4, 2048, 1000, 3, 2),
        };
    }
}

// One cascade as it was last drawn: the receivers read it with the matrices it was drawn with, so a cascade that waits
// a Frame still lines up. Its centre is a whole number of texels along each light axis from its frame's origin.
internal struct ShadowCascade
{
    public bool Drawn;
    public long CellX;
    public long CellY;
    public long CellZ;
    public double Texel;
    public double3 Centre;
    public double3 Anchor;
    public double3 AxisX;
    public double3 AxisY;
    public double3 AxisZ;
    public int Basis;
    public long Frame;
    public long Content;

    // Half the map's side in metres: size texels of Texel.
    public readonly double Extent(int size) => Texel * size * 0.5;

    // Depth in the map, reversed: 1 at Toward metres towards the sun past the box, 0 at its far side, linear in between.
    public readonly double DepthScale(int size) => 1 / ((2 * Extent(size)) + SunShadows.Toward);

    public readonly double DepthOffset(int size) => Extent(size) * DepthScale(size);
}

// The sun's cascaded shadow maps on the CPU (docs/design/rendering.md#lighting, docs/research/forest-shadows.md): fits
// each cascade to a split of the first View's frustum with a sphere, so its texel never changes as the camera turns,
// and snaps its centre to whole texels on a light-space grid through the light frame's origin, in double, so it never
// moves under the camera's sub-texel motion, however far the origin is. It holds the sun's direction until it turns
// 0.05°, so the grid stays put meanwhile. Cascades 0 and 1 draw every Frame; the rest take turns on alternate Frames,
// and draw only when their cells, the light, the content or the 240-Frame refresh change. Prepare allocates nothing.
internal sealed class SunShadows
{
    // How far past its box towards the sun a cascade still takes casters, metres: hills and trees up-sun cast into it.
    public const double Toward = 2000;

    // A shadow texel is a whole number of these, metres, so a cell index times it is exact in double.
    public const double TexelStep = 1.0 / 4096;

    // The sun turns this far, in degrees, before the light's axes follow it.
    public const double HoldDegrees = 0.05;

    // Every cascade draws at least this often, so a missed change cannot leave a stale map for long.
    public const int RefreshFrames = 240;

    // The receivers' normal offset, in texels of the cascade they sample.
    public const float NormalOffsetTexels = 1.5f;

    private static readonly double HoldCos = Math.Cos(HoldDegrees * Math.PI / 180);

    private readonly ShadowCascade[] _cascades = new ShadowCascade[ShadowSettings.MaxCascades];
    private readonly int[] _drawn = new int[ShadowSettings.MaxCascades];
    private ShadowSettings _settings;
    private FrameId _frame;
    private double3 _held;
    private double3 _axisX;
    private double3 _axisY;
    private double3 _axisZ;
    private int _basis;
    private int _drawnCount;
    private long _frames;

    public ShadowSettings Settings => _settings;

    // The cascades to draw this Frame, by index.
    public ReadOnlySpan<int> Drawn => _drawn.AsSpan(0, _drawnCount);

    public ref readonly ShadowCascade this[int cascade] => ref _cascades[cascade];

    // The Reference Frame the cascades live in: the first View's camera's.
    public FrameId Frame => _frame;

    // Works out this Frame's cascades from the first View's camera, its half field of view's tangents across and up,
    // the direction towards the sun in the camera frame's axes, and the point the snap grid runs through, in the
    // camera's frame: the origin of the light's frame, such as a Zone's, so the grid stays put however far that lies
    // from the camera frame's origin. content changes whenever what casts may have.
    [HotPath]
    public void Prepare(in ShadowSettings settings, in CameraView camera, double tanX, double tanY, double3 toLight, double3 anchor, long content)
    {
        _frames++;
        _drawnCount = 0;
        var length = Math.Sqrt(Dot(toLight, toLight));
        if (settings.Cascades == 0 || !(length > 0) || !double.IsFinite(length))
        {
            _settings = settings;
            return;
        }

        if (settings != _settings || camera.Frame != _frame)
        {
            Array.Clear(_cascades);
            _settings = settings;
            _frame = camera.Frame;
            _held = default;
        }

        var direction = toLight * (1 / length);
        if (Dot(direction, _held) < HoldCos)
        {
            _held = direction;
            (_axisX, _axisY, _axisZ) = Basis(direction);
            _basis++;
        }

        Span<double> ends = stackalloc double[ShadowSettings.MaxCascades + 1];
        Splits(ShadowSettings.Near, settings.Far, ShadowSettings.Lambda, ends[..(settings.Cascades + 1)]);
        for (var c = 0; c < settings.Cascades; c++)
        {
            var (axial, radius) = SliceSphere(tanX, tanY, ends[c], ends[c + 1]);
            var texel = TexelOf(radius, settings.Size);
            var centre = camera.Origin - (camera.AxisZ * axial) - anchor;
            var cellX = (long)Math.Round(Dot(centre, _axisX) / texel);
            var cellY = (long)Math.Round(Dot(centre, _axisY) / texel);
            var cellZ = (long)Math.Round(Dot(centre, _axisZ) / texel);
            ref var cascade = ref _cascades[c];
            var turn = c < 2 || (c - 2) % 2 == (int)(_frames % 2);
            var stale = !cascade.Drawn || cascade.Anchor != anchor || cascade.CellX != cellX || cascade.CellY != cellY || cascade.CellZ != cellZ
                || cascade.Texel != texel || cascade.Basis != _basis || cascade.Content != content || _frames - cascade.Frame >= RefreshFrames;
            if (!(c < 2 || (turn && stale)))
            {
                continue;
            }

            cascade.Drawn = true;
            cascade.CellX = cellX;
            cascade.CellY = cellY;
            cascade.CellZ = cellZ;
            cascade.Texel = texel;
            cascade.AxisX = _axisX;
            cascade.AxisY = _axisY;
            cascade.AxisZ = _axisZ;
            cascade.Anchor = anchor;
            cascade.Centre = anchor + (_axisX * (cellX * texel)) + (_axisY * (cellY * texel)) + (_axisZ * (cellZ * texel));
            cascade.Basis = _basis;
            cascade.Frame = _frames;
            cascade.Content = content;
            _drawn[_drawnCount++] = c;
        }
    }

    // A cascade's camera: its centre in the cascades' frame, looking down the light, its axes the light's.
    [HotPath]
    public CameraView ViewOf(int cascade)
    {
        ref readonly var c = ref _cascades[cascade];
        var extent = c.Extent(_settings.Size);
        return new CameraView(_frame, c.Centre, c.AxisX, c.AxisY, c.AxisZ, new float4((float)(1 / extent), (float)(1 / extent), 0, 2f / _settings.Size));
    }

    // instances.slang's ViewConstants.depth for a cascade: clip z = x + y * z, clip w = 1.
    public float4 DepthRow(int cascade) => new((float)_cascades[cascade].DepthOffset(_settings.Size), (float)_cascades[cascade].DepthScale(_settings.Size), 0, 1);

    // What a View's receivers read: per cascade as last drawn, the light's axes in the View's axes with the View's
    // camera's offset from the cascade's centre, then the scales. toShadowFrame takes the View's camera frame into the
    // cascades' frame. A cascade not drawn since the cascades were last reset gets a depth of -1 everywhere, which puts
    // every point outside it, so its layer's old contents are never read.
    [HotPath]
    public ShadowConstants Receiver(in CameraView view, in FrameTransform toShadowFrame)
    {
        var constants = default(ShadowConstants);
        var settings = _settings;
        if (settings.Cascades == 0)
        {
            return constants;
        }

        constants.Params = new float4(settings.Cascades, settings.Size, settings.Taps, NormalOffsetTexels);
        var axisX = toShadowFrame.ApplyDirection(view.AxisX);
        var axisY = toShadowFrame.ApplyDirection(view.AxisY);
        var axisZ = toShadowFrame.ApplyDirection(view.AxisZ);
        var origin = toShadowFrame.Apply(view.Origin);
        for (var c = 0; c < settings.Cascades; c++)
        {
            ref readonly var cascade = ref _cascades[c];
            if (!cascade.Drawn)
            {
                constants.Cascades[c] = new ShadowCascadeConstants(default, default, default, new float4(0, 0, -1, 0));
                continue;
            }

            var offset = origin - cascade.Centre;
            constants.Cascades[c] = new ShadowCascadeConstants(
                Row(cascade.AxisX, axisX, axisY, axisZ, offset),
                Row(cascade.AxisY, axisX, axisY, axisZ, offset),
                Row(cascade.AxisZ, axisX, axisY, axisZ, offset),
                new float4((float)(1 / cascade.Extent(settings.Size)), (float)cascade.DepthScale(settings.Size), (float)cascade.DepthOffset(settings.Size), (float)cascade.Texel));
        }

        return constants;
    }

    // The practical split (Zhang et al., GPU Gems 3 ch. 10): ends[i] blends the logarithmic and uniform splits of
    // [near, far] into ends.Length - 1 slices, ends[0] = near and the last = far exactly.
    public static void Splits(double near, double far, double lambda, Span<double> ends)
    {
        var slices = ends.Length - 1;
        ends[0] = near;
        for (var i = 1; i < slices; i++)
        {
            var f = i / (double)slices;
            ends[i] = (lambda * near * Math.Pow(far / near, f)) + ((1 - lambda) * (near + ((far - near) * f)));
        }

        ends[slices] = far;
    }

    // The smallest sphere around the slice of a symmetric frustum between near and far: its centre's distance along
    // the view and its radius. Corners lie at distance d and d·k off the axis, k² = tanX² + tanY². The near and far
    // corners are equally far from a centre at (near + far)(1 + k²) / 2, unless that lies past far, when the far
    // rectangle's circle is the sphere.
    public static (double Axial, double Radius) SliceSphere(double tanX, double tanY, double near, double far)
    {
        var k2 = (tanX * tanX) + (tanY * tanY);
        var axial = (near + far) * (1 + k2) * 0.5;
        if (axial >= far)
        {
            return (far, far * Math.Sqrt(k2));
        }

        var along = far - axial;
        return (axial, Math.Sqrt((along * along) + (far * far * k2)));
    }

    // A cascade's texel: the sphere's diameter across size - 1 texels, so a centre rounded to the nearest texel keeps
    // the sphere inside the size-texel map, rounded up to a whole number of TexelSteps.
    public static double TexelOf(double radius, int size) => Math.Ceiling(2 * radius / (size - 1) / TexelStep) * TexelStep;

    // The light's axes in the frame's axes: z towards the sun, x and y across it from a fixed reference, so they depend
    // on the sun alone.
    public static (double3 X, double3 Y, double3 Z) Basis(double3 toLight)
    {
        var z = toLight * (1 / Math.Sqrt(Dot(toLight, toLight)));
        var reference = Math.Abs(z.Y) < 0.99 ? double3.UnitY : double3.UnitX;
        var x = Cross(reference, z);
        x *= 1 / Math.Sqrt(Dot(x, x));
        return (x, Cross(z, x), z);
    }

    // shadows.slang's choice of cascade for a point in a View's axes: the first whose box holds it, and how far it is
    // into that box's outer band (0 inside, 1 at the edge), where it blends into the next; -1 when none holds it.
    public static (int Cascade, float Blend) Select(in ShadowConstants constants, float3 p)
    {
        var count = (int)constants.Params.X;
        for (var c = 0; c < count; c++)
        {
            var (inside, edge) = Inside(constants.Cascades[c], p);
            if (inside)
            {
                return (c, Math.Clamp((edge - (1 - ShadowSettings.Band)) / ShadowSettings.Band, 0f, 1f));
            }
        }

        return (-1, 0);
    }

    // shadows.slang's weights: what share of the visibility each cascade gives a point, the rest being lit. The band
    // blends a cascade into the next, or into lit where the next does not hold the point.
    public static void Weights(in ShadowConstants constants, float3 p, Span<float> weights)
    {
        weights.Clear();
        var (c, blend) = Select(constants, p);
        if (c < 0)
        {
            return;
        }

        weights[c] = 1 - blend;
        if (c + 1 < (int)constants.Params.X && Inside(constants.Cascades[c + 1], p).Inside)
        {
            weights[c + 1] = blend;
        }
    }

    // Whether a cascade's box holds a point, and the larger of its two coordinates across the box, 0 at the centre and
    // 1 at the edge, as shadows.slang works them out in float.
    public static (bool Inside, float Edge) Inside(in ShadowCascadeConstants cascade, float3 p)
    {
        var x = Dot(cascade.RowX, p) + cascade.RowX.W;
        var y = Dot(cascade.RowY, p) + cascade.RowY.W;
        var z = Dot(cascade.RowZ, p) + cascade.RowZ.W;
        var edge = MathF.Max(MathF.Abs(x), MathF.Abs(y)) * cascade.Scales.X;
        var depth = (z * cascade.Scales.Y) + cascade.Scales.Z;
        return (edge < 1 && depth >= 0 && depth <= 1, edge);
    }

    private static float4 Row(double3 lightAxis, double3 viewX, double3 viewY, double3 viewZ, double3 offset) =>
        new((float)Dot(lightAxis, viewX), (float)Dot(lightAxis, viewY), (float)Dot(lightAxis, viewZ), (float)Dot(lightAxis, offset));

    private static float Dot(float4 row, float3 p) => (row.X * p.X) + (row.Y * p.Y) + (row.Z * p.Z);

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));
}

// instances.slang's ShadowCascade: rows turning a point in the View's axes into the cascade's light axes, each w the
// View's camera's offset from the cascade's centre along that axis; then 1 / half its side, depth per metre, depth at
// the centre and its texel in metres.
[StructLayout(LayoutKind.Sequential)]
internal readonly struct ShadowCascadeConstants(float4 rowX, float4 rowY, float4 rowZ, float4 scales)
{
    public readonly float4 RowX = rowX;
    public readonly float4 RowY = rowY;
    public readonly float4 RowZ = rowZ;
    public readonly float4 Scales = scales;
}

[InlineArray(ShadowSettings.MaxCascades)]
internal struct ShadowCascadeArray
{
    private ShadowCascadeConstants _first;
}

// instances.slang's ShadowConstants, in each View's constants: x cascades (0: no shadows), y the map's side in texels,
// z the filter's taps per side, w the normal offset in texels; then each cascade.
[StructLayout(LayoutKind.Sequential)]
internal struct ShadowConstants
{
    public float4 Params;
    public ShadowCascadeArray Cascades;
}
