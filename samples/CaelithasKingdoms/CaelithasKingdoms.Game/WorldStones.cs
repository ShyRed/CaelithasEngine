using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasKingdoms.Game;

// Which stones lie on which kind of world: a kind that isn't listed has none. To give one its own, add a row.
//
// Deserts alone, the only kind whose stones the maintainer has seen and approved. Green worlds are to have StoneRecipe.Scree and Rockfall, in
// the colour of their cliffs (rock_face's mean is 0.121, 0.061, 0.032), once the ground under them turns to gravel: on grass they look strewn
// (docs/design/sample-worlds.md).
internal static class WorldStones
{
    private static readonly ImmutableDictionary<WorldKind, ImmutableArray<StoneRecipe>> s_stones = ImmutableDictionary.CreateRange(
    [
        KeyValuePair.Create(WorldKind.Desert, ImmutableArray.Create(StoneRecipe.StonyDesert(default))),
    ]);

    // Those of a world, by its own Seed and in its ground's colour where that has one.
    public static ImmutableArray<StoneRecipe> On(in WorldTint ground, Seed world)
    {
        if (!s_stones.TryGetValue(ground.Kind, out var stones))
        {
            return [];
        }

        var (colour, seed) = (ground.Colour, world.Derive("stones"));
        return [.. stones.Select((recipe, i) => recipe with
        {
            Seed = i == 0 ? seed : seed.At((ulong)i),
            Colour = colour is { } own ? new Vector3(own.X, own.Y, own.Z) : recipe.Colour,
        })];
    }
}
