using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// Places the forest around the player Node by Node on the Generation pool, nearest first on one scale with the
// terrain, its distance over its reach (ADR 0031): the plan and the Nodes with grass, the forest around
// the player, in the Ground band beside the Surface Chunks they stand on, and the rest in the Placement band. A plan,
// itself a pool request, keeps the Nodes within the reach of the player's place (their trees, shrubs and rocks) and, at most grassNodes, the nearest Nodes within the grass's reach (their grass too);
// each wanted Node's ground and CPU layers build as one pool request into a pooled item; the main thread queues the
// plans and builds, takes what finished and the Nodes to drop with Take, and hands them to the renderer. Every shared
// field is behind _lock, which may be taken before the pool's own lock, never after it. The main thread's side
// allocates nothing once the lists have grown.
internal sealed class ForestStreamer : IDisposable
{
    // Placed Nodes waiting for the main thread, and builds in flight, at most.
    private const int Items = 32;

    // Surface Chunks of 145 KB that the Nodes share (SharedGround), for each Node of the reach while many are wanted, so that none is built twice. Once all
    // has been placed for a while, as few as a walk needs, which has some 20 Nodes placed every 16 m.
    private const int ChunksPerNodeOfReach = 18;
    private const int ChunksAtRest = 160;
    private const int ManyNodes = 100;
    private const int RestFrames = 300;

    // Near Nodes' builds in the Ground band in flight at most, about 0.1 s each: ranked on one scale with the terrain,
    // more of them at once held enough of the Generation pool to make the terrain's completion later (#219).
    private const int GroundBuilds = 3;

    // The plan runs before every Node build, and beside the first Surface Chunks: it is cheap and gates the forest.
    private const float PlanPriority = float.MaxValue;

    private readonly ISurface _surface;
    private readonly SurfaceScatter _scatter;
    private readonly SurfaceScatter? _margin;
    private readonly SurfaceGrass? _grass;
    private readonly double _reach;
    private readonly double _grassReach;
    private readonly int _grassNodes;
    private readonly GenerationLane _lane;
    private readonly SharedGround _shared;
    private readonly object _lock = new();
    private readonly Plan _plan;
    private readonly Item[] _items = new Item[Items];
    private readonly Stack<Item> _free = new(Items);
    private readonly List<Job> _pending = [];
    private readonly List<Item> _cancels = [];

    // Placed Nodes whose grass was refused, offered again each Take until it is taken; still in flight until then.
    private readonly List<Item> _refused = [];
    private readonly List<Drop> _drops = [];
    private readonly Dictionary<NodeId, Entry> _entries = [];
    private StreamingRequest _planRequest;
    private double3 _eye;
    private double3 _planned;
    private bool _moved;
    private bool _planning;
    private bool _started;
    private bool _stopping;
    private int _inFlight;
    private int _restedFrames;
    private readonly int _mostChunks;

    // Of those, the builds in the Ground band (GroundBuilds).
    private int _groundInFlight;

    // grassNodes: the Nodes with grass at once at most, the nearest within grassReach: as many as the renderer has field
    // slots, so every one the plan wants finds a slot once those dropped before it are free (#296).
    // grass and margin: the Grass Field's Generator output and the Scatter with its margin, which a Node with grass is
    // placed again with to build its field; null for no fields.
    public ForestStreamer(ISurface surface, SurfaceScatter scatter, double reach, double grassReach, GenerationPool pool, int grassNodes, SurfaceGrass? grass = null, SurfaceScatter? margin = null)
    {
        _surface = surface;
        _scatter = scatter;
        _grass = grass;
        _margin = margin;
        _reach = reach;
        _grassReach = grassReach;
        _grassNodes = grassNodes;
        _lane = pool.AddLane(GenerationBand.Placement);
        _mostChunks = Math.Max(ChunksAtRest, (int)(ChunksPerNodeOfReach * reach / NodeSide(surface, scatter)));
        _shared = new SharedGround(ChunksAtRest);
        _plan = new Plan(this);
        for (var i = 0; i < Items; i++)
        {
            _items[i] = new Item(this, scatter);
            _free.Push(_items[i]);
        }
    }

    // A placed Node for the main thread: what was asked of it, its ground and its placed chunk. Pooled; a pool request
    // while it builds.
    public sealed class Item(ForestStreamer owner, SurfaceScatter scatter) : IStreamingWork
    {
        public readonly ScatterGround Ground = new(owner._shared);
        public readonly ScatterChunk Chunk = new(scatter);

