using System.Runtime.InteropServices;
using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Ui;

/// <summary>Builds the UI once per Frame and hands its textures and geometry to the UI pass, such as Dear ImGui does.</summary>
/// <remarks>
/// <see cref="Renderer.AddUi"/> adds the UI pass, which calls <see cref="Build"/> while it records, on the main thread,
/// after the Frame's swapchain image was acquired. So the UI is built at <c>RenderPhase.Ui</c> of every Frame, whatever
/// order Features started in. Must allocate nothing.
/// </remarks>
public interface IUiSource
{
    /// <summary>Builds this Frame's UI and writes its texture changes, then its geometry, into <paramref name="recorder"/>.</summary>
    void Build(IUiRecorder recorder);
}

/// <summary>Takes a Frame's UI: texture changes first, then triangles with a scissor and a texture per draw.</summary>
/// <remarks>
/// <para>
/// Call order: any <see cref="CreateTexture"/>, <see cref="UpdateTexture"/> and <see cref="DestroyTexture"/>, then
/// <see cref="Begin"/> once, then for each list <see cref="AddList"/> followed by the <see cref="Draw"/>s that read it.
/// The renderer's recorder writes to the GPU as it goes; tests' fakes copy what they are given.
/// </para>
/// <para>
/// Colours are sRGB-encoded with straight alpha, as authored. The UI pass premultiplies and blends in sRGB space into
/// the UI target, and the final pass composites that in linear light at paper white, so text looks as authored in SDR
/// and HDR alike. A texture's RGBA8 texels are sRGB-encoded too and multiply the vertex colour.
/// </para>
/// </remarks>
public interface IUiRecorder
{
    /// <summary>Creates an RGBA8 texture and returns its bindless index, which draws name; never 0.</summary>
    /// <remarks>Its texels are undefined until <see cref="UpdateTexture"/> fills them, which must happen this Frame.</remarks>
    int CreateTexture(int width, int height);

    /// <summary>Copies <paramref name="pixels"/> into the rectangle at <paramref name="x"/>, <paramref name="y"/> of <paramref name="texture"/>.</summary>
    /// <param name="texture">A texture this recorder created.</param>
    /// <param name="x">The left edge, in texels.</param>
    /// <param name="y">The top edge, in texels.</param>
    /// <param name="width">The rectangle's width in texels.</param>
    /// <param name="height">The rectangle's height in texels.</param>
    /// <param name="pixels">RGBA8 rows, the first at the rectangle's top.</param>
    /// <param name="pitch">Bytes from one row's start to the next's, at least <paramref name="width"/> × 4.</param>
    void UpdateTexture(int texture, int x, int y, int width, int height, ReadOnlySpan<byte> pixels, int pitch);

    /// <summary>Frees <paramref name="texture"/> once no Frame in flight can still sample it.</summary>
    void DestroyTexture(int texture);

    /// <summary>Starts the geometry: what part of the UI's space the target shows, and how many vertices and indices follow.</summary>
    /// <param name="displayPosition">The UI coordinates of the target's top-left corner.</param>
    /// <param name="displaySize">The UI coordinates the target covers, such as the window's size in window units.</param>
    /// <param name="vertexCount">The total number of vertices the lists will add.</param>
    /// <param name="indexCount">The total number of indices the lists will add.</param>
    void Begin(float2 displayPosition, float2 displaySize, int vertexCount, int indexCount);

    /// <summary>Adds one list of triangles; the <see cref="Draw"/>s after it index into it.</summary>
    void AddList(ReadOnlySpan<UiVertex> vertices, ReadOnlySpan<ushort> indices);

    /// <summary>Draws indexed triangles of the last list with one texture inside one scissor rectangle.</summary>
    void Draw(in UiDrawCommand command);
}

/// <summary>A UI vertex: position in UI coordinates, texture coordinates and an sRGB colour, laid out as Dear ImGui's <c>ImDrawVert</c>.</summary>
/// <param name="Position">Where the vertex is, in UI coordinates.</param>
/// <param name="Uv">The texture coordinates, 0 to 1.</param>
/// <param name="Color">sRGB-encoded RGBA8 with straight alpha, red in the lowest byte.</param>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct UiVertex(float2 Position, float2 Uv, uint Color);

/// <summary>One draw of a UI list: a range of its indices, a texture and a scissor rectangle in target pixels.</summary>
/// <param name="ScissorOffset">The scissor's top-left corner in target pixels; the pass clamps it to the target.</param>
/// <param name="ScissorSize">The scissor's width and height in target pixels.</param>
/// <param name="Texture">The bindless index <see cref="IUiRecorder.CreateTexture"/> returned.</param>
/// <param name="IndexOffset">The first index, counted from the start of the last list's indices.</param>
/// <param name="IndexCount">How many indices to draw: three per triangle.</param>
/// <param name="VertexOffset">Added to each index, counted from the start of the last list's vertices.</param>
public readonly record struct UiDrawCommand(int2 ScissorOffset, int2 ScissorSize, int Texture, int IndexOffset, int IndexCount, int VertexOffset);
