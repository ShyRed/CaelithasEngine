namespace CaelithasEngine.Universe.Surfaces;

// What a Node has to know of ground rougher than its level's error (ISurface.LevelError), its own and that of the Nodes around
// it: something deep and narrow such as a channel.
// Own: the error of the Node's own grid, 0 where that is its level's. Deeper: the largest error of a grid one or two levels finer in
// the Node and those around it, 0 likewise.
internal readonly record struct RoughGround(double Own, double Deeper)
{
    public bool IsAny => Own > 0 || Deeper > 0;

    // On the way through a step (IGroundStep) after is the ground it leads to, and the larger error of the two counts.
    public static RoughGround Of(ISurface surface, ISurface? after, NodeId node)
    {
        var level = node.Level;
        var own = Error(surface, after, node, level);
        own = own > DetailView.Rougher * surface.LevelError(level) ? own : 0;
        if (level == NodeId.MaxLevel)
        {
            return new RoughGround(own, 0);
        }

        // Two levels, as the next one may not count as rougher yet where the one below it does, and its Nodes need this one split.
        Span<NodeId> near = stackalloc NodeId[9];
        near[0] = node;
        near = near[..(node.Around(near[1..]) + 1)];
        var deeper = 0.0;
        for (var finer = level + 1; finer <= Math.Min(level + 2, NodeId.MaxLevel); finer++)
        {
            var least = DetailView.Rougher * surface.LevelError(finer);
            foreach (var area in near)
            {
                var error = Error(surface, after, area, finer);
                deeper = error > least ? Math.Max(deeper, error) : deeper;
            }
        }

        return new RoughGround(own, deeper);
    }

    private static double Error(ISurface surface, ISurface? after, NodeId area, int level) =>
        after is null ? surface.NodeError(area, level) : Math.Max(surface.NodeError(area, level), after.NodeError(area, level));
}
