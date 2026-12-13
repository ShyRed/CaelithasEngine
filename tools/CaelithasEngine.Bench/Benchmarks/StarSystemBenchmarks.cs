using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Galaxy;
using CaelithasEngine.Universe.Stars;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One <see cref="StarSystemGenerator.Generate"/> per operation, over 64 sun-like stars: the physical Recipe (a home in
/// the Habitable Zone with a 2.5° Sky Feature moon) or the sample's pinned one (a 5° moon, 27.3-day period, 24-hour
/// day). Reported per Star System (M2 slice 5). Each allocates its working list of bodies, that list's copy as the output
/// array, the checks and the <see cref="StarSystem"/>; this is not a hot path.
/// </summary>
internal sealed class StarSystemGenerate(bool pinned) : Benchmark
{
    private const int Systems = 64;
    private const double Degree = Math.PI / 180;

    private readonly StarSystemGenerator _generator = new();
    private StarSystemRecipe[] _recipes = [];
    private GenContext _context;
    private int _bodies;

    public override string Name => pinned ? "Universe.StarSystemPinned" : "Universe.StarSystem";

    public override int OperationsPerInvoke => Systems;

    public override void Setup(BenchContext context)
    {
        var galaxy = Seed.From(0xCAE1_17A5);
        var brief = pinned
            ? new SystemBrief { HabitableHome = true, MoonAngularSize = 5 * Degree, MoonPeriod = 2_360_591_500_000, HomeDayLength = 86_400_000_000 }
            : new SystemBrief { HabitableHome = true, SkyFeature = new SkyFeature(BodyRole.Home, BodyRole.Moon, 2.5 * Degree) };
        _recipes = new StarSystemRecipe[Systems];
        var found = 0;
        for (var index = 0; found < Systems; index++)
        {
            // Sun-like stars are in Star Tiers 3 to 5.
            var id = new StarId(new long3(4, -7, 2), ((3 + (index % 3)) << StarTiers.IndexBits) | (index / 3));
            var star = GalaxyGenerator.StarOf(galaxy, id);
            if (star.Stage == StarStage.MainSequence && star.Mass >= 0.85 * Star.SolarMass && star.Mass <= 1.15 * Star.SolarMass)
            {
                _recipes[found++] = new StarSystemRecipe(galaxy, id, brief);
            }
        }

        _context = new GenContext(new GenScratch(0));
    }

    public override void Invoke()
    {
        var bodies = 0;
        foreach (var recipe in _recipes)
        {
            bodies += _generator.Generate(recipe, _context).Bodies.Length;
        }

        _bodies += bodies;
    }
}
