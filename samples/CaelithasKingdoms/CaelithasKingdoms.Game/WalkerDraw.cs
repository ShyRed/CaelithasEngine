using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.UI;
using CaelithasEngine.Universe;

namespace CaelithasKingdoms.Game;

// The stone walkers of the morning: an Authority moves them (WalkerSystem), and this draws them. Used after DawnFeature, so
// that a Frame reads the player's new place, and before the renderer. Only when there are walkers: a game without them hosts
// no Authority and pays nothing.
internal sealed class WalkerFeature(int count, bool hasStructures, bool stopForPlayer) : Feature
{
    private const string Flag = "--walkers";
    private const string Push = ":push";

    // How many a game without a flag has.
    private const int Usual = 3;

    public override string UseCall => "Use(new WalkerFeature(count, hasStructures, stopForPlayer))";

    public override ProcessRoles Roles => ProcessRoles.Client;

    // --walkers 3, or --walkers 3:push for ones that don't stop for the player. A command line that says nothing of them has none, so that runs that measure, capture or test stay as they
    // are; only a game started without any flag has the usual ones.
    public static (int Count, bool StopForPlayer) Read(IReadOnlyList<string> args)
    {
        var hasFlags = false;
        for (var i = 0; i < args.Count; i++)
        {
            hasFlags |= args[i].StartsWith("--", StringComparison.Ordinal);
            if (args[i] == Flag)
            {
                var value = i + 1 < args.Count ? args[i + 1] : "";
                var pushes = value.EndsWith(Push, StringComparison.Ordinal);
                return int.TryParse(pushes ? value.AsSpan(0, value.Length - Push.Length) : value, NumberStyles.None, CultureInfo.InvariantCulture, out var walkers) && walkers <= WalkerRules.Most
                    ? (walkers, !pushes)
                    : throw new ArgumentException($"{Flag} needs how many walk, 0 to {WalkerRules.Most}, such as {Flag} 3, or {Flag} 3{Push} for ones that don't stop for the player, not '{value}'.", nameof(args));
            }
        }

        return (hasFlags ? 0 : Usual, true);
    }

    protected override void Validate(FeatureCheck check) => check.Require<AuthorityFeature>("UseAuthority()");

    protected override void Start(GameContext game)
    {
        var rules = new WalkerRules(DawnWorld.Generate(DawnRecipe.Sample), count, hasStructures, stopForPlayer);
        game.Authority.Add(new WalkerSystem(game.Authority.World, rules));
        var draw = new WalkerDraw(game, rules);
        game.Client.Add(draw);
        game.Services.Add(draw);
    }
}

internal static class WalkerFeatures
{
    // None leaves the game as it is without them: no Authority, no World and no Tick.
    public static EngineAppBuilder UseWalkers(this EngineAppBuilder builder, int count, bool hasStructures, bool stopForPlayer) =>
        count == 0 ? builder : builder.UseAuthority().Use(new WalkerFeature(count, hasStructures, stopForPlayer));
}

// Owned by the main thread. Allocates nothing in a Frame once every stone has its mesh.
internal sealed class WalkerDraw : IFrameSystem, IDisposable
{
    private readonly GameContext _game;
    private readonly WalkerRules _rules;
    private readonly long _delay;
    private readonly PlayerState[] _player = new PlayerState[1];
    private readonly StoneFigures _walkers;
    private DawnScene? _scene;
    private int _morning;
    private bool _wasPlaying;

    public WalkerDraw(GameContext game, WalkerRules rules)
    {
        (_game, _rules) = (game, rules);

        // Two Ticks ago, so that there is a newer state to blend towards even when a Tick starts late.
        _delay = 2 * game.Time.TimestampFrequency / game.Authority.TicksPerSecond;
        _walkers = new StoneFigures(game, [.. rules.Bodies]);
    }

    // Whether they are drawn: a measurement's segment compares the walk without (Walkers=false). They go on unseen.
    public bool IsShown { get; set; } = true;

    // How many walkers are drawn.
    public int CountShown => IsShown ? _walkers.Count : 0;

    // Whether every stone has its mesh.
    public bool IsMade => _walkers.IsMade;

    // A walker's stones as the renderer has them; null is one that isn't drawn.
    public ReadOnlySpan<MeshInstance?> StonesOf(int walker) => _walkers[walker].Stones;

    [HotPath]
    public void Frame(in FrameContext frame)
    {
        _scene ??= _game.Services.TryGet<DawnScene>(out var found) ? found : null;
        var scene = _scene!;
        var isPlaying = scene is { IsActive: true, IsOnBody: false };
        _morning += isPlaying && !_wasPlaying ? 1 : 0;
        _wasPlaying = isPlaying;
        Tell(scene, isPlaying, frame.Timestamp);
        if (!isPlaying || !scene.IsAtHome)
        {
            Clear();
            return;
        }

        _walkers.Make();
        if (!IsShown)
        {
            Clear();
            return;
        }

        // Until the Authority has begun this morning its rows are the last one's: the walkers stand where that ended.
        var seen = _rules.Walkers.Read(frame.Timestamp - _delay);
        if (seen.Epoch != _morning)
        {
            return;
        }

        foreach (ref readonly var to in seen.To)
        {
            var from = to;
            foreach (ref readonly var row in seen.From)
            {
                if (row.Walker.Id == to.Walker.Id)
                {
                    from = row;
                    break;
                }
            }

            Draw(_walkers[to.Walker.Id], WalkerState.Between(from, to, seen.Part), scene);
        }
    }

    public void Dispose()
    {
        Clear();
        _walkers.Dispose();
    }

    private void Tell(DawnScene scene, bool isPlaying, long timestamp)
    {
        double3 feet = default;
        if (isPlaying && scene.IsAtHome)
        {
            var direction = scene.MarkWalk().Direction;
            feet = direction * (_rules.World.Ground.Radius + _rules.World.Ground.Sample(direction).Height);
        }

        _player[0] = new PlayerState(feet, isPlaying ? _morning : 0, !scene.IsAtHome || scene.IsHeld || _game.Ui.Current is not null);
        _rules.Player.Write(timestamp, _player);
    }

    [HotPath]
    private void Draw(StoneFigure walker, in WalkerState now, DawnScene scene)
    {
        var (at, heading, speed, turnRate) = (now.Walker.Direction, now.Walker.Heading, now.Walker.Speed, now.Walker.TurnRate);
        var motion = new CreatureMotion(at / at.Length(), heading, speed, turnRate, now.Looks ? now.LookAt : null);

        // By the walkers' own time, which stands still when they do.
        walker.Driver.Advance(_rules.World.Ground, motion, Math.Max(0, now.Age - walker.Age));
        walker.Age = now.Age;
        var frame = scene.View!.Camera.Position.Frame;
        _walkers.Show(walker, frame);

        // It is in the player's way where it is seen.
        scene.Player.PutWalker(now.Walker.Id, walker.Body.Physics, new UniversePosition(frame, walker.Driver.Pose.Origin), walker.Driver.Pose.Axes);
    }

    // Takes the stones out of the renderer and out of the player's way; their meshes stay for the next morning.
    private void Clear()
    {
        _scene?.Player.TakeWalkers();
        _walkers.Clear();
    }
}
