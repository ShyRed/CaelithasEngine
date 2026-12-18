using System.Numerics;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>A point on a Tree Skeleton's limb: where the limb's axis passes, how thick it is there and how far it sways.</summary>
/// <param name="Position">On the limb's axis, in metres, with the trunk's foot at the origin and +Y up.</param>
/// <param name="Radius">The limb's radius here, in metres.</param>
/// <param name="Limb">The limb it belongs to.</param>
/// <param name="Lever">
/// The branch wind weight here, 0 to 1: 0 on the trunk and its roots, rising along each limb from its parent's weight where it
/// grows, so a twig moves with its limb. The renderer squares it.
/// </param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct TreeNode(Vector3 Position, float Radius, int Limb, float Lever);

/// <summary>One limb of a Tree Skeleton: a run of nodes from where it grows out of its parent to its tip.</summary>
/// <param name="FirstNode">Its first node, on its parent's axis; the trunk's is at the origin.</param>
/// <param name="NodeCount">Its nodes, at least two, in order from base to tip.</param>
/// <param name="Parent">The limb it grows from, or −1 for the trunk.</param>
/// <param name="Order">
/// 0 for the trunk and its roots, which do not sway, 1 for limbs on the trunk, 2 for their twigs, and so on. A root is
/// an order-0 limb with the trunk as its parent: it starts inside the trunk, under the flare, and ends below ground.
/// </param>
/// <param name="Length">Along its axis, in metres.</param>
/// <param name="Phase">Its wind phase, 0 to 1; a twig's is near its limb's.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct TreeLimb(int FirstNode, int NodeCount, int Parent, int Order, float Length, float Phase);

/// <summary>What one order of a Tree Skeleton's limbs measures, against the axes they grow from.</summary>
/// <param name="Count">The limbs of the order.</param>
/// <param name="Angle">
/// Their mean insertion angle, in degrees: between the parent's axis where a limb leaves it, the chord from the node
/// before to the node after, and the limb's first half metre.
/// </param>
/// <param name="Length">Their mean length along the axis, in metres.</param>
/// <param name="LengthRatio">Their mean length over their parent's.</param>
/// <param name="WidthRatio">Their mean radius where they leave the parent over the parent's radius there.</param>
public readonly record struct BranchStatistics(int Count, double Angle, double Length, double LengthRatio, double WidthRatio);

/// <summary>
/// A tree's Tree Skeleton: limbs as runs of nodes with radii and wind weights. Every Detail Level, the wind data and
/// the colliders are made from it.
/// </summary>
/// <remarks>
/// Limbs are stored parent first: a limb's <see cref="TreeLimb.Parent"/> is always a smaller index, and limb 0 is the
/// trunk. The roots come last. Each limb's nodes are contiguous.
/// </remarks>
public sealed class TreeSkeleton
{
    private readonly TreeNode[] _nodes;
    private readonly TreeLimb[] _limbs;
    private readonly float[] _light;

    internal TreeSkeleton(TreeNode[] nodes, TreeLimb[] limbs, float[] light)
    {
        _nodes = nodes;
        _limbs = limbs;
        _light = light;
    }

    /// <summary>Every limb's nodes, limb by limb.</summary>
    public ReadOnlySpan<TreeNode> Nodes => _nodes;

    /// <summary>The limbs, trunk first, each after its parent.</summary>
    public ReadOnlySpan<TreeLimb> Limbs => _limbs;

    /// <summary>
    /// Each limb's light per internode, one per limb: the light its buds and its own limbs' buds gathered in the last
    /// growth cycle over its internodes, where a bud in open sky gathers 1. Internodes count by length in full growth
    /// steps, so a limb of shorter internodes (<see cref="TreeOrder.Internode"/>), with more buds a step, may hold over 1.
    /// Self-organising growth sheds a limb
    /// whose light falls under <see cref="TreeRecipe.ShedThreshold"/>, so every limb but the trunk holds at least that.
    /// Growths that do not model light give every limb 1; roots get 0.
    /// </summary>
    public ReadOnlySpan<float> Light => _light;

