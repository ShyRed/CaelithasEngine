using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Tests.Creatures;

// Animals no Generator was written for: what a body plan has to carry by numbers alone.
internal static class TestAnimals
{
    /// <summary>A barrel on short legs with hardly a neck, a wedge of a head and no shoulder blades that swing: about a wild sow, 70 cm at the shoulder.</summary>
    /// <remarks>Made up for the tests after a few published lengths. It isn't measured, so it isn't one to show.</remarks>
    public static AnimalPlan Barrel { get; } = new()
    {
        Mass = 190,
        Pace = 0.14f,
        Stride = 1.05f,
        Duty = 0.68f,
        Roll = 0.6f,
        Parts =
        [
            new("trunk", [
                new(-0.6f, 0.91f, -0.5f, 0.42f, 0.16f), new(-0.3f, 0.97f, -0.28f, 0.38f, 0.185f), new(0, 1, 0, 0.36f, 0.195f),
                new(0.25f, 1.01f, 0.25f, 0.38f, 0.185f), new(0.42f, 0.98f, 0.38f, 0.42f, 0.16f),
            ], [new(0, 0.62f, 0, 0)]),
            new("neck", [new(0.3f, 0.92f, 0.3f, 0.48f, 0.13f), new(0.5f, 0.94f, 0.48f, 0.48f, 0.145f), new(0.66f, 0.87f, 0.6f, 0.46f, 0.125f), new(0.76f, 0.8f, 0.7f, 0.47f, 0.105f)],
                [new(0.5f, 0.72f, 0, 1)]) { Onto = 0, Blend = 0.08f, Reach = 0.18f },
            new("head", [new(0.72f, 0.78f, 0.66f, 0.5f, 0.09f), new(0.84f, 0.7f, 0.78f, 0.44f, 0.08f), new(1, 0.56f, 0.95f, 0.37f, 0.055f), new(1.13f, 0.44f, 1.09f, 0.32f, 0.045f), new(1.18f, 0.41f, 1.15f, 0.3f, 0.045f)],
                [new(0.72f, 0.66f, 0, 0.3f)]) { Onto = 1, Blend = 0.05f, EndsFlat = true },
            new("ear", [new(0.76f, 0.72f, 0.72f, 0.71f, 0.03f, 0.05f), new(0.75f, 0.79f, 0.71f, 0.78f, 0.045f, 0.08f), new(0.74f, 0.9f, 0.71f, 0.89f, 0.02f, 0.12f)],
                [new(0.74f, 0.74f, 0.06f, 0.5f)]) { Onto = 2, Blend = 0.015f, IsPaired = true },
            new("hind leg", [
                new(-0.48f, 0.82f, -0.6f, 0.82f, 0.02f, 0.06f), new(-0.4f, 0.6f, -0.68f, 0.62f, 0.075f, 0.12f), new(-0.46f, 0.44f, -0.64f, 0.48f, 0.055f, 0.115f), new(-0.58f, 0.3f, -0.69f, 0.33f, 0.035f, 0.11f),
                new(-0.59f, 0.22f, -0.68f, 0.22f, 0.032f, 0.11f), new(-0.58f, 0.09f, -0.66f, 0.08f, 0.032f, 0.11f), new(-0.54f, 0.002f, -0.63f, -0.002f, 0.036f, 0.11f),
            ], [new(-0.54f, 0.66f, 0.1f, 0.6f), new(-0.44f, 0.46f, 0.1f, 2), new(-0.65f, 0.3f, 0.1f, 3.1f), new(-0.62f, 0.09f, 0.1f, 4.7f)])
            {
                Onto = 0, Blend = 0.05f, Reach = 0.2f, IsPaired = true, EndsFlat = true, Leg = new(Phase: 0, Sole: -0.585f, Toe: 0.045f, KneeAhead: true),
            },
            new("foreleg", [
                new(0.36f, 0.8f, 0.28f, 0.8f, 0.02f, 0.06f), new(0.43f, 0.6f, 0.21f, 0.6f, 0.06f, 0.125f), new(0.4f, 0.46f, 0.25f, 0.47f, 0.05f, 0.115f), new(0.37f, 0.33f, 0.28f, 0.33f, 0.038f, 0.11f),
                new(0.36f, 0.2f, 0.28f, 0.2f, 0.034f, 0.11f), new(0.37f, 0.09f, 0.29f, 0.08f, 0.034f, 0.11f), new(0.41f, 0.002f, 0.31f, -0.002f, 0.038f, 0.11f),
            ], [new(0.36f, 0.62f, 0.1f, 0.9f), new(0.27f, 0.45f, 0.1f, 2.1f), new(0.33f, 0.09f, 0.1f, 4.7f)])
            {
                Onto = 0, Blend = 0.05f, Reach = 0.18f, IsPaired = true, EndsFlat = true, Leg = new(Phase: 0.31f, Sole: 0.36f, Toe: 0.05f, KneeAhead: false),
            },
        ],
    };
}
