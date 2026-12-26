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
/// never changes.
/// </remarks>
public sealed class BodyGround : IExactGround
{
    private readonly BodyRegions _regions;
    private readonly Dictionary<int, Solve> _solves = [];
    private readonly Dictionary<int, Region> _wanted = [];
    private readonly FineSurface?[] _surfaces;

    // By region: 1 once its solve can't be made.
    private readonly int[] _failed;
    private readonly LiquidSample _sea;
    private readonly ShapeWork _shaping;
    private double[] _errors = [];
    private long _call;
    private bool _stopped;

    internal BodyGround(BodyRegions regions, in BodyRecipe recipe, BodyMap coarse, UInt128 key, RegionStageWork[] stages)
    {
        _regions = regions;
        Recipe = recipe;
        Coarse = coarse;
        CoarseKey = key;
        Stages = stages;
        Cut = new BakeRegions(coarse.Grid.Size);
        _surfaces = new FineSurface?[Cut.Count];
        _failed = new int[Cut.Count];
        _sea = BodyNature.Of(recipe).OceanShare is 0 ? LiquidSample.None : new LiquidSample(LiquidKind.Water, 0);
        _shaping = new ShapeWork(this);
        _shaping.Request = regions.Short.Enqueue(_shaping, 0);
    }

    /// <summary>What the body is made from.</summary>
    public BodyRecipe Recipe { get; }

    /// <inheritdoc/>
    /// <remarks>A Bake Region's: a sixty-fourth of a cube face.</remarks>
    public int CoarsestLevel => Cut.NodeOf(0).Level;

    internal BodyMap Coarse { get; }

    internal UInt128 CoarseKey { get; }

    internal RegionStageWork[] Stages { get; }

    internal BakeRegions Cut { get; }

    /// <summary>What the coarse map gives to all ground; null until a worker has laid it out.</summary>
    internal MapShape? Shape { get; private set; }

    /// <summary>Solves whose maps are held just now, for tests and reports.</summary>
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

    /// <summary>Regions with ground, for tests and reports.</summary>
    internal int RegionsHeld => _surfaces.Count(surface => surface is not null);

