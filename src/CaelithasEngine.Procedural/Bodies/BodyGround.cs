using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>One body's exact ground, as far as it is made. From <see cref="BodyRegions.Of(BodyBake)"/>.</summary>
/// <remarks>
/// <see cref="Want"/> belongs to the thread that calls <see cref="BodyRegions.Integrate"/>. <see cref="TryGround"/> and
/// <see cref="StateOf"/> may be called from any thread: a region's ground is published whole, and a Surface once given out
/// never changes: whoever holds one may go on using it after its region or the whole body was let go, and it keeps its memory
/// for as long. Reading ground counts as wanting it, so what somebody stands on stays though they ask for nothing new.
/// </remarks>
public sealed class BodyGround : IExactGround
{
    // In _failed: a region's solve can't be made; or its solves are there and can't be mixed.
    private const int NoSolve = 1;
    private const int NoGround = 2;

    // What is laid out of the coarse map takes, a cell of it, and with large rivers so many times their network's size more, as each of
    // their cells is held by place too; a region's ground; and a solve kept for its neighbours or for drawing.
    internal const int LaidOutBytes = 48;
    internal const double RiversTimes = 3.5;
    internal const int RegionBytes = 180_000;
    internal const int SolveBytes = 224 * 224 * 3 * sizeof(float);

    // Behind everything that is named now; the pool wants a finite number.
    private const float Lingering = float.MinValue;

    private readonly BodyRegions _regions;
    private readonly Dictionary<int, Solve> _solves = [];
    private readonly Dictionary<int, Region> _wanted = [];
    private readonly FineSurface?[] _surfaces;

    // By region, for as long as this object lives: what fails would fail again, except when memory ran out.
    private readonly int[] _failed;

    // By region, whether any thread has read its ground since the last call of Advance.
    private readonly bool[] _isRead;
    private readonly LiquidSample _sea;

    // What solves need of the coarse map: laid out piece by piece, and whether all of it is there.
    private ShortWork _shaping = null!;
    private bool _isWorn;

    // For drawing (BodyRegions.IsDrawn): the solves of all regions held, by region, and as a bit each; the ground as it is
    // drawn, and its next step, being made or ready.
    private readonly BodyMap?[] _kept;
    private int _keptCount;
    private readonly ulong[] _keptSet;
    private DrawnGround? _drawn;
    private StepWork? _stepping;
    private IGroundStep? _step;

    // The solves of a step that couldn't be made: only other ones are tried.
    private ulong[]? _failedStep;

    private MapGround? _coarseGround;

    // The regions' small rivers; null until the large ones are laid out, and for a body without any.
    private SmallRivers? _small;

    // Whether _coarseGround is the one exact ground stands on: with its rivers, where the body has any.
    private bool _hasRivers;

    // What finds the large rivers' ends, several at once, until one has made the ground they shape.
    private readonly RiversWork?[] _finding = new RiversWork?[4];
    private bool _isFinding;
    private int _isMade;
    private double[] _errors = [];

    // What covers the ground; null for nothing.
    private PlaceClasses? _classes;
    private long _call;
    private bool _stopped;

    internal BodyGround(BodyRegions regions, in BodyRecipe recipe, BodyMap coarse, UInt128 key, RegionStageWork[] stages)
    {
        _regions = regions;
        Recipe = recipe;
        Coarse = coarse;
        CoarseKey = key;
        Stages = stages;
        var hasSmall = RiverField.ShareOf(recipe, coarse) > 0 && SmallRivers.AreOn(recipe, coarse.Grid.Count);
        Cut = new BakeRegions(coarse.Grid.Size) { Looks = hasSmall ? RegionRivers.LooksFrom : 0 };
        _surfaces = new FineSurface?[Cut.Count];
        _failed = new int[Cut.Count];
        _isRead = new bool[Cut.Count];
        _kept = new BodyMap?[regions.IsDrawn ? Cut.Count : 0];
        _keptSet = new ulong[(_kept.Length + 63) / 64];
        _sea = BodyNature.Of(recipe).OceanShare is 0 ? LiquidSample.None : new LiquidSample(LiquidKind.Water, 0);
        LayOut(new ShapeWork(this), 0);
    }

    /// <summary>What the body is made from.</summary>
    public BodyRecipe Recipe { get; }

    /// <inheritdoc/>
    public double Radius => Recipe.Radius;

    /// <inheritdoc/>
    /// <remarks>A Bake Region's: a sixty-fourth of a cube face.</remarks>
    public int CoarsestLevel => Cut.NodeOf(0).Level;

