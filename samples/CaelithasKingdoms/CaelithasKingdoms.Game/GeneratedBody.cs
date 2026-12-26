using System.Globalization;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// --body 47: the morning on a body made from plates while the game runs, in place of the home's own ground, for looking
// only: no forest, no grass, no clouds, nothing standing on it. --body 47:shape stays at the first, small map. --body 47:trial
// puts a stand-in for erosion on it, for looking at how ground changes while it is made: it isn't erosion and looks like
// none. The home keeps its sky, radius and air.
internal readonly record struct BodyOption(Seed Seed, bool IsShape, bool IsTrial = false)
{
    private const string Flag = "--body";
    private const string Shape = ":shape";
    private const string Trial = ":trial";

    // Read before anything starts, so a wrong value opens no window. Null without the flag.
    public static BodyOption? Parse(IReadOnlyList<string> args)
    {
        BodyOption? option = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] != Flag)
            {
                continue;
            }

            if (option is not null)
            {
                throw new ArgumentException($"{Flag} is given twice: a run shows one body.", nameof(args));
            }

            var value = i + 1 < args.Count ? args[i + 1] : "";
            var isShape = value.EndsWith(Shape, StringComparison.Ordinal);
            var isTrial = value.EndsWith(Trial, StringComparison.Ordinal);
            option = ulong.TryParse(isShape || isTrial ? value[..value.LastIndexOf(':')] : value, NumberStyles.None, CultureInfo.InvariantCulture, out var seed)
                ? new BodyOption(new Seed(seed), isShape, isTrial)
                : throw new ArgumentException($"{Flag} needs a body's Seed, such as {Flag} 47, {Flag} 47{Shape} for its first, small map or {Flag} 47{Trial} for a stand-in for erosion, not '{value}'.", nameof(args));
        }

        return option;
    }
}

// The body of a --body run: baked on the game's Generation pool, then its ground, which gets better in steps around the
// player, and the places its camera stops are at. Owned by the main thread.
internal sealed class GeneratedBody : IDisposable
{
    // Higher up nobody lands soon.
    private const double AskingHeight = 1_000_000;

    private readonly BodyOption _option;
    private readonly BodyBakes _bakes;
    private readonly BodyBake _bake;
    private readonly BodyRegions _regions;
    private readonly GroundWant[] _wants = new GroundWant[GroundAhead.MostWants];
    private CoarseSurface? _shape;
    private BodyGround? _fine;
    private int _wanted;
    private bool _isThere;

    public GeneratedBody(GameContext game, BodyOption option, double radius)
    {
        _option = option;
        var logger = game.Logging.CreateLogger("CaelithasKingdoms.Body");
        _bakes = new BodyBakes(game.Generation, game.Assets.Cache, logger);
        _bake = _bakes.Request(new BodyRecipe { Seed = option.Seed, Radius = radius });

        // A trial shows how long the ground takes to come, so it never has it from an earlier run.
        _regions = new BodyRegions(game.Generation, option.IsTrial ? null : game.Assets.Cache, logger, game.Time) { IsDrawn = true, HasErosionStandIn = option.IsTrial };
        game.RunLog.SetFact("Body", $"Seed {option.Seed.Value.ToString(CultureInfo.InvariantCulture)}, {(option.IsShape ? "shape tier" : option.IsTrial ? "coarse map with a stand-in for erosion" : "coarse map")}, for looking only");
    }

    // As it is drawn now, which changes with every step; null until the map is there.
    public ISurface? Ground => _fine is { } fine ? fine.Drawn : _shape;

    // Whether it gets better while it is drawn; the shape tier's stays.
    public bool CanChange => _fine is not null;

    public BodyPlaces? Places { get; private set; }

    // The step the terrain goes through, and the last it has ended, until a trial has logged it.
    private IGroundStep? _step;

    public IGroundStep? EndedStep { get; set; }

    // Whether no ground is asked for, so that a clip can start with coarse ground and show it change (--ground hold).
    public bool IsHeld { get; set; }

    // Whether the ground where the player is asked for is there and drawn, so that it changes no more.
    public bool IsSettled => _fine is null || _isThere || IsHeld;

    // Whether the drawn ground is on its way from one step to the next, which takes the game's time, not a worker's.
    public bool IsFading { get; private set; }

    // Takes in finished stages; true once the ground can be drawn. Making it takes some tens of milliseconds, behind the
    // main menu.
    public bool Advance()
    {
        if (Places is not null)
        {
            return true;
        }

        _bakes.Integrate();
        if ((_option.IsShape ? _bake.Shape : _bake.Coarse) is not { } map)
        {
            return _bake.State == BodyBakeState.Baking
                ? false
                : throw new InvalidOperationException($"The body of Seed {_option.Seed.Value} could not be made: it ended {_bake.State} at stage {_bake.Stage}. The log says why.");
        }

        if (_option.IsShape)
        {
            _shape = new CoarseSurface(_bake.Recipe, map);
        }
        else
        {
            _fine ??= _regions.Of(_bake);
            _regions.Integrate();
        }

        if (Ground is null)
        {
            return false;
        }

        Places = new BodyPlaces(map, new CoarseSurface(_bake.Recipe, map));
        _bakes.Dispose();
        return true;
    }

    // Once a Frame, before the camera is placed: asks for exact ground around somebody and where they are going, and has the
    // terrain take the next step of what is drawn.
    [HotPath]
    public void Frame(TerrainInstance terrain, in GroundAhead who)
    {
        if (_fine is not { } ground)
        {
            return;
        }

        var isLow = who.Position.Length() - ground.Radius < AskingHeight && !IsHeld;
        if (isLow)
        {
            _wanted = who.Wants(ground, _wants);
            ground.Want(_wants.AsSpan(0, _wanted));
        }

        _regions.Integrate();
        if (!terrain.IsChanging)
        {
            if (_option.IsTrial && _step is { } ended)
            {
                EndedStep = ended;
            }

            _step = null;
            if (ground.TryStep(out var step))
            {
                terrain.ChangeTo(step);
                _step = step;
            }
        }

        IsFading = terrain.IsChanging && _step is { } going && !ReferenceEquals(terrain.Surface, going.Before);
        _isThere = !isLow || (!terrain.IsChanging && IsDrawnExact(ground));
    }

    // Every Node somebody asks for is what is drawn; one that can't be made won't come.
    private bool IsDrawnExact(BodyGround ground)
    {
        foreach (var want in _wants.AsSpan(0, _wanted))
        {
            if (!ground.IsDrawnExact(want.Node) && ground.StateOf(want.Node) != GroundState.Failed)
            {
                return false;
            }
        }

        return true;
    }

    public void Dispose()
    {
        _regions.Dispose();
        _bakes.Dispose();
    }
}
