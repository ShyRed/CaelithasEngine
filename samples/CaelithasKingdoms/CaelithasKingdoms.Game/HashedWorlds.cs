using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.UI.Bodies;
using CaelithasEngine.Universe.Systems;

namespace CaelithasKingdoms.Game;

// --world hash:1 to hash:6: the worlds the exit criterion is measured on (docs/plans/worlds.md, "Exit criterion"). The commit the
// game was built from picks them and nobody else can: its hash is the Seed of a row of Star Systems, whose rocky bodies are gone
// through in order. The first five Earthlike ones are 1 to 5, the first other one is 6. What is Earthlike says
// docs/design/planet-runtime.md, "Which bodies".
internal static class HashedWorlds
{
    public const int Count = 6;

    private const int Earthlike = Count - 1;

    private const double EarthMass = 5.972e24;

    // Of a body like Earth.
    private const double LeastEarths = 0.5;
    private const double MostEarths = 2;

    // Far more than it takes. Without an end a mistake here would hang a run.
    private const int MostSystems = 10_000;

    // This build's own six, worked out once.
    private static readonly Lazy<BodyChoice[]> s_ofThisBuild = new(() => Of(Commit()));

    public static BodyChoice OfThisBuild(int number) => s_ofThisBuild.Value[number - 1];

    // The hash of the build's commit: what its version ends in, 1.2.0+45e576f2bb62…. The whole of it, and nothing a build put
    // before it, as 1.2.0+mine.45e576f2bb62….
    public static string Commit()
    {
        var version = AppContext.GetData("CaelithasEngine.GameVersion") as string ?? "";
        var hash = version[(version.LastIndexOfAny(['+', '.']) + 1)..];
        return hash.Length is 40 or 64 && hash.All(char.IsAsciiHexDigitLower)
            ? hash
            : throw new InvalidOperationException($"This build doesn't know its commit, so --world hash:1 has nothing to pick worlds by: its version is '{version}'. Build it from a git checkout.");
    }

    // All six, the same for the same hash on every machine. Not in a measured Frame: it takes some 0.1 s.
    public static BodyChoice[] Of(string commit)
    {
        var seed = Seed.From(0).Derive(commit);
        var (found, earthlike) = (new BodyChoice[Count], 0);
        var context = new GenContext(new GenScratch(1 << 16));
        for (var star = 0; star < MostSystems; star++)
        {
            var system = new StarSystemGenerator().Generate(new StarSystemRecipe(seed, new StarId(default, star), new SystemBrief { HabitableHome = true }), context);
            for (var body = 0; body < system.Bodies.Length; body++)
            {
                var desc = system.Bodies[body];
                if (desc.Kind != BodyKind.Rocky || desc.Radius < BodyRecipe.MinRadius)
                {
                    continue;
                }

                // Locked to its star, or with odd days or seasons, it is neither: the design has a row of its own for those.
                var recipe = new BodyRecipe { Seed = seed.At((ulong)star).At((ulong)body), Radius = desc.Radius, Mass = desc.Mass, Orbit = BodyOrbit.Of(system, body) };
                var report = recipe.Check();
                if (!Holds(report, BodyConstraint.ClimateModel))
                {
                    continue;
                }

                var isEarthlike = IsEarthlike(report);
                if (isEarthlike ? earthlike == Earthlike : found[Earthlike] is not null)
                {
                    continue;
                }

                var number = isEarthlike ? ++earthlike : Count;
                found[number - 1] = new BodyChoice($"hash:{number}", recipe);
                if (earthlike == Earthlike && found[Earthlike] is not null)
                {
                    return found;
                }
            }
        }

        throw new InvalidOperationException($"No five Earthlike bodies in the first {MostSystems} Star Systems of commit {commit}.");
    }

    // About as heavy as Earth and with air: temperate, ocean, dry or frozen, but not so hot that its sea would boil.
    private static bool IsEarthlike(BodyReport report) =>
        report.Mass is >= LeastEarths * EarthMass and <= MostEarths * EarthMass && report.Family != BodyFamily.Bare && Holds(report, BodyConstraint.Sea);

    private static bool Holds(BodyReport report, BodyConstraint kind)
    {
        foreach (var check in report.Checks)
        {
            if (check.Kind == kind)
            {
                return check.Outcome == CheckOutcome.Held;
            }
        }

        return false;
    }
}