    /// <summary>The ground to draw now: all of the body, coarse where nothing better is made yet. Null until a worker has laid
    /// it out, which takes some tens of milliseconds, where <see cref="BodyRegions.IsDrawn"/> is off, and once the ground is
    /// forgotten.</summary>
    /// <remarks>For looking only. It is what the last step of <see cref="TryStep"/> leads to.</remarks>
    public ISurface? Drawn => _drawn;

    internal BodyRegions Regions => _regions;

    internal BodyMap Coarse { get; }

    internal UInt128 CoarseKey { get; }

    internal RegionStageWork[] Stages { get; }

    internal BakeRegions Cut { get; }

    /// <summary>What the coarse map gives to all ground; null until a worker has laid it out.</summary>
    internal MapShape? Shape { get; private set; }

    /// <summary>What the coarse map says of the erosion of regions; null until its rivers are laid out, which comes after
    /// <see cref="Shape"/>, and for a map made without erosion.</summary>
    internal CoarseWear? Wear { get; private set; }

    /// <summary>Whether all that solves share is laid out. Before, a piece of it may arrive with any <see cref="BodyRegions.Integrate"/>;
    /// after, only what somebody wants does.</summary>
    internal bool IsLaidOut => _isWorn;

    /// <summary>Whether laying it out failed, so that no ground of it will ever come.</summary>
    internal bool CantBeLaidOut { get; private set; }

    /// <summary>Solves held for mixing just now, for tests and reports; those kept for drawing aren't counted.</summary>
    internal int SolvesHeld
    {
        get
        {
            var held = 0;
            foreach (var solve in _solves.Values)
            {
                held += solve.Map is null ? 0 : 1;
            }

            return held;
        }
    }

    /// <summary>When somebody last wanted any of it, by <see cref="BodyRegions.Time"/> and by its count of calls; 0 for never.</summary>
    internal (long At, long Call) LastWant { get; private set; }

    /// <summary>What it takes in memory besides the coarse map: what is laid out of that, and the regions and solves held.</summary>
    internal long Bytes
    {
        get
        {
            var held = 0;
            foreach (var region in _wanted.Values)
            {
                held += region.Mixed != 0 ? 1 : 0;
            }

            // What is drawn has its own, until its terrain has taken the step that leads away from them.
            held += (_drawn?.Changes ?? 0) + ((_step?.After as DrawnGround)?.Changes ?? 0);

            var solves = _keptCount;
            foreach (var solve in _solves.Values)
            {
                solves += solve.Map is not null && (_kept.Length == 0 || _kept[solve.Region] is null) ? 1 : 0;
            }

            var rivers = (long)((Wear?.BodyWaters.Rivers.Bytes ?? 0) * RiversTimes);
            rivers += (_coarseGround?.Rivers?.Bytes ?? 0) + (Wear?.BodyWaters.Ends.Bytes ?? 0);
            rivers += _small?.Bytes ?? 0;
            return ((long)Coarse.Grid.Count * LaidOutBytes) + (_classes?.Bytes ?? 0) + rivers + (held * (long)RegionBytes) + (solves * SolveBytes);
        }
    }

    /// <summary>Regions with ground, for tests and reports.</summary>
    internal int RegionsHeld => _surfaces.Count(surface => surface is not null);

    /// <summary>Says which Nodes are needed. Call it each Frame or Tick with all of them: what isn't named for some seconds
    /// is no longer made, and what is there already costs nothing.</summary>
    /// <param name="nodes">The Nodes with their priorities, higher first, in any order. What a Node lacks is made at its own
    /// priority, and at the highest where Nodes share it. What was named before and isn't now comes last. Nodes larger than <see cref="CoarsestLevel"/>'s are
    /// passed over, as they are never exact.</param>
    /// <exception cref="ArgumentOutOfRangeException">A priority isn't a finite number.</exception>
    [HotPath]
    public void Want(ReadOnlySpan<GroundWant> nodes)
    {
        ObjectDisposedException.ThrowIf(_stopped, this);
        var now = _regions.Time.GetTimestamp();
        LastWant = (now, _regions.Calls);
        _call++;
        Span<int> needed = stackalloc int[BakeRegions.MostNeeded];
        foreach (var (node, priority) in nodes)
        {
            BodyBakes.ThrowIfNotFinite(priority);
            var number = Cut.RegionOf(node);
            if (number < 0)
            {
                continue;
            }

            var region = RegionOf(number);
            region.LastWant = LastWant;
            var (count, all) = (Cut.Needs(node, needed), 0);
            for (var k = 0; k < count; k++)
            {
                var index = region.Needs.AsSpan().IndexOf(needed[k]);
                all |= 1 << index;
                ref var want = ref region.Wants[index];
                want.Priority = want.Call == _call ? Math.Max(want.Priority, priority) : priority;
                (want.At, want.Call) = (now, _call);
                region.Mask |= 1 << index;
            }

            region.Ask(all, now);
        }
    }

