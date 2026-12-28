using System.Collections.Immutable;
using System.Runtime.ExceptionServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Bodies;

// Places a body's Scatters (BodyLook.Scatter) around the first View and draws them. Owned by the main thread; Nodes are placed and
// shapes made on the Generation pool.
internal sealed class BodyScatterPlacer : IDisposable
{
    // Nodes a Frame hands to the renderer at most.
    private const int NodesPerFrame = 4;

    // Frames between looks for Nodes whose exact ground has come.
    private const int WaitFrames = 15;

    private readonly Renderer _renderer;
    private readonly GenerationLane _lane;
    private readonly List<Mesh> _meshes = [];
    private readonly List<Layer> _layers = [];
    private int _shapesToCome;

    public BodyScatterPlacer(Renderer renderer, GenerationPool pool, IExactGround ground, UniversePosition centre, ImmutableArray<BodyScatter> scatters)
    {
        _renderer = renderer;
        (Ground, Scatters) = (ground, scatters);
        _lane = pool.AddLane(GenerationBand.Placement);
        try
        {
            foreach (var scatter in scatters)
            {
                scatter.Validate();
                var made = new ScatterGenerator().Generate(new ScatterRecipe(scatter.Seed, ground.Radius, scatter.Layers), new GenContext(new GenScratch(0)));
                var variants = new ScatterVariant[scatter.Layers.Length * scatter.Shapes.Length];
                for (var v = 0; v < variants.Length; v++)
                {
                    var shape = scatter.Shapes[v % scatter.Shapes.Length];
                    variants[v] = new ScatterVariant(shape.Species, shape.Kind);
                }

                _layers.Add(new Layer(ground, made, renderer.AddScatter(made, centre, variants), scatter));
            }

            foreach (var shape in scatters.SelectMany(scatter => scatter.Shapes).Distinct(ReferenceEqualityComparer.Instance).Cast<BodyScatterShape>())
            {
                _shapesToCome++;
                _lane.Enqueue(new Making(shape), float.MaxValue);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public IExactGround Ground { get; }

    public ImmutableArray<BodyScatter> Scatters { get; }

    // Whether every instance in reach is placed and drawn. Nodes whose ground can't be made count as done.
    public bool IsSettled
    {
        get
        {
            foreach (var layer in _layers)
            {
                if (!layer.IsSettled)
                {
                    return false;
                }
            }

            return _shapesToCome == 0;
        }
    }

    public long Instances
    {
        get
        {
            var all = 0L;
            foreach (var layer in _layers)
            {
                all += layer.Drawn.Instances;
            }

            return all;
        }
    }

    // Once a Frame, before the renderer draws; eye from the body's centre, in its own axes.
    public void Advance(double3 eye)
    {
        for (var n = 0; n < NodesPerFrame && _lane.TryTakeFinished(out var request, out var work); n++)
        {
            _lane.Release(request);
            if (work is Making making)
            {
                Take(making);
            }
            else
            {
                var item = (Item)work;
                item.Owner.Take(item);
            }
        }

        foreach (var layer in _layers)
        {
            layer.Advance(eye, _lane);
        }
    }

    public void Dispose()
    {
        _lane.Dispose();
        foreach (var layer in _layers)
        {
            _renderer.RemoveScatter(layer.Drawn);
        }

        foreach (var mesh in _meshes)
        {
            mesh.Dispose();
        }
    }

    private void Take(Making making)
    {
        _shapesToCome--;
        making.Failure?.Throw();
        var mesh = _renderer.CreateMesh(making.Made!, making.Shape.Materials.AsSpan(), making.Shape.Kind);
        _meshes.Add(mesh);
        foreach (var layer in _layers)
        {
            var shapes = layer.Scatter.Shapes;
            for (var v = 0; v < layer.Drawn.Variants; v++)
            {
                if (ReferenceEquals(shapes[v % shapes.Length], making.Shape))
                {
                    layer.Drawn.SetVariant(v, mesh);
                }
            }
        }
    }

    // One shape being made.
    private sealed class Making(BodyScatterShape shape) : IStreamingWork
    {
        public BodyScatterShape Shape => shape;

        public MeshBundle? Made { get; private set; }

        // Thrown on the main thread: it is the game's own code that failed.
        public ExceptionDispatchInfo? Failure { get; private set; }

        public void Read()
        {
        }

        public void Decode()
        {
            try
            {
                Made = shape.Make(new GenContext(new GenScratch(1 << 24)));
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Failure = ExceptionDispatchInfo.Capture(exception);
            }
        }

        public void Cancelled()
        {
        }
    }

    // One Node being placed. Pooled, as its ground holds 1.3 MB.
    private sealed class Item(Layer owner, SurfaceScatter scatter) : IStreamingWork
    {
        private readonly ScatterGround _ground = new();
        public readonly ScatterChunk Chunk = new(scatter);
        public NodeId Node;
        public bool IsPlaced;

        public Layer Owner => owner;

        public void Read()
        {
        }

        public void Decode()
        {
            IsPlaced = _ground.TryBuild(owner.Ground, Node, scatter);
            if (IsPlaced)
            {
                scatter.Place(_ground, Chunk);
            }
        }

        public void Cancelled()
        {
        }
    }

    private enum State
    {
        Waiting,
        Building,
        Placed,
        Failed,
    }

    // The Nodes of one Scatter around the player.
    private sealed class Layer
    {
        // Nodes built at once, and how far the player goes before the Nodes are chosen anew.
        private const int Items = 4;
        private const double Step = 16;

        private readonly SurfaceScatter _placed;
        private readonly double _reach;
        private readonly Stack<Item> _free = new(Items);
        private readonly Dictionary<NodeId, State> _states = [];
        private readonly Dictionary<NodeId, double> _wanted = [];
        private readonly Queue<NodeId> _queue = new();
        private readonly List<NodeId> _gone = [];
        private readonly List<(double Distance, NodeId Node)> _waiting = [];
        private double3 _chosenAt;
        private int _frames;

        public Layer(IExactGround ground, SurfaceScatter placed, CpuScatterLayers drawn, BodyScatter scatter)
        {
            (Ground, _placed, Drawn, Scatter, _reach) = (ground, placed, drawn, scatter, scatter.Reach);
            for (var i = 0; i < Items; i++)
            {
                _free.Push(new Item(this, placed));
            }
        }

        public IExactGround Ground { get; }

        public CpuScatterLayers Drawn { get; }

        public BodyScatter Scatter { get; }

        public bool IsSettled => _states.Count > 0 && _waiting.Count == 0 && _free.Count == Items && Drawn.Drawn == Drawn.Nodes;

        public void Advance(double3 eye, GenerationLane lane)
        {
            eye /= eye.Length();
            if (_states.Count == 0 || (eye - _chosenAt).Length() * Ground.Radius > Step)
            {
                Choose(eye);
            }
            else if (_frames++ % WaitFrames != 0)
            {
                return;
            }

            // Nearest last.
            for (var i = _waiting.Count - 1; i >= 0 && _free.Count > 0; i--)
            {
                var (distance, node) = _waiting[i];
                var ground = _placed.StateOf(Ground, node);
                if (ground == GroundState.Missing)
                {
                    continue;
                }

                _waiting.RemoveAt(i);
                if (ground == GroundState.Failed)
                {
                    _states[node] = State.Failed;
                    continue;
                }

                var item = _free.Pop();
                item.Node = node;
                _states[node] = State.Building;
                lane.Enqueue(item, -(float)(distance / _reach));
            }
        }

        public void Take(Item item)
        {
            _free.Push(item);

            // On at once with the next.
            _frames = 0;

            // Out of reach meanwhile, or placed already by an item asked for before that.
            if (!_states.TryGetValue(item.Node, out var state) || state != State.Building)
            {
                return;
            }

            _states[item.Node] = item.IsPlaced ? State.Placed : State.Failed;
            if (item.IsPlaced)
            {
                Drawn.Place(item.Chunk);
            }
        }

        // The Nodes whose centres lie within the reach, by a walk over neighbours from the player's.
        private void Choose(double3 eye)
        {
            _chosenAt = eye;
            _frames = 1;
            _wanted.Clear();
            var start = CubeSphere.NodeAt(eye, _placed.Level);
            _wanted[start] = 0;
            _queue.Enqueue(start);
            while (_queue.TryDequeue(out var node))
            {
                for (var k = 0; k < 9; k++)
                {
                    if (k != 4 && ScatterGround.TryGetNeighbour(node, (k % 3) - 1, (k / 3) - 1, out var next) && !_wanted.ContainsKey(next))
                    {
                        var side = 1 << next.Level;
                        var distance = (CubeSphere.Direction(next.Face, (next.X + 0.5) / side, (next.Y + 0.5) / side) - eye).Length() * Ground.Radius;
                        if (distance <= _reach)
                        {
                            _wanted[next] = distance;
                            _queue.Enqueue(next);
                        }
                    }
                }
            }

            _gone.Clear();
            foreach (var (node, state) in _states)
            {
                if (!_wanted.ContainsKey(node))
                {
                    _gone.Add(node);
                    if (state == State.Placed)
                    {
                        Drawn.Remove(node);
                    }
                }
            }

            foreach (var node in _gone)
            {
                _states.Remove(node);
            }

            _waiting.Clear();
            foreach (var (node, distance) in _wanted)
            {
                if (_states.TryAdd(node, State.Waiting) || _states[node] == State.Waiting)
                {
                    _waiting.Add((distance, node));
                }
            }

            _waiting.Sort(static (a, b) => b.Distance.CompareTo(a.Distance));
        }
    }
}
