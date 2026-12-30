using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.UI.Bodies;
using CaelithasEngine.Universe;

namespace CaelithasKingdoms.Game;

// --body 47: the morning on a body made from plates while the game runs, in place of the home's own ground, for looking
// only: no forest, no grass, no clouds, nothing standing on it. --body 47:shape begins as soon as the first, small map is
// there, in orbit, and shows how the coarse map takes its place. --body 47:fresh makes its exact ground anew in every run, as
// if nobody had been there, and logs how far each change moved the ground in the picture. --body 47:noise has hills of noise and
// no river's bed (BodyRecipe.Valleys 0), for the same places without what water made of them. --body 47:lakes has water in its lakes,
// as much as its rain and its air leave there (Lakes.Natural). --body giant-mountains is an
// example of the planet menu by its name. The home keeps its sky, radius and air.
internal readonly record struct BodyOption(Seed Seed, bool IsShape, bool IsFresh = false, bool IsNoise = false, string? Example = null, bool HasLakes = false)
{
    private const string Flag = "--body";
    private const string Shape = ":shape";
    private const string Fresh = ":fresh";
    private const string Noise = ":noise";
    private const string Lakes = ":lakes";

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
            var isFresh = value.EndsWith(Fresh, StringComparison.Ordinal);
            var isNoise = value.EndsWith(Noise, StringComparison.Ordinal);
            var hasLakes = value.EndsWith(Lakes, StringComparison.Ordinal);
            var body = isShape || isFresh || isNoise || hasLakes ? value[..value.LastIndexOf(':')] : value;
            var example = Planets.Examples.FirstOrDefault(planet => NameOf(planet) == body);
            option = example is not null ? new BodyOption(example.Recipe.Seed, isShape, isFresh, isNoise, body, hasLakes)
                : ulong.TryParse(body, NumberStyles.None, CultureInfo.InvariantCulture, out var seed) ? new BodyOption(new Seed(seed), isShape, isFresh, isNoise, HasLakes: hasLakes)
                : throw new ArgumentException($"{Flag} needs a body's Seed or a planet of the menu, such as {Flag} 47, {Flag} {NameOf(Planets.Examples[0])}, {Flag} 47{Shape} to begin with its first, small map, {Flag} 47{Fresh} for exact ground made anew, {Flag} 47{Noise} for hills of noise or {Flag} 47{Lakes} for water in lakes, not '{value}'.", nameof(args));
        }

        return option;
    }

    // What the body is made from, as large as the home.
    public BodyRecipe Recipe(double radius)
    {
        var example = Example;
        var recipe = example is null ? new BodyRecipe { Seed = Seed } : Planets.Examples.First(planet => NameOf(planet) == example).Recipe;
        return recipe with { Radius = radius, Valleys = IsNoise ? 0 : recipe.Valleys, Lakes = HasLakes ? CaelithasEngine.Procedural.Bodies.Lakes.Natural : recipe.Lakes };
    }

    private static string NameOf(BodyChoice planet) => planet.Name.ToLowerInvariant().Replace(' ', '-');
}

// The body of a --body run: one of game.Bodies in the home's place, which the renderer draws by itself, and the places its
// camera stops are at. Kept from one Play to the next, with its frames. Owned by the main thread.
internal sealed class GeneratedBody
{
    private readonly BodyOption _option;

    // The map Places were found on.
    private BodyMap? _map;
    private BodyPlaces? _places;

    public GeneratedBody(GameContext game, BodyOption option, BodyPlace place, double radius, FrameId galaxy)
    {
        (_option, Galaxy) = (option, galaxy);
        Body = game.Bodies.Add(option.Recipe(radius), place);
        game.RunLog.SetFact("Body", $"Seed {option.Seed.Value.ToString(CultureInfo.InvariantCulture)}, {(option.IsShape ? "from its first shape on" : option.IsFresh ? "coarse map, exact ground made anew" : "coarse map")}, for looking only");

        // What a lab compares before it takes a place of its own body for one of this.
        game.RunLog.SetFact("Body's map", string.Create(CultureInfo.InvariantCulture, $"radius {Body.Bake!.Recipe.Radius:F1} m, key {Body.Bake.Key:x32}"));
    }

    public Body Body { get; }

    // The Galaxy's frame above the body's.
    public FrameId Galaxy { get; }

    // Whether Play can begin: with the first shape, or once the coarse map is ready to be drawn.
    public bool IsThere
    {
        get
        {
            var bake = Body.Bake!;
            if (_option.IsShape ? bake.Shape is not null : Body.Ground?.Drawn is not null)
            {
                return true;
            }

            return bake.State is BodyBakeState.Failed or BodyBakeState.Cancelled || OtherWorlds.CantBeLaidOut(Body)
                ? throw new InvalidOperationException($"The body of Seed {_option.Seed.Value} could not be made: it ended {bake.State} at stage {bake.Stage}. The log says why.")
                : false;
        }
    }

    // The ground of the best map there is, for standing the camera on until the terrain is there.
    public CoarseSurface Coarse() => new(Body.Bake!.Recipe, Map);

    private BodyMap Map => Body.Bake is { } bake ? bake.Coarse ?? bake.Shape! : throw new InvalidOperationException("The run's body was removed.");

    // Where a camera stop is, and which way it faces. Looks for it on the map there is, some tens of milliseconds when that is
    // a new one.
    public (double3 Direction, double3 Heading) Find(in CameraStop stop, double3 near)
    {
        if (!ReferenceEquals(_map, Map))
        {
            _map = Map;
            _places = new BodyPlaces(_map, Coarse());
        }

        if (stop.Name is "river" or "brook" or "valley")
        {
            // Its ground changes while it is made, so these are looked for anew.
            return new BodyPlaces(_map, Coarse(), Body.Ground?.Drawn).Find(stop, near);
        }

        return _places!.Find(stop, near);
    }
}
