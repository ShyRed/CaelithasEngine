using System.Diagnostics.CodeAnalysis;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>Whether a Node's exact ground is there.</summary>
public enum GroundState
{
    /// <summary>Not yet, or not asked for. A Node too large ever to be exact stays so.</summary>
    Missing,

    /// <summary>It is there, and its bits never change.</summary>
    Exact,

    /// <summary>It can't be made: don't wait for it. The log says why.</summary>
    Failed,
}

/// <summary>A Node of exact ground that somebody needs.</summary>
/// <param name="Node">The Node.</param>
/// <param name="Priority">Higher is made sooner.</param>
public readonly record struct GroundWant(NodeId Node, float Priority);

/// <summary>An Orbital Body's exact ground where it has been made so far: what something may stand on, be placed on, collide
/// with or be saved on.</summary>
/// <remarks>
/// Ground is made a part of the body at a time, where someone goes. A Node is exact or it isn't, never a mixture, and what
/// was once exact keeps its bits whatever is made later. All members may be called from any thread at once and allocate
/// nothing. Implemented by <c>BodyGround</c> in <c>CaelithasEngine.Procedural</c>.
/// </remarks>
/// <example>
/// <code>
/// if (ground.TryGround(node, out var surface)) { surface.Build(node, chunk); }   // safe to collide with
/// else if (ground.StateOf(node) == GroundState.Failed) { /* choose another place: waiting won't help */ }
/// </code>
/// </example>
public interface IExactGround
{
    /// <summary>The body's radius, in metres.</summary>
    double Radius { get; }

    /// <summary>The level of the largest Nodes that can be exact. Larger ones never are.</summary>
    int CoarsestLevel { get; }

    /// <summary>Whether a Node's exact ground is there.</summary>
    GroundState StateOf(NodeId node);

    /// <summary>The Surface that holds a Node's exact ground.</summary>
    /// <param name="node">A Node.</param>
    /// <param name="ground">Answers for this Node and what lies in it. Ask again for another Node: this one may throw
    /// there.</param>
    /// <returns>False while it isn't there.</returns>
    bool TryGround(NodeId node, [NotNullWhen(true)] out ISurface? ground);
}
