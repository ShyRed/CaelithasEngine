using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe;

namespace CaelithasKingdoms.Game;

// --body 47: the morning on a body made from plates while the game runs, in place of the home's own ground, for looking
// only: no forest, no grass, no clouds, nothing standing on it. --body 47:shape begins as soon as the first, small map is
// there, in orbit, and shows how the coarse map takes its place. --body 47:fresh makes its exact ground anew in every run, as
// if nobody had been there, and logs how far each change moved the ground in the picture. --body 47:trial is that with a
// stand-in for erosion: it isn't erosion and looks like none. The home keeps its sky, radius and air.
internal readonly record struct BodyOption(Seed Seed, bool IsShape, bool IsFresh = false, bool IsTrial = false)
{
    private const string Flag = "--body";
    private const string Shape = ":shape";
    private const string Fresh = ":fresh";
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
            var isFresh = isTrial || value.EndsWith(Fresh, StringComparison.Ordinal);
            option = ulong.TryParse(isShape || isFresh ? value[..value.LastIndexOf(':')] : value, NumberStyles.None, CultureInfo.InvariantCulture, out var seed)
                ? new BodyOption(new Seed(seed), isShape, isFresh, isTrial)
                : throw new ArgumentException($"{Flag} needs a body's Seed, such as {Flag} 47, {Flag} 47{Shape} to begin with its first, small map, {Flag} 47{Fresh} for exact ground made anew or {Flag} 47{Trial} for a stand-in for erosion, not '{value}'.", nameof(args));
        }

        return option;
    }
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
        Body = game.Bodies.Add(new BodyRecipe { Seed = option.Seed, Radius = radius }, place);
        game.RunLog.SetFact("Body", $"Seed {option.Seed.Value.ToString(CultureInfo.InvariantCulture)}, {(option.IsShape ? "from its first shape on" : option.IsTrial ? "coarse map with a stand-in for erosion" : option.IsFresh ? "coarse map, exact ground made anew" : "coarse map")}, for looking only");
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

        return _places!.Find(stop, near);
    }
}
