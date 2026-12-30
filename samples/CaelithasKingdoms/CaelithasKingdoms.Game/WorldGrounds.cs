using Brutal.Numerics;
using CaelithasEngine.Rendering.Terrain;

namespace CaelithasKingdoms.Game;

// What another world's Surface Classes look like (SurfaceClasses.Default): three materials for all of them, each in the class's own colour, until
// every Biome has its own (W7c). The colours are linear, from measured reflectances where docs/research/orbit-views.md has them; the green ones
// lie around the home's meadow, which is brighter than a real one, as its grass is.
internal static class WorldGrounds
{
    // The Moon's disk, nearly full.
    private static readonly float3 Bare = new(0.124f, 0.098f, 0.082f);

    // The Moon's ground as it looks in the astronauts' colour photographs (docs/research/craters.md).
    private static readonly float3 Grey = new(0.102f, 0.102f, 0.092f);

    // Four parts of rock desert to one of sand, as about a fifth of Earth's deserts is sand.
    public static readonly float3 Dry = new(0.263f, 0.182f, 0.108f);

    // Of rock_face and brown_mud, their own means.
    private static readonly float3 Cliff = new(0.122f, 0.062f, 0.032f);
    private static readonly float3 Mud = new(0.114f, 0.096f, 0.073f);

    // Broadleaf woods from outside, their own shade included.
    private static readonly float3 Woods = new(0.028f, 0.058f, 0.023f);

    // Whether steps raise dust on a class: dry and loose, with little or nothing on it.
    public static bool IsDusty(string name) => name is "regolith" or "grey regolith" or "hot desert" or "cold desert" or "polar desert" or "steppe" or "dry shore" or "ash" or "old lava";

    // home: the home's material, whose layers all of these use.
    public static GroundByClass Of(WorldKind kind, TerrainMaterial home)
    {
        var (soil, stony, rock) = (home.Shore, home.Flat, home.Steep);
        var meadow = DawnScene.Meadow;

        // A world without life has cliffs of what its ground is of.
        var cliff = kind switch
        {
            WorldKind.Airless or WorldKind.Frozen => new ClassGround(rock, Bare) { IsTinted = true },
            WorldKind.Desert or WorldKind.ColdDesert => new ClassGround(rock, Dry * 0.85f) { IsTinted = true },
            _ => new ClassGround(rock, Cliff),
        };
        return new GroundByClass(other: new ClassGround(stony, Bare) { IsTinted = true })
            .With("sea", new ClassGround(soil, new float3(0.10f, 0.11f, 0.10f)) { IsTinted = true })
            .With("shallows", new ClassGround(soil, Mud))
            .With("lake", new ClassGround(soil, new float3(0.10f, 0.11f, 0.10f)) { IsTinted = true })
            .With("river bed", new ClassGround(rock, new float3(0.13f, 0.115f, 0.095f)) { IsTinted = true })
            .With("river bank", new ClassGround(soil, Mud))
            .With("scree", new ClassGround(rock, new float3(0.15f, 0.12f, 0.10f)) { IsTinted = true })
            .With("rock", cliff)
            // Measured beside photographs of the Eiger and of the Arrigetch Peaks (docs/plans/worlds-results-mountains.md): loose stone is brighter and plainer than the walls.
            .With("mountain rock", new ClassGround(rock, new float3(0.11f, 0.104f, 0.097f)) { IsTinted = true, Weathering = new RockWeathering { Strength = 0.55f, Width = 60, Longer = 7, Cracks = 0.35f } })
            .With("mountain scree", new ClassGround(rock, new float3(0.14f, 0.1325f, 0.123f)) { IsTinted = true, Weathering = new RockWeathering { Strength = 0.28f, Width = 60, Longer = 7, Cracks = 0.18f } })
            .With("grey rock", new ClassGround(rock, Grey) { IsTinted = true })
            .With("grey regolith", new ClassGround(stony, Grey) { IsTinted = true })

            // As on photographs of Ha Long Bay (docs/design/sample-worlds.md): rock twice as bright as the woods, which are dark and cool.
            .With("limestone", new ClassGround(rock, new float3(0.105f, 0.104f, 0.097f)) { IsTinted = true, Weathering = new RockWeathering { Strength = 1.1f, Cracks = 0.65f }, Plants = new RockPlants(Woods) })
            .With("steep forest", new ClassGround(stony, Woods) { IsTinted = true, IsWooded = true })
            .With("ice", Snow())
            .With("snow", Snow())
            .With("snow on rock", Snow())
            .With("frost", Snow())
            .With("beach", new ClassGround(soil, Mud))
            .With("dry shore", new ClassGround(soil, Mud))
            .With("lava", new ClassGround(rock, new float3(0.035f, 0.034f, 0.033f)) { IsTinted = true })
            .With("old lava", new ClassGround(rock, new float3(0.065f, 0.056f, 0.048f)) { IsTinted = true })
            .With("ash", new ClassGround(soil, new float3(0.07f, 0.065f, 0.060f)) { IsTinted = true })
            .With("polar desert", new ClassGround(stony, Mix(Bare, Mud, 0.5f)) { IsTinted = true })
            .With("hot desert", new ClassGround(stony, Dry) { IsTinted = true })
            .With("cold desert", new ClassGround(stony, Mix(Dry, Bare, 0.3f)) { IsTinted = true })
            .With("tundra", Meadow(Mix(meadow, Mud, 0.5f)))
            .With("steppe", Meadow(Mix(meadow, Dry, 0.45f)))
            .With("savanna", Meadow(Mix(meadow, Dry, 0.35f)))
            .With("woodland", Meadow(Mix(meadow, Dry, 0.15f)))
            .With("temperate forest", Meadow(meadow))
            .With("temperate rain forest", Meadow(meadow * 0.9f))
            .With("boreal forest", Meadow(meadow * 0.85f))
            .With("tropical seasonal forest", Meadow(meadow * 0.95f))
            .With("tropical rain forest", Meadow(meadow * 0.8f));

        ClassGround Snow() => new(soil, new float3(0.80f, 0.82f, 0.86f)) { IsTinted = true, Relief = 0.2f };

        ClassGround Meadow(float3 colour) => new(stony, colour) { Grows = true };

        static float3 Mix(float3 from, float3 to, float share) => from + ((to - from) * share);
    }
}
