using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;

namespace CaelithasKingdoms.Game;

// What the game's horse wears to be ridden: saddle, bridle and reins of plain leather on a wool pad, over its WholeHorse. Made once, in the background, and shown as often as one likes (TackShown); it wears the
// materials that people's clothes are made of. Owned by the main thread.
internal sealed class HorseTack : IDisposable
{
    private readonly GameContext _game;
    private readonly PersonClothes _clothes;
    private readonly GenerationScheduler _scheduler;
    private Mesh? _mesh;

    public HorseTack(GameContext game, PersonClothes clothes, WholeHorse horse)
    {
        (_game, _clothes) = (game, clothes);
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = NearContent.Band, ScratchBytes = 64 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.Tack"), pool: game.Generation);
        _scheduler.Add(new TackGenerator(), new Sink(this)).Request(new TackRecipe(horse.Kind.Recipe, TackPlan.Riding) { Hair = horse.Kind.Hair }, horse.Priority, out _);
    }

    // Where riders sit comes out of it too (Seat.Of). Null until it is made.
    public TackBundle? Tack { get; private set; }

    // Whether it can be shown.
    public bool IsReady => _mesh is not null;

    // Each Frame until it is ready.
    public void Make()
    {
        if (IsReady)
        {
            return;
        }

        _scheduler.Integrate();

        // By TackGenerator's slots.
        if (Tack is { } tack && _clothes.Leather is { } leather && _clothes.Wool is { } wool && _clothes.Metal is { } metal)
        {
            _mesh = _game.Rendering.CreateMesh(tack.Mesh, [leather, wool, metal]);
        }
    }

    // On one horse. bones: how many the animal has by itself.
    public TackShown Show(int bones) => _mesh is { } mesh && Tack is { } tack ? new TackShown(_game.Rendering, tack, mesh, bones) : throw new InvalidOperationException("The tack isn't made yet: wait for IsReady.");

    // After all that show it.
    public void Dispose()
    {
        _mesh?.Dispose();
        _scheduler.Dispose();
        _mesh = null;
    }

    private sealed class Sink(HorseTack owner) : IGenerationSink<TackRecipe, TackBundle>
    {
        public void Integrate(UInt128 key, in TackRecipe recipe, TackBundle output) => owner.Tack = output;
    }
}

// The tack on one horse: its mesh, and the reins and stirrups that swing. Who holds them says so at Lines before Put; else the reins lie over the pommel and the stirrups hang.
internal sealed class TackShown(Renderer rendering, TackBundle tack, Mesh mesh, int bones) : IDisposable
{
    private readonly Pose _pose = new(tack.Skeleton);
    private MeshInstance? _shown;

    // In the order of the tack's lines.
    public SwingingChains Lines { get; } = new(tack.Skeleton, tack.Names, ChainPlan.Of(tack)!);

    // After the horse's whole pose, and after that of who sits on it, or the reins lag behind their hands.
    [HotPath]
    public void Put(UniversePosition at, Pose horse, double3 gravity, double3 wind, double seconds)
    {
        _pose.Follow(horse, bones);
        Lines.Apply(_pose, gravity, wind, seconds);
        (_shown ??= rendering.AddMesh(mesh, at)).Position = at;
        _shown.Rotation = _pose.Axes;
        _shown.SetPose(_pose.Bones);
    }

    public void Dispose()
    {
        if (_shown is { } shown)
        {
            rendering.RemoveMesh(shown);
        }

        _shown = null;
    }
}
