// The noise functions' shared numbers, stated by hand. CaelithasEngine.Procedural.Noise.NoiseConstants is the source of
// truth: a test in CaelithasEngine.Rendering.Tests parses this file and compares every value with it bit for bit, by
// name. Change both in the same change, and bump NoiseVersion when any output changes.

static const uint NoiseVersion = 1;

static const uint PcgMultiplier = 1664525u;
static const uint PcgIncrement = 1013904223u;
static const uint PcgShift = 16;
static const uint GradientSlotShift = 28;

static const uint UnitShift = 8;
static const float UnitScale = 5.9604644775390625e-8; // 2^-24

static const float FadeA = 6.0;
static const float FadeB = 15.0;
static const float FadeC = 10.0;
static const float FadeSlope = 30.0;

static const float WorleyFar = 16.0;

static const uint MaxOctaves = 16;

// The 12 edge gradients, the first four repeated to fill 16 slots, as x, y and z.
static const int Gradients[48] = {
    1, 1, 0, -1, 1, 0, 1, -1, 0, -1, -1, 0,
    1, 0, 1, -1, 0, 1, 1, 0, -1, -1, 0, -1,
    0, 1, 1, 0, -1, 1, 0, 1, -1, 0, -1, -1,
    1, 1, 0, -1, 1, 0, 1, -1, 0, -1, -1, 0,
};
