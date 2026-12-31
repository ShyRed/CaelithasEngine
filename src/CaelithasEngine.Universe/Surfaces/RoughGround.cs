namespace CaelithasEngine.Universe.Surfaces;

// What a Node has to know of ground rougher than its level's error (ISurface.LevelError), its own and that of the Nodes around
// it: something deep and narrow such as a channel.
// Own: the error of the Node's own grid, 0 where that is its level's. Deeper: the largest error of a grid up to three levels finer in
// the Node and those around it, 0 likewise.
internal readonly record struct RoughGround(double Own, double Deeper)
{
    // How many levels down a Node looks. The next ones may not count as rougher yet where the one below them does, and its Nodes need this one
    // split. With two, a trench held back showed up to 1.9 times the accepted error; with three 1.3 (#673).
    private const int Levels = 3;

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

        Span<NodeId> near = stackalloc NodeId[9];
        near[0] = node;
        near = near[..(node.Around(near[1..]) + 1)];
        var deeper = 0.0;
        for (var finer = level + 1; finer <= Math.Min(level + Levels, NodeId.MaxLevel); finer++)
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
