using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// The sample's forest in the renderer (docs/research/forest-sample.md), arriving progressively (ADR 0031): its CPU
// layers and canopy made at once, its trees, shrubs and rocks placed Node by Node on the host's Generation pool around
// the player out to the Graphics Quality's reach, with grass on the nearer Nodes, while its Assets generate on the same
// pool, coarse first and nearest first, and fill the layers' variants as they arrive. Placed instances draw a Stand-in
// of their species until their own mesh exists. Owned by the main thread; once the Assets exist, a Frame allocates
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
    private readonly GenerationPool _pool;
    private readonly ForestAssets _assets;
    private readonly SurfaceScatter _scatter;
    private readonly CpuScatterLayers _layers;
    private readonly CanopyLayer _canopy;
    private readonly Action<ForestStreamer.Drop> _drop;
    private readonly Action<ForestStreamer.Item> _place;
    private readonly TimeProvider _time;
    private readonly double _focal;
    private readonly double _detail;
    private readonly double _treeScale;
    private readonly double _nodeSlack;
    private ForestStreamer? _streamer;
    private readonly SurfaceGrass _fields;
    private readonly SurfaceScatter _margin;
    private GpuScatterLayer? _grass;
    private GrassLayer? _blades;
    private double3 _eye;

    // verticalFieldOfView: the camera's, in radians, which sets how far trees draw as meshes (MeshReach).
    public Forest(Renderer renderer, AssetCache cache, GenerationPool pool, ISurface ground, UniversePosition centre, ForestRecipe recipe, QualityLevel quality, double verticalFieldOfView, TimeProvider time)
    {
        _time = time;
        _focal = 1 / Math.Tan(verticalFieldOfView / 2);
        _detail = Math.Pow(2, -Math.Clamp(quality.DetailBias, -2, 3));
        _pool = pool;
        _renderer = renderer;
        _ground = ground;
        _centre = centre;
        _quality = quality;
        _scatter = new ScatterGenerator().Generate(recipe.Scatter(ground.Radius, quality.Density), new GenContext(new GenScratch(0)));
        _fields = new GrassFieldGenerator().Generate(recipe.GrassField, new GenContext(new GenScratch(0)));
        _margin = _scatter.WithMargin(_fields.MarginFor(_scatter));
        _treeScale = _scatter.Recipe.Layers[ForestRecipe.TreeLayer].MaxScale;
        _nodeSlack = NodeSide(ground, _scatter) * 0.75;
        _layers = renderer.AddScatter(_scatter, centre, Variants(recipe));
        _layers.SetSink(ForestRecipe.ShrubLayer, ShrubSink);
        _layers.SetSink(ForestRecipe.RockLayer, RockSink);
        _assets = new ForestAssets(renderer, cache, pool, recipe, _layers, ScatterReach(ground, _scatter, quality.Grass), time);
        _canopy = renderer.AddCanopy(centre, _assets.Canopy);
        _drop = Drop;
        _place = Place;
    }

    // How long until every variant had its own mesh, at a rung, once they have.
    public TimeSpan? AssetTime => _assets.MeshTime;

    // How far trees draw as real meshes before their Impostors take over, at this Quality's Detail Level bias and the
    // camera's field of view: the near forest Placed and Visible look at, with the Nodes whose centres lie up to a
    // half-diagonal beyond it (ForestAssets.MeshReach). Null until every tree's Generator output exists.
    public double? MeshReach => _assets.MeshReach(_focal, _detail, _treeScale);

    // How far the forest has arrived (Readiness), near trees first (the maintainer's definition, 2026-12-19): Placed once
    // every Node within MeshReach is placed and taken; Visible once each of those is on the GPU, fading in or whole, and every
    // instance in it draws its own mesh or a Stand-in; Settled once every Node in the forest's whole reach is placed and
    // drawn, every variant draws its own mesh with its fine materials whole and its Impostor settled, and the grass is
    // drawn too.
    public Readiness Readiness
    {
        get
        {
            // A Node whose centre lies up to its half-diagonal beyond the reach may hold trees inside it.
            if (_streamer is null || MeshReach is not { } reach || !_streamer.IsPlacedWithin(reach + _nodeSlack))
            {
                return Readiness.None;
            }

            if (!_layers.ShowsWithin(_eye, reach + _nodeSlack))
            {
                return Readiness.Placed;
            }

            if (!_streamer.IsSettled || _layers.Drawn < _layers.Nodes || !_layers.Showing || (_blades is not null && _blades.Drawn < _blades.Nodes) || (_grass is not null && _grass.Drawn < _grass.Nodes)
                || !_assets.IsSettled)
            {
                return Readiness.Visible;
            }

            return Readiness.Settled;
        }
    }

    // Whether a tree draws: a placed Node on the GPU with a tree drawing its own mesh or a Stand-in.
    public bool Drawing => _layers.Draws(ForestRecipe.TreeLayer);

    // When the first Node holding trees was placed, as a TimeProvider timestamp; null before.
    public long? TreeNodePlacedAt { get; private set; }

    // The CPU layers' instances placed now, and the grass's.
    public long Trees => _layers.Instances;

    public long Clumps => _grass?.Instances ?? 0;

    public int Nodes => _layers.Nodes;

    // Once a Frame, before the renderer draws, eye a direction from the body's centre: takes the Assets that arrived,
    // then the Nodes placed and dropped around eye. Nodes start placing once the grass's Clumps exist, which come first.
    public void Frame(double3 eye)
    {
        _eye = eye;
        _assets.Update(eye * _ground.Radius);
        if (_streamer is null)
        {
            if (_assets.Clumps is not { } clumps)
            {
                return;
            }

            // N6b's prototype: M3's Clumps only behind a switch, for the cost gate's comparison.
            if (Environment.GetEnvironmentVariable("CAELITHAS_CLUMPS") == "1")
            {
                _grass = _renderer.AddScatter(_scatter, ForestRecipe.GrassLayer, _centre, clumps);
            }

            if (Environment.GetEnvironmentVariable("CAELITHAS_GRASS") != "0")
            {
                _blades = _renderer.AddGrass(_centre);
            }

            _streamer = new ForestStreamer(_ground, _scatter, _quality.Reach, ScatterReach(_ground, _scatter, _quality.Grass), _pool, _blades is null ? null : _fields, _margin);
            _streamer.Start(eye);
        }

        _streamer.Look(eye);
        _streamer.Take(NodesPerFrame, _drop, _place);
    }

    public void Dispose()
    {
        _streamer?.Dispose();
        _renderer.RemoveScatter(_layers);
        if (_grass is not null)
        {
            _renderer.RemoveScatter(_grass);
        }

        if (_blades is not null)
        {
            _renderer.RemoveGrass(_blades);
        }

        _renderer.RemoveCanopy(_canopy);
        _assets.Dispose();
    }

    // The CPU layers' variants, layer by layer: each tree species' individuals, interior and edge, stand in for each other, as do the
    // shrubs, the boulders and the slabs.
    private static ScatterVariant[] Variants(ForestRecipe recipe)
    {
        var variants = new List<ScatterVariant>();
        for (var i = 0; i < recipe.Trees.Length; i++)
        {
            variants.Add(new ScatterVariant(recipe.SpeciesOf(i), VertexKind.Foliage));
        }

        foreach (var _ in recipe.Shrubs)
        {
            variants.Add(new ScatterVariant(0, VertexKind.Foliage));
        }

        foreach (var rock in recipe.Rocks)
        {
            variants.Add(new ScatterVariant(rock.Shape == RockShape.Slab ? 1 : 0, VertexKind.Static));
        }

        return [.. variants];
    }

    private void Drop(ForestStreamer.Drop drop)
    {
        if (drop.Cpu)
        {
            _layers.Remove(drop.Node);
            _canopy.Remove(drop.Node);
        }

        if (drop.Grass)
        {
            _grass?.Remove(drop.Node);
            _blades?.Remove(drop.Node);
        }
    }

    private void Place(ForestStreamer.Item item)
    {
        if (item.Cpu)
        {
            if (TreeNodePlacedAt is null && item.Chunk.Layer(ForestRecipe.TreeLayer).Length > 0)
            {
                TreeNodePlacedAt = _time.GetTimestamp();
            }

            _layers.Place(item.Chunk);
            _canopy.Place(item.Chunk);
        }

        if (item.Grass)
        {
            _grass?.Place(item.Ground, item.Chunk);
            if (item.Field is not null)
            {
                _blades?.Place(item.Ground, item.MarginChunk!, item.Field);
            }
        }
    }

    // Grass draws to the Scatter Quality's far distance; a Node's centre may lie a Node's diagonal beyond its grass.
    private static double ScatterReach(ISurface ground, SurfaceScatter scatter, ScatterQuality quality)
    {
        var far = quality switch
        {
            ScatterQuality.Low => 40,
            ScatterQuality.Medium => 60,
            ScatterQuality.Ultra => 130,
            _ => 100,
        };
        return far + (NodeSide(ground, scatter) * 1.5);
    }

    // A Scatter Node's side at the equator of a cube face, in metres.
    private static double NodeSide(ISurface ground, SurfaceScatter scatter) => 2 * ground.Radius * Math.PI / (4 << scatter.Level);
}
