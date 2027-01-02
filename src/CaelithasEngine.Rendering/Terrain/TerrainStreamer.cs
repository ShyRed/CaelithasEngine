using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Terrain;

// Where integrated Surface Chunks go: the Tile Pool's upload path on the GPU, a recording fake in tests.
internal interface ITileUploads
{
    // Copies a Surface Chunk's points, normals and classes for upload into a Tile Pool slot. The chunk is reused once this
    // returns. classes: the terrain's numbers for the chunk's (TerrainClasses.Numbers). drawn: the Frame each slot was last
    // drawn in; frame: this one.
    void Write(int slot, SurfaceChunk chunk, ReadOnlySpan<byte> classes, ReadOnlySpan<long> drawn, long frame);
}

// One Node to draw: its selection, its Tile Pool slot, the sphere the GPU culls its ground by, and
// which of its two surfaces are in view: a drowned Node's ground is hidden, a dry Node has no liquid.
internal readonly record struct TerrainNode(SelectedNode Selection, int Slot, NodeBounds Bounds, bool Ground = true, bool Liquid = false)
{
    public NodeId Node => Selection.Node;

    // Whether its slot also holds how it was before the step its terrain goes through (TerrainInstance.ChangeTo). It is drawn
    // so until all Nodes in use do, and then on its way from there (TerrainStreamer.ToCome).
    public bool IsStep { get; init; }

    // The Node it morphs into, its parent: its slot, or none for a root and, below a root whose build failed, for its children. HasDepths: whether that slot
    // holds its liquid's depths too. IsStep: whether it holds the ground before a step that changes this Node.
    public CoarserTile? Coarser { get; init; }

    // Whether a pipeline with HasStep must draw it.
    public bool NeedsStep => IsStep || Coarser is { IsStep: true } || Selection.MixedEdges != NodeEdges.None || Selection.MixedCorners != NodeCorners.None;

    // Another number whenever the ground in its slot changed in place by enough for a shadow, so its cached shadow is drawn again (TerrainDraw's keys).
    public int Changes { get; init; }

    // Whether it did in this Frame of a fade.
    public bool Moved { get; init; }

    // By how many metres its ground stands out over itself where only every second row and column of it is drawn, as shadows are cast (TerrainDraw.CasterStep).
    public float StandsOut { get; init; }

    // What covers most of it (NodeClasses).
    public ulong Classes { get; init; }

    // Whether one may see into its liquid in this View (ClearWaterRules): it is near enough. HasBed: and somewhere shallow enough for its bed, which is drawn for that.
    public bool SeesInto { get; init; }

    public bool HasBed { get; init; }
}

// Classes: what covers most of it (NodeClasses), as a Node far off is drawn by its parent's points.
internal readonly record struct CoarserTile(int Slot, bool HasDepths, bool IsStep, ulong Classes);

// A resident Node's liquid: what it is, null for a dry Node, and its level; whether it covers all the Node's ground;
// whether so few triangles draw it that no pixel shows (TerrainDraw.DrownedStep); the sphere it is culled by; and how high
// it reaches at most, and how far its flat triangles may sink under that, in metres; and whether any is left once the
// step its Node was built for has ended. Shallowest: how deep it is at least over any of the Node's samples, in metres, below 0 where one is dry, at any time of a step; Sight: how
// deep one sees into its kind (ClearWaterRules.SightDepth).
internal readonly record struct SlotLiquid(LiquidKind? Kind, double Level, bool Drowned, bool Coarse, NodeBounds Bounds, double Highest, double Sag, bool WetAfter = true, double Shallowest = 0, double Sight = 0);

// Streams one terrain Surface's Chunks into the Tile Pool by screen-space error, on the owner (main) thread
// (docs/design/terrain-streaming.md).
// Each Frame: BeginFrame, Select once per View, EndFrame. Selection runs with this streamer as its gate: a Node that error
// would split splits only if it is in view and its four children are resident; otherwise the missing children are
// requested and the Node is drawn whole. New requests wait for the end of each View's selection, which asks for the best
// of them first, in view before out of view and nearer before farther, into the room the in-flight cap leaves. So every drawn Node is resident, the drawn set is balanced with the selector's
// edge flags, and a Node merging back is still resident: it was touched every Frame its children were drawn. EndFrame
// cancels requests no View wanted, then integrates at most MaxIntegrations Surface Chunks into free slots or, once the
// pool is full, evicts by priority: among the Nodes no View touched this Frame or held, the one whose screen-space
// error is lowest in every View, then the least recently used. A Node goes only after its children: each drawn one morphs into
// its parent's tile, so that is always there. A Node selected but culled, or held back out of view,
// is held one Frame more, so turning round does not thrash. The six roots are never evicted, and a selected Node's
// ancestors are touched by the selection that split them.
internal sealed class TerrainStreamer : IDetailGate, ISurfaceChunkSink, IDisposable
{
    private const int NoSlot = -1;

    // How many of its radii from the view a Node out of view may still split. A Node splits only beside its neighbours, so
    // their parents must split first, whose centres lie up to 1.12 of their radii from its own: with a margin of m radii at
    // one level the next coarser needs 1.12 + m / 2, which only holds for every level from 2.24 on, and a little more as
    // Nodes aren't squares. With less, the ground under the eye stayed at levels 5 to 16 in some directions; more costs slots
    // on rough ground (docs/design/terrain-streaming.md, "Out of view").
    private const double NearRadii = 2.5;

    // Added to the priority of a Node out of view, so every one in view within its level's reach is asked for first.
    private const double OutOfView = 2;

    // New requests one Frame collects at most; beyond, a better one replaces the worst.
    private const int Candidates = 256;

    // The budget scaling: above the high share of the Tile Pool in use, coarsen by Coarsen a Frame; below the low share,
    // refine back by Refine a Frame. The scale multiplies the pixel error and divides the reach's floor, down to
    // LeastMinReach, below which balancing stops refining short of the camera. Each step past that sheds one level from
    // the deepest selection goes; MaxScale allows enough steps to shed every level under the Scatter's. The band is
    // wide enough that one step does not cross it: each step drops a few levels' rings, under a tenth of the Nodes.
    private const double HighShare = 0.9;
    private const double LowShare = 0.6;
    private const double Coarsen = 1.1;
    private const double Refine = 1 / 1.05;
    private const double MaxScale = 8;
    private const double LeastMinReach = 0.85;

    // After so many Frames with the pool well used, what didn't fit before is forgotten: another view is there.
    private const int Forgets = 120;

    // Added to the priority of a Node built again for a step, so all that is missing is asked for first.
    private const double Again = 4;

    // How far a Node's ground moves in a step before its cached shadow is drawn again, in metres: less than what hides a
    // texel's error in the nearest cascade, some 0.15 m where that one is cached too (ShadowSettings.StillNear).
    private const double ShadowMove = 0.1;

    // The shader reads the weight in as many parts (TerrainDraw.Share), and all else goes by the same rounded one, so that the
    // eye, the bounds and the drawn ground agree.
    private const double WeightParts = 65_535;