    /// <summary>Says which Nodes are needed. Call it each Frame or Tick with all of them: what isn't named for some seconds
    /// is no longer made, and what is there already costs nothing.</summary>
    /// <param name="nodes">The Nodes with their priorities, higher first; Nodes larger than <see cref="CoarsestLevel"/>'s are
    /// passed over, as they are never exact.</param>
    /// <exception cref="ArgumentOutOfRangeException">A priority isn't a finite number.</exception>
    [HotPath]
    public void Want(ReadOnlySpan<GroundWant> nodes)
    {
        ObjectDisposedException.ThrowIf(_stopped, this);
        var now = _regions.Time.GetTimestamp();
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
            region.WantedAt = now;
            region.Priority = region.Call == _call ? Math.Max(region.Priority, priority) : priority;
            region.Call = _call;
            var count = Cut.Needs(node, needed);
            for (var k = 0; k < count; k++)
            {
                region.Mask |= 1 << region.Needs.AsSpan().IndexOf(needed[k]);
            }
        }
    }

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

        Span<int> needed = stackalloc int[BakeRegions.MostNeeded];
        var count = Cut.Needs(node, needed);
        for (var k = 0; k < count; k++)
        {
            if (Volatile.Read(ref _failed[needed[k]]) != 0)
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
        return ground is not null;
    }

    // What names a solve besides its region (RegionSolveRecipe): the coarse map, what MapShape reads of the Recipe, the stages.
    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(CoarseKey);
        writer.Write(Recipe.Seed);
        writer.Write(Recipe.Radius);
        writer.Write(BodyNature.Of(Recipe).OceanShare);
        foreach (var stage in Stages)
        {
            writer.Write(stage.Stage.Id);
            writer.Write(stage.Stage.Version);
            stage.Write(ref writer);
        }
    }

    /// <summary>A solve arrived.</summary>
    internal void Land(int region, BodyMap map)
    {
        if (_solves.TryGetValue(region, out var solve))
        {
            (solve.Map, solve.State) = (map, SolveState.There);
        }
    }

    /// <summary>Starts what is wanted, mixes what has arrived, and lets go of the rest.</summary>
    internal void Advance(long now)
    {
        if (Shape is null)
        {
            return;
        }

        foreach (var solve in _solves.Values)
        {
            solve.IsNeeded = false;
        }

        foreach (var region in _wanted.Values)
        {
            if (_regions.Time.GetElapsedTime(region.WantedAt, now) <= _regions.Linger && !region.IsMixing)
            {
                Advance(region);
            }
            else if (region.IsMixing)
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
                // Taking the request back forgets the failure there; here it is kept, as the same would fail again.
                _regions.Solves.Withdraw(solve.Request);
                solve.State = SolveState.Failed;
                Volatile.Write(ref _failed[number], 1);
            }
        }

        Evict(now);
    }

    internal void Stop()
    {
        _stopped = true;
        _regions.Short.Cancel(_shaping.Request);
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

    // One wanted region: asks for the solves it lacks, and mixes once more of them are there than in its ground.
    private void Advance(Region region)
    {
        var (there, open) = (0, false);
        for (var k = 0; k < region.Needs.Length; k++)
        {
            var bit = 1 << k;
            if ((region.Mask & bit) == 0 || Volatile.Read(ref _failed[region.Needs[k]]) != 0)
            {
                continue;
            }

            open |= (region.Mixed & bit) == 0;
        }

        if (!open)
        {
            return;
        }

        for (var k = 0; k < region.Needs.Length; k++)
        {
            var bit = 1 << k;
            if ((region.Mask & bit) == 0 || Volatile.Read(ref _failed[region.Needs[k]]) != 0)
            {
                continue;
            }

            var solve = Need(region.Needs[k], region.Priority);
            there |= solve.State == SolveState.There ? bit : 0;
        }

        if (there != region.Mixed && (there & region.Mixed) == region.Mixed)
        {
            var maps = new BodyMap?[region.Needs.Length];
            for (var k = 0; k < maps.Length; k++)
            {
                maps[k] = (there & (1 << k)) != 0 ? _solves[region.Needs[k]].Map : null;
            }

            region.IsMixing = true;
            var mixing = new MixWork(this, region, maps, there);
            mixing.Request = _regions.Short.Enqueue(mixing, region.Priority);
        }
    }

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
            if (_regions.Cache is null)
            {
                Make(solve);
            }
            else
            {
                solve.State = SolveState.Reading;
                solve.Read = new ReadWork(this, solve);
                solve.Read.Request = _regions.Short.Enqueue(solve.Read, priority);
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
            Volatile.Write(ref _failed[solve.Region], 1);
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
    private void Evict(long now)
    {
        while (_wanted.Count > _regions.Kept)
        {
            Region? oldest = null;
            foreach (var region in _wanted.Values)
            {
                if (!region.IsMixing && _regions.Time.GetElapsedTime(region.WantedAt, now) > _regions.Linger && (oldest is null || region.WantedAt < oldest.WantedAt))
                {
                    oldest = region;
                }
            }

            if (oldest is null)
            {
                return;
            }

            _wanted.Remove(oldest.Number);
            Volatile.Write(ref _surfaces[oldest.Number], null);
        }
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

        /// <summary>Which of its needs somebody's Nodes read, a bit each.</summary>
        public int Mask { get; set; }

        /// <summary>Which of them its ground holds.</summary>
        public int Mixed { get; set; }

        public bool IsMixing { get; set; }

        public float Priority { get; set; }

        public long WantedAt { get; set; }

        public long Call { get; set; }
    }

    /// <summary>Lays out what the coarse map gives: some tens of milliseconds.</summary>
    private sealed class ShapeWork(BodyGround ground) : ShortWork
    {
        private MapShape? _shape;
        private double[] _errors = [];

        public override void Land()
        {
            if (Failure is { } failure)
            {
                throw new InvalidOperationException("A body's coarse map can't give ground.", failure);
            }

            (ground._errors, ground.Shape) = (_errors, _shape);
        }

        protected override void Work()
        {
            _shape = new MapShape(ground.Recipe, ground.Coarse);
            _errors = _shape.LevelErrors(RegionHeightStage.Held);
        }
    }

    /// <summary>Looks for a solve in the Asset Cache.</summary>
    private sealed class ReadWork(BodyGround ground, Solve solve) : ShortWork
    {
        private BodyMap? _found;

        public override void Land()
        {
            // An entry that doesn't decode is made again.
            if (_found is { } map && map.Grid.Equals(ground.Cut.SolveGrid(solve.Region)))
            {
                (solve.Map, solve.State) = (map, SolveState.There);
            }
            else
            {
                ground.Make(solve);
            }
        }

        protected override void Work()
        {
            var solves = ground._regions.Solves;
            var key = solves.Generator.Key(new RegionSolveRecipe { Ground = ground, Region = solve.Region });
            if (ground._regions.Cache!.TryRead(GenerationScheduler.CacheKey(solves.Generator, key), out var bytes))
            {
                _found = BodyMap.Codec.Read(bytes);
            }
        }
    }

    /// <summary>Mixes a region from the solves there are, and makes its Surface.</summary>
    private sealed class MixWork(BodyGround ground, Region region, BodyMap?[] solves, int mask) : ShortWork
    {
        private FineSurface? _surface;

        public override void Land()
        {
            region.IsMixing = false;
            if (Failure is { } failure)
            {
                throw new InvalidOperationException($"Bake Region {region.Number} can't be mixed from its solves.", failure);
            }

            if (ground._stopped)
            {
                return;
            }

            region.Mixed = mask;
            Volatile.Write(ref ground._surfaces[region.Number], _surface);
        }

        protected override void Work()
        {
            var baked = ground.Cut.Finish(region.Number, HeightStage.Layer, solves);
            _surface = new FineSurface(baked, ground.Shape!, ground._errors, ground._sea, ground.Recipe.Radius);
        }
    }
}
