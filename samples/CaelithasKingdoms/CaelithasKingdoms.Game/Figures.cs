using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;

namespace CaelithasKingdoms.Game;

// Bodies as the renderer has them, of loose stones or an animal's in one piece that bends: the walkers, and the player's figure until it is
// a person. Owned by the main thread. Showing one allocates nothing in a Frame once all have their meshes.
internal sealed class Figures : IDisposable
{
    // The stones' texture: the weathered face of a loose stone, made for one repeat a metre.
    private const float MetresPerTile = 1;
    private const int TextureSize = 1024;

    // The fur's: one repeat in half a metre, and one over its mean.
    private const float FurMetresPerTile = 0.5f;
    private const float FurBrightness = 1.4f;
    private static readonly MaterialRecipe FurRecipe = MaterialRecipe.From(MaterialTemplate.Fur, Seed.From(62), TextureSize);

    private readonly GameContext _game;
    private readonly ImmutableArray<WalkerBody> _bodies;
    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<RockRecipe, MeshBundle> _requests;
    private readonly GeneratorRequests<AnimalMeshRecipe, MeshBundle> _animalRequests;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _materialRequests;
    private readonly Dictionary<UInt128, MeshBundle> _made = [];
    private readonly Figure[] _figures;
    private readonly int _meshesToMake;
    private MaterialTextures? _maps;
    private Material? _stone;
    private MaterialTextures? _fur;
    private Material? _coat;
    private UInt128 _furKey;
    private bool _asked;
    private int _meshes;

    public Figures(GameContext game, ImmutableArray<WalkerBody> bodies)
    {
        (_game, _bodies) = (game, bodies);
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = GenerationBand.Assets, ScratchBytes = 64 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.Walkers"), pool: game.Generation);
        _requests = _scheduler.Add(new StoneGenerator(), new Sink<RockRecipe, MeshBundle>((key, stone) => _made[key] = stone));
        _animalRequests = _scheduler.Add(new HideGenerator(), new Sink<AnimalMeshRecipe, MeshBundle>((key, animal) => _made[key] = animal));
        _materialRequests = _scheduler.Add(new MaterialTextureGenerator(), new Sink<MaterialRecipe, MaterialTextures>((key, maps) => (_maps, _fur) = key == _furKey ? (_maps, maps) : (maps, _fur)), MaterialTextures.Codec);
        _figures = [.. bodies.Select(body => new Figure(body, body.Animal is { } animal ? [_animalRequests.Generator.Key(Dressed(animal))] : [.. body.Stone!.Rocks.Select(rock => _requests.Generator.Key(rock))]))];
        _meshesToMake = _figures.Sum(static figure => figure.Meshes.Length);
    }

    public int Count => _figures.Length;

    // Whether every stone and every animal has its mesh.
    public bool IsMade => _meshes == _meshesToMake;

    public Figure this[int index] => _figures[index];

    // Asks for the stones with the first call, and makes one mesh a Frame of those that have come.
    public void Make()
    {
        if (!_asked)
        {
            _asked = true;
            if (_bodies.Any(static body => body.Stone is not null))
            {
                _materialRequests.Request(MaterialRecipe.From(MaterialTemplate.FieldStone, Seed.From(61), TextureSize), 0, out _);
            }

            if (_bodies.Any(static body => body.Animal is not null))
            {
                _furKey = _materialRequests.Generator.Key(FurRecipe);
                _materialRequests.Request(FurRecipe, 0, out _);
            }

            foreach (var body in _bodies)
            {
                foreach (var rock in body.Stone?.Rocks ?? [])
                {
                    _requests.Request(rock, -1, out _);
                }

                if (body.Animal is { } animal)
                {
                    _animalRequests.Request(Dressed(animal), -1, out _);
                }
            }
        }

        if (IsMade)
        {
            return;
        }

        _scheduler.Integrate();
        if (_maps is not null)
        {
            _stone ??= _game.Rendering.CreateMaterial(_maps);
        }

        if (_fur is not null && _coat is null)
        {
            // What colour it is comes with the mesh; the texture's own grey is made up for.
            var orm = _game.Rendering.CreateTexture(_fur.OcclusionRoughnessMetallic);
            _coat = new Material
            {
                BaseColor = new(FurBrightness, FurBrightness, FurBrightness, 1),
                BaseColorTexture = _game.Rendering.CreateTexture(_fur.Albedo),
                NormalTexture = _game.Rendering.CreateTexture(_fur.Normal),
                MetallicRoughnessTexture = orm,
                OcclusionTexture = orm,
                HeightScale = 0,
            };
        }

        foreach (var figure in _figures)
        {
            for (var i = 0; i < figure.Meshes.Length; i++)
            {
                if (figure.Meshes[i] is null && (figure.Body.Stone is null ? _coat : _stone) is { } material && _made.TryGetValue(figure.Keys[i], out var bundle))
                {
                    figure.Meshes[i] = _game.Rendering.CreateMesh(bundle, [material]);
                    _meshes++;
                    return;
                }
            }
        }
    }

