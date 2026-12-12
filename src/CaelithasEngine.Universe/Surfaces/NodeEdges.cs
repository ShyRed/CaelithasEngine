namespace CaelithasEngine.Universe.Surfaces;

/// <summary>The four edges of a Node, by the face coordinate they lie on. One flag names one edge.</summary>
[Flags]
public enum NodeEdges : byte
{
    /// <summary>No edge.</summary>
    None = 0,

    /// <summary>The edge at the Node's smallest <c>x</c> (S2's <c>s</c>, <c>u</c>).</summary>
    MinX = 1,

    /// <summary>The edge at the Node's largest <c>x</c>.</summary>
    MaxX = 2,

    /// <summary>The edge at the Node's smallest <c>y</c> (S2's <c>t</c>, <c>v</c>).</summary>
    MinY = 4,

    /// <summary>The edge at the Node's largest <c>y</c>.</summary>
    MaxY = 8,
}
