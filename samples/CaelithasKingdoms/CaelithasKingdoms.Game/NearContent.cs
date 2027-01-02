using CaelithasEngine.Core.Generation;

namespace CaelithasKingdoms.Game;

// Where what stands near the player waits in the Generation pool's queue: people, animals, what they wear. In one band with the forest's Nodes, and on their
// scale, a distance over a reach, negated, so the nearest goes first whatever it is (docs/design/progressive-content.md, "Order").
internal static class NearContent
{
    public const GenerationBand Band = GenerationBand.Placement;

    // Farther than this a person is a few pixels tall.
    private const double Reach = 400;

    // metres: from where the player is when it is asked for.
    public static float Priority(double metres) => -(float)Math.Min(metres / Reach, 1);
}
