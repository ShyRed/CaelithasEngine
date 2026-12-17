using Brutal.Numerics;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// Places the forest around the player Node by Node on worker threads, nearest first. A planner thread keeps the Nodes
// within the reach of the player's place (their trees, shrubs and rocks) and the nearer Nodes within the grass's reach
// (their grass too); builder threads build each wanted Node's ground and place its CPU layers; the main thread takes
// the placed Nodes and the Nodes to drop with Take and hands them to the renderer. Every shared field is behind _lock.
// The main thread's side allocates nothing once the lists have grown.
internal sealed class ForestStreamer : IDisposable
{
    // Placed Nodes waiting for the main thread, and builds in progress, at most: each holds a ground of about 1.3 MB.
    private const int Items = 32;

    private readonly ISurface _surface;
    private readonly SurfaceScatter _scatter;
    private readonly double _reach;
    private readonly double _grassReach;
    private readonly object _lock = new();
    private readonly Thread _planner;
    private readonly Thread[] _builders;
    private readonly Stack<Item> _free = new(Items);
    private readonly List<Job> _pending = [];
    private readonly Queue<Item> _done = new(Items);
    private readonly List<Drop> _drops = [];
    private readonly Dictionary<NodeId, Entry> _entries = [];
    private double3 _eye;
    private double3 _planned;
    private bool _moved;
    private bool _stopping;
    private int _building;

    public ForestStreamer(ISurface surface, SurfaceScatter scatter, double reach, double grassReach, int builders)
    {
        _surface = surface;
        _scatter = scatter;
        _reach = reach;
        _grassReach = grassReach;
        for (var i = 0; i < Items; i++)
        {
            _free.Push(new Item(scatter));
        }

        _planner = new Thread(Plan) { IsBackground = true, Name = "Forest planner", Priority = ThreadPriority.BelowNormal };
        _builders = new Thread[builders];
        for (var i = 0; i < builders; i++)
        {
            _builders[i] = new Thread(Build) { IsBackground = true, Name = "Forest builder", Priority = ThreadPriority.BelowNormal };
        }
    }

    // A placed Node for the main thread: what was asked of it, its ground and its placed chunk. Pooled.
    public sealed class Item(SurfaceScatter scatter)
    {
        public readonly ScatterGround Ground = new();
        public readonly ScatterChunk Chunk = new(scatter);
        internal Job? Job;

        public NodeId Node => Job!.Node;

        // Whether its CPU layers are to be placed, or only its grass on a Node whose CPU layers already are.
        public bool Cpu => Job!.Cpu;

        // Whether its grass is to be placed.
        public bool Grass => Job!.Grass;
    }

