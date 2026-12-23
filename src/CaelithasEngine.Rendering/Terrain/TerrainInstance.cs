using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

/// <summary>A terrain Surface the renderer draws in every View, streaming its Surface Chunks into a Tile Pool.</summary>
/// <remarks>
/// <para>
/// Add one with <see cref="Renderer.AddTerrain"/>. Each Frame, every View selects the Surface's Nodes by screen-space
/// error; a Node splits only once its four children are resident, so what is drawn is always resident, balanced and
/// crack-free, and refines over a few Frames as Generation threads build the Surface Chunks it asks for. Out of view a
/// Node stays whole. At most <see cref="TerrainOptions.MaxIntegrations"/> Surface Chunks are integrated per Frame, and a
/// full Tile Pool evicts the Node no View needs that shows the least error, then the least recently used
/// (docs/design/terrain-streaming.md). Each View culls the selected Nodes by frustum and horizon on the CPU, then by
/// last Frame's depth on the GPU (docs/design/terrain-rendering.md).
/// </para>
/// <para>
/// Owned by the main thread. <see cref="Centre"/>'s frame needs a path to each camera's frame through
/// <see cref="Renderer.Frames"/>, unless the two are the same frame; its axes are the Surface's body-fixed axes.
/// </para>
/// </remarks>
public sealed class TerrainInstance
{
    private readonly Dictionary<(Handle<Texture> Colour, Handle<Texture> Normal), Material> _made = [];
    private TerrainMaterial? _material;

    internal TerrainInstance(ISurface surface, UniversePosition centre, TerrainOptions options, TerrainStreamer streamer, TilePool pool)
    {
        Surface = surface;
        Centre = centre;
        Options = options;
        Streamer = streamer;
        Pool = pool;
    }

    /// <summary>The Surface it draws.</summary>
    public ISurface Surface { get; }

    /// <summary>The body's centre, in the body-fixed frame whose axes the Surface uses.</summary>
    public UniversePosition Centre { get; set; }

    /// <summary>How it streams and draws.</summary>
    public TerrainOptions Options { get; }

    /// <summary>Whether it is drawn at all; streaming pauses while it is not.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Whether its liquid is drawn where its Surface has any: true by default. Turn it off for a game that draws its
    /// own water, or none.</summary>
    /// <remarks>What the liquid is and where it stands come from <see cref="ISurface.SampleLiquid"/>; a Surface without
    /// any pays nothing.</remarks>
    public bool LiquidVisible
    {
        get => Streamer.LiquidVisible;
        set => Streamer.LiquidVisible = value;
    }

    /// <summary>The wireframe Debug View: each triangle's edges drawn over the ground. Needs the device's
    /// <c>fillModeNonSolid</c>; without it the ground is drawn as usual.</summary>
    public bool Wireframe { get; set; }

    /// <summary>Ground textures to draw it with; null keeps the stand-in colours by height and slope.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The material's tile size, sward or far field is out of range.</exception>
    /// <exception cref="InvalidOperationException">A layer's texture handle is default, or its material's texture scale is not whole numbers.</exception>
    public TerrainMaterial? Material
    {
        get => _material;
        set
        {
            value?.Validate();
            Layers = value?.ToMaterials(_made);
            _material = value;
        }
    }

    /// <summary>What it streamed and drew in the last Frame.</summary>
    public TerrainStats Stats => Streamer.Stats;

    internal TerrainStreamer Streamer { get; }

    // The material's layers as Materials, Shore, Flat, Slope and Steep, made when it is set.
    internal Material[]? Layers { get; private set; }

    internal TilePool Pool { get; }

    // Where each View's eye stood over it in a Frame, for the pre-pass's motion (TerrainDraw.MotionOf).
    internal SeenEye[] Seen = new SeenEye[4];
}
