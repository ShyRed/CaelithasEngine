using Brutal.Numerics;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>One Node a Detail Level selection draws, with the edges and corners that face a different level.</summary>
/// <remarks>A Node morphs into the ground of the level above it: its vertices slide onto the grid of the Node it was split from. The vertices it
/// shares with others go by the flags here, so that all who draw one put it in the same place.</remarks>
/// <param name="Node">The Node.</param>
/// <param name="CoarserEdges">Edges facing a Node one level coarser. The renderer morphs their vertices fully onto
/// the coarser grid, which closes every crack.</param>
/// <param name="FinerEdges">Edges facing Nodes one level finer. The renderer keeps those edge vertices unmorphed.</param>
/// <param name="MorphStart">The distance at which its vertices start to slide towards the coarser grid.</param>
/// <param name="MorphEnd">The distance at which the Node is morphed onto the coarser grid in full: the reach of the Node one
/// level coarser, whose split drew this one. Infinite for level 0.</param>
/// <param name="MixedEdges">Edges facing a Node of the same level that starts or ends its morph elsewhere. The renderer
/// morphs their vertices by <paramref name="EdgeEnds"/> instead, over the last <see cref="DetailView.MorphFraction"/>, on both sides, so the vertices the two share stay
/// identical.</param>
/// <param name="EdgeEnds">For each of the <paramref name="MixedEdges"/>, by the edge's bit, the smaller
/// <paramref name="MorphEnd"/> of the two Nodes. Of no meaning for the others.</param>
/// <param name="CoarserCorners">Corners where a coarser Node lies too, if only across the corner. They are morphed fully.</param>
/// <param name="FinerCorners">Other corners where a finer Node lies. They stay unmorphed.</param>
/// <param name="MixedCorners">The remaining corners where some Node of the same level starts or ends its morph elsewhere: as
/// <paramref name="MixedEdges"/>, by <paramref name="CornerEnds"/>.</param>
/// <param name="CornerEnds">For each of the <paramref name="MixedCorners"/>, by the corner's bit, the smallest <paramref name="MorphEnd"/> of the
/// Nodes that meet there. Of no meaning for the others.</param>
public readonly record struct SelectedNode(
    NodeId Node, NodeEdges CoarserEdges, NodeEdges FinerEdges, double MorphStart = double.PositiveInfinity, double MorphEnd = double.PositiveInfinity,
    NodeEdges MixedEdges = NodeEdges.None, double4 EdgeEnds = default,
    NodeCorners CoarserCorners = NodeCorners.None, NodeCorners FinerCorners = NodeCorners.None, NodeCorners MixedCorners = NodeCorners.None, double4 CornerEnds = default);