    /// <summary>The next step of the drawn ground, if there is one: with all that was made since the last. Ask again once a
    /// terrain has taken it.</summary>
    /// <param name="step">From what was drawn to what is drawn now.</param>
    /// <returns>False while nothing new is there.</returns>
    /// <remarks>Belongs to the thread that calls <see cref="BodyRegions.Integrate"/>, and to one terrain: each step is given
    /// once. Ground that is let go because nobody has wanted it for long goes back to coarse in the same way. When a step
    /// can't be made, the log says so, and the next set of solves is tried.</remarks>
    [HotPath]
    public bool TryStep([NotNullWhen(true)] out IGroundStep? step)
    {
        step = _step;
        if (step is null)
        {
            return false;
        }

        _drawn = (DrawnGround)step.After;
        _step = null;
        return true;
    }

    /// <summary>Whether a Node of <see cref="Drawn"/> is its exact ground and stays so as long as somebody wants it. Once the
    /// terrain has ended the last step it was given, things that stand on exact ground there stand on what is seen.</summary>
    /// <remarks>Belongs to the thread that calls <see cref="BodyRegions.Integrate"/>.</remarks>
    [HotPath]
    public bool IsDrawnExact(NodeId node) => _drawn is not null && _drawn.IsFinal(node);

    /// <inheritdoc/>
    [HotPath]
    public GroundState StateOf(NodeId node)
    {
        var number = Cut.RegionOf(node);
        if (number < 0)
        {
            return GroundState.Missing;
        }

        if (Volatile.Read(ref _surfaces[number]) is { } surface && surface.Holds(node))
        {
            return GroundState.Exact;
        }

        if (Volatile.Read(ref _failed[number]) != 0)
        {
            return GroundState.Failed;
        }

        Span<int> needed = stackalloc int[BakeRegions.MostNeeded];
        var count = Cut.Needs(node, needed);
        for (var k = 0; k < count; k++)
        {
            if ((Volatile.Read(ref _failed[needed[k]]) & NoSolve) != 0)
            {
                return GroundState.Failed;
            }
        }

        return GroundState.Missing;
    }

    /// <inheritdoc/>
    [HotPath]
    public bool TryGround(NodeId node, [NotNullWhen(true)] out ISurface? ground)
    {
        var number = Cut.RegionOf(node);
        ground = number >= 0 && Volatile.Read(ref _surfaces[number]) is { } surface && surface.Holds(node) ? surface : null;
        if (ground is null)
        {
            return false;
        }

        // Looked at first, as many threads may read one region: they would take its cache line from each other.
        if (!Volatile.Read(ref _isRead[number]))
        {
            Volatile.Write(ref _isRead[number], true);
        }

        return true;
    }

    // What names a solve besides its region (RegionSolveRecipe): the coarse map, what MapShape reads of the body, the stages.
    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(CoarseKey);
        writer.Write(Recipe.Seed);
        writer.Write(Recipe.Radius);
        writer.Write(BodyNature.Of(Recipe).OceanShare);

