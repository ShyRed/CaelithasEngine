using System.Collections.Immutable;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// A horse that grazes in the meadow: what its rules say it does, by its clips, its neck, its ears and its hair. It wears no tack. Owned by the main thread. A Frame allocates nothing once it is made.
internal sealed class MeadowHorse(GameContext game, WholeHorse horse, WalkerBody body) : IDisposable
{
    private const float HoofRadius = 0.1f;

    // From its hooves to its ears, as it stands.
    private readonly double _tall = 1.19 * horse.Kind.Height;

    private static readonly ImmutableArray<double> Often = Resting.Often(WalkerHerds.Horses);

    private Task<GaitDriver>? _fitting;
    private GaitDriver? _driver;
    private Grazing? _grazing;
    private RestMovements? _rest;
    private SwingingChains? _loose;
    private HorseShown? _shown;
    private float _stops = -1;
    private double _age;

    // Where its trunk is, for those who run into it; null while it isn't made.
    public Pose? Pose => _driver?.Pose;

    // Its body, hair and eyes as the renderer has them; empty while it isn't shown.
    public ReadOnlySpan<MeshInstance?> Parts => _shown is { } shown ? shown.Parts : default;

    // Each Frame until it is made.
    public void Make()
    {
        if (_driver is not null)
        {
            return;
        }

        horse.Make();
        _fitting ??= horse.Drive();
        if (horse.IsReady && _fitting is { IsCompleted: true } && horse.Hair is { } hair)
        {
            _driver = _fitting.GetAwaiter().GetResult();
            _grazing = new Grazing(GrazingPlan.Horse, hair.Skeleton, hair.Names, body.Seed, horse.Kind.Height);
            _rest = new RestMovements(hair.Skeleton, hair.Names, Resting.Horse, body.Seed);
        }
    }

    // level: how small on the screen its hair no longer swings, and how long it keeps its finer Detail Levels.
    [HotPath]
    public void Show(in WalkerState now, ISurface ground, Camera camera, FrameId frame, in QualityLevel level)
    {
        var (driver, stops) = (_driver!, level.SwingHeight);
        if (stops != _stops)
        {
            (_loose, _stops) = (horse.Swing(body.Seed, stops), stops);
        }

        var (direction, pose) = (now.Walker.Direction, driver.Pose);
        var motion = new CreatureMotion(direction / direction.Length(), now.Walker.Heading, now.Walker.Speed, now.Walker.TurnRate, now.Looks ? now.LookAt : _grazing!.LookAt(now, pose));

        // By the walkers' own time, which stands still when they do.
        var seconds = Math.Max(0, now.Age - _age);
        _age = now.Age;
        driver.Advance(ground, motion, seconds);
        _grazing!.Apply(ground, motion, now.Habit, now.Age, seconds, pose);
        _rest!.Apply(pose, seconds, Often[now.Habit]);
        var at = new UniversePosition(frame, pose.Origin);
        if (_loose is { } loose)
        {
            loose.ScreenHeight = (float)(_tall / (2 * Math.Max((camera.Position.Offset - pose.Origin).Length(), 0.1) * Math.Tan(camera.VerticalFieldOfView / 2)));
            loose.Apply(pose, motion.Direction * -9.81, game.Rendering.WindAt(at), seconds);
        }

        var shown = _shown ??= horse.Show();
        shown.DetailBias = level.FigureBias;
        shown.Put(at, pose);
        foreach (ref readonly var hoof in driver.Feet)
        {
            if (hoof.IsDown)
            {
                game.Rendering.GrassContacts.TryAdd(new GrassContact(new UniversePosition(frame, hoof.Position), default, HoofRadius));
            }
        }
    }

    // Takes it out of the picture; it comes back with the next Show.
    public void Clear()
    {
        _shown?.Dispose();
        _shown = null;
    }

    public void Dispose() => Clear();
}
