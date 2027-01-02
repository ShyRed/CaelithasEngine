using System.Collections.Immutable;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Terrain;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// Grounds made from numbers (GroundMaterials), each on a worker for the first world that needs it, and kept in the Asset Cache. Until one is there, and if it
// fails, its classes wear the rock and mud they always had, in their own colours (WorldGrounds).
internal sealed partial class MadeGrounds : IDisposable
{
    // As WorldPatterns: nobody waits long for them.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(15);

    // A volcano's walls and what falls off them are of broken lava as well, in colours of their own.
    private static readonly ImmutableArray<string> Broken = ["lava rock", "volcano rock", "lava scree", "volcano scree"];

    // A row for each ground: the class that wears it in its own mean colour, those that wear it in theirs, which worlds need it, the ground one repeat covers and
    // how deep the eye looks into it, in repeats. That is less than the relief that is lit: where two hexagons meet the look into the depth fades, which smears.
    // Where the ground is steep any depth does, so lava has none.
    private static readonly ImmutableArray<Kind> Kinds =
    [
        new("lava", [], HasVolcanoes, 4, 0, (size, isPlain) => GroundMaterials.Of(new LavaGround(), Seed.From(2), size, isPlain)),
        new("old lava", Broken, HasVolcanoes, 4, 0, (size, isPlain) => GroundMaterials.Of(RubbleGround.BrokenLava, Seed.From(3), size, isPlain)),
        new("ash", [], HasVolcanoes, 2, 0.008f, (size, isPlain) => GroundMaterials.Of(RubbleGround.Cinder, Seed.From(5), size, isPlain)),
        // Stones with steep sides: any depth to look into draws them out into spikes.
        new("hot desert", [], HasDeserts, 4, 0, (size, isPlain) => GroundMaterials.Of(RubbleGround.StonyPlain, Seed.From(6), size, isPlain)) { Join = HexJoin.Higher },
        new("cold desert", [], HasDeserts, 4, 0, (size, isPlain) => GroundMaterials.Of(RubbleGround.ColdPlain, Seed.From(7), size, isPlain)) { Join = HexJoin.Higher },

        // No depth to look into, as the ripples are a centimetre high. Hexagons mixed, as ripples run on from one into the next.
        new("sand", [], HasDeserts, 4, 0, (size, isPlain) => GroundMaterials.Of(SandGround.Dune, Seed.From(8), size, isPlain)),

        new("salt flat", [], HasDryBeds, 4, 0.004f, (size, isPlain) => GroundMaterials.Of(CrustGround.Salt, Seed.From(9), size, isPlain)) { Join = HexJoin.Higher },
        new("water ice", [Planets.SeaIce], HasIce, 4, 0, (size, isPlain) => GroundMaterials.Of(CrustGround.WaterIce, Seed.From(11), size, isPlain)) { Join = HexJoin.Higher },
        new("mud flat", [], HasDryBeds, 4, 0.004f, (size, isPlain) => GroundMaterials.Of(CrustGround.Mud, Seed.From(10), size, isPlain)) { Join = HexJoin.Higher },
    ];

    // TerrainMaterial.TileSize, which the sample leaves as it is.
    private const double TileMetres = 4;

    private readonly GameContext _game;
    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _requests;
    private readonly ILogger _logger;
    private readonly Dictionary<UInt128, Kind> _asked = [];
    private readonly Dictionary<string, ClassGround> _made = [];
    private readonly HashSet<string> _failed = [];
    private int _size;
    private bool _isPlain;
    private long _since;

    public MadeGrounds(GameContext game)
    {
        (_game, _logger) = (game, game.Logging.CreateLogger("CaelithasKingdoms.MadeGrounds"));
        _scheduler = new GenerationScheduler(
            // With the ground they lie on, as WorldPatterns: in a lower band they would come seconds after the player has landed on it.
            new GenerationOptions { Band = GenerationBand.Placement, CoarseBand = GenerationBand.Ground, ScratchBytes = 1 << 20 }, game.Assets.Cache, logger: _logger, pool: game.Generation);
        _requests = _scheduler.Add(new MaterialTextureGenerator(), new Sink(Take), MaterialTextures.Codec);
    }

    // Whether they are worth waiting for: not once those asked for are there, one has failed or it took too long. If they come later still, they are drawn from
    // then on.
    public bool IsAwaited { get; private set; }

    // The classes a world needs made ground for.
    public static IEnumerable<string> NeededBy(BodyRecipe recipe, WorldKind world) => Kinds.Where(kind => kind.IsNeeded(recipe, world)).Select(kind => kind.Class);

