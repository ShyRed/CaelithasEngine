using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// A ShadowQuality's numbers (docs/design/rendering-scene.md#lighting): how many cascades, their side in texels, how far the
// last reaches, the filter's taps per side (1: one 2 x 2 hardware compare; 2: Castaño's 3 x 3 in four taps; 3: his
// 5 x 5 in nine), the Detail Level the nearest cascade's casters draw in (the rest draw the mesh's last), and how far
// the shadow of a caster StepReach up the light may step, in texels of its cached cascade, before that cascade follows
// the sun (HoldDegrees; 0: every cascade follows it each SunShadows.HoldDegrees), and whether the far cascades' Impostors
// cast by one sample of the nearest of their three frames (impostor.slang's impostorPlainShadowFragment) or by all three, blended,
// whether the nearest cascade's casters stand still too, so that it is cached like the rest and casts what they cast, and
// how many texels a cached cascade scrolls by at once: each scroll draws every caster over the strips it brings in,
// however narrow they are, so a few wide ones cost less than one a texel wide every Frame. The cascades take their steps
// out of phase (SunShadows.Snap), and the map is that much wider than a slice needs. And how much of a cached cascade's map
// ground that came or went may make dirty in one Frame, as a share of its cells, before the cascade redraws whole in its turn
// instead (WholeShare; SunShadows.InvalidateGround).
internal readonly record struct ShadowSettings(
    int Cascades, int Size, double Far, int Taps, int NearLevel, double SunStep = 0, bool PlainImpostors = false, bool StillNear = false, int ScrollStep = 1, double WholeShare = 0.6)
{
    // Where the first cascade starts, metres from the camera, and the practical split's weight of the logarithmic split.
    public const double Near = 0.5;
    public const double Lambda = 0.8;

    // The last tenth of each cascade blends into the next; the last one's fades out to lit.
    public const float Band = 0.1f;

    public const int MaxCascades = 4;

    // The caster SunStep speaks of, metres up the light from what it shades: a 20 m tree's top under a sun 30° up.
    public const double StepReach = 40;

    // The longest hold SunStep asks for, in degrees: the shadow of a ridge 500 m up the light then steps 2.2 m.
    public const double MostHoldDegrees = 0.25;

    // The Detail Level a caster draws in when nothing nearer is asked for: the mesh's last, clamped in the cull.
    public const int LastLevel = 3;

    public static ShadowSettings Of(ShadowQuality quality, bool software)
    {
        var effective = software && quality > ShadowQuality.Minimal ? ShadowQuality.Minimal : quality;
        return effective switch
        {
            ShadowQuality.Off => default,
            ShadowQuality.Minimal => new ShadowSettings(1, 512, 100, 1, LastLevel),
            ShadowQuality.Low => new ShadowSettings(3, 1056, 250, 1, LastLevel, SunStep: 0.5, PlainImpostors: true, StillNear: true, ScrollStep: 48),
            ShadowQuality.Medium => new ShadowSettings(4, 2048, 1000, 2, LastLevel),
            _ => new ShadowSettings(4, 2048, 1000, 3, 2),
        };
    }

    // The first cached cascade: every one before it draws whole every Frame, its casters swaying.
    public int FirstCached => StillNear ? 0 : 1;

    // How far the sun turns, in degrees, before a cached cascade with this texel, metres, follows it and redraws whole.
    public double HoldDegrees(double texel) => Math.Max(SunShadows.HoldDegrees, Math.Min(MostHoldDegrees, SunStep * texel / StepReach * (180 / Math.PI)));
}

// A run of shadow texels, half-open, in a cascade's absolute cells: X counts texels along the light's x axis from the
// light frame's origin (the anchor), Y counts texel rows along its -y axis, as the map's rows run. It does not move
// when the cascade scrolls, so a cached cascade keeps its dirty rects across Frames.
internal readonly record struct CellRect(long X0, long Y0, long X1, long Y1)
{
    public bool IsEmpty => X1 <= X0 || Y1 <= Y0;

    public long Area => IsEmpty ? 0 : (X1 - X0) * (Y1 - Y0);

    public CellRect Intersect(in CellRect other) =>
        new(Math.Max(X0, other.X0), Math.Max(Y0, other.Y0), Math.Min(X1, other.X1), Math.Min(Y1, other.Y1));

    public CellRect Union(in CellRect other) =>
        new(Math.Min(X0, other.X0), Math.Min(Y0, other.Y0), Math.Max(X1, other.X1), Math.Max(Y1, other.Y1));
}

// One cascade as it was last drawn: the receivers read it with the matrices it was drawn with, so a cascade that waits
// a Frame still lines up. Its centre is a whole number of texels along each light axis from its frame's origin.
// A cached cascade (every one past the first, and with ShadowSettings.StillNear that one too) is stored with wrap:
// absolute cell (x, y) lives at texel ((x + PhaseX) mod size, (y + PhaseY) mod size) of its layer, so a scroll moves no
// texel. Its centre's cell along the light is held, with Slack metres more reach away from the sun, until the camera
// drifts past that.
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
    public long PhaseX;
    public long PhaseY;
    public double Slack;

    // How far the slice's sphere lies off the box's centre along the light's x and y, in texels: up to half a scroll's step.
    public double ShiftX;
    public double ShiftY;

    // Half the map's side in metres: size texels of Texel.
    public readonly double Extent(int size) => Texel * size * 0.5;

    // Depth in the map, reversed: 1 at Toward metres towards the sun past the box, 0 at Slack metres past its far side,
    // linear in between.
    public readonly double DepthScale(int size) => 1 / ((2 * Extent(size)) + Slack + SunShadows.Toward);

    public readonly double DepthOffset(int size) => (Extent(size) + Slack) * DepthScale(size);

    // The box's first column and row in absolute cells.
    public readonly long FirstX(int size) => CellX - (size / 2);

    public readonly long FirstY(int size) => -CellY - (size / 2);

    // The box in absolute cells.
    public readonly CellRect Box(int size) => new(FirstX(size), FirstY(size), FirstX(size) + size, FirstY(size) + size);

    // Where the box's first texel lives in the layer, in texels: what the receivers add to a tap.
    public readonly int OffsetX(int size) => SunShadows.Wrap(FirstX(size) + PhaseX, size);

    public readonly int OffsetY(int size) => SunShadows.Wrap(FirstY(size) + PhaseY, size);
}

