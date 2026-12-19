using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// The sample's forest in the renderer (docs/research/forest-sample.md): its Assets generated, then its trees, shrubs
// and rocks placed Node by Node, both on the host's Generation pool, around the player out to the Graphics Quality's reach, with grass on the nearer Nodes
// and the canopy's shade beneath the crowns. Owned by the main thread; once the Assets exist, a Frame allocates
// nothing.
internal sealed class Forest : IDisposable
{
    // Placed Nodes a Frame hands to the renderer at most, so a burst of them never stalls a Frame.
    private const int NodesPerFrame = 6;

    // How deep shrubs and rocks sit below their ground points, in metres at scale 1. A shrub's base rests on one point,
    // so on a slope its downhill side would float; rocks, centred on their point, bury a little more so a slab never
    // rests on top of the ground. Trees need none: their Recipe sinks the trunk's foot and roots (RootDepth).
    private const float ShrubSink = 0.1f, RockSink = 0.08f;

    private readonly Renderer _renderer;
    private readonly ISurface _ground;
    private readonly UniversePosition _centre;
    private readonly QualityLevel _quality;
    private readonly TimeProvider _time;
    private readonly GenerationPool _pool;
    private readonly ForestAssets _assets;
    private readonly SurfaceScatter _scatter;
    private readonly Action<ForestStreamer.Drop> _drop;
    private readonly Action<ForestStreamer.Item> _place;
    private ForestStreamer? _streamer;
    private CpuScatterLayers? _layers;
    private GpuScatterLayer? _grass;
    private CanopyLayer? _canopy;
    private double3 _eye;

    public Forest(Renderer renderer, AssetCache cache, GenerationPool pool, ISurface ground, UniversePosition centre, ForestRecipe recipe, QualityLevel quality, TimeProvider time)
    {
        _pool = pool;
        _renderer = renderer;
        _ground = ground;
        _centre = centre;
        _quality = quality;
        _time = time;
        _assets = new ForestAssets(renderer, cache, pool, recipe, time);
        _scatter = new ScatterGenerator().Generate(recipe.Scatter(ground.Radius, quality.Density), new GenContext(new GenScratch(0)));
        _drop = Drop;
        _place = Place;
    }

    // Whether the Assets exist and the Nodes are being placed.
    public bool IsStreaming => _streamer is not null;

    // How long generating the Assets took, once they exist.
    public TimeSpan? AssetTime { get; private set; }

    // How far the forest has arrived (Readiness): Placed once every Node in reach is placed and taken, Visible once each
    // of them draws, Settled once every mesh's textures are whole, its Impostor drawn and the grass drawn too. The
    // Nodes are placed only once every Asset exists, so a placed Node draws its own meshes.
    public Readiness Readiness
    {
        get
        {
            if (_streamer is null || !_streamer.IsSettled)
            {
                return Readiness.None;
            }

            if (_layers!.Drawn < _layers.Nodes)
            {
                return Readiness.Placed;
            }

            if (_grass is null || _grass.Drawn < _grass.Nodes)
            {
                return Readiness.Visible;
            }

            foreach (var mesh in _assets.Variants)
            {
                if (!mesh.IsResident || !mesh.IsImpostorSettled)
                {
                    return Readiness.Visible;
                }
            }

            foreach (var texture in _assets.Textures)
            {
                if (texture.ResidentLevel != 0)
                {
                    return Readiness.Visible;
                }
            }

            return Readiness.Settled;
        }
    }

    // Whether a Node of the CPU layers draws: the first trees, shrubs or rocks on screen.
    public bool Drawing => _layers is { Drawn: > 0 };

    // The CPU layers' instances placed now, and the grass's.
    public long Trees => _layers?.Instances ?? 0;

    public long Clumps => _grass?.Instances ?? 0;

    public int Nodes => _layers?.Nodes ?? 0;

    // Once a Frame, before the renderer draws: takes the Assets that arrived, then the Nodes placed and dropped around
    // eye, a direction from the body's centre.
    public void Frame(double3 eye)
    {
        _eye = eye;
        if (_streamer is null)
        {
            _assets.Update();
            if (!_assets.IsReady)
            {
                return;
            }

            AssetTime = _time.GetElapsedTime(_assets.Started);
            _layers = _renderer.AddScatter(_scatter, _centre, _assets.Variants);
            _layers.SetSink(ForestRecipe.ShrubLayer, ShrubSink);
            _layers.SetSink(ForestRecipe.RockLayer, RockSink);
            _grass = _renderer.AddScatter(_scatter, ForestRecipe.GrassLayer, _centre, _assets.Clumps);
            _canopy = _renderer.AddCanopy(_centre, _assets.Canopy);
            var far = ScatterReach(_quality.Grass);
            _streamer = new ForestStreamer(_ground, _scatter, _quality.Reach, far, _pool);
            _streamer.Start(eye);
        }

        _streamer.Look(eye);
        _streamer.Take(NodesPerFrame, _drop, _place);
    }

    public void Dispose()
    {
        _streamer?.Dispose();
        if (_layers is not null)
        {
            _renderer.RemoveScatter(_layers);
        }

        if (_grass is not null)
        {
            _renderer.RemoveScatter(_grass);
        }

        if (_canopy is not null)
        {
            _renderer.RemoveCanopy(_canopy);
        }

        _assets.Dispose();
    }

    private void Drop(ForestStreamer.Drop drop)
    {
        if (drop.Cpu)
        {
            _layers!.Remove(drop.Node);
            _canopy!.Remove(drop.Node);
        }

        if (drop.Grass)
        {
            _grass!.Remove(drop.Node);
        }
    }

    private void Place(ForestStreamer.Item item)
    {
        if (item.Cpu)
        {
            _layers!.Place(item.Chunk);
            _canopy!.Place(item.Chunk);
        }

        if (item.Grass)
        {
            _grass!.Place(item.Ground, item.Chunk);
        }
    }

    // Grass draws to the Scatter Quality's far distance; a Node's centre may lie a Node's diagonal beyond its grass.
    private double ScatterReach(ScatterQuality quality)
    {
        var far = quality switch
        {
            ScatterQuality.Low => 40,
            ScatterQuality.Medium => 60,
            ScatterQuality.Ultra => 130,
            _ => 100,
        };
        var side = 2 * _ground.Radius * Math.PI / (4 << _scatter.Level);
        return far + (side * 1.5);
    }
}
