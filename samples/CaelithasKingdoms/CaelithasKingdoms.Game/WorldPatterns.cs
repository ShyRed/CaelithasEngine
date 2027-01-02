using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Terrain;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// The one texture that tells where woods end on another world's ground, how its rock is weathered and where bushes stand (WorldGrounds). Made once beside the game,
// long before a player can go there, and kept in the Asset Cache.
// Without it each class is its plain self, so nobody waits long for it.
internal sealed partial class WorldPatterns : IDisposable
{
    private readonly GameContext _game;
    // It takes a second or two on a desktop, once.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(10);

    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<GroundPatternRecipe, GroundPatterns> _requests;
    private readonly UInt128 _key;
    private readonly ILogger _logger;
    private readonly long _since;
    private (Texture Texture, double Metres)? _made;

    public WorldPatterns(GameContext game)
    {
        (_game, _since, _logger) = (game, game.Time.GetTimestamp(), game.Logging.CreateLogger("CaelithasKingdoms.WorldPatterns"));
        _scheduler = new GenerationScheduler(
            // With the ground it is for: a trip away waits for it, and in a lower band it would give way to all of the home's. As a Ladder's only rung, so that
            // it never takes the threads kept for Surface Chunks.
            new GenerationOptions { Band = GenerationBand.Placement, CoarseBand = GenerationBand.Ground, ScratchBytes = 1 << 20 }, game.Assets.Cache, logger: _logger, pool: game.Generation);
        _requests = _scheduler.Add(new GroundPatternGenerator(), new Sink(patterns => _made = (game.Rendering.CreateTexture(patterns.Texture), patterns.Metres)), GroundPatterns.Codec);
        var recipe = new GroundPatternRecipe(Seed.From(42));
        _key = _requests.Generator.Key(recipe);
        _requests.RequestLadder([recipe], 0, out _);
    }

    // Whether it is worth waiting for: not once it is there, has failed or took too long. If it comes later still, it is drawn from then on.
    public bool IsAwaited { get; private set; } = true;

    // Whether they came in this Frame.
    public bool Arrive()
    {
        if (_made is not null)
        {
            return false;
        }

        _scheduler.Integrate();
        if (_made is not null)
        {
            IsAwaited = false;
            return true;
        }

        if (IsAwaited && (_requests.HasFailed(_key) || _game.Time.GetElapsedTime(_since) > Longest))
        {
            IsAwaited = false;
            LogPlain(_logger, _requests.HasFailed(_key));
        }

        return false;
    }

    public GroundByClass On(GroundByClass grounds) => _made is { } made ? grounds.WithPatterns(made.Texture, made.Metres) : grounds;

    public void Dispose() => _scheduler.Dispose();

    [LoggerMessage(1, LogLevel.Warning, "Other worlds go without woods and weathered rock on their ground for now, as the ground patterns aren't there. Failed: {HasFailed}")]
    private static partial void LogPlain(ILogger logger, bool hasFailed);

    private sealed class Sink(Action<GroundPatterns> take) : IGenerationSink<GroundPatternRecipe, GroundPatterns>
    {
        public void Integrate(UInt128 key, in GroundPatternRecipe recipe, GroundPatterns output) => take(output);
    }
}