// Which casters a cascade's draw takes, and into which map: all of them into the map that is read; those that stand still
// into the cascade's Still Map; or those that move, over the Still Map's texels, into the map that is read.
internal enum CasterPart
{
    All,
    Still,
    Moving,
}

// What a cached cascade draws this Frame (SunShadows.Updates): its whole box after a reset, or its dirty rects.
internal readonly record struct CascadeUpdate(bool Full, int First, int Count);

// The sun's cascaded shadow maps on the CPU (docs/design/sun-shadows.md, docs/research/forest-shadows.md and
// nature-shadow-cache.md): fits each cascade to a split of the first View's frustum with a sphere, so its texel never
// changes as the camera turns, and snaps its centre to whole texels on a light-space grid through the light frame's
// origin, in double, so it never moves under the camera's sub-texel motion, however far the origin is. It holds the
// sun's direction until it turns 0.05°, so the grid stays put meanwhile; where the settings ask for it (SunStep), a
// cached cascade with coarse texels keeps the axes it was drawn with for longer.
//
// Cascade 0 draws whole every Frame, unless its casters are still too (ShadowSettings.StillNear). Every other
// cascade is cached: its casters are still (the rest pose, Caster Levels, Impostors), so its layer keeps what was
// drawn and the camera's motion only scrolls it, through the wrap. Each Frame it redraws only its dirty rects: the
// strips a scroll brings in, the bounds of whatever changed (Invalidate), and a band of the rolling refresh. A
// cascade whose grid changed (the sun, its texel, the anchor, a jump of half its side, its held depth, a reset or a
// Frame prepared but never recorded) redraws whole, one such a Frame; one waiting for its turn freezes, and its
// receivers read it as last drawn. Prepare, Invalidate and Finish allocate nothing.
//
// A cached cascade that something moves in is split (Split): a second map, its Still Map, holds what stands still, so that a
// mover's dirty rects take their texels from there and draw the movers alone. Both maps have the one grid and wrap below. A
// Still Map starts as a copy of the map that is read, less the movers, and is dropped once nothing has moved in the cascade
// for RestFrames. The map that is read is whole either way, so neither costs a redraw.
internal sealed class SunShadows
{
    // How far past its box towards the sun a cascade still takes casters, metres: hills and trees up-sun cast into it.
    public const double Toward = 2000;

    // A shadow texel is a whole number of these, metres, so a cell index times it is exact in double.
    public const double TexelStep = 1.0 / 4096;

    // The sun turns this far, in degrees, before the light's axes follow it, and with them every cascade whose texel
    // asks for no longer hold (ShadowSettings.HoldDegrees).
    public const double HoldDegrees = 0.05;

    // A cached cascade's rolling refresh comes round every this many of its Frames, a band of rows at a time, so
    // anything an invalidation misses heals: terrain's morph, a stale caster.
    public const int RefreshFrames = 480;

    // The most dirty rects a cached cascade keeps a Frame; more merge, the pair that grows least first.
    public const int MaxRects = 16;

    // What has kept its place and its pose for this many Frames stands still.
    public const int RestFrames = 30;

    // A cached cascade's least far-side slack, metres: how far the camera may move away from the sun before its held
    // depth redraws it whole.
    public const double LeastSlack = 256;

    // The receivers' normal offset, in texels of the cascade they sample.
    public const float NormalOffsetTexels = 1.5f;

    // An anchor that moves less than this share of a texel keeps a cached cascade's grid.
    private const double AnchorTolerance = 1e-3;

    private static readonly double HoldCos = Math.Cos(HoldDegrees * Math.PI / 180);

    private readonly ShadowCascade[] _cascades = new ShadowCascade[ShadowSettings.MaxCascades];
    private readonly int[] _drawn = new int[ShadowSettings.MaxCascades];
    private readonly bool[] _full = new bool[ShadowSettings.MaxCascades];
    private readonly bool[] _frozen = new bool[ShadowSettings.MaxCascades];

    // A cascade that froze waiting for its whole redraw lost that Frame's invalidations, so it redraws whole even if
    // what made it stale goes away first (a zoom held for a Frame).
    private readonly bool[] _mustRedraw = new bool[ShadowSettings.MaxCascades];

    // Since which of its Frames a cascade is due for a whole redraw that can wait, as its grid still holds: ground changed over
    // much of it. 0: not due. It goes on scrolling and is read as it is until no other redraws whole in a Frame.
    private readonly long[] _due = new long[ShadowSettings.MaxCascades];
    private readonly int[] _refreshRow = new int[ShadowSettings.MaxCascades];
    private readonly CellRect[] _pending = new CellRect[ShadowSettings.MaxCascades * MaxRects];
    private readonly int[] _pendingCount = new int[ShadowSettings.MaxCascades];
    private readonly CellRect[] _ground = new CellRect[ShadowSettings.MaxCascades * MaxRects];
    private readonly int[] _groundCount = new int[ShadowSettings.MaxCascades];
    private readonly long[] _groundCells = new long[ShadowSettings.MaxCascades];
    private readonly CascadeUpdate[] _updates = new CascadeUpdate[ShadowSettings.MaxCascades];
    private readonly CellRect[] _rects = new CellRect[ShadowSettings.MaxCascades * (MaxRects + 4)];