        // With grass: the Node placed again with the margin, and its Grass Field built from it.
        public readonly ScatterChunk? MarginChunk = owner._margin is null ? null : new(owner._margin);
        public readonly GrassField? Field = owner._grass is null ? null : new();
        internal Job? Job;
        internal StreamingRequest Request;

        public NodeId Node => Job!.Node;

        // Whether its CPU layers are to be placed, or only its grass on a Node whose CPU layers already are.
        public bool Cpu => Job!.Cpu;

        // Whether its grass is to be placed.
        public bool Grass => Job!.Grass;

        public void Read()
        {
        }

        public void Decode()
        {
            Ground.Build(owner._surface, Node);
            owner._scatter.Place(Ground, Chunk);
            if (Grass && owner._grass is { } grass && MarginChunk is not null && Field is not null)
            {
                owner._margin!.Place(Ground, MarginChunk);
                grass.Build(Ground, MarginChunk, Field);
            }
            else
            {
                // Only grass reads it again, when it is taken.
                Ground.Release();
            }
        }

        // Its build was cancelled: the item goes back to the free stack, on whichever thread the cancel landed.
        public void Cancelled()
        {
            Ground.Release();
            lock (owner._lock)
            {
                owner._groundInFlight -= Job is { Grass: true } ? 1 : 0;
                Job = null;
                owner._inFlight--;
                owner._free.Push(this);
            }
        }
    }

    // A Node the plan wants built: made by the plan, cancelled by it, or done once its item is taken.
    internal sealed class Job
    {
        public NodeId Node;
        public double Distance;
        public bool Cpu;
        public bool Grass;
        public bool Cancelled;
        public Entry? Entry;
        public Item? Item;
    }

    // A Node to drop: its CPU layers, its grass, or both.
    public readonly record struct Drop(NodeId Node, bool Cpu, bool Grass);

    // The Nodes waiting or building, and every Node placed and not dropped.
    public int Wanted
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    // Whether every wanted Node has been placed and taken.
    public bool IsSettled
    {
        get
        {
            lock (_lock)
            {
                return !_moved && !_planning && _pending.Count == 0 && _inFlight == 0 && _drops.Count == 0 && _entries.Count > 0;
            }
        }
    }

    // Whether every wanted Node whose centre lies within metres of the player's place, by the last plan, has its CPU
    // layers placed and taken. A grass-only rebuild of a placed Node keeps it placed.
    public bool IsPlacedWithin(double metres)
    {
        lock (_lock)
        {
            if (_entries.Count == 0)
            {
                return false;
            }

            foreach (var entry in _entries.Values)
            {
                if (entry.Distance <= metres && !entry.Cpu)
                {
                    return false;
                }
            }

            return true;
        }
    }

    public void Start(double3 eye)
    {
        lock (_lock)
        {
            _eye = eye / eye.Length();
            _moved = true;
            _started = true;
            PlanIfMoved();
        }
    }

    // The player's place now, a direction from the body's centre. The plan runs again once it moved 16 m.
    public void Look(double3 eye)
    {
        lock (_lock)
        {
            _eye = eye / eye.Length();
            if (!_moved && Angle(_eye, _planned) * _surface.Radius > 16)
            {
                _moved = true;
            }

            PlanIfMoved();
        }
    }

