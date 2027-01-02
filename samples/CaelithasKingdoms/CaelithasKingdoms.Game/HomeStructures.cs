using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Structures;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Vessels;
using CaelithasEngine.Procedural.Wood;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// What people built near the home's start, the field wall (HomeWall) and the ruined tower (HomeTower) with a jug and a bench by its fire, in the renderer: made
// on the host's Generation pool behind the forest's nearest Nodes, then handed over a piece a Frame, so that no Frame uploads
// one whole. All of it shares one stone. It shows once the maps are there. Owned by the main thread; once it stands, a Frame
// allocates nothing.
internal sealed class HomeStructures : IDisposable
{
    private const int StoneMapSize = 1024;
    private const int SodMapSize = 512;
    private const int ClayMapSize = 512;
    private const int WoodMapSize = 1024;

    // Over a sawn end's fresh colours: a log's that lay out for years.
    private static readonly float4 OldEnd = new(0.5f, 0.7f, 1.3f, 1);

    // The shapes, in the forest Nodes' band and ahead of them: what one walks into comes with them, and they take a second or two.
    private const float Priority = 0.25f;

    // The textures, which take far longer. By the wall, which is the nearest of them: none is shown before the materials of all are there.
    private static readonly float MapPriority = NearContent.Priority(HomeWall.Sample.Ahead);

    // Over the stone's maps: lime is paler and a little warmer.
    private static readonly float4 Lime = new(1.5f, 1.44f, 1.28f, 1);

    // Over the sod's maps, against the grey in the vertices, and how often they repeat in a metre.
    private static readonly float4 Sod = new(1.9f, 1.8f, 1.5f, 1);
    private const float SodRepeats = 2.5f;

    private readonly Renderer _renderer;
    private readonly FrameId _body;
    private readonly AssetCache _cache;
    private readonly GenerationPool _pool;
    private readonly ILogger _logger;
    private readonly GenerationScheduler _scheduler;
    private readonly GenerationScheduler _mapScheduler;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _maps;
    private readonly GeneratorRequests<WallRecipe, WallBundle> _walls;
    private readonly GeneratorRequests<StoneBuildingRecipe, StoneBuildingBundle> _buildings;
    private readonly GeneratorRequests<VesselRecipe, MeshBundle> _vessels;
    private readonly GeneratorRequests<BoardRecipe, MeshBundle> _boards;
    private readonly GeneratorRequests<WoodRecipe, MeshBundle> _logs;
    private readonly GenerationRequest _stoneMaps;
    private readonly Dictionary<UInt128, HomeSite> _sites = [];
    private readonly List<Func<bool>> _failed = [];
    private readonly List<Piece> _pieces = [];
    private readonly List<Mesh> _meshes = [];
    private readonly List<MeshInstance> _instances = [];
    private MaterialTextures? _stone;
    private MaterialTextures? _sod;
    private MaterialTextures? _clay;
    private GenerationRequest? _sodMaps;
    private GenerationRequest? _clayMaps;
    private MaterialTextures? _grey;
    private MaterialTextures? _sawn;
    private GenerationRequest? _greyMaps;
    private GenerationRequest? _sawnMaps;

    // By the slots of StoneBuildingSlots; a wall uses the first alone. Null until every map asked for is there or has failed.
    private Material[]? _materials;
    private Material[] _clays = [];

    // By BoardGenerator's slots, and by WoodMaterials' with grey wood for the bark.
    private Material[] _planks = [];
    private Material[] _debarked = [];
    private int _asked;
    private int _arrived;
    private bool _visible = true;
    private int _finestLevel;
    private TowerBanner? _banner;

