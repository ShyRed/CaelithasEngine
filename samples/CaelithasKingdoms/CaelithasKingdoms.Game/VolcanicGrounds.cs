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

// Young lava, old lava and cinder, made on a worker for the first world that has volcanoes and kept in the Asset Cache. Until they are there, and if one fails,
// their classes wear the rock and mud they always had, in their own colours (WorldGrounds).
internal sealed partial class VolcanicGrounds : IDisposable
{
    // As WorldPatterns: nobody waits long for them.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(15);

    // A volcano's walls and what falls off them are of broken lava as well, in colours of their own.
    private static readonly ImmutableArray<string> Broken = ["lava rock", "volcano rock", "lava scree", "volcano scree"];

    // Each with the class that wears it, the ground one repeat covers and how deep the eye looks into it, in repeats. That is less than the relief that is lit:
    // where two hexagons meet the look into the depth fades, which smears. On steep walls any depth does, so broken lava has none.
    private static readonly ImmutableArray<Kind> Kinds =
    [
        new("lava", 4, 0.008f, (size, isPlain) => GroundMaterials.Of(new LavaGround(), Seed.From(1), size, isPlain)),
        new("old lava", 4, 0, (size, isPlain) => GroundMaterials.Of(RubbleGround.BrokenLava, Seed.From(3), size, isPlain)),
        new("ash", 2, 0.008f, (size, isPlain) => GroundMaterials.Of(RubbleGround.Cinder, Seed.From(5), size, isPlain)),
    ];

    // TerrainMaterial.TileSize, which the sample leaves as it is.
    private const double TileMetres = 4;

    private readonly GameContext _game;
    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _requests;
    private readonly ILogger _logger;
    private readonly Dictionary<UInt128, Kind> _asked = [];
    private readonly Dictionary<string, ClassGround> _made = [];
    private int _size;
    private bool _isPlain;
    private long _since;

    public VolcanicGrounds(GameContext game)
    {
        (_game, _logger) = (game, game.Logging.CreateLogger("CaelithasKingdoms.VolcanicGrounds"));
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = GenerationBand.Assets, ScratchBytes = 1 << 20 }, game.Assets.Cache, logger: _logger, pool: game.Generation);
        _requests = _scheduler.Add(new MaterialTextureGenerator(), new Sink(Take), MaterialTextures.Codec);
    }

    // Whether they are worth waiting for: not once they are there, one has failed or it took too long. If they come later still, they are drawn from then on.
    public bool IsAwaited { get; private set; }

    public static bool Has(in BodyRecipe recipe) => recipe.Landforms.VolcanoChains is not 0 || recipe.Landforms.SteepVolcanoes is not 0;

    // For a world the player goes to. Asks once: another Quality's size comes with the next start of the game.
    public void Want(in BodyRecipe recipe, bool fine)
    {
        if (_size > 0 || !Has(recipe))
        {
            return;
        }

        (_size, _isPlain, _since, IsAwaited) = (fine ? 1024 : 512, !fine, _game.Time.GetTimestamp(), true);
        foreach (var kind in Kinds)
        {
            _requests.Request(kind.Recipe(_size, _isPlain), 0, out var request);
            _asked[request.Key] = kind;
        }
    }

    // Whether one came in this Frame.
    public bool Arrive()
    {
        if (_size == 0 || _made.Count == Kinds.Length)
        {
            return false;
        }

        var before = _made.Count;
        _scheduler.Integrate();
        if (_made.Count == Kinds.Length)
        {
            IsAwaited = false;
        }
        else if (IsAwaited && (_asked.Keys.Any(_requests.HasFailed) || _game.Time.GetElapsedTime(_since) > Longest))
        {
            IsAwaited = false;
            LogPlain(_logger, _made.Count, Kinds.Length);
        }

        return _made.Count != before;
    }

    // Those that are there, in place of what the classes wear without them.
    public GroundByClass On(GroundByClass grounds)
    {
        foreach (var (name, made) in _made)
        {
            grounds = grounds.With(name, made with { Weathering = grounds[name].Weathering });
            if (name == "old lava")
            {
                foreach (var broken in Broken)
                {
                    grounds = grounds.With(broken, grounds[broken] with { Layer = made.Layer });
                }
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
            : renderer.CreateMaterial(maps, textureScale: new float2(repeats, repeats), heightScale: kind.Depth);
        _made[kind.Class] = new ClassGround(new TerrainLayer(material), maps.MeanColour());
    }

    [LoggerMessage(1, LogLevel.Warning, "Volcanic ground goes without its own materials for now: {Made} of {All} are there.")]
    private static partial void LogPlain(ILogger logger, int made, int all);

    private sealed record Kind(string Class, double TileMetres, float Depth, Func<int, bool, MaterialRecipe> Recipe);

    private sealed class Sink(Action<UInt128, MaterialTextures> take) : IGenerationSink<MaterialRecipe, MaterialTextures>
    {
        public void Integrate(UInt128 key, in MaterialRecipe recipe, MaterialTextures output) => take(key, output);
    }
}