    // Puts a figure's stones where its driver's Pose has them, or bends an animal into it, and its feet on the grass. seconds: what its time
    // went on by, for what hangs loose on an animal.
    [HotPath]
    public void Show(Figure figure, FrameId frame, double seconds = 0)
    {
        var pose = figure.Driver.Pose;
        if (figure.Body.Stone is null && figure.Meshes[0] is { } hide)
        {
            var at = new UniversePosition(frame, pose.Origin);
            var body = figure.Stones[0] ??= _game.Rendering.AddMesh(hide, at);
            (body.Position, body.Rotation) = (at, pose.Axes);

            // They have no weight of their own: the pose has them as they hang.
            figure.Loose?.Apply(pose, default, _game.Rendering.WindAt(at), seconds);
            body.SetPose(pose.Bones);
        }

        var stones = figure.Body.Stone is { } made ? made.Stones : [];
        for (var i = 0; i < stones.Length; i++)
        {
            var stone = stones[i];
            if (figure.Meshes[stone.Rock] is not { } mesh)
            {
                continue;
            }

            var (position, rotation) = pose.Place(stone.Bone, stone.Offset, stone.Turn);
            var place = new UniversePosition(frame, position);
            if (figure.Stones[i] is not { } instance)
            {
                instance = figure.Stones[i] = _game.Rendering.AddMesh(mesh, place);
                instance.Scale = stone.Scale;
            }

            (instance.Position, instance.Rotation) = (place, rotation);
        }

        foreach (ref readonly var foot in figure.Driver.Feet)
        {
            if (foot.IsDown)
            {
                _game.Rendering.GrassContacts.TryAdd(new GrassContact(new UniversePosition(frame, foot.Position), default, figure.FootRadius));
            }
        }
    }

    private static AnimalMeshRecipe Dressed(in AnimalRecipe animal) => new(animal, AnimalCoat.RedDeerSummer);

    // Takes the stones out of the renderer; their meshes stay.
    public void Clear()
    {
        foreach (var figure in _figures)
        {
            for (var i = 0; i < figure.Stones.Length; i++)
            {
                if (figure.Stones[i] is { } instance)
                {
                    _game.Rendering.RemoveMesh(instance);
                    figure.Stones[i] = null;
                }
            }
        }
    }

    public void Dispose()
    {
        Clear();
        _scheduler.Dispose();
    }

    // An animal with texture coordinates: its hair lies along its sides.
    private sealed class HideGenerator : Generator<AnimalMeshRecipe, MeshBundle>
    {
        private readonly AnimalMeshGenerator _animals = new();

        public override string Id => "kingdoms-hide";

        public override int Version => _animals.Version;

        public override MeshBundle Generate(in AnimalMeshRecipe recipe, in GenContext context) => _animals.Generate(recipe, context).WithBoxUvs(FurMetresPerTile);
    }

    // A walker's stone: a rock with texture coordinates, its masks turned into what its Material's colour is multiplied by.
    private sealed class StoneGenerator : Generator<RockRecipe, MeshBundle>
    {
        private static readonly Vector3 Moss = new(0.3f, 0.5f, 0.16f);
        private readonly RockGenerator _rocks = new();

        public override string Id => "kingdoms-walker-stone";

        public override int Version => _rocks.Version;

        public override MeshBundle Generate(in RockRecipe recipe, in GenContext context)
        {
            // Each stone from a place of its own: some lighter, some darker, some warmer.
            var (light, warm) = ((float)recipe.Seed.At(101).ToUnitDouble(), (float)recipe.Seed.At(102).ToUnitDouble());
            var stone = new Vector3(1, 0.97f - (0.05f * warm), 0.94f - (0.16f * warm)) * (0.62f + (0.38f * light));
            return _rocks.Generate(recipe, context).WithBoxUvs(MetresPerTile).Recolour(vertex => Paint(vertex.Color, stone));
        }

        // Mossy where it faces up at rest, darker in cavities and on alternate strata.
        private static uint Paint(uint masks, Vector3 stone)
        {
            var (up, cavity, layer) = ((masks & 0xFF) / 255f, ((masks >> 8) & 0xFF) / 255f, (masks >> 16) & 1);
            var colour = Vector3.Lerp(stone, Moss, Math.Clamp((up - 0.88f) / 0.12f, 0, 1) * 0.8f) * (1 - (cavity * 0.6f) - (layer * 0.1f));
            return Byte(colour.X) | (Byte(colour.Y) << 8) | (Byte(colour.Z) << 16) | 0xFF00_0000u;

            static uint Byte(float value) => (uint)Math.Clamp(MathF.Round(value * 255), 0, 255);
        }
    }

    private sealed class Sink<TRecipe, TOutput>(Action<UInt128, TOutput> take) : IGenerationSink<TRecipe, TOutput>
        where TRecipe : struct, IRecipe
    {
        public void Integrate(UInt128 key, in TRecipe recipe, TOutput output) => take(key, output);
    }
}

// One body, how it walks, and what of it is drawn.
internal sealed class Figure(WalkerBody body, ImmutableArray<UInt128> keys)
{
    public WalkerBody Body { get; } = body;

    public GaitDriver Driver { get; } = new(body.Skeleton, body.Gait);

    public Mesh?[] Meshes { get; } = new Mesh?[keys.Length];

    public ImmutableArray<UInt128> Keys { get; } = keys;

    // Its stones, or the one body of an animal. Null is one that isn't drawn.
    public MeshInstance?[] Stones { get; } = new MeshInstance?[body.Stone?.Stones.Length ?? 1];

    // About as wide as a foot of its size; a hoof parts the grass with the leg above it.
    public float FootRadius { get; } = (body.Stone is null ? 0.1f : 0.24f) * body.Skeleton.Bones[0].Position.Y;

    public double Age { get; set; }

    // An animal's tail and ears, if its plan lets them swing.
    public SwingingChains? Loose { get; } = body.Animal is { } animal ? LooseOf(animal) : null;

    private static SwingingChains? LooseOf(in AnimalRecipe recipe)
    {
        var animal = new AnimalGenerator().Generate(recipe, new GenContext(new GenScratch(0)));
        return ChainPlan.Of(animal) is { } plan ? new SwingingChains(animal.Skeleton, animal.Names, plan, recipe.Seed) : null;
    }
}
