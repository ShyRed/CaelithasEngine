namespace CaelithasEngine.Procedural.Creatures;

public sealed partial record AnimalPlan
{
    /// <summary>A strong horse (<i>Equus caballus</i>) such as the Black Forest breed, 148 to 156 cm at the withers and 500 to 600 kg.</summary>
    /// <remarks>
    /// The outline is read off side photographs of that breed, right to about 5%, and the lengths of its legs off Muybridge's plates and published bones (docs/research/horse-and-riding.md).
    /// It walks, trots and canters by numbers alone; recorded or traced strides look better.
    /// </remarks>
    public static AnimalPlan BlackForestHorse { get; } = new()
    {
        // 500 to 600 kg at 1.48 to 1.56 m, as the breed is described (docs/research/horse-and-riding.md): 550 at 1.53 would be 154. The hind has 80.
        Mass = 150,

        Pace = 0.186f,
        Stride = 1.12f,
        Duty = 0.62f,
        Roll = 0.9f,
        Longest = 1.05,
        Faster =
        [
            new(From: 0.375f, Pace: 0.925f, Stride: 1.5f, Duty: 0.44f, Phases: [0, 0.5f]) { Least = 0.275f, Roll = 0.9f, Lift = 0.1f },

            // On the right lead: left hind, right hind with left fore, right fore.
            new(From: 1.36f, Pace: 1.8f, Stride: 1.73f, Duty: 0.46f, Phases: [0, 0.25f]) { Right = [0.25f, 0.5f], Least = 1.04f, Roll = 0.9f, Bob = 0.02f },
        ],
        Parts =
        [
            // Pelvis, loins and chest: a horse bends its back by no more than about 9 degrees.
            new("trunk", [
                new(-0.335f, 1.012f, -0.31f, 0.6f, 0.165f), new(-0.24f, 1.022f, -0.21f, 0.575f, 0.183f),
                new(-0.1f, 0.982f, -0.1f, 0.545f, 0.192f), new(0, 0.957f, 0, 0.517f, 0.196f), new(0.1f, 0.955f, 0.1f, 0.512f, 0.19f),
                new(0.2f, 0.985f, 0.2f, 0.518f, 0.168f), new(0.3f, 0.955f, 0.32f, 0.54f, 0.143f),
            ], [new(-0.33f, 0.85f, 0, 0), new(-0.12f, 0.87f, 0, 1.8f), new(0.12f, 0.8f, 0, 4.2f)]),
            new("neck", [
                new(0.17f, 0.92f, 0.36f, 0.6f, 0.085f), new(0.26f, 1.005f, 0.465f, 0.635f, 0.115f), new(0.355f, 1.06f, 0.51f, 0.735f, 0.095f),
                new(0.455f, 1.1f, 0.56f, 0.8f, 0.074f), new(0.555f, 1.125f, 0.605f, 0.865f, 0.06f), new(0.65f, 1.12f, 0.64f, 0.93f, 0.054f),
            ], [new(0.33f, 0.82f, 0, 0.9f), new(0.47f, 0.93f, 0, 2.5f), new(0.575f, 0.995f, 0, 3.7f)]) { Onto = 0, Blend = 0.055f, Reach = 0.16f },
            new("head", [
                new(0.69f, 1.118f, 0.625f, 1.03f, 0.044f), new(0.755f, 1.095f, 0.628f, 0.965f, 0.062f), new(0.8f, 1.045f, 0.636f, 0.895f, 0.07f),
                new(0.828f, 0.98f, 0.672f, 0.85f, 0.06f), new(0.845f, 0.915f, 0.722f, 0.822f, 0.046f), new(0.858f, 0.862f, 0.752f, 0.798f, 0.039f),
                new(0.869f, 0.822f, 0.769f, 0.775f, 0.042f), new(0.872f, 0.794f, 0.779f, 0.76f, 0.041f),
            ], [new(0.67f, 1.07f, 0, 0.3f)]) { Onto = 1, Blend = 0.04f },
            new("cheek", [new(0.735f, 0.975f, 0.662f, 0.925f, 0.02f, 0.042f), new(0.762f, 0.935f, 0.69f, 0.885f, 0.02f, 0.04f)], []) { Onto = 2, Blend = 0.03f, Reach = 0.02f, IsPaired = true },
            new("brow", [new(0.765f, 1.03f, 0.75f, 1.013f, 0.01f, 0.05f), new(0.798f, 1.018f, 0.784f, 1.003f, 0.01f, 0.048f)], []) { Onto = 2, Blend = 0.018f, Reach = 0.01f, IsPaired = true },
            new("ear", [
                new(0.72f, 1.07f, 0.688f, 1.07f, 0.016f, 0.03f), new(0.729f, 1.115f, 0.677f, 1.111f, 0.025f, 0.042f), new(0.728f, 1.147f, 0.68f, 1.144f, 0.022f, 0.05f),
                new(0.721f, 1.172f, 0.692f, 1.171f, 0.014f, 0.054f), new(0.717f, 1.187f, 0.697f, 1.187f, 0.0099f, 0.055f),
            ], [new(0.705f, 1.1f, 0.036f, 0.6f)]) { Onto = 2, Blend = 0.012f, Reach = 0.05f, IsPaired = true, Loose = new(PullBack: 7, Drag: 15),

                // Open ahead and a little outwards, like a rolled leaf.
                Hollows = [new([
                    new(0.745f, 1.095f, 0.71f, 1.094f, 0.007f, 0.037f), new(0.752f, 1.113f, 0.7f, 1.111f, 0.0115f, 0.042f), new(0.752f, 1.133f, 0.7f, 1.131f, 0.01f, 0.046f), new(0.747f, 1.151f, 0.71f, 1.15f, 0.0085f, 0.05f), new(0.738f, 1.167f, 0.712f, 1.166f, 0.006f, 0.053f),
                ], Fineness: 1.6f)],
            },
            new("eye", [new(0.781f, 1f, 0.769f, 0.981f, 0.011f, 0.0525f), new(0.797f, 0.989f, 0.785f, 0.971f, 0.011f, 0.0505f)], []) { Onto = 2, Blend = 0.003f, Reach = 0.003f, IsPaired = true },
            new("nostril", [new(0.847f, 0.818f, 0.835f, 0.802f, 0.0099f, 0.034f), new(0.857f, 0.801f, 0.84f, 0.787f, 0.0099f, 0.033f)], [])
            {
                Onto = 2, Blend = 0.006f, Reach = 0.004f, IsPaired = true,
                Hollows = [new([new(0.822f, 0.822f, 0.837f, 0.799f, 0.007f, 0.06f), new(0.822f, 0.821f, 0.836f, 0.8f, 0.0065f, 0.037f), new(0.82f, 0.82f, 0.83f, 0.804f, 0.006f, 0.03f)], Fineness: 1.6f)],
            },
            // A cropped mane, which bends with the neck.
            new("mane", [
                new(0.21f, 1.0f, 0.2f, 0.94f, 0.012f), new(0.27f, 1.045f, 0.29f, 0.98f, 0.017f), new(0.35f, 1.095f, 0.375f, 1.02f, 0.018f),
                new(0.45f, 1.142f, 0.465f, 1.06f, 0.018f), new(0.555f, 1.17f, 0.56f, 1.08f, 0.018f), new(0.655f, 1.165f, 0.645f, 1.08f, 0.017f), new(0.7f, 1.14f, 0.675f, 1.08f, 0.012f),
            ], []) { Onto = 1, Blend = 0.008f, Reach = 0.02f, Crest = new(From: 0.3f, To: 5.3f) },
            new("tail", [
                new(-0.38f, 0.88f, -0.39f, 0.965f, 0.04f), new(-0.47f, 0.885f, -0.5f, 0.952f, 0.036f), new(-0.51f, 0.81f, -0.588f, 0.855f, 0.043f), new(-0.514f, 0.68f, -0.628f, 0.69f, 0.052f),
                new(-0.518f, 0.52f, -0.643f, 0.52f, 0.052f), new(-0.525f, 0.36f, -0.633f, 0.36f, 0.043f), new(-0.54f, 0.2f, -0.603f, 0.2f, 0.022f),
            ], [new(-0.465f, 0.91f, 0, 0.9f), new(-0.55f, 0.79f, 0, 2.3f), new(-0.572f, 0.6f, 0, 3.5f), new(-0.578f, 0.42f, 0, 4.6f)]) { Onto = 0, Blend = 0.035f, Reach = 0.05f, Loose = new(PullBack: 2, Drag: 3) },
            new("hind leg", [
                new(-0.25f, 0.86f, -0.38f, 0.87f, 0.03f, 0.06f), new(-0.165f, 0.73f, -0.482f, 0.795f, 0.08f, 0.106f), new(-0.188f, 0.605f, -0.474f, 0.685f, 0.077f, 0.117f),
                new(-0.252f, 0.5f, -0.442f, 0.58f, 0.058f, 0.111f), new(-0.325f, 0.43f, -0.455f, 0.495f, 0.046f, 0.103f), new(-0.383f, 0.375f, -0.49f, 0.415f, 0.041f, 0.1f),
                new(-0.393f, 0.32f, -0.475f, 0.325f, 0.034f, 0.098f), new(-0.396f, 0.24f, -0.462f, 0.235f, 0.029f, 0.096f), new(-0.388f, 0.168f, -0.462f, 0.152f, 0.031f, 0.095f),
                new(-0.37f, 0.13f, -0.48f, 0.108f, 0.041f, 0.095f), new(-0.342f, 0.09f, -0.457f, 0.067f, 0.0365f, 0.095f), new(-0.324f, 0.055f, -0.427f, 0.03f, 0.043f, 0.095f),
                new(-0.306f, 0.002f, -0.418f, -0.002f, 0.048f, 0.095f),
            ], [new(-0.36f, 0.8f, 0.095f, 0.5f), new(-0.225f, 0.596f, 0.095f, 2.2f) { Bend = 1.4f, Later = 0.3f }, new(-0.435f, 0.383f, 0.095f, 5), new(-0.42f, 0.121f, 0.095f, 8.8f), new(-0.378f, 0.045f, 0.095f, 10f)])
            {
                Onto = 0, Blend = 0.028f, Reach = 0.15f, IsPaired = true, EndsFlat = true, Leg = new(Phase: 0, Sole: -0.362f, Toe: 0.056f, KneeAhead: true, Heel: 0.056f) { Hoof = new(Gives: 0.3f, Tucks: 0.55f) },
            },
            new("foreleg", [
                new(0.25f, 0.9f, 0.15f, 0.88f, 0.025f, 0.07f), new(0.36f, 0.8f, 0.15f, 0.75f, 0.045f, 0.11f), new(0.435f, 0.68f, 0.17f, 0.64f, 0.055f, 0.115f),
                new(0.4f, 0.575f, 0.195f, 0.565f, 0.052f, 0.106f), new(0.345f, 0.49f, 0.22f, 0.49f, 0.048f, 0.095f), new(0.318f, 0.4f, 0.225f, 0.4f, 0.038f, 0.088f),
                new(0.317f, 0.31f, 0.228f, 0.315f, 0.04f, 0.086f), new(0.302f, 0.25f, 0.231f, 0.25f, 0.03f, 0.085f), new(0.294f, 0.18f, 0.226f, 0.17f, 0.029f, 0.085f),
                new(0.307f, 0.115f, 0.197f, 0.1f, 0.04f, 0.085f), new(0.332f, 0.083f, 0.219f, 0.062f, 0.0355f, 0.085f), new(0.351f, 0.052f, 0.247f, 0.028f, 0.043f, 0.085f),
                new(0.37f, 0.002f, 0.253f, -0.002f, 0.049f, 0.085f),
            ], [new(0.3f, 0.88f, 0.085f, 0), new(0.395f, 0.68f, 0.085f, 1.5f) { Bend = 1.6f }, new(0.235f, 0.53f, 0.085f, 3.6f) { Bend = 1.1f, Later = -0.7f }, new(0.272f, 0.294f, 0.085f, 6), new(0.262f, 0.102f, 0.085f, 8.65f), new(0.3f, 0.042f, 0.085f, 10f)])
            {
                Onto = 0, Blend = 0.024f, Reach = 0.1f, IsPaired = true, EndsFlat = true, Leg = new(Phase: 0.25f, Sole: 0.312f, Toe: 0.058f, KneeAhead: false, Blade: 0.3f, Heel: 0.058f, Fold: 2.25f) { Hoof = new(Gives: 0.35f, Tucks: 0.6f) },
            },
        ],
    };
}