        // By which rivers lie lower where water makes the hills. What it is unless asked for follows from the map.
        writer.Write(Recipe.Valleys ?? -1);
        foreach (var stage in Stages)
        {
            writer.Write(stage.Stage.Id);
            writer.Write(stage.Stage.Version);
            writer.Write(stage.Limit.Near);
            writer.Write(stage.Limit.Most);
            stage.Write(ref writer);
        }
    }

    /// <summary>A solve arrived.</summary>
    internal void Land(int region, UInt128 key, BodyMap map)
    {
        if (_solves.TryGetValue(region, out var solve) && solve.State == SolveState.Making && solve.Request.Key == key)
        {
            Arrive(solve, map);
        }
    }

    private void Arrive(Solve solve, BodyMap map)
    {
        (solve.Map, solve.State) = (map, SolveState.There);
        if (_kept.Length > 0)
        {
            _keptCount += _kept[solve.Region] is null ? 1 : 0;
            _kept[solve.Region] = map;
        }
    }

    /// <summary>Starts what is wanted, mixes what has arrived, and lets go of the rest.</summary>
    internal void Advance(long now)
    {
        if (!_isWorn)
        {
            return;
        }

        foreach (var solve in _solves.Values)
        {
            solve.IsNeeded = false;
        }

        foreach (var region in _wanted.Values)
        {
            if (Volatile.Read(ref _isRead[region.Number]))
            {
                Volatile.Write(ref _isRead[region.Number], false);
                region.LastWant = LastWant = (now, _regions.Calls);
            }

            if (region.Mixing is null)
            {
                Advance(region, now);
            }
            else
            {
                Keep(region);
            }
        }

        foreach (var (number, solve) in _solves)
        {
            if (!solve.IsNeeded)
            {
                Drop(solve);
                _solves.Remove(number);
            }
            else if (solve.State == SolveState.Making && _regions.Solves.HasFailed(solve.Request.Key))
            {
                // Taking the request back forgets the failure there; here it is kept.
                _regions.Solves.Withdraw(solve.Request);
                solve.State = SolveState.Failed;
                Fail(number, NoSolve);
            }
        }

        Evict();
        if (_kept.Length > 0)
        {
            Step();
        }
    }

    internal void Stop()
    {
        _stopped = true;
        if (_stepping is { } stepping)
        {
            _regions.Layouts.Cancel(stepping.Request);
        }

        (_drawn, _step) = (null, null);
        _kept.AsSpan().Clear();
        _keptCount = 0;

        _regions.Layouts.Cancel(_shaping.Request);
        _isFinding = false;
        foreach (var finding in _finding)
        {
            if (finding is not null)
            {
                _regions.Layouts.Cancel(finding.Request);
            }
        }

        foreach (var region in _wanted.Values)
        {
            if (region.Mixing is { } mixing)
            {
                mixing.Lane.Cancel(mixing.Request);
            }
        }

        foreach (var solve in _solves.Values)
        {
            Drop(solve);
        }

        _solves.Clear();
        _wanted.Clear();
    }

    private Region RegionOf(int number)
    {
        if (!_wanted.TryGetValue(number, out var region))
        {
            _wanted.Add(number, region = new Region(number, Cut.Needs(number)));
        }

        return region;
    }

    // One region: asks for the solves it lacks, and mixes once all are there that some wanted Node needs. Not with every one that comes: a region's
    // small rivers take a tenth of a second or two each time, and nobody can stand on ground that lacks a solve.
    private void Advance(Region region, long now)
    {
        var (open, highest) = (0, Lingering);
        for (var k = 0; k < region.Needs.Length; k++)
        {
            var bit = 1 << k;
            if ((region.Mask & bit) == 0)
            {
                continue;
            }

            if (_regions.Time.GetElapsedTime(region.Wants[k].At, now) > _regions.Linger)
            {
                region.Mask &= ~bit;
            }
            else if ((region.Mixed & bit) == 0 && (_failed[region.Needs[k]] & NoSolve) == 0)
            {
                open |= bit;
                highest = Math.Max(highest, PriorityOf(region.Wants[k]));
            }
        }

        if (open == 0 || _failed[region.Number] != 0)
        {
            return;
        }

        // Those its ground holds already are needed again to mix it anew. The most urgent is asked for first, as a thread that waits
        // for work takes the first it sees.
        var there = 0;
        for (var left = open | region.Mixed; left != 0;)
        {
            var (k, urgent) = (-1, float.NegativeInfinity);
            for (var other = 0; other < region.Needs.Length; other++)
            {
                if ((left & (1 << other)) != 0 && UrgencyOf(other) is var urgency && (k < 0 || urgency > urgent))
                {
                    (k, urgent) = (other, urgency);
                }
            }

            var bit = 1 << k;
            left &= ~bit;
            var solve = Need(region.Needs[k], urgent);
            there |= solve.State == SolveState.There ? bit : 0;
            if (solve.State == SolveState.Failed && (region.Mixed & bit) != 0)
            {
                // It was made once and can't be now, so what else is wanted here won't come.
                Fail(region.Number, NoGround);
            }
        }

        // Ground once given out never changes, so it waits for the rivers in it.
        if (_hasRivers && there != region.Mixed && (there & region.Mixed) == region.Mixed && region.IsMoreAsked(there, _regions.Time, now, _regions.Linger))
        {
            var maps = new BodyMap?[region.Needs.Length];
            for (var k = 0; k < maps.Length; k++)
            {
                maps[k] = (there & (1 << k)) != 0 ? _solves[region.Needs[k]].Map : null;
            }

            // The ground's own scale, on which 0 is the best place: the game's priorities don't belong there.
            // Some milliseconds, but a tenth of a second or two where small rivers are found with it: too long for a thread kept for ground.
            region.Mixing = new MixWork(this, region, maps, there, _small is null ? _regions.Short : _regions.Layouts);
            region.Mixing.Request = _small is null ? _regions.Short.Enqueue(region.Mixing, 0) : _regions.Layouts.Enqueue(region.Mixing, 0, GenerationBand.Ground);
        }

        float UrgencyOf(int k) => (open & (1 << k)) != 0 ? PriorityOf(region.Wants[k]) : highest;
    }

    // Lets go of solves no region has any more, and makes the next step once the solves there are aren't those drawn.
    private void Step()
    {
        _keptSet.AsSpan().Clear();
        foreach (var region in _wanted.Values)
        {
            for (var k = 0; k < region.Needs.Length; k++)
            {
                if (((region.Mask | region.Mixed) & (1 << k)) != 0 && _kept[region.Needs[k]] is not null)
                {
                    _keptSet[region.Needs[k] / 64] |= 1UL << (region.Needs[k] % 64);
                }
            }
        }

        var (isSame, isStale) = (!_hasRivers || _drawn!.HasItsRivers, false);
        for (var number = 0; number < _kept.Length; number++)
        {
            var isKept = ((_keptSet[number / 64] >> (number % 64)) & 1) != 0;
            if (!isKept)
            {
                _keptCount -= _kept[number] is null ? 0 : 1;
                _kept[number] = null;
            }

            var isDrawn = _drawn!.Holds(number);
            isSame &= isDrawn == isKept;
            isStale |= isDrawn && isKept && _step is not null && !((DrawnGround)_step.After).Holds(number);
        }

        if (isStale)
        {
            // Its region was let go and is wanted again: the step would take ground away that somebody may stand on.
            _step = null;
        }

        if (!isSame && _step is null && _stepping is null && !_keptSet.AsSpan().SequenceEqual(_failedStep))
        {
            // Some tens of milliseconds where many regions change.
            var (coarse, errors) = _hasRivers && !_drawn!.HasItsRivers ? (_coarseGround, _errors) : (null, null);
            _stepping = new StepWork(this, _drawn!, _kept.AsSpan().ToArray(), _keptSet.AsSpan().ToArray(), coarse, errors);
            _stepping.Request = _regions.Layouts.Enqueue(_stepping, 0, GenerationBand.Ground);
        }
    }

    // Of the ground with hills of noise, or of the smooth ground that rivers make their hills on. Near the sea's level those grow with the
    // ground's height, so a change there counts for more than itself. That is left out: on real bodies one point in 44,000 lies over the
    // error, and with a change counted twice Giant Mountains would take up to 40% more Nodes.
    private double[] ErrorsOf(MapShape shape, int octaves = int.MaxValue)
    {
        var limit = default(ChangeLimit);
        foreach (var stage in Stages)
        {
            limit += stage.Limit;
        }

        return shape.LevelErrors(Cut.FineSize, limit.Mixed.Near, limit.Most, octaves);
    }

    private float PriorityOf(in Wanted want) => want.Call == _call ? want.Priority : Lingering;

    // Only the owner thread writes; the others see it when they next ask.
    private void Fail(int number, int what) => Volatile.Write(ref _failed[number], _failed[number] | what);

    // While a region is mixed, its solves stay for what it still lacks.
    private void Keep(Region region)
    {
        foreach (var number in region.Needs)
        {
            if (_solves.TryGetValue(number, out var solve))
            {
                solve.IsNeeded = true;
            }
        }
    }

    private Solve Need(int number, float priority)
    {
        if (!_solves.TryGetValue(number, out var solve))
        {
            _solves.Add(number, solve = new Solve(number));
            solve.Priority = priority;
            solve.IsNeeded = true;
            if (_kept.Length > 0 && _kept[number] is { } kept)
            {
                (solve.Map, solve.State) = (kept, SolveState.There);
            }
            else if (_regions.Cache is null)
            {
                Make(solve);
            }
            else
            {
                solve.State = SolveState.Reading;
                solve.Read = new ReadWork(this, solve);
                solve.Read.Request = _regions.Short.Enqueue(solve.Read, 0);
            }

            return solve;
        }

        // As urgent as the most urgent of the regions that need it.
        var wanted = solve.IsNeeded ? Math.Max(solve.Priority, priority) : priority;
        solve.IsNeeded = true;
        if (wanted != solve.Priority)
        {
            solve.Priority = wanted;
            if (solve.State == SolveState.Making)
            {
                _regions.Solves.SetPriority(solve.Request, wanted);
            }
        }

        return solve;
    }

    private void Make(Solve solve)
    {
        var recipe = new RegionSolveRecipe { Ground = this, Region = solve.Region };
        solve.State = _regions.Solves.Request(recipe, solve.Priority, out var request) ? SolveState.Making : SolveState.Failed;
        solve.Request = request;
        if (solve.State == SolveState.Failed)
        {
            Fail(solve.Region, NoSolve);
        }
    }

    private void Drop(Solve solve)
    {
        if (solve.State == SolveState.Making)
        {
            _regions.Solves.Withdraw(solve.Request);
        }
        else if (solve.State == SolveState.Reading)
        {
            _regions.Short.Cancel(solve.Read!.Request);
        }
    }

    // Beyond the regions kept, those unwanted for longest go. A wanted one never does.
    private void Evict()
    {
        while (_wanted.Count > _regions.Kept && EvictOldest())
        {
        }
    }

    /// <summary>When the region was last wanted that nobody has for longest; null if none may go.</summary>
    internal long? OldestUnwanted() => FindOldest()?.LastWant.At;

    /// <summary>Lets go of that region.</summary>
    /// <returns>Whether there was one.</returns>
    internal bool EvictOldest()
    {
        if (FindOldest() is not { } oldest)
        {
            return false;
        }

        _wanted.Remove(oldest.Number);
        if (_kept.Length == 0)
        {
            // Else the next step of what is drawn says so.
            _small?.Forget(oldest.Number);
        }

        Volatile.Write(ref _surfaces[oldest.Number], null);
        return true;
    }

    private Region? FindOldest()
    {
        Region? oldest = null;
        foreach (var region in _wanted.Values)
        {
            if (region.Mixing is null && _regions.IsLeft(region.LastWant) && (oldest is null || region.LastWant.At < oldest.LastWant.At))
            {
                oldest = region;
            }
        }

        return oldest;
    }

    private enum SolveState
    {
        Reading,
        Making,
        There,
        Failed,
    }

    private sealed class Solve(int region)
    {
        public int Region => region;

        public SolveState State { get; set; }

        public BodyMap? Map { get; set; }

        public GenerationRequest Request { get; set; }

        public ReadWork? Read { get; set; }

        public float Priority { get; set; }

        public bool IsNeeded { get; set; }
    }

    private sealed class Region(int number, int[] needs)
    {
        public int Number => number;

        public int[] Needs => needs;

        /// <summary>By need: who wants it, and how much.</summary>
        public Wanted[] Wants { get; } = new Wanted[needs.Length];

        /// <summary>Which of its needs somebody's Nodes read, now or some seconds ago, a bit each.</summary>
        public int Mask { get; set; }

        /// <summary>Which of them its ground holds.</summary>
        public int Mixed { get; set; }

        /// <summary>Its next ground, while that is being mixed.</summary>
        public MixWork? Mixing { get; set; }

        public (long At, long Call) LastWant { get; set; }

        // Which needs together some Node asks for, and when it last did. A Node reads the regions around it in at most four ways across and four
        // down, so there is room for all.
        private readonly (int Needs, long At)[] _asked = new (int, long)[16];

        /// <summary>Somebody wants a Node that reads all of these.</summary>
        public void Ask(int all, long now)
        {
            var oldest = 0;
            for (var k = 0; k < _asked.Length; k++)
            {
                if (_asked[k].Needs == all || _asked[k].Needs == 0)
                {
                    oldest = k;
                    break;
                }

                oldest = _asked[k].At < _asked[oldest].At ? k : oldest;
            }

            _asked[oldest] = (all, now);
        }

        /// <summary>Whether with these solves a Node's ground can be made that is still wanted and isn't there yet.</summary>
        public bool IsMoreAsked(int there, TimeProvider time, long now, TimeSpan linger)
        {
            foreach (var (all, at) in _asked)
            {
                if (all != 0 && (all & ~there) == 0 && (all & ~Mixed) != 0 && time.GetElapsedTime(at, now) <= linger)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private struct Wanted
    {
        public long At;
        public long Call;
        public float Priority;
    }

    // A body whose laying has begun goes before those that wait, or many would all end late.
    private void LayOut(ShortWork work, float priority)
    {
        if (_stopped)
        {
            return;
        }

        _shaping = work;
        work.Request = _regions.Layouts.Enqueue(work, priority, GenerationBand.Ground);
    }

    private void FindRivers(int slot)
    {
        if (_stopped)
        {
            return;
        }

        var work = _finding[slot] = new RiversWork(this, slot);
        work.Request = _regions.Layouts.Enqueue(work, 1, GenerationBand.Ground);
    }

    // Nothing is drawn then either: callers tell by that that the body can't be had.
    private void FailLayout(Exception failure)
    {
        BodyRegions.LogLayoutFailed(_regions.Logger, failure);
        (_drawn, CantBeLaidOut) = (null, true);
        for (var number = 0; number < Cut.Count; number++)
        {
            Fail(number, NoSolve);
        }
    }

    /// <summary>Lays out what the coarse map gives: some tens of milliseconds.</summary>
    private sealed class ShapeWork(BodyGround ground) : ShortWork
    {
        private BodyGround _ground = ground;
        private MapShape? _shape;
        private MapGround? _coarse;
        private double[] _errors = [];
        private bool _isDone;
        private PlaceClasses? _classes;
        private Exception? _noClasses;

        public override void Land()
        {
            if (Failure is { } failure)
            {
                _ground.FailLayout(failure);
                return;
            }

            if (_noClasses is not null)
            {
                BodyRegions.LogNoClasses(_ground._regions.Logger, _noClasses);
            }

            (_ground._errors, _ground._coarseGround, _ground.Shape, _ground._hasRivers, _ground._classes) = (_errors, _coarse, _shape, _isDone, _classes);
            _ground._drawn = _ground._kept.Length > 0
                ? new DrawnGround(_ground.Cut, _coarse!, _errors, _ground._sea, _ground.Recipe.Radius) { HasItsRivers = _isDone, Classes = _classes }
                : null;
            _ground.LayOut(new WearWork(_ground, null), 1);
        }

        public override void LetGo() => (_ground, _shape, _coarse) = (null!, null, null);

        protected override void Work()
        {
            _shape = new MapShape(_ground.Recipe, _ground.Coarse);
            _coarse = new MapGround(_shape);
            _isDone = RiverField.ShareOf(_ground.Recipe, _ground.Coarse) == 0 && _shape.Young == 0;
            _errors = _ground.ErrorsOf(_shape);
            _classes = PlaceClasses.Of(_ground.Recipe, _ground.Coarse, _shape.Steep, out _noClasses);
        }
    }

    /// <summary>Lays out the rivers and lakes all regions share, a piece at a time, so that no Generation thread is held for long: a
    /// very wet body takes a second.</summary>
    private sealed class WearWork(BodyGround ground, CoarseWear? wear) : ShortWork
    {
        private BodyGround _ground = ground;
        private CoarseWear? _wear = wear;
        private bool _isDone;

        public override void Land()
        {
            if (Failure is OutOfMemoryException failure)
            {
                _ground.FailLayout(failure);
            }
            else if (Failure is not null)
            {
                // As with a stage that fails, plain ground is better than none, and every machine gets the same.
                BodyRegions.LogNoErosion(_ground._regions.Logger, Failure);
                (_ground._isWorn, _ground._hasRivers) = (true, true);
            }
            else if (_isDone)
            {
                (_ground.Wear, _ground._isWorn) = (_wear, true);
                if (!_ground._hasRivers)
                {
                    _ground._isFinding = true;
                    for (var slot = 0; slot < _ground._finding.Length; slot++)
                    {
                        _ground.FindRivers(slot);
                    }
                }
            }
            else
            {
                _ground.LayOut(new WearWork(_ground, _wear), 1);
            }
        }

        public override void LetGo() => (_ground, _wear) = (null!, null);

        protected override void Work()
        {
            _wear ??= CoarseWear.Of(_ground.Recipe, _ground.Coarse, _ground.Shape!);
            _isDone = _wear is null || _wear.Lay(_ground._regions.WaysAtOnce);
        }
    }

    /// <summary>Finds where the large rivers end, a piece at a time beside others of its kind, and the last makes the ground they shape. Solves
    /// don't need it, so it runs beside them.</summary>
    private sealed class RiversWork(BodyGround ground, int slot) : ShortWork
    {
        // Side rivers looked at before it looks at the clock: some two milliseconds.
        private const int AtOnce = 20;

        // How long it goes on: about a Frame, as the next one begins only once this has landed.
        private static readonly TimeSpan Most = TimeSpan.FromMilliseconds(12);

        private BodyGround _ground = ground;
        private MapGround? _coarse;
        private SmallRivers? _small;
        private double[] _errors = [];

        public override void Land()
        {
            _ground._finding[slot] = null;
            if (!_ground._isFinding)
            {
                return;
            }

            if (Failure is OutOfMemoryException failure)
            {
                _ground._isFinding = false;
                _ground.FailLayout(failure);
            }
            else if (Failure is not null)
            {
                BodyRegions.LogNoErosion(_ground._regions.Logger, Failure);
                (_ground._isFinding, _ground._hasRivers) = (false, true);
            }
            else if (_coarse is not null)
            {
                (_ground._isFinding, _ground._coarseGround, _ground._errors, _ground._small, _ground._hasRivers) = (false, _coarse, _errors, _small, true);
            }
            else
            {
                _ground.FindRivers(slot);
            }
        }

        public override void LetGo() => (_ground, _coarse, _small) = (null!, null, null);

        // Those every region holds, where the body asks for water in them.
        private LakeField? LakesOf(BodyWaters? waters) => waters is not null && _ground.Recipe.Lakes.HaveWater
            ? LakeField.Of(_ground.Coarse, waters.Held, new FineGround(_ground.Shape!, BodyGrid.Whole(_ground.Cut.FineSize)), RiverField.SizeOf(_ground.Recipe.Radius, _ground.Cut.FineSize), BodyNature.Of(_ground.Recipe).Lapse)
            : null;

        protected override void Work()
        {
            // Without a share of them no river has a bed. The ground is made all the same, for its mountains.
            var share = RiverField.ShareOf(_ground.Recipe, _ground.Coarse);
            var waters = share == 0 ? null : _ground.Wear?.BodyWaters;
            var time = _ground._regions.Time;
            var began = time.GetTimestamp();
            var isDone = waters is null;
            while (!isDone && time.GetElapsedTime(began) < Most)
            {
                isDone = waters!.Ends.Go(AtOnce);
                if (!isDone)
                {
                    // The next ones may wait for what another thread has in hand.
                    Thread.Yield();
                }
            }

            if (isDone && Interlocked.Exchange(ref _ground._isMade, 1) == 0)
            {
                var field = new RiverField(_ground.Recipe.Seed, _ground.Recipe.Radius, _ground.Cut.FineSize, waters, share, LakesOf(waters));
                _coarse = new MapGround(_ground.Shape!, field, _ground.ErrorsOf(_ground.Shape!, MapGround.SmoothOctaves));
                _errors = _coarse.LevelErrors(_ground.Shape!.Strongest);
                _small = waters is null || !SmallRivers.AreOn(_ground.Recipe, _ground.Coarse.Grid.Count) ? null : new SmallRivers(_ground.Cut, _ground.Shape!, waters, _ground.Recipe);
            }
        }
    }

    /// <summary>Looks for a solve in the Asset Cache.</summary>
    private sealed class ReadWork(BodyGround ground, Solve solve) : ShortWork
    {
        private BodyGround _ground = ground;
        private Solve _solve = solve;
        private BodyMap? _found;

        public override void Land()
        {
            // An entry that doesn't decode is made again.
            if (_found is { } map && map.Grid.Equals(_ground.Cut.SolveGrid(_solve.Region)))
            {
                _ground.Arrive(_solve, map);
            }
            else
            {
                _ground.Make(_solve);
            }
        }

        public override void LetGo() => (_ground, _solve, _found) = (null!, null!, null);

        protected override void Work()
        {
            var solves = _ground._regions.Solves;
            var key = solves.Generator.Key(new RegionSolveRecipe { Ground = _ground, Region = _solve.Region });
            if (_ground._regions.Cache!.TryRead(GenerationScheduler.CacheKey(solves.Generator, key), out var bytes))
            {
                _found = BodyMap.Codec.Read(bytes);
            }
        }
    }

    /// <summary>Mixes a region from the solves there are, and makes its Surface.</summary>
    private sealed class MixWork(BodyGround ground, Region region, BodyMap?[] solves, int mask, GenerationLane lane) : ShortWork
    {
        public GenerationLane Lane => lane;

        private BodyGround _ground = ground;
        private Region _region = region;
        private BodyMap?[] _solves = solves;
        private FineSurface? _surface;

        public override void Land()
        {
            _region.Mixing = null;
            if (Failure is { } failure)
            {
                BodyRegions.LogMixFailed(_ground._regions.Logger, failure, _region.Number);
                _ground.Fail(_region.Number, NoGround);
                return;
            }

            _region.Mixed = mask;
            Volatile.Write(ref _ground._surfaces[_region.Number], _surface);
        }

        public override void LetGo() => (_ground, _region, _solves, _surface) = (null!, null!, [], null);

        protected override void Work()
        {
            var baked = _ground.Cut.Finish(_region.Number, RegionSolveGenerator.Layer, _solves);
            _surface = new FineSurface(baked, _ground._coarseGround!, _ground._small?.Of(_region.Number, _solves, baked, orMore: true), _ground._errors, _ground._sea, _ground.Recipe.Radius, _ground._classes);
        }
    }

    /// <summary>Makes the drawn ground's next step.</summary>
    private sealed class StepWork(BodyGround ground, DrawnGround drawn, BodyMap?[] solves, ulong[] set, MapGround? coarse, double[]? errors) : ShortWork
    {
        private BodyGround _ground = ground;
        private DrawnGround _drawn = drawn;
        private BodyMap?[] _solves = solves;
        private IGroundStep? _step;

        public override void Land()
        {
            _ground._stepping = null;
            _ground._step = _step;
            if (Failure is { } failure)
            {
                BodyRegions.LogStepFailed(_ground._regions.Logger, failure);
                _ground._failedStep = set;
            }
        }

        public override void LetGo() => (_ground, _drawn, _solves, _step) = (null!, null!, [], null);

        protected override void Work() => _step = _drawn.To(_solves, _ground._small, coarse, errors);
    }
}
