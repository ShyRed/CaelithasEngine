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

// Bodies of loose stones as the renderer has them: the walkers, and the player's figure until it is a person. Owned by the main
// thread. Showing one allocates nothing in a Frame once every stone has its mesh.
internal sealed class StoneFigures : IDisposable
{
    // The stones' texture: the weathered face of a loose stone, made for one repeat a metre.
    private const float MetresPerTile = 1;
    private const int TextureSize = 1024;

    private readonly GameContext _game;
    private readonly ImmutableArray<StoneWalker> _bodies;
    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<RockRecipe, MeshBundle> _requests;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _materialRequests;
    private readonly Dictionary<UInt128, MeshBundle> _made = [];
    private readonly StoneFigure[] _figures;
    private readonly int _meshesToMake;
    private MaterialTextures? _maps;
    private Material? _stone;
    private bool _asked;
    private int _meshes;

    public StoneFigures(GameContext game, ImmutableArray<StoneWalker> bodies)
    {
        (_game, _bodies) = (game, bodies);
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = GenerationBand.Assets, ScratchBytes = 64 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.Walkers"), pool: game.Generation);
        _requests = _scheduler.Add(new StoneGenerator(), new Sink<RockRecipe, MeshBundle>((key, stone) => _made[key] = stone));
        _materialRequests = _scheduler.Add(new MaterialTextureGenerator(), new Sink<MaterialRecipe, MaterialTextures>((_, maps) => _maps = maps), MaterialTextures.Codec);
        _figures = [.. bodies.Select(body => new StoneFigure(body, [.. body.Rocks.Select(rock => _requests.Generator.Key(rock))]))];
        _meshesToMake = _figures.Sum(static figure => figure.Meshes.Length);
    }

    public int Count => _figures.Length;

    // Whether every stone has its mesh.
    public bool IsMade => _meshes == _meshesToMake;

    public StoneFigure this[int index] => _figures[index];

    // Asks for the stones with the first call, and makes one mesh a Frame of those that have come.
    public void Make()
    {
        if (!_asked)
        {
            _asked = true;
            _materialRequests.Request(MaterialRecipe.From(MaterialTemplate.FieldStone, Seed.From(61), TextureSize), 0, out _);
            foreach (var body in _bodies)
            {
                foreach (var rock in body.Rocks)
                {
                    _requests.Request(rock, -1, out _);
                }
            }
        }

        if (IsMade)
        {
            return;
        }

        _scheduler.Integrate();
        if (_maps is null)
        {
            return;
        }

        _stone ??= _game.Rendering.CreateMaterial(_maps);
        foreach (var figure in _figures)
        {
            for (var i = 0; i < figure.Meshes.Length; i++)
            {
                if (figure.Meshes[i] is null && _made.TryGetValue(figure.Keys[i], out var bundle))
                {
                    figure.Meshes[i] = _game.Rendering.CreateMesh(bundle, [_stone]);
                    _meshes++;
                    return;
                }
            }
        }
    }

    // Puts a figure's stones where its driver's Pose has them, and its feet on the grass.
    [HotPath]
    public void Show(StoneFigure figure, FrameId frame)
    {
        for (var i = 0; i < figure.Body.Stones.Length; i++)
        {
            var stone = figure.Body.Stones[i];
            if (figure.Meshes[stone.Rock] is not { } mesh)
            {
                continue;
            }

            var (position, rotation) = figure.Driver.Pose.Place(stone.Bone, stone.Offset, stone.Turn);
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

// One body of stones, how it walks, and what of it is drawn.
internal sealed class StoneFigure(StoneWalker body, ImmutableArray<UInt128> keys)
{
    public StoneWalker Body { get; } = body;

    public GaitDriver Driver { get; } = new(body.Skeleton, body.Gait);

    public Mesh?[] Meshes { get; } = new Mesh?[body.Rocks.Length];

    public ImmutableArray<UInt128> Keys { get; } = keys;

    // Null is one that isn't drawn.
    public MeshInstance?[] Stones { get; } = new MeshInstance?[body.Stones.Length];

    // About as wide as a foot of its size.
    public float FootRadius { get; } = 0.24f * body.Skeleton.Bones[0].Position.Y;

    public double Age { get; set; }
}