    // On the main thread: every Node to drop, then up to most placed Nodes, each
    // given to place before its item is reused, then queues the nearest wanted Nodes while items are free. A Node
    // dropped while it was building is never given. place returns whether the Node's grass was taken, true for a Node
    // without: the renderer refuses it while the slots of Nodes just dropped are not free yet, and the item is then kept and
    // given again, for its grass alone, so the forest settles only once it stands.
    public void Take(int most, Action<Drop> drop, Func<Item, bool> place)
    {
        lock (_lock)
        {
            if (!_started || _stopping)
            {
                return;
            }

            foreach (var item in _cancels)
            {
                _lane.Cancel(item.Request);
            }

            _cancels.Clear();
            foreach (var d in _drops)
            {
                drop(d);
            }

            _drops.Clear();
            var n = 0;
            for (var i = 0; i < _refused.Count && n < most; n++)
            {
                if (Give(_refused[i], place))
                {
                    _refused.RemoveAt(i);
                }
                else
                {
                    i++;
                }
            }

            while (n < most && _lane.TryTakeFinished(out var request, out var work))
            {
                _lane.Release(request);
                if (work is Plan)
                {
                    _planning = false;
                    MoveQueued();
                    PlanIfMoved();
                    continue;
                }

                var item = (Item)work;
                if (!Give(item, place))
                {
                    _refused.Add(item);
                }

                n++;
            }

            if (_pending.Count > ManyNodes)
            {
                _shared.Chunks = _mostChunks;
            }

            // Nearest last in the pending list: a free item takes the nearest wanted Node. Near Nodes, which come first,
            // wait while GroundBuilds of them build.
            while (_pending.Count > 0 && _free.Count > 0 && !(_pending[^1].Grass && _groundInFlight >= GroundBuilds))
            {
                var item = _free.Pop();
                var job = _pending[^1];
                _pending.RemoveAt(_pending.Count - 1);
                item.Job = job;
                job.Item = item;
                _inFlight++;
                _groundInFlight += job.Grass ? 1 : 0;
                item.Request = _lane.Enqueue(item, Priority(job), job.Grass ? GenerationBand.Ground : GenerationBand.Placement);
            }

            _restedFrames = _inFlight == 0 && _pending.Count == 0 ? _restedFrames + 1 : 0;
            if (_restedFrames == RestFrames)
            {
                _shared.Chunks = ChunksAtRest;
            }
        }
    }

    // Under the lock: gives a finished item to place, unless its Node was dropped or planned anew, and frees it. False
    // when its grass was refused: the item stays in use, with its CPU layers placed.
    private bool Give(Item item, Func<Item, bool> place)
    {
        var job = item.Job!;
        if (!job.Cancelled)
        {
            var taken = place(item);
            var entry = job.Entry!;
            entry.Cpu |= job.Cpu;
            if (job.Grass && !taken)
            {
                job.Cpu = false;
                return false;
            }

            entry.Building = null;
            entry.Grass |= job.Grass;
        }

        item.Ground.Release();
        job.Item = null;
        item.Job = null;
        _inFlight--;
        _groundInFlight -= job.Grass ? 1 : 0;
        _free.Push(item);
        return true;
    }

    // A Scatter Node's side at the equator of a cube face, in metres.
    public static double NodeSide(ISurface ground, SurfaceScatter scatter) => 2 * ground.Radius * Math.PI / (4 << scatter.Level);

    // Cancels every queued plan and build; one running ends on its own and is never given.
    public void Dispose()
    {
        lock (_lock)
        {
            _stopping = true;
            if (_planning)
            {
                _lane.Cancel(_planRequest);
            }

            foreach (var item in _items)
            {
                if (item.Job is not null)
                {
                    _lane.Cancel(item.Request);
                }
            }
        }

        _lane.Dispose();
    }

    // Under the lock: queues a plan when the player moved and none is in flight.
    private void PlanIfMoved()
    {
        if (_started && _moved && !_planning && !_stopping)
        {
            _planning = true;
            _planRequest = _lane.Enqueue(_plan, PlanPriority, GenerationBand.Ground);
        }
    }

    // A build's priority: its Node's distance over a reach, negated, as the terrain's Surface Chunks take their distance
    // over their level's reach. Nodes with grass, in the Ground band, use the grass's reach, the near forest's, so a Node 100 m
    // away runs beside the Surface Chunks needed there; the others, in the Placement band, the forest's.
    private float Priority(Job job) => -(float)(job.Distance / (job.Grass ? _grassReach : _reach));

    // After a plan: builds still queued move to their Nodes' new distances.
    private void MoveQueued()
    {
        foreach (var item in _items)
        {
            if (item.Job is { } job)
            {
                _lane.SetPriority(item.Request, Priority(job));
            }
        }
    }

    // The plan, on a Generation thread: the Nodes within reach by a walk over neighbours from the player's Node, then
    // what to build, what to drop and the order to build in.
    private sealed class Plan(ForestStreamer owner) : IStreamingWork
    {
        private readonly Dictionary<NodeId, double> _wanted = [];
        private readonly Queue<NodeId> _queue = new();
        private readonly List<NodeId> _removed = [];
        private readonly List<double> _near = [];

        public void Read()
        {
        }

