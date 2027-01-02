using System.Collections.Immutable;
using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Gameplay.Movement;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.UI;
using CaelithasEngine.Universe;

namespace CaelithasKingdoms.Game;

// The walkers of the morning, of stone and, if asked for, red deer hinds and horses: an Authority moves them (WalkerSystem), and this draws them. Used after DawnFeature, so
// that a Frame reads the player's new place, and before the renderer. Only when there are walkers: a game without them hosts
// no Authority and pays nothing.
internal sealed class WalkerFeature((int Count, bool StopForPlayer, bool KeepTogether) stone, bool hasStructures, (int Count, HindPlace? At) hinds = default, (int Count, HindPlace? At) horses = default) : Feature
{
    private const string Flag = "--walkers";
    private const string HindFlag = "--hinds";
    private const string HorseFlag = "--horses";
    private const string Push = "push";
    private const string Together = "together";

    // How many a game without a flag has.
    private const int Usual = 3;
    private const int UsualHinds = 8;
    private const int UsualHorses = 1;

    public override string UseCall => "Use(new WalkerFeature(stone, hasStructures, hinds, horses))";

    public override ProcessRoles Roles => ProcessRoles.Client;

    // --walkers 3; --walkers 3:push for ones that don't stop for the player, 3:together for ones that keep together. A command line that says nothing of them has none, so that
    // runs that measure, capture or test stay as they are; only a game started without any flag has the usual ones.
    public static (int Count, bool StopForPlayer, bool KeepTogether) Read(IReadOnlyList<string> args)
    {
        var hasFlags = false;
        for (var i = 0; i < args.Count; i++)
        {
            hasFlags |= args[i].StartsWith("--", StringComparison.Ordinal);
            if (args[i] == Flag)
            {
                var value = i + 1 < args.Count ? args[i + 1] : "";
                var parts = value.Split(':');
                var ways = parts.AsSpan(1);
                return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var walkers) && walkers <= WalkerRules.Most && !ways.ContainsAnyExcept(Push, Together)
                    ? (walkers, !ways.Contains(Push), ways.Contains(Together))
                    : throw new ArgumentException($"{Flag} needs how many walk, 0 to {WalkerRules.Most}, such as {Flag} 3, {Flag} 3:{Push} for ones that don't stop for the player, or {Flag} 5:{Together} for ones that keep together, not '{value}'.", nameof(args));
            }
        }

        return (hasFlags ? 0 : Usual, true, false);
    }

    // --hinds 8: a herd of so many red deer hinds grazes in the meadow. As with the walkers, a command line that says nothing of
    // them has none, and a game started without any flag has the usual ones. --hinds 8:255:40 has them belong that way
    // from the start, in degrees from north over east, and that many metres off; --hinds 8:255:40:12 also keeps them within 12 m of there.
    public static (int Count, HindPlace? At) ReadHinds(IReadOnlyList<string> args) => ReadHerd(args, HindFlag, "hinds walk", UsualHinds, WalkerRules.MostHinds, HindPlace.Usual.Within);

    // --horses 1: so many horses graze on the way to the tower, by the same rules as the hinds; --horses 2:48:46:11 says where.
    public static (int Count, HindPlace? At) ReadHorses(IReadOnlyList<string> args) => ReadHerd(args, HorseFlag, "horses graze", UsualHorses, WalkerRules.MostHorses, HindPlace.Horses.Within);

    private static (int Count, HindPlace? At) ReadHerd(IReadOnlyList<string> args, string flag, string what, int usual, int most, double usualWithin)
    {
        var hasFlags = false;
        for (var i = 0; i < args.Count; i++)
        {
            hasFlags |= args[i].StartsWith("--", StringComparison.Ordinal);
            if (args[i] == flag)
            {
                var parts = (i + 1 < args.Count ? args[i + 1] : "").Split(':');
                Span<double> numbers = [0, 0, usualWithin];
                var isRead = parts.Length is 1 or 3 or 4;
                for (var k = 1; k < parts.Length && isRead; k++)
                {
                    isRead = double.TryParse(parts[k], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[k - 1]) && double.IsFinite(numbers[k - 1]);
                }

                return isRead && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count <= most
                    && numbers[1] is >= 0 and <= WalkerSystem.Reach && numbers[2] is >= 4 and <= WalkerSystem.Reach
                    ? (count, parts.Length == 1 ? null : new HindPlace(numbers[0], numbers[1], numbers[2]))
                    : throw new ArgumentException($"{flag} needs how many {what}, 0 to {most}. It may take where they belong, such as {flag} {usual}:255:40 for 40 m from the start at 255 degrees, {WalkerSystem.Reach:F0} m at most, and how far from there they go, 4 to {WalkerSystem.Reach:F0} m: {flag} {usual}:255:40:12.", nameof(args));
            }
        }

        return (hasFlags ? 0 : usual, null);
    }

    protected override void Validate(FeatureCheck check) => check.Require<AuthorityFeature>("UseAuthority()");

    protected override void Start(GameContext game)
    {
        var rules = new WalkerRules(DawnWorld.Generate(DawnRecipe.Sample), stone.Count, hasStructures, stone.StopForPlayer, hinds.Count, hinds.At, stone.KeepTogether, horses.Count, horses.At);
        game.Authority.Add(new WalkerSystem(game.Authority.World, rules));
        var draw = new WalkerDraw(game, rules);
        game.Client.Add(draw);
        game.Services.Add(draw);
        game.ScriptedRun.AddStep("--scare", value => new ScareStep(draw, value), example: "75:24");
    }
}