    /// <summary>
    /// Measures the limbs of one order, 1 for the limbs on the trunk and 2 for theirs, as forestry measures branches:
    /// insertion angle, length and width against the parent. Roots are not counted.
    /// </summary>
    /// <param name="order">The order, at least 1.</param>
    /// <returns>The order's statistics; a count of 0 and zeros if it has no limbs.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="order"/> is under 1.</exception>
    public BranchStatistics Branching(int order)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(order, 1);
        var (count, angle, length, lengthRatio, widthRatio) = (0, 0.0, 0.0, 0.0, 0.0);
        foreach (var limb in _limbs)
        {
            if (limb.Order != order || limb.Parent < 0)
            {
                continue;
            }

            var parent = _limbs[limb.Parent];
            var start = _nodes[limb.FirstNode].Position;
            var at = 0;
            var nearest = float.MaxValue;
            for (var k = 0; k < parent.NodeCount; k++)
            {
                var d = Vector3.DistanceSquared(_nodes[parent.FirstNode + k].Position, start);
                (at, nearest) = d < nearest ? (k, d) : (at, nearest);
            }

            // The parent's axis there: its chord across the node, so a zig-zag does not count as the limb's angle.
            var along = _nodes[parent.FirstNode + Math.Min(at + 1, parent.NodeCount - 1)].Position - _nodes[parent.FirstNode + Math.Max(at - 1, 0)].Position;
            var reach = Math.Min(0.5f, 0.5f * limb.Length);
            var tip = 1;
            while (tip < limb.NodeCount - 1 && Vector3.Distance(_nodes[limb.FirstNode + tip].Position, start) < reach)
            {
                tip++;
            }

            var chord = Vector3.Normalize(_nodes[limb.FirstNode + tip].Position - start) - Vector3.Normalize(along);
            count++;
            angle += 2 * DetMath.Asin(Math.Min(1, chord.Length() / 2)) * (180 / Math.PI);
            length += limb.Length;
            lengthRatio += limb.Length / Math.Max(parent.Length, 1e-6f);
            widthRatio += _nodes[limb.FirstNode].Radius / Math.Max(_nodes[parent.FirstNode + at].Radius, 1e-6f);
        }

        return count == 0 ? default : new BranchStatistics(count, angle / count, length / count, lengthRatio / count, widthRatio / count);
    }
}