    // For a world the player goes to: what it needs and no world before it did. In the size of the first one's Quality, as another's comes with the next start of
    // the game.
    public void Want(in BodyRecipe recipe, WorldKind world, bool fine)
    {
        foreach (var kind in Kinds)
        {
            if (!kind.IsNeeded(recipe, world) || _asked.ContainsValue(kind))
            {
                continue;
            }

            (_size, _isPlain) = _size > 0 ? (_size, _isPlain) : (fine ? 1024 : 512, !fine);
            var ground = kind.Recipe(_size, _isPlain);
            _requests.RequestLadder([ground], 0, out _);
            _asked[_requests.Generator.Key(ground)] = kind;
            (_since, IsAwaited) = (_game.Time.GetTimestamp(), true);
        }
    }

    // Whether water has left flat ground behind somewhere (SurfaceClass.LakeBed).
    private static bool HasDryBeds(BodyRecipe recipe, WorldKind world) => recipe.Lakes is { HaveWater: true, Evaporation: > 0, WetTimes: > 1 };

    private static bool HasIce(BodyRecipe recipe, WorldKind world) => recipe.Ice.Growth > 0;

    private static bool HasVolcanoes(BodyRecipe recipe, WorldKind world) => recipe.Landforms.VolcanoChains is not 0 || recipe.Landforms.SteepVolcanoes is not 0;

    // Green worlds too: half of One Continent's land is too dry for plants, and a fifth of Giant Mountains' (2026-12-30).
    private static bool HasDeserts(BodyRecipe recipe, WorldKind world) => world is not (WorldKind.Airless or WorldKind.Frozen);

    // Whether one came in this Frame.
    public bool Arrive()
    {
        if (_made.Count == _asked.Count)
        {
            return false;
        }

        var before = _made.Count;
        _scheduler.Integrate();
        if (_made.Count == _asked.Count)
        {
            IsAwaited = false;
        }
        else if (IsAwaited)
        {
            // One that failed for an earlier world isn't waited for again.
            var hasNewlyFailed = false;
            foreach (var (key, kind) in _asked)
            {
                hasNewlyFailed |= _requests.HasFailed(key) && _failed.Add(kind.Class);
            }

            if (hasNewlyFailed || _made.Count + _failed.Count >= _asked.Count || _game.Time.GetElapsedTime(_since) > Longest)
            {
                IsAwaited = false;
                LogPlain(_logger, _made.Count, _asked.Count);
            }
        }

        return _made.Count != before;
    }

    // Those that are there, in place of what the classes wear without them.
    public GroundByClass On(GroundByClass grounds)
    {
        foreach (var kind in Kinds)
        {
            if (!_made.TryGetValue(kind.Class, out var made))
            {
                continue;
            }

            grounds = grounds.With(kind.Class, made with { Weathering = grounds[kind.Class].Weathering });
            foreach (var other in kind.Others)
            {
                grounds = grounds.With(other, grounds[other] with { Layer = made.Layer });
            }
        }

        return grounds;
    }

    public void Dispose() => _scheduler.Dispose();

    private void Take(UInt128 key, MaterialTextures maps)
    {
        var kind = _asked[key];
        var repeats = (float)(TileMetres / kind.TileMetres);

        // Low reads two maps in place of four and has no depth to look into: each read counts on an integrated GPU.
        var renderer = _game.Rendering;
        var material = _isPlain
            ? new Material
            {
                BaseColorTexture = renderer.CreateTexture(maps.Albedo), NormalTexture = renderer.CreateTexture(maps.Normal), Roughness = maps.MeanRoughness(),
                TextureScale = new float2(repeats, repeats),
            }
            : renderer.CreateMaterial(maps, textureScale: new float2(repeats, repeats), heightScale: kind.Depth, hexJoin: kind.Join);
        _made[kind.Class] = new ClassGround(new TerrainLayer(material), maps.MeanColour());
    }

    [LoggerMessage(1, LogLevel.Warning, "Ground goes without some of its own materials for now: {Made} of {All} are there.")]
    private static partial void LogPlain(ILogger logger, int made, int all);

    private sealed record Kind(
        string Class, ImmutableArray<string> Others, Func<BodyRecipe, WorldKind, bool> IsNeeded, double TileMetres, float Depth, Func<int, bool, MaterialRecipe> Recipe)
    {
        // Mixed, single stones and the plates of a crust smear into those of another place on it. Ripples run on.
        public HexJoin Join { get; init; }
    }

    private sealed class Sink(Action<UInt128, MaterialTextures> take) : IGenerationSink<MaterialRecipe, MaterialTextures>
    {
        public void Integrate(UInt128 key, in MaterialRecipe recipe, MaterialTextures output) => take(key, output);
    }
}