    // The most of a fade one Frame takes, in seconds.
    private const double LongestStride = 0.1;

    // What is drawn, and what Nodes are selected by: the same but while a step fades, when the first is between two grounds and
    // the second the one before it, whose spheres the selector mixes with those of the one after.
    private ISurface _surface;
    private ISurface _judged;
    private readonly TerrainOptions _options;
    private readonly ITileUploads _uploads;
    private readonly DetailSelector _selector;
    private readonly SurfaceChunkScheduler _scheduler;
    private double _ground;
    private double _opaque;
    private readonly int _contactLevel;

    private readonly Dictionary<NodeId, int> _resident;
    private readonly NodeId[] _slotNode;
    private readonly ulong[] _slotClasses;
    private readonly TerrainClasses _classes;
    private readonly long[] _slotUsed;
    private readonly long[] _slotHeld;
    private readonly NodeBounds[] _slotBounds;

    // The boxes of each Node's quarters (NodeBox), and after the step for those that hold it; how many of its children are resident; and,
    // for liquid, whether the slot holds its depths and the boxes of what can show of it, a quarter each too.
    private readonly NodeBox[] _slotQuarters;
    private readonly NodeBox[] _slotQuartersAfter;
    private readonly byte[] _slotChildren;

    // The grid each Node was built for (SurfaceChunk.GridStep).
    private readonly byte[] _slotGridStep;
    private readonly bool[] _slotHasDepths;
    private readonly NodeBox[] _slotLiquidQuarters;
    private readonly SlotLiquid[] _slotLiquid;
    private readonly int[] _free;
    private int _freeCount;

    // The step the terrain goes through, and what each slot holds of it. A Node built again takes a new slot, as this
    // Frame's draws still read the old one, which is free from the next Frame on (_leaving).
    private IGroundStep? _step;
    private readonly SlotStep[] _slotStep;
    private readonly NodeBounds[] _slotAfter;
    private readonly float[] _slotMoves;
    private readonly float[] _slotStandsOut;
    private readonly int[] _slotMoved;
    private readonly int[] _slotChanges;
    private readonly int[] _leaving;
    private int _leavingCount;
    private int _oldInUse;
    private bool _hasSelected;
    private bool _isUnseen;

    // The fade once every Node in use holds both grounds: how far it is, 0 to 1, and the clock's last reading.
    private FadingGround? _fading;
    private double _faded;
    private int _rested;
    private double _lastClock;
    private int _again;

    private readonly NodeId[] _pending;
    private readonly long[] _pendingWanted;
    private readonly double[] _pendingPriority;
    private readonly bool[] _pendingAgain;
    private int _pendingCount;

    private readonly Candidate[] _candidates = new Candidate[Candidates];
    private int _candidateCount;

    private TerrainNode[] _drawn = new TerrainNode[256];
    private TerrainNode[] _casters = new TerrainNode[256];
    private int _casterCount;
    private TerrainEye[] _eyes = new TerrainEye[4];

    // Each eye's floor of the reach, in Node sides (MinReach).
    private double[] _eyeReach = new double[4];
    private int _eyeCount;
    private TerrainEye _eye;
    private DetailView _detail;
    private long _frame;
    private int _touched;
    private int _touchedBefore;
    private int _selected;
    private int _drawnTotal;
    private int _integrated;
    private long _evicted;
    private long _dropped;
    private int _occluded;
    private double _scale = 1;

    // What the budget remembers of a finer error that didn't fit, so that it isn't tried again and again: the scale at which the pool ran short, how many
    // slots that took and how many a step or two coarser do, 0 before that is known; whether it was tried twice, with refining in between; and for how many
    // Frames the pool has been well used since.
    private double _shortAt;
    private int _shortUsed;
    private int _restUsed;
    private bool _hasRefined;
    private bool _isKnownShort;
    private int _wellUsed;
    private bool _disposed;

    public TerrainStreamer(ISurface surface, TerrainOptions options, ITileUploads uploads, GenerationPool pool, TimeProvider? time = null, ILogger? logger = null)
    {
        _surface = surface;
        _judged = surface;
        _options = options;
        _uploads = uploads;
        var slots = options.PoolSlots;
        _resident = new Dictionary<NodeId, int>(slots);
        _slotNode = new NodeId[slots];
        _slotClasses = new ulong[slots];
        _classes = new TerrainClasses(surface.Classes);
        _slotUsed = new long[slots];
        _slotHeld = new long[slots];
        _slotBounds = new NodeBounds[slots];
        _slotQuarters = new NodeBox[slots * NodeBox.Quarters];
        _slotQuartersAfter = new NodeBox[options.CanChange ? slots * NodeBox.Quarters : 0];
        _slotChildren = new byte[slots];
        _slotGridStep = new byte[slots];
        _slotLiquid = new SlotLiquid[MayBeWet(surface, options.CanChange) ? slots : 0];
        _slotHasDepths = new bool[_slotLiquid.Length];
        _slotLiquidQuarters = new NodeBox[_slotLiquid.Length * NodeBox.Quarters];
        _slotStep = new SlotStep[slots];
        _slotAfter = new NodeBounds[options.CanChange ? slots : 0];
        _slotMoves = new float[options.CanChange ? slots : 0];
        _slotStandsOut = new float[slots];
        _slotChanges = new int[slots];
        _slotMoved = new int[slots];
        _leaving = new int[options.MaxIntegrations];
        _free = new int[slots];
        for (var i = slots - 1; i >= 0; i--)
        {
            _free[_freeCount++] = i;
        }

        _contactLevel = options.ContactLevel ?? SurfaceScatter.LevelFor(surface.Radius);
        _pending = new NodeId[options.Chunks];
        _pendingWanted = new long[options.Chunks];
        _pendingPriority = new double[options.Chunks];
        _pendingAgain = new bool[options.Chunks];

        // Room for a whole-sphere selection at the finest error: four times the pool, as the selector's bounds cache keeps
        // four times its capacity.
        _selector = new DetailSelector(Math.Max(4096, slots * 4));

        // The horizon is that of the lowest ground any root admits: conservative wherever the ground is higher.
        // Liquid is opaque from above too, so where it has a lowest level, nothing shows through under that.
        (_ground, _opaque) = LowestOf(surface);
        MayBeRough = DetailView.IsRoughAnywhere(surface);
        MayGainLight = TerrainLight.MayGain(surface);

        _scheduler = new SurfaceChunkScheduler(
            surface,
            new SurfaceChunkOptions
            {
                Chunks = options.Chunks,
                MaxIntegrations = options.MaxIntegrations,
                IntegrationBudget = TimeSpan.FromMilliseconds(1),
            },
            time,
            logger,
            pool);
    }

    public ISurface Surface => _surface;

    // The classes of its Nodes by its own numbers; null where they have none.
    public SurfaceClass?[]? Classes => _classes.IsShown(hasBoth: _step is not null && _fading is null) ? _classes.Rows : null;

