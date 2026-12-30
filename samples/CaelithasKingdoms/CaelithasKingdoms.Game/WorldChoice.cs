using System.Globalization;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Systems;

namespace CaelithasKingdoms.Game;

// Another world to visit: a rocky body of the home's Star System by its index there, as it is or made to order in that place.
// --world 5, --world 5:frozen, --world 5:frozen:7.
internal readonly record struct WorldChoice(int Body, string? Kind = null, ulong Seed = 0)
{
    private const string Kinds = "temperate, noise, desert, ocean, frozen or rocky";

    public static WorldChoice Parse(string value)
    {
        var parts = value.Split(':');
        var seed = 0UL;
        if (parts.Length > 3
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var body)
            || (parts.Length > 2 && !ulong.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out seed))
            || (parts.Length > 1 && StartOf(parts[1]) is null))
        {
            throw new ArgumentException($"--world needs a body's number in the home's Star System, and may name what to make there and its Seed: --world 5, --world 5:frozen or --world 5:frozen:7, with {Kinds}; or a planet of the menu, such as --world {Planets.NameOf(Planets.Examples[0])}; not '{value}'.", nameof(value));
        }

        return new WorldChoice(body, parts.Length > 1 ? parts[1] : null, seed);
    }

    // What it is made from. Mass and size are the body's own, so that its orbit and its moons' stay true.
    public BodyRecipe Recipe(StarSystem system, Seed galaxy)
    {
        if (Body >= system.Bodies.Length || system.Bodies[Body].Kind != BodyKind.Rocky || Body == system.Home)
        {
            throw new ArgumentException($"Body {Body} is no other world to land on. Choose one of {Rocky(system)}.");
        }

        var desc = system.Bodies[Body];
        return (Kind is null ? new BodyRecipe() : StartOf(Kind)!.Value) with
        {
            Seed = system.Id.SeedIn(galaxy).Derive("other-worlds").Derive(Body.ToString(CultureInfo.InvariantCulture)).Derive(Seed.ToString(CultureInfo.InvariantCulture)),
            Radius = desc.Radius,
            Mass = desc.Mass,
        };
    }

    private static BodyRecipe? StartOf(string kind) => kind switch
    {
        "temperate" => BodyRecipe.Temperate,

        // The same with hills of noise and no river's bed, to measure what rivers cost.
        "noise" => BodyRecipe.Temperate with { Valleys = 0 },
        "desert" => BodyRecipe.Desert,
        "ocean" => BodyRecipe.Ocean,
        "frozen" => BodyRecipe.Frozen,
        "rocky" => BodyRecipe.Rocky,
        _ => null,
    };

    private static string Rocky(StarSystem system)
    {
        var found = new List<int>();
        for (var body = 0; body < system.Bodies.Length; body++)
        {
            if (system.Bodies[body].Kind == BodyKind.Rocky && body != system.Home)
            {
                found.Add(body);
            }
        }

        return string.Join(", ", found);
    }

    public override string ToString() => Kind is null ? $"{Body}" : Seed == 0 ? $"{Body}:{Kind}" : $"{Body}:{Kind}:{Seed}";
}
