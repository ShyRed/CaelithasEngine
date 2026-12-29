using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Terrain;

namespace CaelithasKingdoms.Game;

// The one texture that tells where woods end on another world's ground, how its rock is weathered and where bushes stand (WorldGrounds). Made once beside the game,
// long before a player can go there, and kept in the Asset Cache.
internal sealed class WorldPatterns : IDisposable
{
    private readonly GameContext _game;
    private readonly GenerationScheduler _scheduler;
    private (Texture Texture, double Metres)? _made;

    public WorldPatterns(GameContext game)
    {
        _game = game;
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = GenerationBand.Assets, ScratchBytes = 1 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.WorldPatterns"), pool: game.Generation);
        _scheduler.Add(new GroundPatternGenerator(), new Sink(patterns => _made = (game.Rendering.CreateTexture(patterns.Texture), patterns.Metres)), GroundPatterns.Codec)
            .Request(new GroundPatternRecipe(Seed.From(42)), 0, out _);
    }

    public bool IsMade => _made is not null;

    // Whether they came in this Frame.
    public bool Arrive()
    {
        if (IsMade)
        {
            return false;
        }

        _scheduler.Integrate();
        return IsMade;
    }

    public GroundByClass On(GroundByClass grounds) => _made is { } made ? grounds.WithPatterns(made.Texture, made.Metres) : grounds;

    public void Dispose() => _scheduler.Dispose();

    private sealed class Sink(Action<GroundPatterns> take) : IGenerationSink<GroundPatternRecipe, GroundPatterns>
    {
        public void Integrate(UInt128 key, in GroundPatternRecipe recipe, GroundPatterns output) => take(output);
    }
}