        public void Decode()
        {
            double3 eye;
            lock (owner._lock)
            {
                if (owner._stopping)
                {
                    return;
                }

                eye = owner._eye;
                owner._planned = eye;
                owner._moved = false;
            }

            var scatter = owner._scatter;
            var reach = owner._reach;

            // Every Node whose centre lies within the reach, as a walk over neighbours that stops past it.
            _wanted.Clear();
            _queue.Clear();
            var start = CubeSphere.NodeAt(eye, scatter.Level);
            _wanted[start] = owner.Distance(eye, start);
            _queue.Enqueue(start);
            var margin = 2 * owner._surface.Radius * Math.PI / (4 << scatter.Level);
            while (_queue.TryDequeue(out var node))
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if ((dx | dy) == 0 || !ScatterGround.TryGetNeighbour(node, dx, dy, out var next) || _wanted.ContainsKey(next))
                        {
                            continue;
                        }

                        var distance = owner.Distance(eye, next);
                        if (distance <= reach + margin)
                        {
                            _wanted[next] = distance;
                            _queue.Enqueue(next);
                        }
                    }
                }
            }

            lock (owner._lock)
            {
                if (!owner._stopping)
                {
                    Apply();
                }
            }
        }

        public void Cancelled()
        {
        }

        // Under the owner's lock: drop what is out of reach, cancel what is building there or with the wrong grass (a
        // build without grass on a Node now near enough for it would never get it), forget grass beyond its reach, then
        // want what is in reach and not yet placed or building. Where more than grassNodes Nodes lie within the grass's
        // reach, the reach ends just short of the first one past them.
        private void Apply()
        {
            var entries = owner._entries;
            var reach = owner._reach;
            var grassReach = owner._grassReach;
            _near.Clear();
            foreach (var distance in _wanted.Values)
            {
                if (distance <= grassReach)
                {
                    _near.Add(distance);
                }
            }

            if (_near.Count > owner._grassNodes)
            {
                _near.Sort();
                grassReach = Math.BitDecrement(_near[owner._grassNodes]);
            }

            _removed.Clear();
            foreach (var (node, entry) in entries)
            {
                var keep = _wanted.TryGetValue(node, out var distance) && distance <= reach;
                var grass = keep && distance <= grassReach;
                if (entry.Building is { } building && (!keep || building.Grass != grass))
                {
                    building.Cancelled = true;
                    owner._pending.Remove(building);
                    if (building.Item is { } item)
                    {
                        owner._cancels.Add(item);
                    }

                    entry.Building = null;
                }

                if (!keep)
                {
                    if (entry.Cpu || entry.Grass)
                    {
                        owner._drops.Add(new Drop(node, entry.Cpu, entry.Grass));
                    }

                    _removed.Add(node);
                }
                else if (entry.Grass && !grass)
                {
                    owner._drops.Add(new Drop(node, Cpu: false, Grass: true));
                    entry.Grass = false;
                }
            }

            foreach (var node in _removed)
            {
                entries.Remove(node);
            }

            foreach (var (node, distance) in _wanted)
            {
                if (distance > reach)
                {
                    continue;
                }

                if (!entries.TryGetValue(node, out var entry))
                {
                    entry = new Entry();
                    entries.Add(node, entry);
                }

                entry.Distance = distance;

                var grass = distance <= grassReach;
                if (entry.Building is not null || (entry.Cpu && (entry.Grass || !grass)))
                {
                    if (entry.Building is { } building)
                    {
                        building.Distance = distance;
                    }

                    continue;
                }

                var job = new Job { Node = node, Distance = distance, Cpu = !entry.Cpu, Grass = grass, Entry = entry };
                entry.Building = job;
                owner._pending.Add(job);
            }

            // Nearest last, so the main thread takes from the end.
            owner._pending.Sort(static (a, b) => b.Distance.CompareTo(a.Distance));
        }
    }

    private double Distance(double3 eye, NodeId node)
    {
        var side = 1 << node.Level;
        var centre = CubeSphere.Direction(node.Face, (node.X + 0.5) / side, (node.Y + 0.5) / side);
        return Angle(eye, centre) * _surface.Radius;
    }

    private static double Angle(double3 a, double3 b)
    {
        var dot = double3.Dot(a, b) / (a.Length() * b.Length());
        return Math.Acos(Math.Clamp(dot, -1, 1));
    }

    // What one Node has: its CPU layers placed, its grass placed, and its build in progress.
    internal sealed class Entry
    {
        // Its centre's distance from the player's place at the last plan, in metres along the ground.
        public double Distance;
        public bool Cpu;
        public bool Grass;
        public Job? Building;
    }
}
