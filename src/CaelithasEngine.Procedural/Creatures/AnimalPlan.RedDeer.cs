namespace CaelithasEngine.Procedural.Creatures;

public sealed partial record AnimalPlan
{
    /// <summary>A red deer hind (<i>Cervus elaphus</i>), 95 to 115 cm at the shoulder.</summary>
    /// <remarks>Proportions after measured bones and side photographs, right to about 5% (docs/research/creature-generators.md).</remarks>
    public static AnimalPlan RedDeerHind { get; } = new()
    {
        Mass = 80,
        Pace = 0.163f,
        Stride = 1.25f,
        Duty = 0.68f,
        Roll = 0.7f,

        // Her legs reach no further: at 1.35 she would sink by 17 cm.
        Longest = 1.05,

        // A trot, up to 4.1 m/s for her weight, where she would gallop: 2.1 strides a second there and a foot down for 0.41 of one (docs/design/herds.md).
        Faster = [new(From: 0.5f, Pace: 1.24f, Stride: 1.67f, Duty: 0.42f, Phases: [0, 0.5f]) { Least = 0.36f, Roll = 0.7f }],
        Parts =
        [
            new("trunk", [
                new(-0.39f, 0.99f, -0.315f, 0.605f, 0.122f), new(-0.24f, 1.022f, -0.21f, 0.59f, 0.126f), new(-0.1f, 1.015f, -0.09f, 0.548f, 0.13f),
                new(0.05f, 1, 0.05f, 0.525f, 0.135f), new(0.2f, 0.995f, 0.2f, 0.528f, 0.13f), new(0.33f, 0.999f, 0.32f, 0.528f, 0.117f),
                new(0.425f, 0.982f, 0.425f, 0.538f, 0.098f),
            ], [new(0, 0.8f, 0, 0)]),
            new("neck", [
                new(0.33f, 0.88f, 0.38f, 0.62f, 0.07f), new(0.445f, 0.957f, 0.52f, 0.575f, 0.098f), new(0.585f, 1.02f, 0.68f, 0.735f, 0.078f),
                new(0.65f, 1.085f, 0.765f, 0.885f, 0.054f), new(0.7f, 1.16f, 0.815f, 1.02f, 0.046f), new(0.75f, 1.225f, 0.855f, 1.09f, 0.046f),
            ], [new(0.46f, 0.83f, 0, 0.8f), new(0.67f, 0.95f, 0, 2.6f)]) { Onto = 0, Blend = 0.05f, Reach = 0.15f },
            new("head", [
                new(0.76f, 1.213f, 0.718f, 1.119f, 0.044f), new(0.821f, 1.201f, 0.755f, 1.053f, 0.058f), new(0.881f, 1.177f, 0.801f, 0.996f, 0.064f),
                new(0.931f, 1.141f, 0.864f, 0.992f, 0.052f), new(0.982f, 1.108f, 0.931f, 0.993f, 0.038f), new(1.035f, 1.08f, 0.992f, 0.983f, 0.032f),
                new(1.075f, 1.06f, 1.035f, 0.968f, 0.034f), new(1.1f, 1.047f, 1.063f, 0.963f, 0.033f), new(1.112f, 1.036f, 1.08f, 0.963f, 0.028f),
            ], [new(0.755f, 1.15f, 0, 0.3f)]) { Onto = 1, Blend = 0.04f },
            new("ear", [
                new(0.778f, 1.166f, 0.742f, 1.166f, 0.022f, 0.026f), new(0.78f, 1.198f, 0.722f, 1.194f, 0.037f, 0.056f), new(0.778f, 1.24f, 0.706f, 1.235f, 0.054f, 0.098f),
                new(0.76f, 1.284f, 0.704f, 1.281f, 0.044f, 0.144f), new(0.74f, 1.322f, 0.714f, 1.32f, 0.018f, 0.186f),
            ], [new(0.757f, 1.185f, 0.044f, 0.6f)]) { Onto = 2, Blend = 0.012f, Reach = 0.06f, IsPaired = true, Loose = new(PullBack: 6, Drag: 15) },
            new("eye", [new(0.854f, 1.133f, 0.838f, 1.109f, 0.013f, 0.063f), new(0.872f, 1.122f, 0.857f, 1.1f, 0.012f, 0.06f)], []) { Onto = 2, Blend = 0.004f, Reach = 0.003f, IsPaired = true },
            new("tail", [
                new(-0.4f, 0.9f, -0.41f, 0.935f, 0.022f), new(-0.455f, 0.885f, -0.476f, 0.922f, 0.026f), new(-0.477f, 0.855f, -0.514f, 0.872f, 0.027f),
                new(-0.478f, 0.8f, -0.518f, 0.805f, 0.023f), new(-0.484f, 0.745f, -0.51f, 0.748f, 0.014f),
            ], [new(-0.462f, 0.9f, 0, 1)]) { Onto = 0, Blend = 0.03f, Loose = new(PullBack: 6, Drag: 15) },
            new("hind leg", [
                new(-0.32f, 0.87f, -0.39f, 0.87f, 0.02f, 0.05f), new(-0.217f, 0.723f, -0.493f, 0.717f, 0.06f, 0.09f), new(-0.242f, 0.57f, -0.458f, 0.63f, 0.057f, 0.093f),
                new(-0.361f, 0.461f, -0.469f, 0.549f, 0.038f, 0.088f), new(-0.452f, 0.402f, -0.518f, 0.468f, 0.029f, 0.082f), new(-0.5f, 0.371f, -0.57f, 0.399f, 0.026f, 0.078f),
                new(-0.499f, 0.329f, -0.561f, 0.321f, 0.022f, 0.076f), new(-0.487f, 0.224f, -0.537f, 0.216f, 0.02f, 0.074f), new(-0.466f, 0.122f, -0.524f, 0.108f, 0.025f, 0.072f),
                new(-0.456f, 0.073f, -0.494f, 0.057f, 0.02f, 0.072f), new(-0.429f, 0.041f, -0.487f, 0.019f, 0.026f, 0.072f), new(-0.414f, 0.002f, -0.486f, -0.002f, 0.029f, 0.072f),
            ], [new(-0.46f, 0.8f, 0.075f, 0.4f), new(-0.29f, 0.57f, 0.075f, 2.4f), new(-0.55f, 0.39f, 0.075f, 5), new(-0.49f, 0.11f, 0.075f, 8)])
            {
                Onto = 0, Blend = 0.03f, Reach = 0.18f, IsPaired = true, EndsFlat = true, Leg = new(Phase: 0, Sole: -0.455f, Toe: 0.04f, KneeAhead: true),
            },
            new("foreleg", [
                new(0.382f, 0.928f, 0.288f, 0.892f, 0.024f, 0.078f), new(0.478f, 0.812f, 0.292f, 0.748f, 0.036f, 0.104f), new(0.515f, 0.672f, 0.315f, 0.678f, 0.044f, 0.1f),
                new(0.442f, 0.558f, 0.314f, 0.592f, 0.042f, 0.086f), new(0.403f, 0.466f, 0.321f, 0.474f, 0.031f, 0.072f), new(0.392f, 0.385f, 0.328f, 0.385f, 0.026f, 0.066f),
                new(0.391f, 0.334f, 0.329f, 0.336f, 0.027f, 0.064f), new(0.383f, 0.269f, 0.331f, 0.271f, 0.021f, 0.063f), new(0.376f, 0.189f, 0.33f, 0.191f, 0.019f, 0.062f),
                new(0.376f, 0.113f, 0.324f, 0.107f, 0.021f, 0.062f), new(0.384f, 0.067f, 0.348f, 0.053f, 0.018f, 0.062f), new(0.409f, 0.039f, 0.355f, 0.017f, 0.025f, 0.062f),
                new(0.424f, 0.002f, 0.356f, -0.002f, 0.027f, 0.062f),
            ], [new(0.34f, 0.95f, 0.075f, 0), new(0.5f, 0.7f, 0.075f, 1.7f), new(0.33f, 0.59f, 0.075f, 2.9f), new(0.36f, 0.34f, 0.075f, 6), new(0.35f, 0.11f, 0.075f, 9)])
            {
                Onto = 0, Blend = 0.03f, Reach = 0.14f, IsPaired = true, EndsFlat = true, Leg = new(Phase: 0.31f, Sole: 0.385f, Toe: 0.04f, KneeAhead: false, Blade: 0.35f, Fold: 2.25f),
            },
        ],
    };
}
