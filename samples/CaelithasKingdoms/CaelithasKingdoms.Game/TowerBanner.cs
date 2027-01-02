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

// The banner on the ruined tower (HomeBanner), its bar and its mast: made on the host's Generation pool, then swung in the wind that
// bends the grass below it (Renderer.WindAt, SwingingChains). Owned by the main thread; once it hangs, a Frame allocates nothing.
internal sealed class TowerBanner : IDisposable
{
    private const int MapSize = 512;
    private const double Gravity = 9.81;

    // The share of the wind it takes. In a real breeze of 7 m/s cloth fixed at its top streams nearly level, and nobody sees its pattern.
    private const double Calm = 0.5;

    // Swung every Frame up to here, every second one up to there, and beyond it hangs as it was: too small to see, and then its shadow rests too.
    private const double Near = 25;
    private const double Far = 90;

    // Two Frames of this length are just the steps the chains take at once. Of longer ones none is skipped, or it would swing in slow motion.
    private const double LongestSkipped = SwingingChains.MaxSteps * SwingingChains.StepSeconds / 2;

    // Heavy wool with a rod sewn into its hem, as such banners have, which keeps it straight below.
    private static readonly ChainJoint Wool = new() { Air = 1.1f, Drag = 0.6f, Flutter = 0.3f };
    private static readonly ChainJoint Hem = Wool with { Mass = 7, Air = Wool.Air / 7 };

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
    private MeshBundle? _bar;
    private MeshBundle? _mast;
    private Material? _wool;
    private Material[]? _wood;
    private SwingingChains? _chains;
    private Pose? _pose;
    private double _owed;
    private readonly UInt128 _barKey;
    private bool _skips;
    private bool _visible = true;

    // site: the tower's axes with their origin at the mast's top.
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
        _beams = _scheduler.Add(new WoodGenerator(), new Sink<WoodRecipe, MeshBundle>((key, wood) => (_bar, _mast) = key == _barKey ? (wood, _mast) : (_bar, wood)));
        var priority = NearContent.Priority(HomeTower.Sample.Ahead);
        ReadOnlySpan<MaterialRecipe> maps = [WoodMaterials.Cloth(recipe.Seed, MapSize), WoodMaterials.SplitWood(recipe.Seed, MapSize), WoodMaterials.SawnWood(recipe.Seed, MapSize)];
        for (var i = 0; i < maps.Length; i++)
        {
            _maps.Request(maps[i], priority, out _asked[i]);
        }

        _banners.Request(recipe.Cloth, priority, out _);
        _beams.Request(recipe.Bar, priority, out var bar);
        _barKey = bar.Key;
        _beams.Request(recipe.Mast, priority, out _);
    }

    // Whether it hangs.
    public bool IsWhole => _instances.Count == 3 || !_visible;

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
            if (_cloth is null || _bar is null || _mast is null || _textures.Contains(null))
            {
                return;
            }

            if (!Make(_cloth, _bar, _mast))
            {
                return;
            }

            Hang();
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
        _skips = distance > Near && !_skips && seconds <= LongestSkipped;
        _owed += seconds;
        if (distance > Far || _skips)
        {
            _owed = Math.Min(_owed, SwingingChains.MaxSteps * SwingingChains.StepSeconds);
            return;
        }

        var air = _renderer.WindAt(new UniversePosition(_body, _site.Origin)) * Calm;
        _chains!.Apply(_pose!, new double3(0, -Gravity, 0), new double3(double3.Dot(air, _site.X), double3.Dot(air, _site.Y), double3.Dot(air, _site.Z)), _owed);
        _instances[0].SetPose(_pose!.Bones);
        _owed = 0;
    }

    // One material or mesh a Frame, as each copies a megabyte or more on the main thread, then the chains. Whether all were there before.
    private bool Make(BannerBundle cloth, MeshBundle bar, MeshBundle mast)
    {
        if (_chains is not null)
        {
            return true;
        }

        if (_materials.Count < _textures.Length)
        {
            _materials.Add(_renderer.CreateMaterial(_textures[_materials.Count]!));
            return false;
        }

        if (_wood is null)
        {
            var (weave, split, sawn) = (_materials[0], _materials[1], _materials[2]);

            // The weave's threads without its colour, which repeats every 6 cm; the vertices have the cloth's own. Light shines through it.
            _wool = new Material
            {
                Roughness = weave.Roughness, DoubleSided = true, Foliage = true, TextureScale = new float2(1 / WoodMaterials.ClothMetres, 1 / WoodMaterials.ClothMetres),
                NormalTexture = weave.NormalTexture, MetallicRoughnessTexture = weave.MetallicRoughnessTexture, OcclusionTexture = weave.OcclusionTexture,
            };
            _materials.Add(_wool);

            // Poles without their bark, grey from the weather.
            _wood = new Material[WoodMaterials.Count];
            Array.Fill(_wood, Weathered(split));
            _wood[WoodMaterials.Sawn] = Weathered(sawn);
        }

        if (_meshes.Count < 3)
        {
            _meshes.Add(_meshes.Count == 0 ? _renderer.CreateMesh(cloth.Mesh, [_wool!]) : _renderer.CreateMesh(_meshes.Count == 1 ? bar : mast, _wood));
            return false;
        }

        var plan = new ChainPlan { Chains = [.. cloth.Strips.Select(static strip => new Chain(strip.Bones, strip.Tip, [.. strip.Bones.Select((_, i) => i == strip.Bones.Length - 1 ? Hem : Wool)]))], IsLinked = true, Slack = 0.1f, Joint = Wool };
        (_chains, _pose) = (new SwingingChains(cloth.Skeleton, cloth.Names, plan, _recipe.Seed), new Pose(cloth.Skeleton));
        return false;
    }

    private void Hang()
    {
        var hung = new double3(0, -HomeBanner.Below, HomeBanner.Beside);
        Add(_meshes[0], hung, Quaternion.Identity);
        Add(_meshes[1], hung, Quaternion.Identity);
        Add(_meshes[2], new double3(0, -_recipe.Mast.Length / 2, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2));
    }

    private Material Weathered(Material wood)
    {
        var grey = new Material
        {
            BaseColor = new float4(0.38f, 0.5f, 0.72f, 1), Metallic = wood.Metallic, Roughness = wood.Roughness, BaseColorTexture = wood.BaseColorTexture, NormalTexture = wood.NormalTexture,
            MetallicRoughnessTexture = wood.MetallicRoughnessTexture, OcclusionTexture = wood.OcclusionTexture,
        };
        _materials.Add(grey);
        return grey;
    }

    private void Add(Mesh mesh, double3 at, Quaternion first)
    {
        var instance = _renderer.AddMesh(mesh, new UniversePosition(_body, _site.Origin + (_site.X * at.X) + (_site.Y * at.Y) + (_site.Z * at.Z)));
        var axes = new Matrix4x4(
            (float)_site.X.X, (float)_site.X.Y, (float)_site.X.Z, 0, (float)_site.Y.X, (float)_site.Y.Y, (float)_site.Y.Z, 0,
            (float)_site.Z.X, (float)_site.Z.Y, (float)_site.Z.Z, 0, 0, 0, 0, 1);
        var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(axes) * first);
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
