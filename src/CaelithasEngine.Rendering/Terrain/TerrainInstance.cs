using Brutal.Numerics;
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
    private ClassGrounds? _classGrounds;

    internal TerrainInstance(UniversePosition centre, TerrainOptions options, TerrainStreamer streamer, TilePool pool)
    {
        Centre = centre;
        Options = options;
        Streamer = streamer;
        Pool = pool;
    }

    /// <summary>The ground it draws. While a step goes on (<see cref="ChangeTo"/>) that is first the one before it, then one
    /// between the two that moves from Frame to Frame: sample it, build nothing from it.</summary>
    /// <remarks>The one between is a single Surface for the whole of a step's way, for looking only even where both ends are
    /// final. Once <see cref="IsChanging"/> is false this is the step's <c>After</c> itself, which the next step starts
    /// from.</remarks>
    public ISurface Surface => Streamer.Surface;

    /// <summary>Whether a step goes on: ask for the next one once it is over.</summary>
    public bool IsChanging => Streamer.IsChanging;

    /// <summary>Goes over to the ground after a step, such as a <c>BodyGround</c>'s next one. The Nodes in use that differ are
    /// built again on Generation threads while the old ground is drawn, which takes a second or a few; then all go to
    /// the new ground together, over <see cref="TerrainOptions.ChangeSeconds"/>.</summary>
    /// <remarks>Terrain that isn't drawn changes at once, and builds what differs when it is drawn again. What is placed by the ground doesn't move with it.</remarks>
    /// <param name="step">A step from <see cref="Surface"/>.</param>
    /// <exception cref="InvalidOperationException">Another step goes on, or the terrain was made without
    /// <see cref="TerrainOptions.CanChange"/>.</exception>
    /// <exception cref="ArgumentException">The step doesn't start from this terrain's Surface.</exception>
    /// <example>
    /// <code>
    /// // Once a Frame, before the camera is placed; setting the Surface moves the eye with the ground:
    /// if (!terrain.IsChanging &amp;&amp; ground.TryStep(out var step)) { terrain.ChangeTo(step); }
    /// walker.Surface = terrain.Surface;
    /// </code>
    /// </example>
    public void ChangeTo(IGroundStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (!Options.CanChange)
        {
            throw new InvalidOperationException("This terrain has no room for steps: add it with TerrainOptions.CanChange.");
        }

        if (IsChanging)
        {
            throw new InvalidOperationException("The terrain is still going through a step: wait until IsChanging is false.");
        }

        if (!ReferenceEquals(step.Before, Surface))
        {
            throw new ArgumentException("The step starts from another Surface than the one this terrain draws. Take steps one after another, from the first.", nameof(step));
        }

        Streamer.ChangeTo(step);
    }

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
            _classGrounds = null;
        }
    }

    /// <summary>What it streamed and drew in the last Frame.</summary>
    public TerrainStats Stats => Streamer.Stats with { LightTiles = Light?.Tiles.Shown ?? 0, LightTilesRequested = (Light?.Tiles.Making ?? 0) + (LightComes ? 1 : 0) };

    internal TerrainStreamer Streamer { get; }

    // Its Light Tiles and their memory, null until they are drawn with (TerrainDraw.UseFineLight).
    internal (TerrainLight Tiles, LightPool Pool)? Light { get; set; }

    // Whether it is to have them once the pipelines for it are made.
    internal bool LightComes { get; set; }

    // The material's layers as Materials, Shore, Flat, Slope and Steep, made when it is set.
    internal Material[]? Layers { get; private set; }

    // What its material draws on its Nodes' classes, null where either has none. Laid out anew when the material is another or a step brought other
    // classes (TerrainClasses).
    internal ClassGrounds? ClassGrounds
    {
        get
        {
            var table = Streamer.Classes;
            if (_material?.Classes is not { } grounds || table is null)
            {
                return null;
            }

            return ReferenceEquals(_classGrounds?.Table, table) ? _classGrounds : _classGrounds = new ClassGrounds(grounds, table, _made);
        }
    }

    // The Materials made from pairs of texture handles, which nobody else has.
    internal IReadOnlyCollection<Material> Made => _made.Values;

    internal TilePool Pool { get; }

    // Where each View's eye stood over it in a Frame, for the pre-pass's motion (TerrainDraw.MotionOf).
    internal SeenEye[] Seen = new SeenEye[4];

    // How much of its step was still to come in what each shadow cascade holds of it (TerrainDraw.KeepShadowSteps).
    internal float4 ShadowsToCome;
}