    // finestLevel: the finest Detail Level of buildings to draw, by the Graphics Quality. logger: hears of a Generator that failed; what it
    // was to make then never shows.
    public HomeStructures(Renderer renderer, AssetCache cache, GenerationPool pool, FrameId body, int finestLevel, ILogger logger)
    {
        (_renderer, _body, _finestLevel, _cache, _pool, _logger) = (renderer, body, finestLevel, cache, pool, logger);
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = GenerationBand.Placement, ScratchBytes = 16 << 20, IntegrationBudget = TimeSpan.FromMilliseconds(1) }, cache, logger: logger, pool: pool);
        _mapScheduler = new GenerationScheduler(
            new GenerationOptions { Band = NearContent.Band, ScratchBytes = 16 << 20, IntegrationBudget = TimeSpan.FromMilliseconds(1) }, cache, logger: logger, pool: pool);
        _maps = _mapScheduler.Add(
            new MaterialTextureGenerator(),
            new Sink<MaterialRecipe, MaterialTextures>((key, m) =>
            {
                if (key == _stoneMaps.Key)
                {
                    _stone = m;
                }
                else if (key == _clayMaps?.Key)
                {
                    _clay = m;
                }
                else if (key == _greyMaps?.Key)
                {
                    _grey = m;
                }
                else if (key == _sawnMaps?.Key)
                {
                    _sawn = m;
                }
                else
                {
                    _sod = m;
                }
            }),
            MaterialTextures.Codec);
        _walls = _scheduler.Add(new PaintedWall(), new Sink<WallRecipe, WallBundle>((key, wall) =>
        {
            foreach (var stretch in wall.Stretches)
            {
                Take(key, stretch.Mesh, stretch.Origin, PieceKind.Wall);
            }

            _arrived++;
        }));
        _buildings = _scheduler.Add(new PaintedBuilding(), new Sink<StoneBuildingRecipe, StoneBuildingBundle>((key, building) =>
        {
            foreach (var panel in building.Panels)
            {
                Take(key, panel.Mesh, panel.Origin, PieceKind.Building);
            }

            _arrived++;
        }));
        _vessels = _scheduler.Add(new VesselGenerator(), new Sink<VesselRecipe, MeshBundle>((key, vessel) =>
        {
            Take(key, vessel, Vector3.Zero, PieceKind.Vessel);
            _arrived++;
        }));
        _boards = _scheduler.Add(new BoardGenerator(), new Sink<BoardRecipe, MeshBundle>((key, board) =>
        {
            Take(key, board, Vector3.Zero, PieceKind.Board);
            _arrived++;
        }));
        _logs = _scheduler.Add(new WoodGenerator(), new Sink<WoodRecipe, MeshBundle>((key, log) =>
        {
            Take(key, log, Vector3.Zero, PieceKind.Log);
            _arrived++;
        }));
        _maps.Request(MaterialRecipe.From(MaterialTemplate.FieldStone, HomeWall.Sample.Seed.Derive("field stone"), StoneMapSize), MapPriority, out _stoneMaps);
    }

    // Whether every piece is handed over, or none is still to come: a Generator that failed was logged, and what is missing
    // stays missing.
    public bool IsWhole => _banner is null or { IsWhole: true } && (_materials is null
        ? _maps.HasFailed(_stoneMaps.Key)
        : _arrived + Failed() == _asked && _instances.Count == _pieces.Count);

    // Off while the player is on another world.
    public bool Visible
    {
        get => _visible;
        set
        {
            if (_visible != value)
            {
                _visible = value;
                _banner?.Visible = value;
                Clear();
            }
        }
    }

    // Of buildings; the field wall keeps all its levels, as its stones show the difference close up. Another one makes the
    // meshes again, a piece a Frame.
    public int FinestLevel
    {
        get => _finestLevel;
        set
        {
            if (_finestLevel != value)
            {
                _finestLevel = value;
                Clear();
                DisposeMeshes();
            }
        }
    }

    public void Add(HomeWallPlace wall)
    {
        foreach (var piece in wall.Pieces)
        {
            _walls.Request(piece, Priority, out var request);
            Ask(request, wall.Site, () => _walls.HasFailed(request.Key));
        }
    }

    public void Add(HomeTowerPlace tower)
    {
        _buildings.Request(tower.Recipe, Priority, out var request);
        Ask(request, tower.Site, () => _buildings.HasFailed(request.Key));
        if (_sodMaps is null)
        {
            _maps.Request(MaterialRecipe.From(MaterialTemplate.Grass, HomeWall.Sample.Seed.Derive("sod"), SodMapSize), MapPriority, out var sod);
            _sodMaps = sod;
        }

        if (_clayMaps is null)
        {
            _maps.Request(VesselGenerator.Clay(HomeTower.Sample.Seed.Derive("clay"), ClayMapSize), MapPriority, out var clay);
            _clayMaps = clay;
        }

        _vessels.Request(HomeTowerPlace.Vessel, Priority, out var jug);
        Ask(jug, tower.Site with { Origin = tower.Jug }, () => _vessels.HasFailed(jug.Key));
        if (_greyMaps is null)
        {
            var wood = HomeTower.Sample.Seed.Derive("grey wood");
            _maps.Request(WoodMaterials.Weathered(wood, WoodMapSize), MapPriority, out var grey);
            _maps.Request(WoodMaterials.SawnWood(wood, WoodMapSize / 2), MapPriority, out var sawn);
            (_greyMaps, _sawnMaps) = (grey, sawn);
        }

        _boards.Request(tower.Bench.Seat, Priority, out var seat);
        Ask(seat, tower.Bench.SeatAt, () => _boards.HasFailed(seat.Key));
        foreach (var (recipe, at) in tower.Bench.Logs)
        {
            _logs.Request(recipe, Priority, out var log);
            Ask(log, at, () => _logs.HasFailed(log.Key));
        }
    }

    // Hangs the banner on the tower, or takes it away.
    public void Hang(HomeTowerPlace tower, HomeBanner? banner)
    {
        _banner?.Dispose();
        _banner = banner is { } recipe ? new TowerBanner(_renderer, _cache, _pool, _body, recipe, tower.BannerSite(recipe), _logger) { Visible = _visible } : null;
    }

    // The pieces drawn so far, and the colliders of each: nobody is to run into a wall they can't see yet.
    public int Pieces => _meshes.Count;

    public (PhysicsDescription Colliders, double3 At, doubleQuat Turn) CollidersOf(int piece) => (_pieces[piece].Mesh.Physics, _pieces[piece].At, _pieces[piece].Turn);

    // Once a Frame, before the renderer draws. seconds: what the game's time went on by. eye: the player's, from the body's centre.
    public void Frame(double seconds, double3 eye)
    {
        _banner?.Frame(seconds, eye);
        _scheduler.Integrate();
        _mapScheduler.Integrate();
        if (!_visible || _instances.Count == _pieces.Count || !HasMaterials())
        {
            return;
        }

        var piece = _pieces[_instances.Count];
        if (_meshes.Count == _instances.Count)
        {
            _meshes.Add(_renderer.CreateMesh(piece.Mesh, MaterialsOf(piece.Kind), finestLevel: piece.Kind == PieceKind.Building ? _finestLevel : 0));
        }

        var instance = _renderer.AddMesh(_meshes[_instances.Count], new UniversePosition(_body, piece.At));
        instance.Rotation = piece.Turn;
        _instances.Add(instance);
    }

    public void Dispose()
    {
        Visible = false;
        _banner?.Dispose();
        _scheduler.Dispose();
        _mapScheduler.Dispose();
        DisposeMeshes();

        // After the meshes, which hold them: they are made anew at every Play.
        foreach (var material in (_materials ?? []).Concat(_clays).Concat(_planks).Union(_debarked))
        {
            _renderer.RemoveMaterial(material);
        }

        (_materials, _clays, _planks, _debarked) = (null, [], [], []);
    }

    private void Ask(in GenerationRequest request, in HomeSite site, Func<bool> hasFailed)
    {
        _sites[request.Key] = site;
        _failed.Add(hasFailed);
        _asked++;
    }

    private void Take(UInt128 key, MeshBundle mesh, Vector3 origin, PieceKind kind)
    {
        var site = _sites[key];
        var axes = new Matrix4x4(
            (float)site.X.X, (float)site.X.Y, (float)site.X.Z, 0, (float)site.Y.X, (float)site.Y.Y, (float)site.Y.Z, 0,
            (float)site.Z.X, (float)site.Z.Y, (float)site.Z.Z, 0, 0, 0, 0, 1);
        var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(axes));
        _pieces.Add(new Piece(mesh, site.Origin + (site.X * origin.X) + (site.Y * origin.Y) + (site.Z * origin.Z), new doubleQuat(turn.X, turn.Y, turn.Z, turn.W), kind));
    }

    // Stone, lime, sod and clay. Lime takes the stone's maps, sod without its own a plain green and clay without its own none.
    private bool HasMaterials()
    {
        if (_materials is null && _stone is not null && IsHere(_sod, _sodMaps) && IsHere(_clay, _clayMaps) && IsHere(_grey, _greyMaps) && IsHere(_sawn, _sawnMaps))
        {
            var stone = _renderer.CreateMaterial(_stone);
            var lime = new Material
            {
                BaseColor = Lime, Metallic = stone.Metallic, BaseColorTexture = stone.BaseColorTexture, NormalTexture = stone.NormalTexture,
                MetallicRoughnessTexture = stone.MetallicRoughnessTexture, OcclusionTexture = stone.OcclusionTexture, HeightTexture = stone.HeightTexture,
            };
            var sod = _sod is null ? new Material { BaseColor = new float4(0.06f, 0.09f, 0.02f, 1), Roughness = 0.95f } : Sodded(_renderer.CreateMaterial(_sod));
            _materials = [stone, lime, sod];
            _clays = [_clay is null ? new Material { Roughness = 0.75f } : _renderer.CreateMaterial(_clay)];
            var grey = _grey is null ? new Material { BaseColor = new float4(0.25f, 0.23f, 0.22f, 1), Roughness = 0.9f } : _renderer.CreateMaterial(_grey);
            var sawn = _sawn is null ? new Material { BaseColor = new float4(0.3f, 0.21f, 0.12f, 1), Roughness = 0.9f } : _renderer.CreateMaterial(_sawn);
            var old = new Material
            {
                BaseColor = sawn.BaseColor * OldEnd, Metallic = sawn.Metallic, Roughness = sawn.Roughness, BaseColorTexture = sawn.BaseColorTexture, NormalTexture = sawn.NormalTexture,
                MetallicRoughnessTexture = sawn.MetallicRoughnessTexture, OcclusionTexture = sawn.OcclusionTexture, HeightTexture = sawn.HeightTexture,
            };
            (_planks, _debarked) = ([grey, sawn], [grey, grey, old, grey]);
            (_stone, _sod, _clay, _grey, _sawn) = (null, null, null, null, null);
        }

        return _materials is not null;

        bool IsHere(MaterialTextures? maps, GenerationRequest? asked) => maps is not null || asked is not { } request || _maps.HasFailed(request.Key);
    }

    private Material[] MaterialsOf(PieceKind kind) => kind switch { PieceKind.Vessel => _clays, PieceKind.Board => _planks, PieceKind.Log => _debarked, _ => _materials! };

    private static Material Sodded(Material maps) => new()
    {
        BaseColor = Sod, Metallic = maps.Metallic, TextureScale = new float2(SodRepeats, SodRepeats), BaseColorTexture = maps.BaseColorTexture, NormalTexture = maps.NormalTexture,
        MetallicRoughnessTexture = maps.MetallicRoughnessTexture, OcclusionTexture = maps.OcclusionTexture, HeightTexture = maps.HeightTexture,
    };

    private int Failed()
    {
        var count = 0;
        foreach (var hasFailed in _failed)
        {
            count += hasFailed() ? 1 : 0;
        }

        return count;
    }

    private void Clear()
    {
        foreach (var instance in _instances)
        {
            _renderer.RemoveMesh(instance);
        }

        _instances.Clear();
    }

    private void DisposeMeshes()
    {
        foreach (var mesh in _meshes)
        {
            mesh.Dispose();
        }

        _meshes.Clear();
    }

    private static uint Byte(float value) => (uint)Math.Clamp(MathF.Round(value * 255), 0, 255);

    // One mesh of a structure and where it stands.
    private readonly record struct Piece(MeshBundle Mesh, double3 At, doubleQuat Turn, PieceKind Kind);

    private enum PieceKind
    {
        Wall, Building, Vessel, Board, Log,
    }

    private sealed class Sink<TRecipe, TOutput>(Action<UInt128, TOutput> take) : IGenerationSink<TRecipe, TOutput>
        where TRecipe : IRecipe
    {
        public void Integrate(UInt128 key, in TRecipe recipe, TOutput output) => take(key, output);
    }

    // The wall Generator with its masks turned into the sample's colours on the worker, so the main thread only hands over.
    private sealed class PaintedWall : Generator<WallRecipe, WallBundle>
    {
        // Linear RGB of the moss on what faces up, multiplied with the stone's maps.
        private static readonly Vector3 Moss = new(0.16f, 0.24f, 0.05f);
        private static readonly WallGenerator Wall = new();

        public override string Id => "painted-wall";

        public override int Version => Wall.Version;

        public override int LookRevision => Wall.LookRevision;

        public override WallBundle Generate(in WallRecipe recipe, in GenContext context)
        {
            var wall = Wall.Generate(recipe, context);
            return wall with { Stretches = [.. wall.Stretches.Select(static s => s with { Mesh = s.Mesh.Recolour(static v => Paint(v.Color)) })] };
        }

        // A vertex's colour from the wall's masks: a tint of its own for every stone, moss on what faces up, dark in the joints,
        // damp and dirty at the foot, pale with lichen on the cope.
        private static uint Paint(uint masks)
        {
            var up = (masks & 0xFF) / 255f;
            var cavity = ((masks >> 8) & 0xFF) / 255f;
            var tint = (masks >> 16) & 0xFF;
            var high = (masks >> 24) / 255f;
            var damp = Math.Clamp(1 - (high / 0.22f), 0, 1);
            var lichen = Math.Clamp((high - 0.78f) * 5, 0, 1) * (tint * 53 % 256) / 255f;
            var light = 0.42f + (0.55f * (tint * 37 % 256) / 255f);
            var warm = -0.09f + (0.2f * (tint * 91 % 256) / 255f);
            var moss = Math.Clamp((up - 0.72f + (0.25f * (tint * 13 % 256) / 255f)) * 3, 0, 0.85f);
            var stone = Vector3.Lerp(new Vector3(light * (0.92f + warm), light * 0.92f, light * (0.92f - warm)), new Vector3(0.95f, 0.97f, 0.86f), 0.6f * lichen);
            var colour = Vector3.Lerp(stone, Moss, moss) * (1 - (0.7f * cavity)) * Vector3.Lerp(Vector3.One, new Vector3(0.62f, 0.58f, 0.5f), damp);
            return Byte(colour.X) | (Byte(colour.Y) << 8) | (Byte(colour.Z) << 16) | 0xFF00_0000u;
        }
    }

    // The same for stone buildings, whose masks say themselves where moss and lichen grow. Lime and sod carry them too.
    private sealed class PaintedBuilding : Generator<StoneBuildingRecipe, StoneBuildingBundle>
    {
        private static readonly Vector3 Moss = new(0.17f, 0.25f, 0.05f);
        private static readonly Vector3 Lichen = new(0.95f, 0.97f, 0.8f);
        private static readonly StoneBuildingGenerator Building = new();

        public override string Id => "painted-building";

        public override int Version => Building.Version;

        public override int LookRevision => Building.LookRevision;

        public override StoneBuildingBundle Generate(in StoneBuildingRecipe recipe, in GenContext context)
        {
            var building = Building.Generate(recipe, context);
            return building with { Panels = [.. building.Panels.Select(static p => p with { Mesh = p.Mesh.Recolour(static v => Paint(v.Color)) })] };
        }

        private static uint Paint(uint masks)
        {
            var (moss, hollow, lichen) = ((masks & 0xFF) / 255f, ((masks >> 8) & 0xFF) / 255f, (masks >> 24) / 255f);
            var tint = (masks >> 16) & 0xFF;
            var light = 0.42f + (0.55f * (tint * 37 % 256) / 255f);
            var warm = -0.09f + (0.2f * (tint * 91 % 256) / 255f);
            var stone = Vector3.Lerp(new Vector3(light * (0.92f + warm), light * 0.92f, light * (0.92f - warm)), Lichen, 0.7f * lichen);
            var colour = Vector3.Lerp(stone, Moss, 0.85f * moss) * (1 - (0.6f * hollow));
            return Byte(colour.X) | (Byte(colour.Y) << 8) | (Byte(colour.Z) << 16) | 0xFF00_0000u;
        }
    }
}