    // A Node the planner wants built: made by the planner, cancelled by it, or done once its item is taken.
    internal sealed class Job
    {
        public NodeId Node;
        public double Distance;
        public bool Cpu;
        public bool Grass;
        public bool Cancelled;
        public Entry? Entry;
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
                return !_moved && _pending.Count == 0 && _building == 0 && _done.Count == 0 && _drops.Count == 0 && _entries.Count > 0;
            }
        }
    }

    public void Start(double3 eye)
    {
        _eye = eye / eye.Length();
        _moved = true;
        _planner.Start();
        foreach (var builder in _builders)
        {
            builder.Start();
        }
    }

    // The player's place now, a direction from the body's centre. The planner plans again once it moved 16 m.
    public void Look(double3 eye)
    {
        lock (_lock)
        {
            _eye = eye / eye.Length();
            if (!_moved && Angle(_eye, _planned) * _surface.Radius > 16)
            {
                _moved = true;
                Monitor.PulseAll(_lock);
            }
        }
    }

    // On the main thread: every Node to drop, then up to most placed Nodes, each given to place before its item is
    // reused. A Node dropped while it was building is never given.
    public void Take(int most, Action<Drop> drop, Action<Item> place)
    {
        lock (_lock)
        {
            foreach (var d in _drops)
            {
                drop(d);
            }

            _drops.Clear();
            for (var n = 0; n < most && _done.TryDequeue(out var item); n++)
            {
                var job = item.Job!;
                if (!job.Cancelled)
                {
                    place(item);
                    var entry = job.Entry!;
                    entry.Building = null;
                    entry.Cpu |= job.Cpu;
                    entry.Grass |= job.Grass;
                }

                item.Job = null;
                _free.Push(item);
            }

            Monitor.PulseAll(_lock);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _stopping = true;
            Monitor.PulseAll(_lock);
        }

        if (_planner.IsAlive)
        {
            _planner.Join();
        }

        foreach (var builder in _builders)
        {
            if (builder.IsAlive)
            {
                builder.Join();
            }
        }
    }

    // The planner: each time the player moved, the Nodes within reach by a walk over neighbours from the player's Node,
    // then what to build, what to drop and the order to build in.
    private void Plan()
    {
        var wanted = new Dictionary<NodeId, double>();
        var queue = new Queue<NodeId>();
        var removed = new List<NodeId>();
        while (true)
        {
            double3 eye;
            lock (_lock)
            {
                while (!_moved && !_stopping)
                {
                    Monitor.Wait(_lock);
                }

                if (_stopping)
                {
                    return;
                }

                eye = _eye;
                _planned = eye;
                _moved = false;
            }

            // Every Node whose centre lies within the reach, as a walk over neighbours that stops past it.
            wanted.Clear();
            queue.Clear();
            var start = CubeSphere.NodeAt(eye, _scatter.Level);
            wanted[start] = Distance(eye, start);
            queue.Enqueue(start);
            var margin = 2 * _surface.Radius * Math.PI / (4 << _scatter.Level);
            while (queue.TryDequeue(out var node))
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if ((dx | dy) == 0 || !ScatterGround.TryGetNeighbour(node, dx, dy, out var next) || wanted.ContainsKey(next))
                        {
                            continue;
                        }

                        var distance = Distance(eye, next);
                        if (distance <= _reach + margin)
                        {
                            wanted[next] = distance;
                            queue.Enqueue(next);
                        }
                    }
                }
            }

            lock (_lock)
            {
                // Drop what is out of reach, cancel what is building there or with the wrong grass (a build without grass
                // on a Node now near enough for it would never get it), and forget grass beyond its reach.
                removed.Clear();
                foreach (var (node, entry) in _entries)
                {
                    var keep = wanted.TryGetValue(node, out var distance) && distance <= _reach;
                    var grass = keep && distance <= _grassReach;
                    if (entry.Building is { } building && (!keep || building.Grass != grass))
                    {
                        building.Cancelled = true;
                        _pending.Remove(building);
                        entry.Building = null;
                    }

                    if (!keep)
                    {
                        if (entry.Cpu || entry.Grass)
                        {
                            _drops.Add(new Drop(node, entry.Cpu, entry.Grass));
                        }

                        removed.Add(node);
                    }
                    else if (entry.Grass && !grass)
                    {
                        _drops.Add(new Drop(node, Cpu: false, Grass: true));
                        entry.Grass = false;
                    }
                }

                foreach (var node in removed)
                {
                    _entries.Remove(node);
                }

                // Build what is wanted and not yet placed or building: a whole Node, or its grass once it is near.
                foreach (var (node, distance) in wanted)
                {
                    if (distance > _reach)
                    {
                        continue;
                    }

                    if (!_entries.TryGetValue(node, out var entry))
                    {
                        entry = new Entry();
                        _entries.Add(node, entry);
                    }

                    var grass = distance <= _grassReach;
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
                    _pending.Add(job);
                }

                // Nearest last, so builders take from the end.
                _pending.Sort(static (a, b) => b.Distance.CompareTo(a.Distance));
                Monitor.PulseAll(_lock);
            }
        }
    }

    // A builder: the nearest pending Node, once an item is free to build it into.
    private void Build()
    {
        while (true)
        {
            Item into;
            lock (_lock)
            {
                while (!_stopping && (_pending.Count == 0 || _free.Count == 0))
                {
                    Monitor.Wait(_lock);
                }

                if (_stopping)
                {
                    return;
                }

                into = _free.Pop();
                into.Job = _pending[^1];
                _pending.RemoveAt(_pending.Count - 1);
                _building++;
            }

            into.Ground.Build(_surface, into.Node);
            _scatter.Place(into.Ground, into.Chunk);
            lock (_lock)
            {
                _building--;
                _done.Enqueue(into);
            }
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
        public bool Cpu;
        public bool Grass;
        public Job? Building;
    }
}
