using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>That a Node's Bounds aren't far too large, which no other test would tell: an eye that counts as inside of hundreds of Nodes splits them as deep as they
/// go, and the Tile Pool fills up (terraces of craters, 2026-12-29).</summary>
internal static class NodeBoundsLimit
{
    // Steep ground needs a few sides, and a small Node room for all that is smaller than it.
    private const double Sides = 6;
    private const double Room = 100;

    public static void Holds(NodeId node, double radius, HeightRange bounds)
    {
        var side = Math.PI / 2 * radius / (1L << node.Level);
        Assert.True(bounds.Max - bounds.Min <= (Sides * side) + Room, $"{node}, {side:F0} m wide, has Bounds {bounds.Max - bounds.Min:F0} m high.");
    }
}
