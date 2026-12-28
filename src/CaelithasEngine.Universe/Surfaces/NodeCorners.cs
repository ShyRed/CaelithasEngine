namespace CaelithasEngine.Universe.Surfaces;

/// <summary>The four corners of a Node. One flag names one corner; its bit is <c>(j &lt;&lt; 1) | i</c> for lattice corner <c>(i, j)</c>.</summary>
[Flags]
public enum NodeCorners : byte
{
    /// <summary>No corner.</summary>
    None = 0,

    /// <summary>The corner at the Node's smallest <c>x</c> and <c>y</c>.</summary>
    MinXMinY = 1,

    /// <summary>The corner at the Node's largest <c>x</c> and smallest <c>y</c>.</summary>
    MaxXMinY = 2,

    /// <summary>The corner at the Node's smallest <c>x</c> and largest <c>y</c>.</summary>
    MinXMaxY = 4,

    /// <summary>The corner at the Node's largest <c>x</c> and <c>y</c>.</summary>
    MaxXMaxY = 8,
}
