namespace CaelithasEngine.Rendering;

/// <summary>How many of each terrain Node's ground points its triangles use (<see cref="RenderingSettings.TerrainGrid"/>).</summary>
public enum TerrainGrid
{
    /// <summary>Every point: 64 x 64 quads a Node.</summary>
    Full,

    /// <summary>
    /// Every second point each way: a quarter of the triangles a Node, for a GPU that triangles hold back. The saving over
    /// a View is smaller, as Nodes go one level deeper, and more of them draw in tall windows. The ground may lie
    /// about four times as far from its Surface where a level's reach comes from its Node side, and hills shade softer.
    /// Trees and rocks still stand on what is drawn, though only half as far out.
    /// </summary>
    Half,
}
