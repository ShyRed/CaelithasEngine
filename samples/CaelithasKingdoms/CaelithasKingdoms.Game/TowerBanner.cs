using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Banners;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Wood;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// The banner on the ruined tower (HomeBanner) and the beam it hangs on: made on the host's Generation pool, then swung in the wind that
// bends the grass below it (Renderer.WindAt, SwingingChains). Owned by the main thread; once it hangs, a Frame allocates nothing.
internal sealed class TowerBanner : IDisposable
{
    private const int MapSize = 512;
    private const double Gravity = 9.81;

    // The tower takes most of the wind from it: this share is left.
    private const double Shelter = 0.45;

    // Swung every Frame up to here, every second one up to there, and beyond it hangs as it was: too small to see, and then its shadow rests too.
    private const double Near = 25;
    private const double Far = 90;

    private static readonly ChainJoint Wool = new() { Air = 1.3f, Drag = 0.6f, Flutter = 0.3f };

    private readonly Renderer _renderer;
    private readonly FrameId _body;
    private readonly HomeBanner _recipe;
    private readonly HomeSite _site;
    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _maps;
    private readonly GeneratorRequests<BannerRecipe, BannerBundle> _banners;
    private readonly GeneratorRequests<WoodRecipe, MeshBundle> _beams;
    private readonly GenerationRequest[] _asked = new GenerationRequest[3];
    private readonly MaterialTextures?[] _textures = new MaterialTextures?[3];
    private readonly List<Mesh> _meshes = [];
    private readonly List<Material> _materials = [];
    private readonly List<MeshInstance> _instances = [];
    private BannerBundle? _cloth;
    private MeshBundle? _beam;
    private SwingingChains? _chains;
    private Pose? _pose;
    private double _owed;
    private bool _skips;
    private bool _visible = true;