// --scare 75:24: from now on the hinds shy from a place, and horses look up at it, that way from the start, in degrees from north over east, and that many metres off, and no longer from the player: so that a
// run can look at them from the side as they go.
internal sealed class ScareStep : IScriptedStep
{
    private readonly WalkerDraw _draw;
    private readonly double2 _at;

    public ScareStep(WalkerDraw draw, string value)
    {
        var parts = value.Split(':');
        if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var bearing) || !double.IsFinite(bearing)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var metres) || !(metres is >= 0 and <= WalkerSystem.Reach))
        {
            throw new ArgumentException($"--scare needs a bearing in degrees and metres from the start, 0 to {WalkerSystem.Reach:F0}, such as --scare 75:24, not '{value}'.", nameof(value));
        }

        var (sin, cos) = Math.SinCos(bearing * Math.PI / 180);
        (_draw, _at) = (draw, new double2(sin, cos) * metres);
    }

    public StepStatus Advance()
    {
        _draw.Scare = _at;
        return StepStatus.Done;
    }
}

internal static class WalkerFeatures
{
    // None leaves the game as it is without them: no Authority, no World and no Tick.
    public static EngineAppBuilder UseWalkers(this EngineAppBuilder builder, (int Count, bool StopForPlayer, bool KeepTogether) stone, bool hasStructures, (int Count, HindPlace? At) hinds, (int Count, HindPlace? At) horses) =>
        stone.Count + hinds.Count + horses.Count == 0 ? builder : builder.UseAuthority().Use(new WalkerFeature(stone, hasStructures, hinds, horses));
}

// Owned by the main thread. Allocates nothing in a Frame once every stone has its mesh.
internal sealed class WalkerDraw : IFrameSystem, IDisposable
{
    private readonly GameContext _game;
    private readonly WalkerRules _rules;
    private readonly long _delay;
    private readonly PlayerState[] _player = new PlayerState[1];
    private static readonly ImmutableArray<double> Often = Resting.Often(WalkerHerds.Hinds);

    // About how far from the start the Stone Walkers begin, for the order things are made in.
    private const double StoneMetres = 30;

    private readonly Figures _walkers;
    private MeadowHorse[] _horses = [];
    private readonly FlatMap _map;
    private DawnScene? _scene;
    private int _morning;
    private bool _wasPlaying;

    public WalkerDraw(GameContext game, WalkerRules rules)
    {
        (_game, _rules) = (game, rules);

        // Two Ticks ago, so that there is a newer state to blend towards even when a Tick starts late.
        _delay = 2 * game.Time.TimestampFrequency / game.Authority.TicksPerSecond;
        _walkers = new Figures(game, rules.Bodies[..(rules.StoneCount + rules.HindCount)], id => id < rules.StoneCount ? NearContent.Priority(StoneMetres, NearContent.Person) : NearContent.Priority(rules.HindsAt.Metres));
        _map = new FlatMap(rules.World.Point, rules.World.Ground.Radius);
    }

