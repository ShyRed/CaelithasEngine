namespace CaelithasEngine.Universe.Surfaces;

/// <summary>
/// Has the last word on whether a Node that screen-space error would split may split, such as a renderer that splits
/// only Nodes in view whose four children are resident.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="DetailSelector.Select"/> asks only about Nodes that error alone would split and whose four same-level
/// neighbours exist. A refusal works like the error test failing: the Node is selected whole, and balancing holds its
/// neighbours' children back as usual, so the selection still covers the sphere once, stays balanced and flags every
/// edge facing another level.
/// </para>
/// <para>
/// It runs on the selector's thread, once per Node asked about, and must not call the selector. It may record what it
/// is asked, such as the children a refused Node would need.
/// </para>
/// </remarks>
public interface IDetailGate
{
    /// <summary>Whether <paramref name="node"/> may split.</summary>
    /// <param name="node">A Node that screen-space error would split.</param>
    /// <param name="bounds">Its bounding sphere, as <see cref="CubeSphere.Bounds"/> gives it.</param>
    /// <param name="reach">Its reach: how near the camera must be to it for it to split, in metres.</param>
    bool MaySplit(NodeId node, in NodeBounds bounds, double reach);
}