/// <summary>A Tree Skeleton being built in a Generator's scratch memory, and the wind weights baked onto it.</summary>
internal ref struct SkeletonDraft
{
    private readonly Span<Node> _nodes;
    private readonly Span<Limb> _limbs;

    private SkeletonDraft(Span<Node> nodes, Span<Limb> limbs)
    {
        _nodes = nodes;
        _limbs = limbs;
    }

    public int NodeCount { get; private set; }

    public int LimbCount { get; private set; }

    /// <summary>The trunk's distance from its foot at which the root flare ends and roots reach no higher, in metres; 0 before <see cref="TreeRoots.Grow"/>.</summary>
    public float FlareTop { get; set; }

    /// <summary>The first root limb; the roots run from it to the last limb.</summary>
    public int FirstRoot { get; set; } = int.MaxValue;

    /// <summary>Whether limb <paramref name="limb"/> is one of the trunk's roots.</summary>
    public readonly bool IsRoot(int limb) => limb >= FirstRoot;

    public readonly Span<Node> Nodes => _nodes[..NodeCount];

    public readonly Span<Limb> Limbs => _limbs[..LimbCount];

    public static SkeletonDraft Take(GenScratch scratch, int maxNodes, int maxLimbs) =>
        new(scratch.Take<Node>(maxNodes), scratch.Take<Limb>(maxLimbs));

    /// <summary>Starts a limb growing out of node <paramref name="parentNode"/> of limb <paramref name="parent"/>; later nodes join it.</summary>
    public int StartLimb(int parent, int parentNode)
    {
        if (LimbCount == _limbs.Length)
        {
            throw new InvalidOperationException($"A Tree Skeleton holds at most {_limbs.Length} limbs; the Recipe grows more.");
        }

        var order = parent < 0 ? 0 : _limbs[parent].Order + 1;
        _limbs[LimbCount] = new Limb { First = NodeCount, Parent = parent, ParentNode = parentNode, Order = order, Tall = 1, Light = 1 };
        return LimbCount++;
    }

    /// <summary>Sets limb <paramref name="limb"/>'s light per internode; a new limb has 1.</summary>
    public readonly void SetLight(int limb, float light) => _limbs[limb].Light = light;

    /// <summary>Adds a node to the last limb started.</summary>
    public void AddNode(Vector3 position, float radius)
    {
        if (NodeCount == _nodes.Length)
        {
            throw new InvalidOperationException($"A Tree Skeleton holds at most {_nodes.Length} nodes; the Recipe grows more.");
        }

        ref var limb = ref _limbs[LimbCount - 1];
        _nodes[NodeCount++] = new Node { Position = position, Radius = radius, Limb = LimbCount - 1 };
        limb.Count++;
    }

    /// <summary>
    /// Bakes distances, lengths and the wind weights onto the finished skeleton (docs/research/flora-wind.md): the
    /// lever rises linearly from the parent's weight where a limb grows to 1 at its tip, the phase is a hash per limb
    /// near its parent's, and the size is the arm of its order-1 ancestor over the tree's height.
    /// </summary>
    public readonly void Finish(Seed seed, float height)
    {
        var phases = seed.Derive("wind");
        for (var l = 0; l < LimbCount; l++)
        {
            ref var limb = ref _limbs[l];
            if (limb.Count < 2)
            {
                throw new InvalidOperationException($"Limb {l} has {limb.Count} node; a limb needs at least two.");
            }

            var distance = 0f;
            _nodes[limb.First].Distance = 0;
            for (var k = 1; k < limb.Count; k++)
            {
                distance += TreeMaths.Distance(_nodes[limb.First + k].Position, _nodes[limb.First + k - 1].Position);
                _nodes[limb.First + k].Distance = distance;
            }

            limb.Length = distance;
            var hash = phases.At((ulong)l).ToUnitSingle();
            float baseLever;
            if (limb.Order == 0)
            {
                // The trunk and its roots: still in the wind, with the trunk's word.
                (baseLever, limb.Phase, limb.Size) = (0, 0, 1);
            }
            else
            {
                var parent = _limbs[limb.Parent];
                baseLever = _nodes[limb.ParentNode].Lever;
                limb.Phase = limb.Order == 1 ? hash : Fraction(parent.Phase + (0.25f * hash));
                limb.Size = limb.Order == 1 ? Math.Min(1, distance / height) : parent.Size;
            }

            for (var k = 0; k < limb.Count; k++)
            {
                ref var node = ref _nodes[limb.First + k];
                node.Lever = limb.Order == 0 ? 0 : baseLever + ((1 - baseLever) * (node.Distance / Math.Max(distance, 1e-6f)));
            }
        }
    }

    /// <summary>Copies the skeleton out, its only allocations.</summary>
    public readonly TreeSkeleton ToSkeleton()
    {
        var nodes = new TreeNode[NodeCount];
        for (var n = 0; n < NodeCount; n++)
        {
            var node = _nodes[n];
            nodes[n] = new TreeNode(node.Position, node.Radius, node.Limb, node.Lever);
        }

        var limbs = new TreeLimb[LimbCount];
        var light = new float[LimbCount];
        for (var l = 0; l < LimbCount; l++)
        {
            var limb = _limbs[l];
            limbs[l] = new TreeLimb(limb.First, limb.Count, limb.Parent, limb.Order, limb.Length, limb.Phase);
            light[l] = IsRoot(l) ? 0 : limb.Light;
        }

        return new TreeSkeleton(nodes, limbs, light);
    }

    private static float Fraction(float x) => x - MathF.Floor(x);

    internal struct Node
    {
        public Vector3 Position;
        public float Radius;
        public int Limb;
        public float Distance;
        public float Lever;
    }

    internal struct Limb
    {
        public int First;
        public int Count;
        public int Parent;
        public int ParentNode;
        public int Order;
        public float Length;
        public float Phase;
        public float Size;

        /// <summary>A root's height over its width where it leaves the trunk, 1 for a round limb; it eases to 1 at the tip.</summary>
        public float Tall;

        /// <summary>The limb's light per internode; 1 where the growth does not model light.</summary>
        public float Light;
    }
}
