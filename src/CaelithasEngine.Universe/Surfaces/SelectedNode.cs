namespace CaelithasEngine.Universe.Surfaces;

/// <summary>One Node a Detail Level selection draws, with the edges that face a different level.</summary>
/// <param name="Node">The Node.</param>
/// <param name="CoarserEdges">Edges facing a Node one level coarser. The renderer morphs their odd vertices fully onto
/// the coarser grid, which closes every crack.</param>
/// <param name="FinerEdges">Edges facing Nodes one level finer. The renderer keeps those edge vertices unmorphed.</param>
public readonly record struct SelectedNode(NodeId Node, NodeEdges CoarserEdges, NodeEdges FinerEdges);
