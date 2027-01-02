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

    // A stony plain and sand, as satellites see deserts of either kind, and what stones are left of the first without the dust between them.
    private static readonly float3 StonyPlain = new(0.211f, 0.146f, 0.090f);
    private static readonly float3 Sand = new(0.470f, 0.326f, 0.182f);
    public static readonly float3 PlainStones = new(0.190f, 0.130f, 0.080f);

    // Four parts of rock desert to one of sand, as about a fifth of Earth's deserts is sand.
    public static readonly float3 Dry = new(0.263f, 0.182f, 0.108f);

    // Of brown_mud, its own mean.
    private static readonly float3 Mud = new(0.114f, 0.096f, 0.073f);

    // Broadleaf woods from outside, their own shade included.
    private static readonly float3 Woods = new(0.028f, 0.058f, 0.023f);

    // Whether steps raise dust on a class: dry and loose, with little or nothing on it.
    public static bool IsDusty(string name) => name is "regolith" or "grey regolith" or "hot desert" or "cold desert" or "sand" or "polar desert" or "steppe" or "dry shore" or "ash" or "old lava" or "lava scree" or "volcano scree";

    // Lava fields are flat, and one looks along them to the horizon: a pattern this wide repeats too rarely there to draw rays.
    private static readonly RockWeathering Flow = new() { Strength = 0.5f, Width = 90, Longer = 1.5f, Cracks = 0.4f };
    private static readonly RockWeathering Pan = new() { Strength = 0.25f, Width = 500, Longer = 1, Cracks = 0 };
    private static readonly RockWeathering Young = new() { Strength = 0.35f, Width = 90, Longer = 1.5f, Cracks = 0.5f };
    private static readonly RockWeathering Wall = new() { Strength = 0.45f, Width = 40, Longer = 4, Cracks = 0.5f };
    private static readonly RockWeathering Cinder = new() { Strength = 0.6f, Width = 60, Longer = 8, Cracks = 0 };

    // home: the home's material, whose layers all of these use.
    public static GroundByClass Of(WorldKind kind, TerrainMaterial home)
    {
        var (soil, stony, rock) = (home.Shore, home.Flat, home.Steep);
        var meadow = DawnScene.Meadow;

        var grounds = new GroundByClass(other: new ClassGround(stony, Bare) { IsTinted = true })
            .With("sea", new ClassGround(soil, new float3(0.10f, 0.11f, 0.10f)) { IsTinted = true })
            .With("shallows", new ClassGround(soil, Mud))
            .With("lake", new ClassGround(soil, new float3(0.10f, 0.11f, 0.10f)) { IsTinted = true })

            // Beside photographs (docs/research/walking-on-ice.md): a lake's old, clear ice is blue, and young ice on the sea greyer and no brighter.
            .With("water ice", new ClassGround(soil, new float3(0.15f, 0.34f, 0.46f)) { IsTinted = true, Relief = 0.2f, Weathering = Pan })
            .With(Planets.SeaIce, new ClassGround(soil, new float3(0.27f, 0.325f, 0.385f)) { IsTinted = true, Relief = 0.5f, Weathering = Pan })
            .With("river bed", new ClassGround(rock, new float3(0.13f, 0.115f, 0.095f)) { IsTinted = true })
            .With("river bank", new ClassGround(soil, Mud))

            // By climate, each beside its scree, with streaks of one size, as they fade into each other: hue and brightness from satellites and photographs of bare rock (docs/research/rock-colours.md).
            .WithRock("rock", "scree", rock, new float3(0.082f, 0.076f, 0.067f))
            .WithRock("wet rock", "wet scree", rock, new float3(0.080f, 0.064f, 0.047f), new RockWeathering { Strength = 0.65f, Width = 60, Longer = 7, Cracks = 0.5f })
            .WithRock("ochre rock", "ochre scree", rock, new float3(0.115f, 0.092f, 0.066f))
            .WithRock("dry rock", "dry scree", rock, new float3(0.224f, 0.158f, 0.098f))
            .WithRock("cold rock", "cold scree", rock, new float3(0.096f, 0.091f, 0.085f))

            // What High Desert has, and the edges of Giant Mountains' and Thousand Islands' own gravel (Planets).
            .With("tan rock", new ClassGround(rock, Dry * 0.85f) { IsTinted = true })
            .With("plain scree", new ClassGround(rock, new float3(0.15f, 0.12f, 0.10f)) { IsTinted = true })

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
            .With("drift", Snow())
            .With("snow on rock", Snow())
            .With("frost", Snow())
            .With("beach", new ClassGround(soil, Mud))
            .With("dry shore", new ClassGround(soil, Mud))

            // Volcanic ground, with what MadeGrounds makes for it in place of these layers once that is there. How much each varies from some metres to
            // hundreds of them is measured on photographs (docs/research/volcanic-ground.md): lava is broken by clefts, a flank of cinder is nearly even.
            // Young lava is darker than old lava, which has weathered and is grown over.
            .With("lava", new ClassGround(rock, new float3(0.0155f, 0.0151f, 0.0148f)) { IsTinted = true, Weathering = Young })
            .With("old lava", new ClassGround(rock, new float3(0.045f, 0.037f, 0.030f)) { IsTinted = true, Weathering = Flow })
            .With("ash", new ClassGround(soil, new float3(0.055f, 0.043f, 0.036f)) { IsTinted = true, Weathering = Cinder })

            // A wall of broken lava is half as bright as cinder beside it, much of it by the shade between its blocks. Nothing casts that here, so the colour has it.
            .With("lava rock", new ClassGround(rock, new float3(0.020f, 0.018f, 0.016f)) { IsTinted = true, Weathering = Wall })
            .With("volcano rock", new ClassGround(rock, new float3(0.020f, 0.018f, 0.016f)) { IsTinted = true, Weathering = Wall })
            .With("lava scree", new ClassGround(rock, new float3(0.040f, 0.033f, 0.028f)) { IsTinted = true, Weathering = Cinder })
            .With("volcano scree", new ClassGround(rock, new float3(0.040f, 0.033f, 0.028f)) { IsTinted = true, Weathering = Cinder })

            // The floors of dry lakes (docs/plans/worlds-results-lakes.md): flat to the horizon, so with patches so wide that none shows twice, and faint ones.
            .With("mud flat", new ClassGround(soil, new float3(0.27f, 0.225f, 0.17f)) { IsTinted = true, Weathering = Pan })
            .With("salt flat", new ClassGround(soil, new float3(0.60f, 0.60f, 0.60f)) { IsTinted = true, Weathering = Pan })
            .With("polar desert", new ClassGround(stony, Mix(Bare, Mud, 0.5f)) { IsTinted = true })
            // Without weathering: on plains this wide its pattern repeats and draws rays, and the far patches vary them already.
            .With("hot desert", new ClassGround(stony, StonyPlain) { IsTinted = true })
            .With("cold desert", new ClassGround(stony, Mix(StonyPlain, Bare, 0.3f)) { IsTinted = true })
            .With("sand", new ClassGround(soil, Sand) { IsTinted = true, Relief = 0.3f })
            .With("tundra", Meadow(Mix(meadow, Mud, 0.5f)))
            .With("steppe", Meadow(Mix(meadow, Dry, 0.45f)))
            .With("savanna", Meadow(Mix(meadow, Dry, 0.35f)))
            .With("woodland", Meadow(Mix(meadow, Dry, 0.15f)))
            .With("temperate forest", Meadow(meadow))
            .With("temperate rain forest", Meadow(meadow * 0.9f))
            .With("boreal forest", Meadow(meadow * 0.85f))
            .With("tropical seasonal forest", Meadow(meadow * 0.95f))
            .With("tropical rain forest", Meadow(meadow * 0.8f));

        // Where all is frozen next to nothing falls, but no desert ever stained the rock. Without air nothing weathers, and a wall is of what the ground is of.
        return kind switch
        {
            WorldKind.Frozen => grounds.With("dry rock", grounds["cold rock"]).With("dry scree", grounds["cold scree"]),
            WorldKind.Airless => grounds.With("cold rock", new ClassGround(rock, Bare) { IsTinted = true }).With("cold scree", grounds["plain scree"]),
            _ => grounds,
        };

        ClassGround Snow() => new(soil, new float3(0.80f, 0.82f, 0.86f)) { IsTinted = true, Relief = 0.2f };

        ClassGround Meadow(float3 colour) => new(stony, colour) { Grows = true };

        static float3 Mix(float3 from, float3 to, float share) => from + ((to - from) * share);
    }
}
