using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Which of a body's single things reach into a Node, such as its steep volcanoes: so who asks about a Node looks at those few
/// and not at all of the body.</summary>
/// <remarks>Lists for the Nodes of the upper levels, each with its own; a smaller Node has that of the one it lies in.</remarks>
[Deterministic]
internal sealed class NodeLists
{
    // Nodes 310 km wide on a body like Earth, in which few things lie. All levels down to here are some 8,000 Nodes.
    private const int Deepest = 5;

    // The sphere around a Node may stick out of that of the Node it lies in: by a trace on the lowest level here, whose list all smaller
    // ones have, and by more on the large, round ones above it.
    private const double Leeway = 1.05;
    private const double LeewayAbove = 1.5;

    private readonly RunLists _lists;

    /// <param name="things">The middle of each, as a unit direction, and how far it reaches from there, as a chord.</param>
    public NodeLists(ReadOnlySpan<(double3 Place, double Reach)> things)
    {
        var reached = new Dictionary<int, List<int>>();
        for (var k = 0; k < things.Length; k++)
        {
            for (var face = 0; face < 6; face++)
            {
                Add(new NodeId(face, 0, 0, 0), k, things[k].Place, things[k].Reach);
            }
        }

        _lists = new RunLists(FirstOf(Deepest + 1), reached);

        void Add(NodeId node, int thing, double3 place, double reach)
        {
            var away = SphereWays.Square(RockyGround.Centre(node, out var half) - place);
            var (far, farther) = ((half * Leeway) + reach, (half * LeewayAbove) + reach);
            if (away >= farther * farther)
            {
                return;
            }

            if (away < far * far)
            {
                RunLists.Add(reached, NumberOf(node), thing);
            }

            for (var child = 0; child < 4 && node.Level < Deepest; child++)
            {
                Add(node.Child(child), thing, place, reach);
            }
        }
    }

    /// <summary>The numbers of those that reach into a Node, in rising order, and maybe of some that only come near.</summary>
    /// <param name="node">Of any level.</param>
    [HotPath]
    public ReadOnlySpan<int> In(NodeId node) => _lists[NumberOf(node)];

    private static int NumberOf(NodeId node)
    {
        var level = Math.Min(node.Level, Deepest);
        var up = node.Level - level;
        return FirstOf(level) + (((node.Face << level) + (node.Y >> up)) << level) + (node.X >> up);
    }

    // Six Nodes at the top and four times as many on each level below.
    private static int FirstOf(int level) => 2 * ((1 << (2 * level)) - 1);
}

/// <summary>A short list of numbers for each of many places, most of them empty, all in two arrays.</summary>
internal sealed class RunLists
{
    // Where each place's list starts, with its length first. 0 for none.
    private readonly int[] _starts;
    private readonly int[] _all;

    /// <param name="places">How many there are.</param>
    /// <param name="filled">The lists that aren't empty, by place.</param>
    public RunLists(int places, Dictionary<int, List<int>> filled)
    {
        _starts = new int[places];
        var all = new List<int> { 0 };
        foreach (var (place, list) in filled.OrderBy(one => one.Key))
        {
            _starts[place] = all.Count;
            all.Add(list.Count);
            all.AddRange(list);
        }

        _all = [.. all];
    }

    /// <summary>A place's list.</summary>
    [HotPath]
    public ReadOnlySpan<int> this[int place]
    {
        get
        {
            var start = _starts[place];
            return _all.AsSpan(start + 1, _all[start]);
        }
    }

    /// <summary>Puts one more number into a place's list, for the constructor.</summary>
    public static void Add(Dictionary<int, List<int>> filled, int place, int number)
    {
        if (!filled.TryGetValue(place, out var list))
        {
            filled.Add(place, list = []);
        }

        list.Add(number);
    }
}