    // Per cascade: whether it is split, when something last moved in it, and the rects of the map that is read that are made
    // anew from its Still Map and the movers.
    private readonly bool[] _split = new bool[ShadowSettings.MaxCascades];
    private readonly long[] _movedAt = new long[ShadowSettings.MaxCascades];
    private readonly CellRect[] _over = new CellRect[ShadowSettings.MaxCascades * MaxRects];
    private readonly int[] _overCount = new int[ShadowSettings.MaxCascades];
    private readonly int[] _overlaid = new int[ShadowSettings.MaxCascades];
    private int _overlaidCount;
    private ShadowSettings _settings;
    private FrameId _frame;
    private double3 _held;
    private double3 _axisX;
    private double3 _axisY;
    private double3 _axisZ;
    private int _basis;
    private int _drawnCount;
    private int _nextFull;
    private int _nextRefresh;
    private long _frames;
    private bool _awaitingRecord;

    public ShadowSettings Settings => _settings;

    // The cascades to draw this Frame, by index, after Finish.
    public ReadOnlySpan<int> Drawn => _drawn.AsSpan(0, _drawnCount);

    public ref readonly ShadowCascade this[int cascade] => ref _cascades[cascade];

    // The Reference Frame the cascades live in: the first View's camera's.
    public FrameId Frame => _frame;

    // Cached cascades redrawn whole since the counts were last read: a reset, a sun turn, a jump; and in this Frame.
    public int FullRedraws { get; private set; }

    public int FrameFullRedraws { get; private set; }

    // Whether a cascade is cached: every one but the first, and that one too where its casters are still.
    public bool Cached(int cascade) => cascade >= _settings.FirstCached;

    // Whether a cached cascade waits this Frame for its whole redraw, one a Frame, and shows what it last drew.
    public bool Waits(int cascade) => _frozen[cascade];

    // A cached cascade drawn this Frame: whole, or its rects (Rects).
    public CascadeUpdate Update(int cascade) => _updates[cascade];

    // A drawn cached cascade's dirty rects this Frame, inside its box, in absolute cells.
    public ReadOnlySpan<CellRect> Rects(int cascade) => _rects.AsSpan(_updates[cascade].First, _updates[cascade].Count);

    // Whether a cached cascade has a Still Map: what it draws this Frame (Update) goes there.
    public bool IsSplit(int cascade) => _split[cascade];

    // The split cascades whose map that is read is made anew this Frame, after Finish, and where, in absolute cells.
    public ReadOnlySpan<int> Overlaid => _overlaid.AsSpan(0, _overlaidCount);

    public ReadOnlySpan<CellRect> OverlaidRects(int cascade) => _over.AsSpan(cascade * MaxRects, _overCount[cascade]);

    // The cascade whose Still Map starts this Frame as a copy of the map that is read, before anything is drawn; -1 for none.
    public int Copied { get; private set; } = -1;