    // Whether they are drawn: a measurement's segment compares the walk without (Walkers=false). They go on unseen.
    public bool IsShown { get; set; } = true;

    // What frightens the hinds, and has the horses look up, in place of the player, on the map around the start; null is the player.
    public double2? Scare { get; set; }

    // How many walkers are drawn.
    public int CountShown => IsShown ? _walkers.Count + _horses.Length : 0;

    // Whether every stone and every animal has its mesh.
    public bool IsMade => _walkers.IsMade && _horses.Length == _rules.HorseCount && Array.TrueForAll(_horses, static horse => horse.Pose is not null);

    // A walker's stones as the renderer has them, an animal's one body, or a horse's body, hair and eyes; null is one that isn't drawn.
    public ReadOnlySpan<MeshInstance?> StonesOf(int walker) => walker < _walkers.Count ? _walkers[walker].Stones : _horses[walker - _walkers.Count].Parts;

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
        MakeHorses(scene);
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

            var now = WalkerState.Between(from, to, seen.Part);
            if (to.Walker.Id < _walkers.Count)
            {
                Draw(_walkers[to.Walker.Id], now, scene);
            }
            else
            {
                Draw(_horses[to.Walker.Id - _walkers.Count], now, scene);
            }
        }
    }

    // The scene's, which the ride takes its own from too.
    private void MakeHorses(DawnScene scene)
    {
        if (_horses.Length < _rules.HorseCount)
        {
            // No lambda: what it captures would be allocated in each Frame, also once they are there.
            _horses = new MeadowHorse[_rules.HorseCount];
            for (var i = 0; i < _horses.Length; i++)
            {
                _horses[i] = new MeadowHorse(_game, scene.Horses.Grazing(_rules.HorsesAt.Metres), _rules.Bodies[_walkers.Count + i]);
            }
        }

        foreach (var horse in _horses)
        {
            horse.Make();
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

        _player[0] = new PlayerState(feet, isPlaying ? _morning : 0, !scene.IsAtHome || scene.IsHeld || _game.Ui.Current is not null, Scare is { } at ? _map.DirectionAt(at) : default);
        _rules.Player.Write(timestamp, _player);
    }

    [HotPath]
    private void Draw(Figure walker, in WalkerState now, DawnScene scene)
    {
        var (at, heading, speed, turnRate) = (now.Walker.Direction, now.Walker.Heading, now.Walker.Speed, now.Walker.TurnRate);
        var motion = new CreatureMotion(at / at.Length(), heading, speed, turnRate, now.Looks ? now.LookAt : walker.Grazing?.LookAt(now, walker.Driver.Pose));

        // By the walkers' own time, which stands still when they do.
        var seconds = Math.Max(0, now.Age - walker.Age);
        walker.Driver.Advance(_rules.World.Ground, motion, seconds);
        walker.Grazing?.Apply(_rules.World.Ground, motion, now.Habit, now.Age, seconds, walker.Driver.Pose);
        walker.Rest?.Apply(walker.Driver.Pose, seconds, Often[now.Habit]);
        walker.Age = now.Age;
        var frame = scene.View!.Camera.Position.Frame;
        _walkers.Show(walker, frame, seconds);

        // It is in the player's way where it is seen.
        scene.Player.PutWalker(now.Walker.Id, walker.Body.Physics, new UniversePosition(frame, walker.Driver.Pose.Origin), walker.Driver.Pose.Axes);
    }

    [HotPath]
    private void Draw(MeadowHorse horse, in WalkerState now, DawnScene scene)
    {
        if (horse.Pose is null)
        {
            return;
        }

        var camera = scene.View!.Camera;
        var frame = camera.Position.Frame;
        horse.Show(now, _rules.World.Ground, camera, frame, QualityLevel.Of(scene.DrawnGraphics));
        scene.Player.PutWalker(now.Walker.Id, _rules.Bodies[now.Walker.Id].Physics, new UniversePosition(frame, horse.Pose!.Origin), horse.Pose.Axes);
    }

    // Takes the stones out of the renderer and out of the player's way; their meshes stay for the next morning.
    private void Clear()
    {
        _scene?.Player.TakeWalkers();
        _walkers.Clear();
        foreach (var horse in _horses)
        {
            horse.Clear();
        }
    }
}
