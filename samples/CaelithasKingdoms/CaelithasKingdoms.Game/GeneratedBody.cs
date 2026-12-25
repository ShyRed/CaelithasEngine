using System.Globalization;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasKingdoms.Game;

// --body 47: the morning on a body made from plates while the game runs, in place of the home's own ground, for looking
// only: no forest, no grass, no clouds, nothing standing on it. --body 47:shape stays at the first, small map. The home keeps its
// sky, radius and air.
internal readonly record struct BodyOption(Seed Seed, bool IsShape)
{
    private const string Flag = "--body";
    private const string Shape = ":shape";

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
            option = ulong.TryParse(isShape ? value[..^Shape.Length] : value, NumberStyles.None, CultureInfo.InvariantCulture, out var seed)
                ? new BodyOption(new Seed(seed), isShape)
                : throw new ArgumentException($"{Flag} needs a body's Seed, such as {Flag} 47, or {Flag} 47{Shape} for its first, small map, not '{value}'.", nameof(args));
        }

        return option;
    }
}

// The body of a --body run: baked on the game's Generation pool, then a Surface and the places its camera stops are at.
// Owned by the main thread.
internal sealed class GeneratedBody : IDisposable
{
    private readonly BodyOption _option;
    private readonly BodyBakes _bakes;
    private readonly BodyBake _bake;

    public GeneratedBody(GameContext game, BodyOption option, double radius)
    {
        _option = option;
        _bakes = new BodyBakes(game.Generation, game.Assets.Cache, game.Logging.CreateLogger("CaelithasKingdoms.Body"));
        _bake = _bakes.Request(new BodyRecipe { Seed = option.Seed, Radius = radius });
        game.RunLog.SetFact("Body", $"Seed {option.Seed.Value.ToString(CultureInfo.InvariantCulture)}, {(option.IsShape ? "shape tier" : "coarse map")}, for looking only");
    }

    // Null until the map is there.
    public CoarseSurface? Ground { get; private set; }

    public BodyPlaces? Places { get; private set; }

    // Takes in finished stages; true once the ground can be drawn. Making it takes some tens of milliseconds of the one
    // Frame in which it is, behind the main menu.
    public bool Advance()
    {
        if (Ground is not null)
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

        Ground = new CoarseSurface(_bake.Recipe, map);
        Places = new BodyPlaces(map, Ground);
        _bakes.Dispose();
        return true;
    }

    public void Dispose() => _bakes.Dispose();
}
