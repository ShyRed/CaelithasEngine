using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Streaming;

namespace CaelithasEngine.Rendering.Terrain;

/// <summary>One ground texture of a <see cref="TerrainMaterial"/>: its colour and its normal map.</summary>
/// <param name="Colour">The base colour: a 2D colour texture, such as BC7 sRGB from Cook.</param>
/// <param name="Normal">The normal map, OpenGL style (+Y up in the image): a 2D BC5 texture from Cook.</param>
public readonly record struct TerrainLayer(Handle<Texture> Colour, Handle<Texture> Normal);

/// <summary>Ground textures for a terrain: one for the shore, one for flat ground and one for steep ground.</summary>
/// <remarks>
/// <para>
/// Set it as <see cref="TerrainInstance.Material"/>. The layers blend by the ground's height and slope, as the terrain's
/// stand-in colours do: <see cref="Shore"/> up to about 40 m above the Surface's radius, <see cref="Steep"/> where the
/// ground leans more than about 30 degrees, <see cref="Flat"/> elsewhere; snow and the sea floor keep their colours.
/// The textures repeat every <see cref="TileSize"/> metres along the cube-sphere's face grid, so a repeat is about that
/// size and up to twice as large or small across a face; the grid's directions turn at a face's edge, where the
/// texture shows a seam.
/// </para>
/// <para>
/// The six textures stream like any other: the terrain wants them at full detail while it is drawn. Until every one has
/// at least its tail on the GPU, the ground keeps its stand-in colours.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// TerrainLayer Layer(string name) => new(
///     game.Assets.Load&lt;Texture&gt;($"terrain/{name}_diff_1k.jpg.ktx2"), game.Assets.Load&lt;Texture&gt;($"terrain/{name}_nor_gl_1k.jpg.ktx2"));
/// terrain.Material = new TerrainMaterial { Shore = Layer("mud"), Flat = Layer("grass"), Steep = Layer("rock") };
/// </code>
/// </example>
public sealed record TerrainMaterial
{
    /// <summary>The ground by the sea, up to about 40 m.</summary>
    public required TerrainLayer Shore { get; init; }

    /// <summary>Flat and gently sloping ground.</summary>
    public required TerrainLayer Flat { get; init; }

    /// <summary>Steep ground, such as cliffs.</summary>
    public required TerrainLayer Steep { get; init; }

    /// <summary>About how many metres one repeat of the textures covers: 4 by default.</summary>
    public double TileSize { get; init; } = 4;

    // Each layer's textures, in the shader's order: colours, then normals, by Shore, Flat, Steep.
    internal Handle<Texture> this[int index] => index switch
    {
        0 => Shore.Colour,
        1 => Flat.Colour,
        2 => Steep.Colour,
        3 => Shore.Normal,
        4 => Flat.Normal,
        _ => Steep.Normal,
    };

    internal void Validate()
    {
        if (!(TileSize > 0 && double.IsFinite(TileSize)))
        {
            throw new ArgumentOutOfRangeException(nameof(TileSize), TileSize, "The tile size is a positive number of metres, such as 4.");
        }

        for (var i = 0; i < TerrainDraw.MaterialTextures; i++)
        {
            _ = this[i].Value; // a default handle throws here, not in the Frame
        }
    }
}
