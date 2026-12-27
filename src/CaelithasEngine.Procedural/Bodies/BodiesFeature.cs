using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How generated bodies are made: <see cref="BodyFeatures.UseBodies"/>.</summary>
public sealed record BodiesOptions
{
    /// <summary>Whether exact ground is kept in the Asset Cache, if the app has one: true unless set. Without, it is made anew in
    /// every run, to look at how it arrives or to measure it. The maps of whole bodies are kept all the same.</summary>
    public bool IsGroundCached { get; init; } = true;

    /// <summary>The memory all bodies together may keep that nobody wants (<see cref="BodyList.MemoryBytes"/>). Null, the default,
    /// for 256 MiB where the app runs a client and 1.5 GiB where it only hosts an Authority.</summary>
    public long? MemoryBytes { get; init; }
}

/// <summary>Gives the app <c>game.Bodies</c>. Added by <see cref="BodyFeatures.UseBodies"/>.</summary>
/// <remarks>Finished work comes in at the start of each Frame where the app runs a client, and of each Tick where it only hosts
/// an Authority. So with both in one process the list belongs to the main thread, and so do the frames its bodies are placed
/// in (<see cref="BodyPlace.Frames"/>). It reads and writes the Asset Cache where
/// the app has one; without, a body added again is made again.</remarks>
public sealed class BodiesFeature(BodiesOptions? options) : Feature
{
    /// <inheritdoc/>
    public override string UseCall => "UseBodies()";

    /// <inheritdoc/>
    protected override void Validate(FeatureCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        if (check.Has<ClientFeature>())
        {
            check.Require<ClientFeature>("UseClient(...)");
        }
        else if (check.Has<AuthorityFeature>())
        {
            check.Require<AuthorityFeature>("UseAuthority()");
        }
        else
        {
            check.Report("UseBodies() needs Frames or Ticks to take finished bodies in: add UseClient(...) or UseAuthority().");
        }

        // Optional, but where there is one it has to start first, or nothing would be cached.
        if (check.Has<AssetsFeature>())
        {
            check.Require<AssetsFeature>("UseAssets()");
        }
    }

    /// <inheritdoc/>
    protected override void Start(GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var cache = game.Services.TryGet<AssetLibrary>(out var assets) ? assets.Cache : null;
        var isDrawn = game.Services.TryGet<Client>(out var client);
        var (logger, chosen) = (game.Logging.CreateLogger("CaelithasEngine.Bodies"), options ?? new BodiesOptions());
        var bodies = new BodyList(
            new BodyBakes(game.Generation, cache, logger, game.Time),
            new BodyRegions(game.Generation, chosen.IsGroundCached ? cache : null, logger, game.Time) { IsDrawn = isDrawn },
            game.Time)
        {
            MemoryBytes = chosen.MemoryBytes ?? (isDrawn ? BodyList.ClientMemory : BodyList.ServerMemory),
        };
        game.Services.Add(bodies);
        if (client is not null)
        {
            client.Add(new InFrames(bodies));
        }
        else
        {
            game.Authority.Add(new InTicks(bodies));
        }
    }

    private sealed class InFrames(BodyList bodies) : IFrameSystem
    {
        public void Frame(in FrameContext frame) => bodies.Integrate();
    }

    private sealed class InTicks(BodyList bodies) : ITickSystem
    {
        public void Tick(in TickContext tick) => bodies.Integrate();
    }
}

/// <summary>The <c>Use…</c> call for generated bodies.</summary>
public static class BodyFeatures
{
    /// <summary>Gives the app <c>game.Bodies</c>, which makes Orbital Bodies from Recipes while the game runs.</summary>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args).UseAuthority().UseAssets().UseBodies().Build();
    /// var world = app.Context.Bodies.Add(new BodyRecipe { Seed = Seed.From(42) });
    /// </code>
    /// </example>
    public static EngineAppBuilder UseBodies(this EngineAppBuilder builder, BodiesOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new BodiesFeature(options));
    }
}

/// <summary>The generated bodies on the <see cref="GameContext"/>.</summary>
public static class BodyServices
{
    extension(GameContext game)
    {
        /// <summary>The generated Orbital Bodies. Get it in a Feature's <c>Start</c> and keep it.</summary>
        /// <exception cref="InvalidOperationException">The app doesn't use the Bodies Feature.</exception>
        public BodyList Bodies => game.Services.TryGet<BodyList>(out var bodies)
            ? bodies
            : throw new InvalidOperationException("The app has no generated bodies. Call builder.UseBodies(), and require BodiesFeature in Validate.");
    }
}
