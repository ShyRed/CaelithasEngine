using CaelithasEngine.Core.Generation;

namespace CaelithasKingdoms.Game;

// Where what stands near the player waits in the Generation pool's queue, whatever it is: people, animals, what they wear, buildings. After the forest's Nodes,
// which are cheap to place, and after another world's Bake; the nearest first; and ahead of fine textures whose coarse ones show already
// (docs/design/progressive-content.md, "Order").
internal static class NearContent
{
    public const GenerationBand Band = GenerationBand.Assets;

    // The player's own figure, which is always seen: ahead of the Nodes too.
    public const GenerationBand FigureBand = GenerationBand.Placement;
    public const float FigurePriority = 0;

    // In the same band, for what only makes better what is there: after all that Priority gives.
    public const float Finer = -2;

    // Farther than this a person is a few pixels tall.
    private const double Reach = 400;

    // A person counts as if they stood at a quarter of their distance, and a horse, whose mesh takes longest, at half: whom the player meets matters more
    // than a hind that grazes nearer.
    public const double Person = 4;
    public const double Horse = 2;

    // metres: from where the player is when it is asked for. weight: how much more it matters than others as far away.
    public static float Priority(double metres, double weight = 1) => -(float)Math.Min(metres / weight / Reach, 1);
}