    // site: the tower's axes with their origin where the beam leaves its wall.
    public TowerBanner(Renderer renderer, AssetCache cache, GenerationPool pool, FrameId body, HomeBanner recipe, HomeSite site, ILogger logger)
    {
        (_renderer, _body, _recipe, _site) = (renderer, body, recipe, site);
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = GenerationBand.Placement, ScratchBytes = 16 << 20, IntegrationBudget = TimeSpan.FromMilliseconds(1) }, cache, logger: logger, pool: pool);
        _maps = _scheduler.Add(new MaterialTextureGenerator(), new Sink<MaterialRecipe, MaterialTextures>((key, maps) =>
        {
            for (var i = 0; i < _asked.Length; i++)
            {
                _textures[i] = key == _asked[i].Key ? maps : _textures[i];
            }
        }), MaterialTextures.Codec);
        _banners = _scheduler.Add(new BannerGenerator(), new Sink<BannerRecipe, BannerBundle>((_, banner) => _cloth = banner));
        _beams = _scheduler.Add(new WoodGenerator(), new Sink<WoodRecipe, MeshBundle>((_, beam) => _beam = beam));
        ReadOnlySpan<MaterialRecipe> maps = [WoodMaterials.Cloth(recipe.Seed, MapSize), WoodMaterials.SplitWood(recipe.Seed, MapSize), WoodMaterials.SawnWood(recipe.Seed, MapSize)];
        for (var i = 0; i < maps.Length; i++)
        {
            _maps.Request(maps[i], 0, out _asked[i]);
        }

        _banners.Request(recipe.Cloth, 0, out _);
        _beams.Request(recipe.Beam, 0, out _);
    }

    // Whether it hangs.
    public bool IsWhole => _instances.Count == 2 || !_visible;

    // Off while the player is on another world.
    public bool Visible
    {
        get => _visible;
        set
        {
            _visible = value;
            if (!value)
            {
                Take();
            }
        }
    }

    // Once a Frame, before the renderer draws. seconds: none while the game is paused. eye: the player's, from the body's centre.
    public void Frame(double seconds, double3 eye)
    {
        if (!_visible)
        {
            return;
        }

        if (_instances.Count == 0)
        {
            _scheduler.Integrate();
            if (_cloth is null || _beam is null || _textures.Contains(null))
            {
                return;
            }

            Hang(_cloth, _beam);
        }

        Swing(seconds, (eye - _site.Origin).Length());
    }

    public void Dispose()
    {
        Take();
        _scheduler.Dispose();
        foreach (var mesh in _meshes)
        {
            mesh.Dispose();
        }

        foreach (var material in _materials)
        {
            _renderer.RemoveMaterial(material);
        }
    }

    private void Swing(double seconds, double distance)
    {
        _skips = distance > Near && !_skips;
        _owed += seconds;
        if (distance > Far || _skips)
        {
            _owed = Math.Min(_owed, SwingingChains.MaxSteps * SwingingChains.StepSeconds);
            return;
        }

        var air = _renderer.WindAt(new UniversePosition(_body, _site.Origin)) * Shelter;
        _chains!.Apply(_pose!, new double3(0, -Gravity, 0), new double3(double3.Dot(air, _site.X), double3.Dot(air, _site.Y), double3.Dot(air, _site.Z)), _owed);
        _instances[0].SetPose(_pose!.Bones);
        _owed = 0;
    }

    private void Hang(BannerBundle cloth, MeshBundle beam)
    {
        if (_meshes.Count == 0)
        {
            var (weave, split, sawn) = (_renderer.CreateMaterial(_textures[0]!), _renderer.CreateMaterial(_textures[1]!), _renderer.CreateMaterial(_textures[2]!));

            // The weave's own brown out of it, so that the vertices' colours show; light shines through it.
            var wool = new Material
            {
                BaseColor = new float4(2, 2.5f, 3.6f, 1), Roughness = weave.Roughness, DoubleSided = true, Foliage = true, TextureScale = new float2(1 / WoodMaterials.ClothMetres, 1 / WoodMaterials.ClothMetres),
                BaseColorTexture = weave.BaseColorTexture, NormalTexture = weave.NormalTexture, MetallicRoughnessTexture = weave.MetallicRoughnessTexture, OcclusionTexture = weave.OcclusionTexture,
            };
            _materials.AddRange([weave, split, sawn, wool]);

            // A beam without its bark.
            var wood = new Material[WoodMaterials.Count];
            Array.Fill(wood, split);
            wood[WoodMaterials.Sawn] = sawn;
            _meshes.AddRange([_renderer.CreateMesh(cloth.Mesh, [wool]), _renderer.CreateMesh(beam, wood)]);
            var plan = new ChainPlan { Chains = [.. cloth.Strips.Select(static strip => new Chain(strip.Bones, strip.Tip))], IsLinked = true, Joint = Wool };
            (_chains, _pose) = (new SwingingChains(cloth.Skeleton, cloth.Names, plan, _recipe.Seed), new Pose(cloth.Skeleton));
        }

        var size = _recipe.Cloth;
        Add(_meshes[0], new double3(HomeBanner.Gap + (size.Width / 2), 0, 0));
        Add(_meshes[1], new double3((_recipe.Beam.Length / 2) - HomeBanner.Anchored, 0, 0));
    }

    private void Add(Mesh mesh, double3 at)
    {
        var instance = _renderer.AddMesh(mesh, new UniversePosition(_body, _site.Origin + (_site.X * at.X) + (_site.Y * at.Y) + (_site.Z * at.Z)));
        var axes = new Matrix4x4(
            (float)_site.X.X, (float)_site.X.Y, (float)_site.X.Z, 0, (float)_site.Y.X, (float)_site.Y.Y, (float)_site.Y.Z, 0,
            (float)_site.Z.X, (float)_site.Z.Y, (float)_site.Z.Z, 0, 0, 0, 0, 1);
        var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(axes));
        instance.Rotation = new doubleQuat(turn.X, turn.Y, turn.Z, turn.W);
        _instances.Add(instance);
    }

    private void Take()
    {
        foreach (var instance in _instances)
        {
            _renderer.RemoveMesh(instance);
        }

        _instances.Clear();
    }

    private sealed class Sink<TRecipe, TOutput>(Action<UInt128, TOutput> take) : IGenerationSink<TRecipe, TOutput>
        where TRecipe : IRecipe
    {
        public void Integrate(UInt128 key, in TRecipe recipe, TOutput output) => take(key, output);
    }
}