    // Points of a Node closer together than this, in pixels, are close enough whatever the level's error: triangles of a pixel
    // show no more, and an AMD integrated GPU at Low took 33 ms from orbit over a small rugged moon, and 25 with this. Under the half
    // grid, which draws every second point, the triangles are twice as large.
    private const double LeastSpacing = 2;

    // How far above a level the eye must be, in metres, before the ground under it is left out.
    private const double ClearOfLevel = 1;

    // Whether liquid is drawn (TerrainInstance.LiquidVisible): then the ground wholly under it is not.
    public bool LiquidVisible { get; set; } = true;

    // Goes over to a Surface that differs in some Nodes. Until every Node in use that differs has been built again, all are
    // drawn as they were; then all go to how they are together, over TerrainOptions.ChangeSeconds
    // (docs/design/terrain-change.md). Nodes asked for meanwhile are built for both, so the Nodes in
    // the way only become fewer and the step always ends.
    public void ChangeTo(IGroundStep step)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _step = step;
        (ToCome, ToComeBefore) = (1, 1);
        BuiltAgain = 0;
        _hasSelected = false;
        _isUnseen = _resident.Count == 0;
        for (var i = _pendingCount - 1; i >= 0; i--)
        {
            if (step.Differs(_pending[i]))
            {
                _scheduler.Cancel(_pending[i]);
                RemovePending(i);
            }
        }

        _scheduler.Follow(step.After, step);
        _classes.Follow(step.After.Classes);
        _selector.Expect(step);
        foreach (var (node, slot) in _resident)
        {
            _slotStep[slot] = step.Differs(node) ? SlotStep.Old : SlotStep.Same;
        }

