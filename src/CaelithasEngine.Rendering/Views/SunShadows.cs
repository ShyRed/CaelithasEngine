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
// however narrow they are, so a few wide ones cost less than one a texel wide every Frame. SpreadFrames: the most Frames
// a cached cascade's whole redraw for a turned sun is spread over, in a spare layer (1: none, and no spare layer).
internal readonly record struct ShadowSettings(
    int Cascades, int Size, double Far, int Taps, int NearLevel, double SunStep = 0, bool PlainImpostors = false, bool StillNear = false, int ScrollStep = 1, int SpreadFrames = 1)
{
    // Where the first cascade starts, metres from the camera, and the practical split's weight of the logarithmic split.
    public const double Near = 0.5;
    public const double Lambda = 0.8;

    // The last tenth of each cascade blends into the next; the last one's fades out to lit.
    public const float Band = 0.1f;

    public const int MaxCascades = 4;

    // The most cascades a Frame draws: every one, and the next version of a cached one (SunShadows.Next).
    public const int MaxDrawn = MaxCascades + 1;

    // SpreadFrames above Low: three cached cascades one after another take 36 Frames, and at 60 fps the sample's sun, 20
    // times as fast as the real one, turns SunShadows.HoldDegrees in 37.
    public const int MostSpread = 12;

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
            ShadowQuality.Low => new ShadowSettings(3, 1024, 250, 1, LastLevel, SunStep: 0.5, PlainImpostors: true, StillNear: true, ScrollStep: 16),
            ShadowQuality.Medium => new ShadowSettings(4, 2048, 1000, 2, LastLevel, SpreadFrames: MostSpread),
            _ => new ShadowSettings(4, 2048, 1000, 3, 2, SpreadFrames: MostSpread),
        };
    }

    // The maps' layers: one a cascade, and a spare one where whole redraws are spread.
    public int Layers => Cascades + (SpreadFrames > 1 ? 1 : 0);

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
// Where the settings spread whole redraws (SpreadFrames), a cascade the sun has turned away from is not redrawn in one
// Frame. Its next version, on the sun's new axes, is one more cached cascade (Next) in the maps' spare layer: it
// scrolls and takes what changed like the others, and a band of its rows draws each Frame. Meanwhile the old version
// goes on scrolling and taking changes, and the receivers read it alone. On the Frame the last band draws, the two swap
// layers, so no receiver reads a layer half drawn, nor two suns in one cascade. One next version is drawn at a time, and
// faster the faster the sun turns; a sun too fast for that, or that jumped, redraws whole as above.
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

    // A cached cascade's least far-side slack, metres: how far the camera may move away from the sun before its held
    // depth redraws it whole.
    public const double LeastSlack = 256;

    // The next version of a cached cascade, while one is drawn a band a Frame, by index: past every cascade.
    public const int Next = ShadowSettings.MaxCascades;

    // A cascade that lags the sun by more than this, in degrees, redraws whole at once instead of a band a Frame: Time
    // Warp, or the light passing from the sun to the moon. Spread under a sun that turns evenly, it lags by up to twice
    // HoldDegrees and a Frame's turn: a hold until the sun asks, and one until the last redraw it asked for is done. Just
    // after the sun sped up it lags by more, as the redraws still take the Frames of its last pace.
    public const double MostLagDegrees = 0.2;

    // The receivers' normal offset, in texels of the cascade they sample.
    public const float NormalOffsetTexels = 1.5f;

    // An anchor that moves less than this share of a texel keeps a cached cascade's grid.
    private const double AnchorTolerance = 1e-3;

    private static readonly double HoldCos = Math.Cos(HoldDegrees * Math.PI / 180);
    private static readonly double LagCos = Math.Cos(MostLagDegrees * Math.PI / 180);

    private readonly ShadowCascade[] _cascades = new ShadowCascade[ShadowSettings.MaxDrawn];
    private readonly int[] _drawn = new int[ShadowSettings.MaxDrawn];
    private readonly bool[] _full = new bool[ShadowSettings.MaxDrawn];
    private readonly bool[] _frozen = new bool[ShadowSettings.MaxDrawn];

    // A cascade that froze waiting for its whole redraw lost that Frame's invalidations, so it redraws whole even if
    // what made it stale goes away first (a zoom held for a Frame).
    private readonly bool[] _mustRedraw = new bool[ShadowSettings.MaxCascades];
    private readonly int[] _refreshRow = new int[ShadowSettings.MaxCascades];
    private readonly CellRect[] _pending = new CellRect[ShadowSettings.MaxDrawn * MaxRects];
    private readonly int[] _pendingCount = new int[ShadowSettings.MaxDrawn];
    private readonly CascadeUpdate[] _updates = new CascadeUpdate[ShadowSettings.MaxDrawn];
    private readonly CellRect[] _rects = new CellRect[ShadowSettings.MaxDrawn * (MaxRects + 4)];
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

    // Which layer of the maps holds each cascade, and in Next's place the spare one.
    private readonly int[] _layerOf = [0, 1, 2, 3, 4];

    // The cascade whose next version is being drawn (-1: none), whether its last band draws this Frame, and with the layer
    // it then frees, and which of its rows still wait: [_nextRow, _nextEnd) in absolute cells, _nextRows of them a Frame.
    private int _building = -1;
    private bool _built;
    private int _freed;
    private long _nextRow;
    private long _nextEnd;
    private int _nextRows;

    // Frames since the shared axes last followed the sun, and how many they had held then: how fast the sun turns.
    private int _sinceTurn;
    private int _lastHold = int.MaxValue;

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

    // Which cascade a drawn index is or, for Next, will be.
    public int CascadeOf(int index) => index == Next ? _building : index;

    // The maps' layer an index draws into and, for a cascade, its receivers read.
    public int LayerOf(int index) => _layerOf[index];

    // Whether a cascade's next version is being drawn, a band a Frame.
    public bool Builds(int cascade) => _building == cascade;

    // Whether a cached cascade waits this Frame for its whole redraw, one a Frame, and shows what it last drew.
    public bool Waits(int cascade) => _frozen[cascade];

    // A cached cascade drawn this Frame: whole, or its rects (Rects).
    public CascadeUpdate Update(int cascade) => _updates[cascade];

    // A drawn cached cascade's dirty rects this Frame, inside its box, in absolute cells.
    public ReadOnlySpan<CellRect> Rects(int cascade) => _rects.AsSpan(_updates[cascade].First, _updates[cascade].Count);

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
        _updates.AsSpan().Clear();
        if (_built)
        {
            // The last Frame's receivers read the next version already; the layer it replaced is the spare one now.
            (_layerOf[Next], _built, _building) = (_freed, false, -1);
        }

        // Before a Frame without light leaves: the layers a reset lays out must fit the maps the settings ask for.
        if (settings != _settings || camera.Frame != _frame)
        {
            Array.Clear(_cascades);
            Array.Clear(_mustRedraw);
            _settings = settings;
            _frame = camera.Frame;
            _held = default;
            _awaitingRecord = false;
            _building = -1;
            (_sinceTurn, _lastHold) = (0, int.MaxValue);
            for (var c = 0; c < _layerOf.Length; c++)
            {
                _layerOf[c] = c;
            }

            _layerOf[Next] = settings.Cascades;

            // A cached nearest cascade has the first turn.
            _nextFull = settings.StillNear ? 0 : _nextFull;
        }

        var length = Math.Sqrt(Dot(toLight, toLight));
        if (settings.Cascades == 0 || !(length > 0) || !double.IsFinite(length))
        {
            _building = -1;
            _frozen.AsSpan().Fill(true);
            return;
        }

        // A Frame prepared but never recorded moved the caches' grids without drawing them: draw them again whole.
        if (_awaitingRecord)
        {
            for (var c = settings.FirstCached; c < settings.Cascades; c++)
            {
                _cascades[c].Drawn = false;
            }

            _building = -1;
            _awaitingRecord = false;
        }

        var direction = toLight * (1 / length);
        _sinceTurn++;
        if (Dot(direction, _held) < HoldCos)
        {
            _lastHold = _held == default ? int.MaxValue : _sinceTurn;
            _sinceTurn = 0;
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

        // How many Frames a redraw for a turned sun may take where every cached cascade needs one before the sun asks
        // again; at 1 it is whole.
        var spread = Math.Min(settings.SpreadFrames, _lastHold / Math.Max(cachedCount, 1));
        var (turned, waiting) = (-1, 0);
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
                Place(ref cascade, centre, anchor, texel, (_axisX, _axisY, _axisZ), slack: 0, step);
                _drawn[_drawnCount++] = 0;
                continue;
            }

            // On the axes it was drawn with, which are not the shared ones where it holds longer.
            var slack = Math.Max(Extent(texel, size), LeastSlack);
            var late = cascade.Drawn && Turned(cascade, settings, direction);
            var stale = !cascade.Drawn || _mustRedraw[c] || Left(cascade, centre, anchor, texel, size, step)
                || (late && (spread <= 1 || Dot(direction, cascade.AxisZ) < LagCos));
            if (stale)
            {
                _building = _building == c ? -1 : _building;
                if (fullTaken)
                {
                    _frozen[c] = true;
                    _mustRedraw[c] = true;
                    continue;
                }

                fullTaken = true;
                _mustRedraw[c] = false;
                FrameFullRedraws = 1;
                _nextFull = (c - firstCached + 1) % cachedCount;
                _full[c] = true;
                PlaceCached(ref cascade, centre, anchor, texel, slack, step, direction);
                FullRedraws++;
                continue;
            }

            turned = late && turned < 0 ? c : turned;
            waiting += late ? 1 : 0;
            Scroll(c, centre, step);
        }

        if (_building < 0 && turned >= 0 && !fullTaken)
        {
            // The next cascade in turn that the sun left starts its next version, from its first row.
            var (axial, radius) = SliceSphere(tanX, tanY, ends[turned], ends[turned + 1]);
            var texel = TexelOf(radius, size, settings.ScrollStep);
            PlaceCached(ref _cascades[Next], camera.Origin - (camera.AxisZ * axial) - anchor, anchor, texel, Math.Max(Extent(texel, size), LeastSlack), settings.ScrollStep, direction);
            _building = turned;
            _nextFull = (turned - firstCached + 1) % cachedCount;
            var box = _cascades[Next].Box(size);

            // Its share of the Frames left until the sun asks again, so that a sun that sped up is caught up with inside one
            // hold; but no less than half an even share, which a hold that ran out early would ask for.
            var frames = Math.Max(Math.Min(settings.SpreadFrames, (_lastHold - _sinceTurn) / waiting), Math.Max(2, spread / 2));
            (_nextRow, _nextEnd, _nextRows) = (box.Y0, box.Y1, (size + frames - 1) / frames);
        }
        else if (_building >= 0)
        {
            var (axial, radius) = SliceSphere(tanX, tanY, ends[_building], ends[_building + 1]);
            var centre = camera.Origin - (camera.AxisZ * axial) - anchor;
            if (Left(_cascades[Next], centre, anchor, TexelOf(radius, size, settings.ScrollStep), size, settings.ScrollStep))
            {
                // It starts again on a later Frame, if the sun still asks.
                _building = -1;
                return;
            }

            // Rows the box has left need no drawing; should they come back, they come in as a scroll does.
            Scroll(Next, centre, settings.ScrollStep);
            _nextRow = Math.Max(_nextRow, _cascades[Next].FirstY(size));
        }
    }

    // Whether a cached cascade can't go on scrolling to a centre, whatever the sun does: its texel or its anchor changed,
    // the box jumped by half its side, or its held depth ran out.
    private static bool Left(in ShadowCascade cascade, double3 centre, double3 anchor, double texel, int size, int step)
    {
        var anchored = cascade.Anchor - anchor;
        return cascade.Texel != texel
            || Math.Abs(Dot(anchored, cascade.AxisX)) > AnchorTolerance * texel || Math.Abs(Dot(anchored, cascade.AxisY)) > AnchorTolerance * texel
            || Math.Abs(Dot(anchored, cascade.AxisZ)) > AnchorTolerance * texel
            || Math.Abs(Snap(Dot(centre, cascade.AxisX) / texel, step) - cascade.CellX) >= size / 2
            || Math.Abs(Snap(Dot(centre, cascade.AxisY) / texel, step) - cascade.CellY) >= size / 2
            || Math.Abs(Math.Round(Dot(centre, cascade.AxisZ) / texel) - cascade.CellZ) * texel > cascade.Slack;
    }

    // A cached cascade on the sun's axes, its box at the start of its layer. The shared axes lag the sun by up to 0.05°:
    // one that holds longer takes the sun's own, so its hold runs from where the sun is.
    private void PlaceCached(ref ShadowCascade cascade, double3 centre, double3 anchor, double texel, double slack, int step, double3 direction)
    {
        var axes = _settings.HoldDegrees(texel) > HoldDegrees ? Basis(direction) : (_axisX, _axisY, _axisZ);
        Place(ref cascade, centre, anchor, texel, axes, slack, step);
        cascade.PhaseX = Wrap(-cascade.FirstX(_settings.Size), _settings.Size);
        cascade.PhaseY = Wrap(-cascade.FirstY(_settings.Size), _settings.Size);
    }

    // A cached cascade follows its slice's centre on the axes it was drawn with: the cells that come into the box are
    // dirty, the rest keep their texels.
    private void Scroll(int c, double3 centre, int step)
    {
        ref var cascade = ref _cascades[c];
        var (size, texel) = (_settings.Size, cascade.Texel);
        var (x, y) = (Dot(centre, cascade.AxisX) / texel, Dot(centre, cascade.AxisY) / texel);
        var before = cascade.Box(size);
        (cascade.CellX, cascade.CellY) = (Snap(x, step), Snap(y, step));
        (cascade.ShiftX, cascade.ShiftY) = (x - cascade.CellX, y - cascade.CellY);
        cascade.Centre = cascade.Anchor + (cascade.AxisX * (cascade.CellX * texel)) + (cascade.AxisY * (cascade.CellY * texel)) + (cascade.AxisZ * (cascade.CellZ * texel));
        var after = cascade.Box(size);
        if (after.X0 > before.X0)
        {
            AddDrawn(c, after with { X0 = Math.Max(before.X1, after.X0) });
        }
        else if (after.X0 < before.X0)
        {
            AddDrawn(c, after with { X1 = Math.Min(before.X0, after.X1) });
        }

        if (after.Y0 > before.Y0)
        {
            AddDrawn(c, after with { Y0 = Math.Max(before.Y1, after.Y0) });
        }
        else if (after.Y0 < before.Y0)
        {
            AddDrawn(c, after with { Y1 = Math.Min(before.Y0, after.Y1) });
        }
    }

    // A dirty rect, less the rows of a next version that still wait for their band, which draws them as they then are.
    private void AddDrawn(int cascade, CellRect rect)
    {
        if (cascade != Next)
        {
            AddRect(cascade, rect);
            return;
        }

        AddRect(Next, rect with { Y1 = Math.Min(rect.Y1, _nextRow) });
        AddRect(Next, rect with { Y0 = Math.Max(rect.Y0, _nextEnd) });
    }

    // What casts changed inside a sphere, in the camera frame's axes from its origin: every cached cascade it reaches
    // redraws its cells this Frame. A cascade drawn whole this Frame needs nothing; one frozen this Frame (or every one,
    // on a Frame with no light) redraws whole when its turn comes.
    [HotPath]
    public void Invalidate(double3 centre, double radius)
    {
        for (var c = _settings.FirstCached; c < _settings.Cascades; c++)
        {
            Invalidate(c, centre, radius);
        }

        if (_building >= 0)
        {
            Invalidate(Next, centre, radius);
        }
    }

    private void Invalidate(int c, double3 centre, double radius)
    {
        ref readonly var cascade = ref _cascades[c];
        if (_full[c] || !cascade.Drawn)
        {
            return;
        }

        var p = centre - cascade.Anchor;
        var texel = cascade.Texel;
        var z = Dot(p, cascade.AxisZ) - (cascade.CellZ * texel);
        var extent = cascade.Extent(_settings.Size);
        if (z + radius < -extent - cascade.Slack || z - radius > extent + Toward)
        {
            return;
        }

        var x = Dot(p, cascade.AxisX);
        var y = -Dot(p, cascade.AxisY);
        var rect = new CellRect(
            (long)Math.Floor((x - radius) / texel), (long)Math.Floor((y - radius) / texel), (long)Math.Floor((x + radius) / texel) + 1, (long)Math.Floor((y + radius) / texel) + 1);
        var inside = rect.Intersect(cascade.Box(_settings.Size));
        if (inside.IsEmpty)
        {
            return;
        }

        // A frozen cascade draws nothing this Frame, so what changed under it waits for a whole redraw.
        if (_frozen[c])
        {
            _mustRedraw[c] = true;
        }
        else
        {
            AddDrawn(c, inside);
        }
    }

    // Completes the Frame: the rolling refresh's band for one cached cascade, each cascade's rects clipped to its box,
    // and the cascades to draw. RecordShadows then calls Recorded.
    [HotPath]
    public void Finish()
    {
        var cascades = _settings.Cascades;
        var size = _settings.Size;
        var firstCached = _settings.FirstCached;
        if (cascades > firstCached && _building < 0)
        {
            // One cached cascade a Frame takes its band, in turn, so each comes round every RefreshFrames of its Frames. None
            // while a next version draws: the sun's step redraws every one of them anyway.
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

        // Not beside a whole redraw, which another cascade can still ask for (its held depth ran out).
        if (_building >= 0 && FrameFullRedraws == 0)
        {
            var box = _cascades[Next].Box(size);
            AddRect(Next, box with { Y0 = Math.Max(box.Y0, _nextRow), Y1 = Math.Min(box.Y1, _nextRow + _nextRows) });
            _nextRow += _nextRows;
            if (_nextRow >= Math.Min(_nextEnd, box.Y1))
            {
                // Its last band draws this Frame, before any receiver reads: the cascade is its next version from here on,
                // and the layer that held it, which draws no more, is the spare one from the next Frame.
                _built = true;
                _cascades[_building] = _cascades[Next];
                (_freed, _layerOf[_building]) = (_layerOf[_building], _layerOf[Next]);
            }
        }

        var first = 0;
        for (var i = firstCached; i <= cascades; i++)
        {
            var c = i < cascades ? i : Next;
            if (c == Next ? _building < 0 : _built && c == _building)
            {
                continue;
            }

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

        // Left set by a Frame never recorded until a Prepare that draws sees it.
        if (_drawnCount > firstCached)
        {
            _awaitingRecord = true;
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

        _building = -1;
    }

    // Whether a sphere, in the camera frame's axes from its origin, casts into what a drawn cached cascade redraws this
    // Frame: inside its depth, and over its box when it redraws whole or one of its rects otherwise.
    [HotPath]
    public bool Touches(int cascade, double3 centre, double radius)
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

        foreach (var rect in Rects(cascade))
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

    // The nearest whole number of steps, in texels.
    private static long Snap(double cells, int step) => (long)Math.Round(cells / step) * step;

    private static double Extent(double texel, int size) => texel * size * 0.5;

    // Whether the sun, in direction, has left the axes a cached cascade was drawn with: the shared axes stepped, or,
    // where its texel asks for a longer hold, the sun turned past that.
    private bool Turned(in ShadowCascade cascade, in ShadowSettings settings, double3 direction)
    {
        var hold = settings.HoldDegrees(cascade.Texel);
        return hold > HoldDegrees ? Dot(direction, cascade.AxisZ) < Math.Cos(hold * Math.PI / 180) : cascade.Basis != _basis;
    }

    private void Place(ref ShadowCascade cascade, double3 centre, double3 anchor, double texel, in (double3 X, double3 Y, double3 Z) axes, double slack, int step)
    {
        cascade.Drawn = true;
        var (x, y) = (Dot(centre, axes.X) / texel, Dot(centre, axes.Y) / texel);
        (cascade.CellX, cascade.CellY) = (Snap(x, step), Snap(y, step));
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
    private void AddRect(int cascade, CellRect rect)
    {
        if (rect.IsEmpty)
        {
            return;
        }

        var rects = _pending.AsSpan(cascade * MaxRects, MaxRects);
        ref var count = ref _pendingCount[cascade];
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
                Cached(c) ? new float4(cascade.OffsetX(settings.Size), cascade.OffsetY(settings.Size), 0, _layerOf[c]) : new float4(0, 0, 1, _layerOf[c]),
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
// layer wraps; 0 for any other), 1 where its casters sway in the wind, 0 where they keep the rest pose, and its layer; then the part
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
