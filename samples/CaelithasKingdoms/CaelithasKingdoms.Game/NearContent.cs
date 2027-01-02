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

    // metres: from where the player is when it is asked for.
    public static float Priority(double metres) => -(float)Math.Min(metres / Reach, 1);
}