        MayBeRough |= DetailView.IsRoughAnywhere(step.After, step.Before);
        MayGainLight |= TerrainLight.MayGain(step.After);
        var (ground, opaque) = LowestOf(step.After);
        (_ground, _opaque) = (Math.Min(_ground, ground), Math.Min(_opaque, opaque));
    }

    // The step's end: what was built again is drawn as it is now, and what wasn't goes: its parent is drawn. A root whose
    // build failed has none, so it stays as it was.
    public void EndStep()
    {
        if (_step is not { } step)
        {
            return;
        }

        LetGoOfOld();
        _step = null;
        _fading = null;
        var isDrawn = ToCome == 0;
        (_faded, _rested, ToCome, ToComeBefore) = (0, 0, 0, 0);
        _surface = _judged = step.After;
        _selector.Weight = 0;
        _scheduler.Follow(_surface);
        (_ground, _opaque) = LowestOf(_surface);
        MayBeRough = DetailView.IsRoughAnywhere(_surface);
        MayGainLight = TerrainLight.MayGain(_surface);
        for (var slot = 0; slot < _slotStep.Length; slot++)
        {
            var was = _slotStep[slot];
            _slotStep[slot] = SlotStep.Same;
            if (was == SlotStep.New)
            {
                _slotQuartersAfter.AsSpan(slot * NodeBox.Quarters, NodeBox.Quarters).CopyTo(_slotQuarters.AsSpan(slot * NodeBox.Quarters));
                if (isDrawn)
                {
                    // Its shadows are there already.
                    _slotMoved[slot] = Moves(slot, 1);
                }
                else
                {
                    _slotChanges[slot]++;
                }

                if (_slotLiquid.Length > 0 && !_slotLiquid[slot].WetAfter)
                {
                    _slotLiquid[slot] = default;
                }
            }
        }

        foreach (var (node, slot) in _resident)
        {
            Bound(node, slot);
        }
    }

    // The Nodes nobody uses that hold the ground before the step alone: beside ground on its way they would stand out. A root
    // whose build failed has no parent to be drawn instead, so it stays. What is left below the others goes with them.
    private void LetGoOfOld()
    {
        for (var slot = 0; slot < _slotStep.Length; slot++)
        {
            if (_slotStep[slot] == SlotStep.Old && !(_slotNode[slot].Level == 0 && _scheduler.HasFailed(_slotNode[slot])))
            {
                LetGo(slot);
            }
        }

        for (var isAny = true; isAny;)
        {
            isAny = false;
            for (var slot = 0; slot < _slotStep.Length; slot++)
            {
                var node = _slotNode[slot];
                if (node.Level > 0 && _resident.TryGetValue(node, out var held) && held == slot && !_resident.ContainsKey(node.Parent) && !_scheduler.HasFailed(node.Parent))
                {
                    LetGo(slot);
                    isAny = true;
                }
            }
        }

        void LetGo(int slot)
        {
            _slotStep[slot] = SlotStep.Same;
            Remove(_slotNode[slot]);
            _free[_freeCount++] = slot;
        }
    }

    // Out of the Tile Pool, and off its parent's count.
    private bool Remove(NodeId node, out int slot)
    {
        if (!_resident.Remove(node, out slot))
        {
            return false;
        }

        if (node.Level > 0 && _resident.TryGetValue(node.Parent, out var parent))
        {
            _slotChildren[parent]--;
        }

        return true;
    }

    private void Remove(NodeId node) => Remove(node, out _);

    // Once a Frame in a step: begins the fade when no Node in use is still only as it was, takes it further, and ends the step.
    // At the Frame's end, so that whatever stands on the ground finds it where the next Frame draws it.
    private void AdvanceStep()
    {
        if (_step is not { } step || !_hasSelected)
        {
            return;
        }

        if (_fading is null)
        {
            if (_oldInUse > 0)
            {
                return;
            }

            // Nothing of the ground before was ever drawn, or nothing moves.
            if (_options.ChangeSeconds <= 0 || step.Largest == 0 || _isUnseen)
            {
                EndStep();
                return;
            }

            LetGoOfOld();
            _surface = _fading = new FadingGround(step);
        }

        if (ToCome == 0)
        {
            // The ground is as it is after the step, but its last move's motion has only just been drawn, and the cascades,
            // redrawn one a Frame, still hold it a little back: only Nodes with both grounds can be looked up there.
            ToComeBefore = 0;
            if (++_rested >= ShadowSettings.MaxCascades)
            {
                EndStep();
            }

            return;
        }

        ToComeBefore = ToCome;
        // A long Frame, or a terrain hidden for a while, must not swallow the fade.
        _faded = Math.Min(_faded + (Math.Clamp(Clock - _lastClock, 0, LongestStride) / _options.ChangeSeconds), 1);
        ToCome = Math.Round((1 - (_faded * _faded * (3 - (2 * _faded)))) * WeightParts) / WeightParts;
        _fading.Weight = _selector.Weight = 1 - ToCome;
    }

    // Seconds by the clock the renderer's own motion runs by: set before BeginFrame.
    public double Clock { get; set; }

    // How much of the step is still to come for the Nodes that hold both grounds, 1 to 0: in this Frame, and in the last.
    public double ToCome { get; private set; }

    public double ToComeBefore { get; private set; }

    // The sphere around a Node's own points and those of its parent it morphs into, before the step ahead and after it. Every vertex
    // terrain.slang draws lies inside: a morphed vertex lies between one of its own points and the midpoint of two of its parent's, inside
    // their box, and a skirt vertex hangs its spacing below. Its liquid's in the same way: where one of the two shows some and the other
    // doesn't, the other's lies at the same places, off by no more than the parent level's error.
    private void Bound(NodeId node, int slot)
    {
        var spacing = DetailView.Spacing(_surface.Radius, node.Level);
        var parent = NoSlot;
        var hasParent = node.Level > 0 && _resident.TryGetValue(node.Parent, out parent);
        var quarter = (node.X & 1) | ((node.Y & 1) << 1);
        _slotBounds[slot] = Around(_slotQuarters, _slotQuarters).Sphere(spacing);
        if (_slotStep[slot] == SlotStep.New)
        {
            _slotAfter[slot] = Around(_slotQuartersAfter, hasParent && _slotStep[parent] == SlotStep.New ? _slotQuartersAfter : _slotQuarters).Sphere(spacing);
        }

        if (_slotLiquid.Length > 0 && _slotLiquid[slot].Kind is not null)
        {
            var off = hasParent ? _surface.LevelError(node.Level - 1) : 0;

            // The parent's may stand higher over the same ground, as a river's level goes with its banks, and those with the level.
            var highest = _surface.LiquidBounds(node).Max;
            _slotLiquid[slot] = _slotLiquid[slot] with
            {
                Bounds = Around(_slotLiquidQuarters, _slotLiquidQuarters).Sphere(spacing + off),
                Highest = hasParent ? Math.Max(highest, _surface.LiquidBounds(node.Parent).Max) : highest,
            };
        }

        NodeBox Around(NodeBox[] own, NodeBox[] above)
        {
            var box = NodeBox.Of(own.AsSpan(slot * NodeBox.Quarters, NodeBox.Quarters));
            return hasParent ? box.With(above[(parent * NodeBox.Quarters) + quarter]) : box;
        }
    }

    // Where a slot's ground is drawn now.
    private NodeBounds BoundsOf(int slot)
    {
        ref readonly var before = ref _slotBounds[slot];
        if (_fading is not { } fading || _slotStep[slot] != SlotStep.New)
        {
            return before;
        }

        // Every point is between its two places by the same share, and so is a sphere around it.
        ref readonly var after = ref _slotAfter[slot];
        return new NodeBounds(before.Centre + ((after.Centre - before.Centre) * fading.Weight), double.Lerp(before.Radius, after.Radius, fading.Weight));
    }

    private int ChangesOf(int slot) =>
        (_slotChanges[slot] << 16) ^ (_fading is { } fading && _slotStep[slot] == SlotStep.New ? Moves(slot, fading.Weight) : _slotMoved[slot]);

    private bool HasMoved(int slot) =>
        _fading is not null && _slotStep[slot] == SlotStep.New && Moves(slot, 1 - ToCome) != Moves(slot, 1 - ToComeBefore);

    // How often a slot's cached shadow was drawn again on its way so far.
    private int Moves(int slot, double weight) => (int)(_slotMoves[slot] * weight / ShadowMove);

    public bool IsChanging => _step is not null;

    // The step it goes through; null for none.
    public IGroundStep? Changing => _step;

    // Whether any Node may split for ground rougher than its level's, so that edges may be mixed (SelectedNode.MixedEdges).
    public bool MayBeRough { get; private set; }

    // Whether any may be lit better by a Light Tile (TerrainLight).
    public bool MayGainLight { get; private set; }

    // Whether the step's ground is on its way, or just there with its shadows still following.
    public bool IsFading => _fading is not null;

    // Nodes built again since the step began, for tests.
    public int BuiltAgain { get; private set; }

    private static (double Ground, double Opaque) LowestOf(ISurface surface)
    {
        var (ground, opaque) = (double.PositiveInfinity, double.PositiveInfinity);
        for (var face = 0; face < 6; face++)
        {
            var root = new NodeId(face, 0, 0, 0);
            var lowest = surface.Bounds(root).Min;
            ground = Math.Min(ground, surface.Radius + lowest);
            opaque = Math.Min(opaque, surface.Radius + Math.Max(lowest, surface.LiquidBounds(root).Min));
        }

        return (ground, opaque);
    }

    // Whether any root's bounds let liquid stand above its ground: a terrain where none does pays nothing for liquid. Ground
    // that can change may sink under a liquid that is lower everywhere now.
    public static bool MayBeWet(ISurface surface, bool canChange = false)
    {
        for (var face = 0; face < 6; face++)
        {
            var root = new NodeId(face, 0, 0, 0);
            var liquid = surface.LiquidBounds(root).Max;
            if (liquid > surface.Bounds(root).Min || (canChange && double.IsFinite(liquid)))
            {
                return true;
            }
        }

        return false;
    }

    // The liquid of the Node in a slot.
    public ref readonly SlotLiquid LiquidOf(int slot) => ref _slotLiquid[slot];

    public TerrainStats Stats => new(_selected, _drawnTotal, _resident.Count, _scheduler.Requested, _integrated, _evicted, _dropped, PixelError, _occluded);

    // The pixel error the ground is held to: the options' unless the Tile Pool ran short, coarser then until it fits.
    public double PixelError => _options.PixelError * _scale;

    // The step between the rows and columns drawn of each Node (TerrainGrid): 1 or 2. Set before BeginFrame.
    // Ground that fits its grid is built again for another one, best first and in place, as a step's is; meanwhile both kinds meet as well as
    // they can.
    public int Step
    {
        get => _scheduler.GridStep;
        set => _scheduler.GridStep = value;
    }

    // How much farther levels reach for an eye in space (RenderingSettings.OrbitReach). Set before BeginFrame.
    public double OrbitReach { get; set; } = 1;

    // The pixel error selection and eviction weigh a level's own error by. A Node drawn at every second row and column
    // lies four times as far from the ground as its level says, so its level must show a quarter of the error.
    private double LevelPixelError => PixelError / (Step * Step);

    // What selection sees of a View this Frame, and so what the morph ranges it gives come from. A short pool
    // coarsens the error, the reach's floor down to LeastMinReach, then the deepest level, one Sample more.
    public DetailView Detail(in TerrainEye eye)
    {
        var high = HighReach(eye);
        // At half the points a level draws the triangles of the one above it, so the contact level's own take one level more.
        var deeper = Step - 1;
        var contact = _contactLevel == 0 ? 0 : _contactLevel + deeper;
        var view = eye.Detail(LevelPixelError, Math.Min(_options.MaxLevel + deeper, NodeId.MaxLevel), contact, MinReach(high)) with { IgnoresLiquid = !LiquidVisible, LeastSpacing = LeastSpacing };
        // Levels shed: the Coarsen steps past the floor's least, rounded down; a small margin keeps 1.1 to the n at n.
        var shed = Math.Max((int)((Math.Log(_scale * LeastMinReach / high) / Math.Log(Coarsen)) + 1e-9), 0);
        return shed == 0 ? view : view with { MaxLevel = Math.Max(view.FinestLevel(_surface) - shed, 0) };
    }

    private double MinReach(double high) => Math.Max(high * DetailView.DefaultMinReach / _scale, LeastMinReach);

    // How much farther a level reaches for an eye this high over the ground (TerrainOptions.HighReach, OrbitReach). Each in proportion to
    // the height until it is full: a floor that fell faster than the height would coarsen the ground on the way down.
    private double HighReach(in TerrainEye eye)
    {
        if (_options.HighReach <= 1 && OrbitReach <= 1)
        {
            return 1;
        }

        var distance = Math.Sqrt(double3.Dot(eye.Position, eye.Position));
        var height = distance > 0 ? distance - _surface.Radius - _surface.Sample(eye.Position * (1 / distance)).Height : 0;
        return Math.Max(Math.Clamp(height / TerrainOptions.HighReachFrom, 1, _options.HighReach), OrbitReach * Math.Min(1, height / TerrainOptions.OrbitReachFrom));
    }

    // What the GPU cull's pyramids hid of the Nodes in view, read back by TerrainDraw two Frames late.
    public void ClearOccluded() => _occluded = 0;

    public void AddOccluded(int nodes) => _occluded += nodes;

    // Whether a resident Node is safe from eviction this Frame: a View touched it, or holds it from the Frame before.
    public bool InUse(NodeId node) => _resident.TryGetValue(node, out var slot) && (_slotUsed[slot] >= _frame || _slotHeld[slot] >= _frame);

    // Whether a Node is in the Tile Pool, and in which slot.
    public bool IsResident(NodeId node, out int slot) => _resident.TryGetValue(node, out slot);

    [HotPath]
    public void BeginFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _frame++;
        while (_leavingCount > 0)
        {
            _free[_freeCount++] = _leaving[--_leavingCount];
        }

        _hasSelected = false;
        _oldInUse = 0;
        _touchedBefore = _touched;
        _touched = 0;
        _selected = 0;
        _drawnTotal = 0;
        _integrated = 0;
        _eyeCount = 0;
    }

    // Every resident Node of the last Select's selection, in view or not: what casts the sun's shadows into it
    // (TerrainDraw.PrepareShadows). Valid until the next Select.
    public ReadOnlySpan<TerrainNode> Selected => _casters.AsSpan(0, _casterCount);

    // Whether the last Select's View sees into its liquid, and has some in the picture.
    public bool SeesIntoAny { get; private set; }

    // Selects one View's Nodes and returns those to draw: resident and in view. clear: how one sees into liquid there, default for not at all. Valid until the next call.
    [HotPath]
    public ReadOnlySpan<TerrainNode> Select(in TerrainEye eye, in ClearWaterRules clear = default)
    {
        SeesIntoAny = false;
        _eye = eye;
        _hasSelected = true;
        if (_eyeCount == _eyes.Length)
        {
            GrowEyes();
        }

        _eyes[_eyeCount++] = eye;
        _detail = Detail(eye);
        _eyeReach[_eyeCount - 1] = _detail.MinReach;
        var selected = _selector.Select(_judged, _detail, this);
        if (_drawn.Length < selected.Length)
        {
            Grow(selected.Length);
        }

        var count = 0;
        var altitude = Math.Sqrt(double3.Dot(eye.Position, eye.Position)) - _surface.Radius;
        // From under the liquid there, as the selector judges it. A Node's own level may stand above the eye, up a river.
        var level = LiquidVisible && _slotLiquid.Length > 0 && altitude > -_surface.Radius
            ? _surface.SampleLiquid(eye.Position * (1 / (altitude + _surface.Radius))).Level
            : double.NegativeInfinity;
        _casterCount = 0;
        // By what is near, whichever way the eye looks: turning changes nothing of how the liquid is drawn.
        var isClear = false;
        if (clear.IsOn && altitude >= level)
        {
            foreach (var node in selected)
            {
                if (_resident.TryGetValue(node.Node, out var slot) && LetsSeeInto(slot, eye, clear))
                {
                    isClear = true;
                    break;
                }
            }
        }

        foreach (var node in selected)
        {
            if (!_resident.TryGetValue(node.Node, out var slot))
            {
                // A root not yet loaded, or a Node evicted under a full pool: drawn once it arrives.
                Want(node.Node, 0);
                continue;
            }

            Touch(slot);
            var bounds = BoundsOf(slot);
            var (ground, liquid, casts, seesInto, hasBed) = (true, false, true, false, false);
            if (LiquidVisible && _slotLiquid.Length > 0 && _slotLiquid[slot].Kind is not null)
            {
                // Liquid is opaque from above, so the ground wholly under it neither shows nor casts, once the eye is clear of
                // the near plane's cut through the level. From below, only the ground shows: the level faces away, and its
                // Skirts would hang there as walls.
                ref readonly var water = ref _slotLiquid[slot];
                ground = !(water.Drowned && altitude > level + ClearOfLevel);
                liquid = altitude >= level && Shows(water, eye);
                if (isClear)
                {
                    // Nothing hides the floor then, so it is left out wherever it can't be seen. What is drawn of it for that alone casts no shadow.
                    ground = !(water.Drowned && altitude > level + clear.Cut);
                    casts = ground;
                    seesInto = liquid && water.Bounds.DistanceTo(eye.Position) < clear.Reach;
                    hasBed = seesInto && water.Shallowest < water.Sight;
                    ground |= hasBed || bounds.DistanceTo(eye.Position) < clear.AllBedsWithin;
                    SeesIntoAny |= liquid;
                }
            }

            if (ground)
            {
                if (casts)
                {
                    _casters[_casterCount++] = Drawn(node, slot, bounds) with { Changes = ChangesOf(slot), Moved = HasMoved(slot), StandsOut = _slotStandsOut[slot] };
                }

                ground = InSight(eye, bounds);
            }

            if (ground || liquid)
            {
                _drawn[count++] = Drawn(node, slot, bounds) with { Ground = ground, Liquid = liquid, SeesInto = seesInto, HasBed = hasBed };
            }
            else
            {
                Hold(slot);
            }
        }

        _selected += selected.Length;
        _drawnTotal += count;

        // Requested now, so they build while the rest of the Frame records, as the roots must for the first view.
        RequestCandidates();
        return _drawn.AsSpan(0, count);
    }

    // Whether a slot's liquid is in view.
    private bool Shows(in SlotLiquid water, in TerrainEye eye) =>
        InSight(eye, water.Bounds) && !eye.PastHorizon(water.Bounds.Centre, water.Bounds.Radius, _opaque - water.Sag, _surface.Radius + water.Highest);

    // Whether a slot has liquid that lets a View see into it, in the picture or not: with a bed one sees within the reach, or any at all close by.
    private bool LetsSeeInto(int slot, in TerrainEye eye, in ClearWaterRules clear)
    {
        if (!LiquidVisible || _slotLiquid.Length == 0 || _slotLiquid[slot].Kind is null)
        {
            return false;
        }

        ref readonly var water = ref _slotLiquid[slot];
        return water.Bounds.DistanceTo(eye.Position) < (water.Shallowest < water.Sight ? clear.Reach : clear.AnyWithin);
    }

    private TerrainNode Drawn(in SelectedNode node, int slot, in NodeBounds bounds) => new(node, slot, bounds)
    {
        IsStep = _slotStep[slot] == SlotStep.New,
        Classes = _slotClasses[slot],
        Coarser = node.Node.Level > 0 && _resident.TryGetValue(node.Node.Parent, out var parent)
            ? new CoarserTile(parent, _slotHasDepths.Length > 0 && _slotHasDepths[parent], _slotStep[parent] == SlotStep.New && _slotStep[slot] != SlotStep.Same, _slotClasses[parent])
            : null,
    };

    private bool InSight(in TerrainEye eye, in NodeBounds bounds) =>
        eye.InFrustum(bounds.Centre, bounds.Radius) && !eye.BelowHorizon(bounds.Centre, bounds.Radius, _ground);

    // After every View: cancels what no View wanted this Frame, asks for the best new Nodes, then integrates unless told
    // to wait, as while the Tile Pool still holds uploads no Frame has recorded.
    [HotPath]
    public void EndFrame(bool integrate = true)
    {
        for (var i = _pendingCount - 1; i >= 0; i--)
        {
            // A Node whose build threw is forgotten here, never cancelled: cancelling would clear the failure and
            // build it again.
            if (_scheduler.HasFailed(_pending[i]))
            {
                RemovePending(i);
            }
            else if (_pendingWanted[i] != _frame)
            {
                _scheduler.Cancel(_pending[i]);
                RemovePending(i);
            }
        }

        RequestCandidates();
        _integrated = integrate ? _scheduler.Integrate(this) : 0;

        // What the Views keep and want against the pool: coarsen while it runs short, refine back once it has room.
        // Nodes built again take the place of what is there.
        Balance(_touched + _pendingCount - _again);

        // What goes now was in no draw of this Frame.
        AdvanceStep();
        _lastClock = Clock;
    }

    // One step of the error can bring back a whole level of Nodes, from under the low share to over the high one. Then the one before it is as fine as
    // the pool allows, and the ground stays there until what is in view needs so much less that the finer one would fit.
    private void Balance(int used)
    {
        var (high, low) = (_options.PoolSlots * HighShare, _options.PoolSlots * LowShare);
        if (used > high)
        {
            _isKnownShort = _hasRefined && _scale < _shortAt * Coarsen && _scale * Coarsen > _shortAt;
            (_shortAt, _shortUsed, _restUsed, _hasRefined, _wellUsed) = (_scale, used, 0, false, 0);
            _scale = Math.Min(_scale * Coarsen, MaxScale);
        }
        else if (used < low)
        {
            var finer = Math.Max(_scale * Refine, 1);
            _wellUsed = 0;
            if (_isKnownShort && finer <= _shortAt)
            {
                _restUsed = _restUsed == 0 ? used : _restUsed;
                if ((double)used * _shortUsed / _restUsed > high)
                {
                    return;
                }

                _isKnownShort = false;
            }

            (_scale, _hasRefined) = (finer, true);
        }
        else if (++_wellUsed >= Forgets)
        {
            _isKnownShort = false;
        }
    }

    // The selector's gate: split only Nodes in view whose four children are resident; ask for the missing ones.
    [HotPath]
    public bool MaySplit(NodeId node, in NodeBounds bounds, double reach)
    {
        // Out of view, a Node stays whole, unless it is within its own size of the view: balancing lets a Node split
        // only beside same-level Nodes, so the levels must ramp down around what is in view.
        var margin = bounds.Radius * NearRadii;
        if (!_eye.InFrustum(bounds.Centre, margin) || _eye.BelowHorizon(bounds.Centre, margin, _ground))
        {
            // Children in use last Frame are held one more, in case the View turns back. No longer: they don't count towards the budget, so held for
            // good they fill the pool unseen, and what is in view finds no slot.
            for (var c = 0; c < 4; c++)
            {
                if (_resident.TryGetValue(node.Child(c), out var held) && _slotUsed[held] >= _frame - 1)
                {
                    Hold(held);
                }
            }

            return false;
        }

        // Nearer and coarser first: the distance in units of the Node's reach, where the split happens; in view before
        // the margin around it.
        var priority = bounds.DistanceTo(_eye.Position) / reach;
        if (!_eye.InFrustum(bounds.Centre, bounds.Radius) || _eye.BelowHorizon(bounds.Centre, bounds.Radius, _ground))
        {
            priority += OutOfView;
        }

        // A split Node stays resident, drawn again the moment its children merge back; one not yet loaded is wanted
        // first, as a root is before anything below it.
        // Its children morph into its tile, so without it they wait, unless it is a root whose build failed: any other keeps its parent whole.
        var all = true;
        if (_resident.TryGetValue(node, out var own))
        {
            Touch(own);
        }
        else
        {
            Want(node, priority * 0.5);
            all = node.Level == 0 && _scheduler.HasFailed(node);
        }

        for (var c = 0; c < 4; c++)
        {
            var child = node.Child(c);
            if (_resident.TryGetValue(child, out var slot))
            {
                // Kept while its siblings load.
                Touch(slot);
            }
            else
            {
                all = false;
                Want(child, priority);
            }
        }

        return all;
    }

    // Integration: a built Surface Chunk into a free slot, else into the slot of the evictable Node with the lowest
    // priority.
    [HotPath]
    public void Integrate(SurfaceChunk chunk)
    {
        var node = chunk.Node;
        for (var i = 0; i < _pendingCount; i++)
        {
            if (_pending[i] == node)
            {
                RemovePending(i);
                break;
            }
        }

        var slot = TakeSlot();
        if (slot == NoSlot)
        {
            _dropped++;
            return;
        }

        var (used, held) = (_frame, 0L);
        if (Remove(node, out var old))
        {
            // Built again: whatever this Frame draws still reads the old slot.
            (used, held) = (_slotUsed[old], _slotHeld[old]);
            _slotStep[old] = SlotStep.Same;
            _leaving[_leavingCount++] = old;
            BuiltAgain++;
        }

        _resident.Add(node, slot);
        _slotNode[slot] = node;
        _slotClasses[slot] = NodeClasses.Of(chunk, _classes.Numbers);
        (_slotUsed[slot], _slotHeld[slot]) = (used, held);
        if (node.Level > 0 && _resident.TryGetValue(node.Parent, out var parent))
        {
            _slotChildren[parent]++;
        }

        var spacing = DetailView.Spacing(_surface.Radius, node.Level);
        // One still building when the last step ended, and the same in this one, holds that step's change: it is over.
        var isStep = _step is { } step && chunk.IsStep && step.Differs(node);
        _slotStep[slot] = isStep ? SlotStep.New : SlotStep.Same;
        _slotMoved[slot] = 0;
        _slotStandsOut[slot] = chunk.SparseGridStandsOut;
        NodeBox.Of(chunk, _slotQuarters.AsSpan(slot * NodeBox.Quarters, NodeBox.Quarters), before: isStep);
        if (isStep)
        {
            NodeBox.Of(chunk, _slotQuartersAfter.AsSpan(slot * NodeBox.Quarters, NodeBox.Quarters));
            var most = 0f;
            foreach (var higher in chunk.Higher)
            {
                most = Math.Max(most, Math.Abs(higher));
            }

            _slotMoves[slot] = most;
        }

        if (_slotLiquid.Length > 0)
        {
            var liquid = LiquidOf(chunk, slot, spacing);
            _slotLiquid[slot] = isStep || liquid.WetAfter ? liquid : default;
        }

        // Its children morph into it from now on.
        Bound(node, slot);
        _slotChildren[slot] = 0;
        _slotGridStep[slot] = (byte)chunk.GridStep;
        for (var c = 0; node.Level < NodeId.MaxLevel && c < 4; c++)
        {
            var child = node.Child(c);
            if (_resident.TryGetValue(child, out var below))
            {
                _slotChildren[slot]++;
                Bound(child, below);
            }
        }

        if (_step is not null)
        {
            _selector.Warm(node);
        }

        _uploads.Write(slot, chunk, _classes.Numbers, _slotUsed, _frame);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _scheduler.Dispose();
    }

    // A chunk's liquid, but for its sphere and how high it stands (Bound). Its
    // coarse grid's chords sink under the level by their span squared over eight radii, which must stay within what
    // selection lets the level's ground be off by.
    private SlotLiquid LiquidOf(SurfaceChunk chunk, int slot, double spacing)
    {
        _slotHasDepths[slot] = !chunk.LiquidDepths.IsEmpty;
        var quarters = _slotLiquidQuarters.AsSpan(slot * NodeBox.Quarters, NodeBox.Quarters);
        quarters.Fill(NodeBox.Empty);
        if (chunk.Liquid is not { } kind)
        {
            return default;
        }

        var span = TerrainDraw.DrownedStep * spacing;
        var sag = span * span / (8 * _surface.Radius);
        var coarse = chunk.Drowned && sag <= _surface.LevelError(chunk.Node.Level);
        LiquidBoxesOf(chunk, quarters, out var wetAfter, out var shallowest);
        return new SlotLiquid(kind, chunk.LiquidLevel, chunk.Drowned, coarse, default, default, sag, wetAfter, shallowest, SightOf(kind));
    }

    // Of the kind asked for last, as nearly all Nodes of a body have the same.
    private double SightOf(LiquidKind kind)
    {
        if (!ReferenceEquals(_sightKind, kind))
        {
            (_sightKind, _sight) = (kind, ClearWaterRules.SightDepth(kind));
        }

        return _sight;
    }

    private LiquidKind? _sightKind;
    private double _sight;

    // The boxes around a chunk's liquid, a quarter each and empty where none shows: each ground point lifted to the level, as water.slang does.
    // Only around what can show: the liquid goes on under dry land, and a sphere around that too stands inside the hills,
    // where nothing hides it. A corner of a triangle takes its point and depth from samples at most one step from its own,
    // its triangle's others lie one further and take theirs from one more, so liquid shows within three samples of a wet
    // one. Kept by blocks of 8 x 8 quads, one bit each. At every second row and column (TerrainGrid) a triangle and all the
    // samples it takes lie in one cell of 4 x 4 quads, which a block holds whole, with any wet sample of it.
    // Of a Node built for a step, around what shows before it or after; wetAfter: whether any does after.
    internal static void LiquidBoxesOf(SurfaceChunk chunk, Span<NodeBox> quarters, out bool wetAfter, out double shallowest)
    {
        const int Block = 8;
        const int Blocks = SurfaceChunk.Quads / Block;
        const int Near = 3;
        var points = chunk.Points;
        var depths = chunk.LiquidDepths;
        var higher = chunk.Higher;
        var shown = 0UL;
        wetAfter = false;
        var least = float.PositiveInfinity;
        for (var j = 0; j < SurfaceChunk.Samples; j++)
        {
            for (var i = 0; i < SurfaceChunk.Samples; i++)
            {
                var sample = SurfaceChunk.IndexOf(i, j);
                var isLine = chunk.IsBesideLine(sample);
                wetAfter |= depths[sample] >= 0 || isLine;
                least = Math.Min(least, depths[sample] + (higher.IsEmpty ? 0 : Math.Min(higher[sample], 0)));
                if (depths[sample] + (higher.IsEmpty ? 0 : Math.Max(higher[sample], 0)) >= 0 || isLine)
                {
                    for (var y = Math.Max((j - Near - 1) >> 3, 0); y <= Math.Min((j + Near) >> 3, Blocks - 1); y++)
                    {
                        for (var x = Math.Max((i - Near - 1) >> 3, 0); x <= Math.Min((i + Near) >> 3, Blocks - 1); x++)
                        {
                            shown |= 1UL << ((y * Blocks) + x);
                        }
                    }
                }
            }
        }

        shallowest = least;
        quarters.Fill(NodeBox.Empty);
        for (; shown != 0; shown &= shown - 1)
        {
            var block = System.Numerics.BitOperations.TrailingZeroCount(shown);
            var (left, top) = (block % Blocks * Block, block / Blocks * Block);
            ref var box = ref quarters[(left * 2 / SurfaceChunk.Quads) | (top * 2 / SurfaceChunk.Quads << 1)];
            for (var j = top; j <= top + Block; j++)
            {
                for (var i = left; i <= left + Block; i++)
                {
                    var index = SurfaceChunk.IndexOf(i, j);
                    if (!float.IsFinite(depths[index]))
                    {
                        continue;
                    }

                    var p = points[index];
                    // Beside a river too narrow for the grid the liquid lies on the ground (water.slang).
                    var lift = chunk.IsBesideLine(index) ? Math.Max(depths[index], 0) : depths[index];
                    p *= 1 + (lift / Math.Sqrt(double3.Dot(p, p)));
                    box = box.With(p);
                }
            }
        }
    }

    private void Grow(int nodes)
    {
        _drawn = new TerrainNode[nodes * 2];
        _casters = new TerrainNode[nodes * 2];
    }

    private void GrowEyes()
    {
        Array.Resize(ref _eyes, _eyeCount * 2);
        Array.Resize(ref _eyeReach, _eyeCount * 2);
    }

    // Counts as touched for the next Frame too, though not towards the budget.
    private void Hold(int slot) => _slotHeld[slot] = _frame + 1;

    private void Touch(int slot)
    {
        if (_slotUsed[slot] != _frame)
        {
            _slotUsed[slot] = _frame;
            _touched++;
            if (_slotStep[slot] == SlotStep.Old && !_scheduler.HasFailed(_slotNode[slot]))
            {
                _oldInUse++;
                Want(_slotNode[slot], Again);
            }
            else if (_slotGridStep[slot] != Step && _surface.FitsGrid)
            {
                Want(_slotNode[slot], Again);
            }
        }
    }

    // Keeps a pending request alive at the best priority any View gave it this Frame (lower is sooner), or makes the
    // Node a candidate for EndFrame to request. A Node whose build threw is never asked for again, so its parent stays
    // whole.
    private void Want(NodeId node, double priority)
    {
        if (_scheduler.HasFailed(node))
        {
            return;
        }

        if (_scheduler.IsRequested(node))
        {
            for (var i = 0; i < _pendingCount; i++)
            {
                if (_pending[i] == node)
                {
                    if (_pendingWanted[i] == _frame)
                    {
                        priority = Math.Min(priority, _pendingPriority[i]);
                    }

                    _pendingWanted[i] = _frame;
                    _pendingPriority[i] = priority;
                    break;
                }
            }

            _scheduler.Request(node, priority);
            return;
        }

        // Once per Node a Frame, at its best priority; when the list is full a better one replaces the worst.
        var worst = 0;
        for (var i = 0; i < _candidateCount; i++)
        {
            if (_candidates[i].Node == node)
            {
                _candidates[i].Priority = Math.Min(_candidates[i].Priority, priority);
                return;
            }

            if (_candidates[i].Priority > _candidates[worst].Priority)
            {
                worst = i;
            }
        }

        if (_candidateCount < _candidates.Length)
        {
            _candidates[_candidateCount++] = new Candidate(node, priority);
        }
        else if (priority < _candidates[worst].Priority)
        {
            _candidates[worst] = new Candidate(node, priority);
        }
    }

    // Requests this Frame's candidates best first, while the in-flight cap has room and the pool could take them
    // without evicting a Node in use; the rest are wanted again next Frame if still selected.
    private void RequestCandidates()
    {
        var candidates = _candidates.AsSpan(0, _candidateCount);
        candidates.Sort(static (a, b) => a.Priority.CompareTo(b.Priority));
        foreach (var candidate in candidates)
        {
            if (_pendingCount == _pending.Length || _pendingCount + Math.Max(_touched, _touchedBefore) >= _options.PoolSlots)
            {
                break;
            }

            // Half the buffers at most, or ground that is missing would wait for ground that is only getting better.
            var isAgain = candidate.Priority == Again;
            if (isAgain && _again >= Math.Max(_pending.Length / 2, 1))
            {
                break;
            }

            // Refused only when every buffer is taken: Want already skips failed Nodes.
            if (!_scheduler.Request(candidate.Node, candidate.Priority))
            {
                break;
            }

            _pending[_pendingCount] = candidate.Node;
            _pendingWanted[_pendingCount] = _frame;
            _pendingPriority[_pendingCount] = candidate.Priority;
            _pendingAgain[_pendingCount] = isAgain;
            _again += isAgain ? 1 : 0;
            _pendingCount++;
        }

        _candidateCount = 0;
    }

    private void RemovePending(int i)
    {
        _pendingCount--;
        _again -= _pendingAgain[i] ? 1 : 0;
        _pendingAgain[i] = _pendingAgain[_pendingCount];
        _pending[i] = _pending[_pendingCount];
        _pendingWanted[i] = _pendingWanted[_pendingCount];
        _pendingPriority[i] = _pendingPriority[_pendingCount];
    }

    // What a slot holds of the step the terrain goes through: a Node that is the same before and after, or there is no step;
    // one as it was, to be built again; or one with both.
    private enum SlotStep : byte
    {
        Same,
        Old,
        New,
    }

    // A Node wanted this Frame and not yet requested, and its priority: lower is sooner.
    private record struct Candidate(NodeId Node, double Priority);

    private int TakeSlot()
    {
        if (_freeCount > 0)
        {
            return _free[--_freeCount];
        }

        var victim = NoSlot;
        var lowest = double.PositiveInfinity;
        var oldest = _frame;
        for (var slot = 0; slot < _slotNode.Length; slot++)
        {
            if (_slotUsed[slot] >= _frame || _slotHeld[slot] >= _frame || _slotNode[slot].Level == 0 || _slotChildren[slot] > 0)
            {
                continue;
            }

            var priority = Priority(slot);
            if (priority < lowest || (priority == lowest && _slotUsed[slot] < oldest))
            {
                lowest = priority;
                oldest = _slotUsed[slot];
                victim = slot;
            }
        }

        if (victim != NoSlot)
        {
            Remove(_slotNode[victim]);
            _evicted++;
        }

        return victim;
    }

    // How much any of this Frame's Views wants a resident Node split: its reach over its distance, the most any
    // View gives. Selection splits it above 1. With no View this Frame, all are equal and eviction is by age alone.
    // A drowned Node shows its liquid to a View above the level and its ground to one below.
    private double Priority(int slot)
    {
        var eyes = _eyes.AsSpan(0, _eyeCount);
        var node = _slotNode[slot];
        if (!LiquidVisible || _slotLiquid.Length == 0 || !_slotLiquid[slot].Drowned)
        {
            return Priority(_surface, LevelPixelError, _eyeReach, node, BoundsOf(slot), eyes);
        }

        ref readonly var water = ref _slotLiquid[slot];
        var most = 0.0;
        for (var i = 0; i < eyes.Length; i++)
        {
            var above = Math.Sqrt(double3.Dot(eyes[i].Position, eyes[i].Position)) - _surface.Radius >= water.Level;
            most = Math.Max(most, Priority(_surface, LevelPixelError, _eyeReach.AsSpan(i, 1), node, above ? water.Bounds : BoundsOf(slot), eyes.Slice(i, 1)));
        }

        return most;
    }

    internal static double Priority(ISurface surface, double pixelError, ReadOnlySpan<double> minReach, NodeId node, in NodeBounds bounds, ReadOnlySpan<TerrainEye> eyes)
    {
        // Its own ground's error where that is rougher. What the Nodes around it ask of it is left out: that only matters in use.
        var error = surface.NodeError(node, node.Level);
        var isRough = error > DetailView.Rougher * surface.LevelError(node.Level);
        var most = 0.0;
        for (var i = 0; i < eyes.Length; i++)
        {
            ref readonly var eye = ref eyes[i];
            var view = eye.Detail(pixelError, NodeId.MaxLevel, 0, minReach[i]) with { LeastSpacing = LeastSpacing };
            var reach = view.Reach(surface, node.Level);
            if (isRough)
            {
                reach = Math.Max(reach, view.ProjectionScale * Math.Min(error / pixelError, DetailView.Spacing(surface.Radius, node.Level) / LeastSpacing));
            }

            most = Math.Max(most, reach / Math.Max(bounds.DistanceTo(eye.Position), 1e-3));
        }

        return most;
    }
}