    // Whether something moved in a cached cascade within the last RestFrames.
    public bool HasMovers
    {
        get
        {
            for (var c = _settings.FirstCached; c < _settings.Cascades; c++)
            {
                if (MovesIn(c))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private bool MovesIn(int cascade) => _movedAt[cascade] > 0 && _frames - _movedAt[cascade] <= RestFrames;

    // Reads and clears FullRedraws.
    public int TakeFullRedraws()
    {
        var count = FullRedraws;
        FullRedraws = 0;
        return count;
    }

    // Works out this Frame's cascades from the first View's camera, its half field of view's tangents across and up,
    // the direction towards the sun in the camera frame's axes, and the point the snap grid runs through, in the
    // camera's frame: the origin of the light's frame, such as a Zone's, so the grid stays put however far that lies
    // from the camera frame's origin. Invalidate, then Finish, complete the Frame.
    [HotPath]
    public void Prepare(in ShadowSettings settings, in CameraView camera, double tanX, double tanY, double3 toLight, double3 anchor)
    {
        _frames++;
        _drawnCount = 0;
        FrameFullRedraws = 0;
        _full.AsSpan().Clear();
        _frozen.AsSpan().Clear();
        _pendingCount.AsSpan().Clear();
        _groundCount.AsSpan().Clear();
        _groundCells.AsSpan().Clear();
        _updates.AsSpan().Clear();
        _overCount.AsSpan().Clear();
        (_overlaidCount, Copied) = (0, -1);
        var length = Math.Sqrt(Dot(toLight, toLight));
        if (settings.Cascades == 0 || !(length > 0) || !double.IsFinite(length))
        {
            _settings = settings;
            _frozen.AsSpan().Fill(true);
            return;
        }

        if (settings != _settings || camera.Frame != _frame)
        {
            Array.Clear(_cascades);
            Array.Clear(_mustRedraw);
            Array.Clear(_due);
            Array.Clear(_split);
            Array.Clear(_movedAt);
            _settings = settings;
            _frame = camera.Frame;
            _held = default;
            _awaitingRecord = false;

            // The nearest cached cascade has the first turn.
            _nextFull = 0;
        }

        // A Frame prepared but never recorded moved the caches' grids without drawing them: draw them again whole.
        if (_awaitingRecord)
        {
            for (var c = settings.FirstCached; c < settings.Cascades; c++)
            {
                _cascades[c].Drawn = false;
            }

            _awaitingRecord = false;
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
        var size = settings.Size;
        var fullTaken = false;

        // The cached cascades take the one whole redraw a Frame in turn, from where the last one left off: the order is
        // fixed before the loop, so each cascade is visited once.
        var start = _nextFull;
        var firstCached = settings.FirstCached;
        var cachedCount = settings.Cascades - firstCached;
        Span<(double3 Centre, double Texel, double Slack)> fits = stackalloc (double3, double, double)[ShadowSettings.MaxCascades];
        for (var k = 0; k < settings.Cascades; k++)
        {
            var c = k < firstCached ? k : firstCached + ((start + k - firstCached) % cachedCount);
            var (axial, radius) = SliceSphere(tanX, tanY, ends[c], ends[c + 1]);
            var step = c < firstCached ? 1 : settings.ScrollStep;
            var texel = TexelOf(radius, size, step);
            var centre = camera.Origin - (camera.AxisZ * axial) - anchor;
            ref var cascade = ref _cascades[c];
            if (c < firstCached)
            {
                Place(ref cascade, centre, anchor, texel, (_axisX, _axisY, _axisZ), slack: 0, step, default);
                _drawn[_drawnCount++] = 0;
                continue;
            }

            // On the axes it was drawn with, which are not the shared ones where it holds longer.
            var (x, y) = (Dot(centre, cascade.AxisX) / texel, Dot(centre, cascade.AxisY) / texel);
            var (phaseX, phaseY) = Phases(c - firstCached, cachedCount, step);
            var (cellX, cellY) = (Snap(x, step, phaseX), Snap(y, step, phaseY));
            var cellZ = Math.Round(Dot(centre, cascade.AxisZ) / texel);
            var slack = Math.Max(Extent(texel, size), LeastSlack);
            var anchored = cascade.Anchor - anchor;
            var stale = !cascade.Drawn || _mustRedraw[c] || cascade.Texel != texel || Turned(cascade, settings, direction)
                || Math.Abs(Dot(anchored, cascade.AxisX)) > AnchorTolerance * texel || Math.Abs(Dot(anchored, cascade.AxisY)) > AnchorTolerance * texel
                || Math.Abs(Dot(anchored, cascade.AxisZ)) > AnchorTolerance * texel
                || Math.Abs(cellX - cascade.CellX) >= size / 2 || Math.Abs(cellY - cascade.CellY) >= size / 2
                || Math.Abs(cellZ - cascade.CellZ) * texel > cascade.Slack;
            if (stale)
            {
                if (fullTaken)
                {
                    _frozen[c] = true;
                    _mustRedraw[c] = true;
                    continue;
                }

                fullTaken = true;
                RedrawWhole(c, centre, anchor, texel, slack, direction);
                continue;
            }

            fits[c] = (centre, texel, slack);

            // Scrolled: the cells that came into the box are dirty; the rest keep their texels.
            var before = cascade.Box(size);
            cascade.CellX = cellX;
            cascade.CellY = cellY;
            (cascade.ShiftX, cascade.ShiftY) = (x - cellX, y - cellY);
            cascade.Centre = cascade.Anchor + (cascade.AxisX * (cellX * texel)) + (cascade.AxisY * (cellY * texel)) + (cascade.AxisZ * (cascade.CellZ * texel));
            var after = cascade.Box(size);
            if (after.X0 > before.X0)
            {
                AddRect(c, after with { X0 = Math.Max(before.X1, after.X0) });
            }
            else if (after.X0 < before.X0)
            {
                AddRect(c, after with { X1 = Math.Min(before.X0, after.X1) });
            }

            if (after.Y0 > before.Y0)
            {
                AddRect(c, after with { Y0 = Math.Max(before.Y1, after.Y0) });
            }
            else if (after.Y0 < before.Y0)
            {
                AddRect(c, after with { Y1 = Math.Min(before.Y0, after.Y1) });
            }
        }

        // A Frame in which no grid had to be made anew draws the one that has been due the longest.
        if (!fullTaken)
        {
            var oldest = -1;
            for (var c = firstCached; c < settings.Cascades; c++)
            {
                oldest = _due[c] > 0 && (oldest < 0 || _due[c] < _due[oldest]) ? c : oldest;
            }

            if (oldest >= 0)
            {
                RedrawWhole(oldest, fits[oldest].Centre, anchor, fits[oldest].Texel, fits[oldest].Slack, direction);
            }
        }
    }

    // The one whole redraw this Frame: the cascade's box around a point, on axes of its own or the shared ones, its wrap as at the start.
    private void RedrawWhole(int c, double3 centre, double3 anchor, double texel, double slack, double3 direction)
    {
        ref var cascade = ref _cascades[c];
        var size = _settings.Size;
        var (firstCached, cachedCount) = (_settings.FirstCached, _settings.Cascades - _settings.FirstCached);
        _mustRedraw[c] = false;
        _due[c] = 0;
        FrameFullRedraws = 1;
        _nextFull = (c - firstCached + 1) % cachedCount;
        _full[c] = true;

        // The shared axes lag the sun by up to 0.05°: one that holds longer takes the sun's own, so its hold runs from where
        // the sun is.
        var axes = _settings.HoldDegrees(texel) > HoldDegrees ? Basis(direction) : (_axisX, _axisY, _axisZ);
        Place(ref cascade, centre, anchor, texel, axes, slack, _settings.ScrollStep, Phases(c - firstCached, cachedCount, _settings.ScrollStep));
        cascade.PhaseX = Wrap(-cascade.FirstX(size), size);
        cascade.PhaseY = Wrap(-cascade.FirstY(size), size);
        FullRedraws++;
    }

    // Before Prepare: what casts inside a sphere goes on moving from Frame to Frame. Every cached cascade it reached redraws
    // whole, one a Frame, and is read as last drawn until its turn, so each holds it as it was in one Frame. A cascade that
    // scrolled first would draw its strips and its refresh band at another.
    [HotPath]
    public void RedrawInTurn(double3 centre, double radius)
    {
        for (var c = _settings.FirstCached; c < _settings.Cascades; c++)
        {
            _mustRedraw[c] |= _cascades[c].Drawn && Reaches(_cascades[c], centre, radius, out _);
        }
    }

    // After Prepare, before anything is invalidated: drops the Still Maps of the cascades that nothing moves in any more,
    // or of all without room for them, and starts one where something does. One that redraws whole this Frame needs no copy;
    // of the others, one a Frame takes it (Copied), and the caller names what moved in it (TakeOut).
    [HotPath]
    public void Split(bool room)
    {
        for (var c = _settings.FirstCached; c < _settings.Cascades; c++)
        {
            if (_split[c] || !room || !MovesIn(c))
            {
                _split[c] &= room && MovesIn(c);
            }
            else if (_full[c])
            {
                _split[c] = true;
            }
            else if (Copied < 0 && _cascades[c].Drawn && !_frozen[c])
            {
                (_split[c], Copied) = (true, c);
            }
        }
    }

    // What moves was drawn inside a sphere: the Still Map copied this Frame draws what stands still there, without it.
    [HotPath]
    public void TakeOut(double3 centre, double radius)
    {
        if (Copied >= 0 && Reaches(_cascades[Copied], centre, radius, out var inside))
        {
            AddRect(Copied, inside);
        }
    }

    // What casts inside a sphere stands still from now on, or moves, without having changed: only the Still Maps draw it anew.
    [HotPath]
    public void ChangeSides(double3 centre, double radius)
    {
        for (var c = _settings.FirstCached; c < _settings.Cascades; c++)
        {
            if (_split[c] && !_full[c] && _cascades[c].Drawn && Reaches(_cascades[c], centre, radius, out var inside))
            {
                _mustRedraw[c] |= _frozen[c];
                AddRect(c, inside);
            }
        }
    }

    // As Invalidate, for what moves on: a split cascade makes only the map that is read anew.
    [HotPath]
    public void InvalidateMoving(double3 centre, double radius)
    {
        for (var c = _settings.FirstCached; c < _settings.Cascades; c++)
        {
            ref readonly var cascade = ref _cascades[c];
            if (!cascade.Drawn || !Reaches(cascade, centre, radius, out var inside))
            {
                continue;
            }

            _movedAt[c] = _frames;
            if (_frozen[c])
            {
                _mustRedraw[c] = true;
            }
            else if (!_full[c])
            {
                AddTo(_split[c] ? _over : _pending, c, ref (_split[c] ? ref _overCount[c] : ref _pendingCount[c]), inside);
            }
        }
    }

    // What casts changed inside a sphere, in the camera frame's axes from its origin: every cached cascade it reaches
    // redraws its cells this Frame. A cascade drawn whole this Frame needs nothing; one frozen this Frame (or every one,
    // on a Frame with no light) redraws whole when its turn comes.
    // inTurn: for what moves on (RedrawInTurn), a cascade that has scrolled to it only now waits for its turn too.
    [HotPath]
    public void Invalidate(double3 centre, double radius, bool inTurn = false)
    {
        for (var c = _settings.FirstCached; c < _settings.Cascades; c++)
        {
            ref readonly var cascade = ref _cascades[c];
            if (_full[c] || !cascade.Drawn || !Reaches(cascade, centre, radius, out var inside))
            {
                continue;
            }

            // A frozen cascade draws nothing this Frame, so what changed under it waits for a whole redraw.
            if (_frozen[c] || inTurn)
            {
                _mustRedraw[c] = true;
            }
            else
            {
                AddRect(c, inside);
            }
        }
    }

    // As Invalidate, for ground that came or went inside a sphere, such as a terrain's Nodes that split or merged. Many do so in
    // one Frame, and their rects overlap: drawn as rects, in every cascade at once, they cost more than redrawing each whole. So
    // a cascade they make dirty over more than WholeShare of its cells is due for a whole redraw instead, one such a Frame, and
    // until then holds the ground as it was. That fits what is drawn: a Node that splits begins as its parent's shape.
    [HotPath]
    public void InvalidateGround(double3 centre, double radius, bool inTurn = false)
    {
        for (var c = _settings.FirstCached; c < _settings.Cascades; c++)
        {
            ref readonly var cascade = ref _cascades[c];
            if (_full[c] || !cascade.Drawn || !Reaches(cascade, centre, radius, out var inside))
            {
                continue;
            }

            if (_frozen[c] || inTurn)
            {
                _mustRedraw[c] = true;
            }
            else
            {
                _groundCells[c] += inside.Area;
                AddTo(_ground, c, ref _groundCount[c], inside);
            }
        }
    }

    // In Finish: each cascade's changed ground becomes dirty rects, or the cascade is due for a whole redraw.
    private void FinishGround()
    {
        for (var c = _settings.FirstCached; c < _settings.Cascades; c++)
        {
            if (_groundCells[c] > _settings.WholeShare * _settings.Size * _settings.Size)
            {
                _due[c] = _due[c] > 0 ? _due[c] : _frames;
            }

            // One that is due draws it with everything else.
            for (var r = 0; r < _groundCount[c] && _due[c] == 0; r++)
            {
                AddRect(c, _ground[(c * MaxRects) + r]);
            }
        }
    }

    // Whether a sphere casts into a cascade, and its cells there.
    private bool Reaches(in ShadowCascade cascade, double3 centre, double radius, out CellRect inside)
    {
        inside = default;
        var p = centre - cascade.Anchor;
        var texel = cascade.Texel;
        var z = Dot(p, cascade.AxisZ) - (cascade.CellZ * texel);
        var extent = cascade.Extent(_settings.Size);
        if (z + radius < -extent - cascade.Slack || z - radius > extent + Toward)
        {
            return false;
        }

        var x = Dot(p, cascade.AxisX);
        var y = -Dot(p, cascade.AxisY);
        var rect = new CellRect(
            (long)Math.Floor((x - radius) / texel), (long)Math.Floor((y - radius) / texel), (long)Math.Floor((x + radius) / texel) + 1, (long)Math.Floor((y + radius) / texel) + 1);
        inside = rect.Intersect(cascade.Box(_settings.Size));
        return !inside.IsEmpty;
    }

    // Completes the Frame: the rolling refresh's band for one cached cascade, each cascade's rects clipped to its box,
    // and the cascades to draw. RecordShadows then calls Recorded.
    [HotPath]
    public void Finish()
    {
        var cascades = _settings.Cascades;
        var size = _settings.Size;
        var firstCached = _settings.FirstCached;
        FinishGround();
        if (cascades > firstCached)
        {
            // One cached cascade a Frame takes its band, in turn, so each comes round every RefreshFrames of its Frames.
            var c = firstCached + (_nextRefresh++ % (cascades - firstCached));
            if (!_full[c] && !_frozen[c] && _cascades[c].Drawn)
            {
                var rows = Math.Max(1, (size + RefreshFrames - 1) / RefreshFrames);
                var box = _cascades[c].Box(size);
                var row = _refreshRow[c];
                AddRect(c, box with { Y0 = box.Y0 + row, Y1 = box.Y0 + Math.Min(size, row + rows) });
                _refreshRow[c] = row + rows >= size ? 0 : row + rows;
            }
        }

        var first = 0;
        for (var c = firstCached; c < cascades; c++)
        {
            if (_full[c])
            {
                _updates[c] = new CascadeUpdate(true, first, 0);
                _drawn[_drawnCount++] = c;
                continue;
            }

            if (_frozen[c] || !_cascades[c].Drawn)
            {
                continue;
            }

            var box = _cascades[c].Box(size);
            var count = 0;
            for (var r = 0; r < _pendingCount[c]; r++)
            {
                var rect = _pending[(c * MaxRects) + r].Intersect(box);
                if (!rect.IsEmpty)
                {
                    _rects[first + count++] = rect;
                }
            }

            if (count > 0)
            {
                _updates[c] = new CascadeUpdate(false, first, count);
                _drawn[_drawnCount++] = c;
                first += count;
            }
        }

        FinishOverlays();

        // Left set by a Frame never recorded until a Prepare that draws sees it.
        if (_drawnCount > firstCached || _overlaidCount > 0 || Copied >= 0)
        {
            _awaitingRecord = true;
        }
    }

    // Of each split cascade, the map that is read is made anew where something moved and where its Still Map is drawn.
    private void FinishOverlays()
    {
        var size = _settings.Size;
        for (var c = _settings.FirstCached; c < _settings.Cascades; c++)
        {
            if (!_split[c] || _frozen[c] || !_cascades[c].Drawn)
            {
                continue;
            }

            ref var count = ref _overCount[c];
            if (_full[c])
            {
                (_over[c * MaxRects], count) = (_cascades[c].Box(size), 1);
            }
            else
            {
                foreach (var rect in Rects(c))
                {
                    AddTo(_over, c, ref count, rect);
                }
            }

            if (count > 0)
            {
                _overlaid[_overlaidCount++] = c;
            }
        }
    }

    // The shadows pass recorded this Frame's cascades.
    public void Recorded() => _awaitingRecord = false;

    // Every cached cascade redraws whole from the next Frame, one a Frame, as after a reset: when the maps' image was
    // made anew, and for tests.
    internal void RedrawCached()
    {
        for (var c = 0; c < _settings.Cascades; c++)
        {
            _cascades[c].Drawn = false;
        }
    }

    // Whether a sphere, in the camera frame's axes from its origin, casts into a cascade's box: cull.slang's castShadow, a
    // centimetre wider for the GPU's rounding.
    [HotPath]
    public bool Holds(int cascade, double3 centre, double radius)
    {
        ref readonly var c = ref _cascades[cascade];
        var extent = c.Extent(_settings.Size);
        var p = centre - c.Centre;
        var z = Dot(p, c.AxisZ);
        radius += 0.01;
        return z + radius >= -extent - c.Slack && z - radius <= extent + Toward && Math.Abs(Dot(p, c.AxisX)) - radius <= extent && Math.Abs(Dot(p, c.AxisY)) - radius <= extent;
    }

    // Whether a sphere, in the camera frame's axes from its origin, casts into what a drawn cached cascade redraws this
    // Frame: inside its depth, and over its box when it redraws whole or one of its rects otherwise. moving: into what is
    // made anew of the map that is read, over the Still Map (OverlaidRects).
    [HotPath]
    public bool Touches(int cascade, double3 centre, double radius, bool moving = false)
    {
        ref readonly var c = ref _cascades[cascade];
        var size = _settings.Size;
        var p = centre - c.Anchor;
        var texel = c.Texel;
        var z = Dot(p, c.AxisZ) - (c.CellZ * texel);
        var extent = c.Extent(size);
        if (z + radius < -extent - c.Slack || z - radius > extent + Toward)
        {
            return false;
        }

        var x = Dot(p, c.AxisX);
        var y = -Dot(p, c.AxisY);
        var sphere = new CellRect(
            (long)Math.Floor((x - radius) / texel), (long)Math.Floor((y - radius) / texel), (long)Math.Floor((x + radius) / texel) + 1, (long)Math.Floor((y + radius) / texel) + 1);
        if (_updates[cascade].Full)
        {
            return !sphere.Intersect(c.Box(size)).IsEmpty;
        }

        foreach (var rect in moving ? OverlaidRects(cascade) : Rects(cascade))
        {
            if (!sphere.Intersect(rect).IsEmpty)
            {
                return true;
            }
        }

        return false;
    }

    // A cascade's rect in its light axes, metres from its centre: (x0, y0, x1, y1), as cull.slang's castCached reads it.
    public float4 MetreRect(int cascade, in CellRect rect)
    {
        ref readonly var c = ref _cascades[cascade];
        var t = c.Texel;
        return new float4((float)((rect.X0 - c.CellX) * t), (float)((-rect.Y1 - c.CellY) * t), (float)((rect.X1 - c.CellX) * t), (float)((-rect.Y0 - c.CellY) * t));
    }

    // Where a cached cascade's rect lies in its layer, in up to four pieces, one per quadrant of the wrap (qx, qy each 0
    // or 1: 1 where the box's columns or rows wrapped past the layer's end), as texel rects (x, y, width, height).
    // Returns how many it wrote to pieces, with their quadrants in quadrants.
    public int Pieces(int cascade, in CellRect rect, Span<int4> pieces, Span<int> quadrants)
    {
        ref readonly var c = ref _cascades[cascade];
        var size = _settings.Size;
        var (ox, oy) = (c.OffsetX(size), c.OffsetY(size));
        var (i0, j0) = ((int)(rect.X0 - c.FirstX(size)), (int)(rect.Y0 - c.FirstY(size)));
        var (i1, j1) = ((int)(rect.X1 - c.FirstX(size)), (int)(rect.Y1 - c.FirstY(size)));
        var count = 0;
        for (var qy = 0; qy < 2; qy++)
        {
            // Rows before the wrap draw at oy on; those past it at oy - size.
            var (lowY, highY) = qy == 0 ? (0, size - oy) : (size - oy, size);
            var (a0, a1) = (Math.Max(j0, lowY), Math.Min(j1, highY));
            if (a1 <= a0)
            {
                continue;
            }

            for (var qx = 0; qx < 2; qx++)
            {
                var (lowX, highX) = qx == 0 ? (0, size - ox) : (size - ox, size);
                var (b0, b1) = (Math.Max(i0, lowX), Math.Min(i1, highX));
                if (b1 <= b0)
                {
                    continue;
                }

                pieces[count] = new int4(b0 + ox - (qx * size), a0 + oy - (qy * size), b1 - b0, a1 - a0);
                quadrants[count++] = qx | (qy << 1);
            }
        }

        return count;
    }

    // Which texel of the layer holds absolute cell x (or row y) of a cached cascade.
    public static int Wrap(long cell, int size)
    {
        var m = cell % size;
        return (int)(m < 0 ? m + size : m);
    }

    // The nearest whole number of steps less a phase, in texels.
    private static long Snap(double cells, int step, int phase) => ((long)Math.Round((cells + phase) / step) * step) - phase;

    // By how much the steps of the k-th cached cascade are shifted, along the light's x and y. As the camera turns, the boxes swing by the same
    // share of their width, so steps that began together would bring in the strips of all cascades, along both axes, in the same
    // Frames. Spread evenly over a step they seldom meet. By single texels there is no phase.
    private static (int X, int Y) Phases(int k, int cached, int step) => (2 * k * step / (2 * cached), ((2 * k) + 1) * step / (2 * cached));

    private static double Extent(double texel, int size) => texel * size * 0.5;

    // Whether the sun, in direction, has left the axes a cached cascade was drawn with: the shared axes stepped, or,
    // where its texel asks for a longer hold, the sun turned past that.
    private bool Turned(in ShadowCascade cascade, in ShadowSettings settings, double3 direction)
    {
        var hold = settings.HoldDegrees(cascade.Texel);
        return hold > HoldDegrees ? Dot(direction, cascade.AxisZ) < Math.Cos(hold * Math.PI / 180) : cascade.Basis != _basis;
    }

    private void Place(ref ShadowCascade cascade, double3 centre, double3 anchor, double texel, in (double3 X, double3 Y, double3 Z) axes, double slack, int step, (int X, int Y) phases)
    {
        cascade.Drawn = true;
        var (x, y) = (Dot(centre, axes.X) / texel, Dot(centre, axes.Y) / texel);
        (cascade.CellX, cascade.CellY) = (Snap(x, step, phases.X), Snap(y, step, phases.Y));
        (cascade.ShiftX, cascade.ShiftY) = (x - cascade.CellX, y - cascade.CellY);
        cascade.CellZ = (long)Math.Round(Dot(centre, axes.Z) / texel);
        cascade.Texel = texel;
        cascade.AxisX = axes.X;
        cascade.AxisY = axes.Y;
        cascade.AxisZ = axes.Z;
        cascade.Anchor = anchor;
        cascade.Slack = slack;
        cascade.Centre = anchor + (axes.X * (cascade.CellX * texel)) + (axes.Y * (cascade.CellY * texel)) + (axes.Z * (cascade.CellZ * texel));
        cascade.Basis = _basis;
    }

    // Adds a dirty rect to a cached cascade's this Frame; past MaxRects, the two whose union grows least merge.
    private void AddRect(int cascade, CellRect rect) => AddTo(_pending, cascade, ref _pendingCount[cascade], rect);

    private static void AddTo(CellRect[] all, int cascade, ref int count, CellRect rect)
    {
        if (rect.IsEmpty)
        {
            return;
        }

        var rects = all.AsSpan(cascade * MaxRects, MaxRects);
        if (count < MaxRects)
        {
            rects[count++] = rect;
            return;
        }

        // Full: the new rect joins whichever one it grows least, or the closest pair merges to make room.
        var (bestA, bestB, bestGrowth) = (-1, -1, long.MaxValue);
        for (var a = 0; a < count; a++)
        {
            var growth = rects[a].Union(rect).Area - rects[a].Area - rect.Area;
            if (growth < bestGrowth)
            {
                (bestA, bestB, bestGrowth) = (a, -1, growth);
            }

            for (var b = a + 1; b < count; b++)
            {
                var pair = rects[a].Union(rects[b]).Area - rects[a].Area - rects[b].Area;
                if (pair < bestGrowth)
                {
                    (bestA, bestB, bestGrowth) = (a, b, pair);
                }
            }
        }

        if (bestB < 0)
        {
            rects[bestA] = rects[bestA].Union(rect);
        }
        else
        {
            rects[bestA] = rects[bestA].Union(rects[bestB]);
            rects[bestB] = rect;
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
                constants.Cascades[c] = new ShadowCascadeConstants(default, default, default, new float4(0, 0, -1, 0), default, default);
                continue;
            }

            var offset = origin - cascade.Centre;
            var extent = cascade.Extent(settings.Size);

            // Scrolling by steps, the box lies up to half a step off its slice's sphere: points are taken around the
            // sphere's own centre, in the part of the box that always holds it, so the blend runs on smoothly.
            var step = Cached(c) ? settings.ScrollStep : 1;
            var pick = step > 1
                ? new float4((float)(cascade.ShiftX * cascade.Texel), (float)(cascade.ShiftY * cascade.Texel), (float)(1 / (extent * (1 - (step / (double)settings.Size)))), 0)
                : new float4(0, 0, (float)(1 / extent), 0);
            constants.Cascades[c] = new ShadowCascadeConstants(
                Row(cascade.AxisX, axisX, axisY, axisZ, offset),
                Row(cascade.AxisY, axisX, axisY, axisZ, offset),
                Row(cascade.AxisZ, axisX, axisY, axisZ, offset),
                new float4((float)(1 / extent), (float)cascade.DepthScale(settings.Size), (float)cascade.DepthOffset(settings.Size), (float)cascade.Texel),
                Cached(c) ? new float4(cascade.OffsetX(settings.Size), cascade.OffsetY(settings.Size), 0, 0) : new float4(0, 0, 1, 0),
                pick);
        }

        return constants;
    }

    // shadows.slang's address of a tap in a cascade's layer, in texels: the tap at (x, y) texels into the cascade's box
    // is held inside it, half a texel from each edge (less a hair, so a wrapped neighbour never takes a share of the
    // bilinear weight), then moved by where the box's first texel lives in the layer. The layer wraps (Repeat).
    public static float2 TapTexel(in ShadowCascadeConstants cascade, float x, float y, int size)
    {
        var high = size - 0.5f - (1f / 512);
        return new float2(Math.Clamp(x, 0.5f, high) + cascade.Offset.X, Math.Clamp(y, 0.5f, high) + cascade.Offset.Y);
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

    // A cascade's texel: the sphere's diameter across size - step texels, so a centre rounded to the nearest step of
    // texels keeps the sphere inside the size-texel map, rounded up to a whole number of TexelSteps.
    public static double TexelOf(double radius, int size, int step) => Math.Ceiling(2 * radius / (size - step) / TexelStep) * TexelStep;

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

    // Whether a cascade takes a point, and the larger of its two coordinates across the part of its box that takes points,
    // 0 at the centre and 1 at the edge, as shadows.slang works them out in float.
    public static (bool Inside, float Edge) Inside(in ShadowCascadeConstants cascade, float3 p)
    {
        var x = Dot(cascade.RowX, p) + cascade.RowX.W - cascade.Pick.X;
        var y = Dot(cascade.RowY, p) + cascade.RowY.W - cascade.Pick.Y;
        var z = Dot(cascade.RowZ, p) + cascade.RowZ.W;
        var edge = MathF.Max(MathF.Abs(x), MathF.Abs(y)) * cascade.Pick.Z;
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
// the centre and its texel in metres; then where the box's first texel lives in its layer, in texels (a cached cascade's
// layer wraps; 0 for any other), and 1 where its casters sway in the wind, 0 where they keep the rest pose; then the part
// of the box that takes points: its centre from the box's in metres, and 1 / half its side.
[StructLayout(LayoutKind.Sequential)]
internal readonly struct ShadowCascadeConstants(float4 rowX, float4 rowY, float4 rowZ, float4 scales, float4 offset, float4 pick)
{
    public readonly float4 RowX = rowX;
    public readonly float4 RowY = rowY;
    public readonly float4 RowZ = rowZ;
    public readonly float4 Scales = scales;
    public readonly float4 Offset = offset;
    public readonly float4 Pick = pick;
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
