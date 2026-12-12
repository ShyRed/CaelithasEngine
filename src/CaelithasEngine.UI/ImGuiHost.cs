using Brutal.ImGuiApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Ui;

namespace CaelithasEngine.UI;

/// <summary>Draws one part of the UI with Dear ImGui each Frame, such as a debug window or, later, the UI kit's Screens.</summary>
/// <remarks>Runs inside the UI pass on the main thread, between ImGui's <c>NewFrame</c> and <c>Render</c>. Must allocate nothing.</remarks>
/// <example>
/// <code>
/// sealed class DemoWindow : IImGuiDrawer
/// {
///     public void Draw() => ImGui.ShowDemoWindow();
/// }
///
/// game.ImGui.Add(new DemoWindow());
/// </code>
/// </example>
public interface IImGuiDrawer
{
    /// <summary>Calls ImGui to draw this part of the UI for the current Frame.</summary>
    void Draw();
}

/// <summary>Dear ImGui for the main window: its context, input from the Platform, and its draw data handed to the renderer.</summary>
/// <remarks>
/// <para>
/// <c>UseImGui()</c> creates it on the main thread, which owns it, and adds it to the renderer as the UI source. Each
/// Frame the UI pass asks it to build the UI: it feeds the Frame's device events, window size and time to ImGui, calls
/// <c>NewFrame</c>, every <see cref="IImGuiDrawer"/> in the order added, then <c>Render</c>, and hands the textures
/// (ImGui 1.92's texture protocol) and draw lists to the pass. Building happens at <c>RenderPhase.Ui</c>, so no
/// Frame System or Feature order matters. A Frame allocates nothing.
/// </para>
/// <para>
/// Colours stay sRGB as authored; the final pass shows UI white at paper white in SDR and HDR alike. Fonts come from
/// ImGui's dynamic atlas: a size used for the first time is rasterised on this thread and uploaded the same Frame.
/// </para>
/// </remarks>
public sealed unsafe class ImGuiHost : IUiSource, IDisposable
{
    private readonly Client _client;
    private readonly TimeProvider _time;
    private readonly ImGuiContextPtr _context;
    private readonly ImGuiInput _input;
    private readonly List<IImGuiDrawer> _drawers = [];
    private long _lastBuild;
    private bool _disposed;

    internal ImGuiHost(IPlatform platform, IWindow window, Client client, TimeProvider time)
    {
        _client = client;
        _time = time;
        _context = ImGui.CreateContext();
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.IniFilename = default;
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset | ImGuiBackendFlags.RendererHasTextures;
        io.Fonts.TexDesiredFormat = ImTextureFormat.RGBA32;
        _input = new ImGuiInput(platform, window, io, ImGui.GetPlatformIO());
    }

    /// <summary>How many Frames ImGui has built.</summary>
    public long FramesBuilt { get; private set; }

    /// <summary>Whether ImGui wants the mouse this Frame, such as over a window: gameplay should ignore clicks then.</summary>
    public bool WantsMouse
    {
        get
        {
            Use();
            return ImGui.GetIO().WantCaptureMouse;
        }
    }

    /// <summary>Whether ImGui wants the keyboard this Frame, such as while a text field has focus.</summary>
    public bool WantsKeyboard
    {
        get
        {
            Use();
            return ImGui.GetIO().WantCaptureKeyboard;
        }
    }

    /// <summary>Adds a part of the UI, drawn each Frame after those added before it.</summary>
    public void Add(IImGuiDrawer drawer)
    {
        ArgumentNullException.ThrowIfNull(drawer);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _drawers.Add(drawer);
    }

    /// <summary>Stops drawing a part of the UI.</summary>
    /// <returns>Whether it was drawn.</returns>
    public bool Remove(IImGuiDrawer drawer) => _drawers.Remove(drawer);

    /// <summary>Builds this Frame's UI and hands its textures and draw lists to <paramref name="recorder"/>.</summary>
    /// <remarks>The UI pass calls it; tests call it with a fake recorder to run ImGui headless.</remarks>
    [HotPath]
    public void Build(IUiRecorder recorder)
    {
        ArgumentNullException.ThrowIfNull(recorder);
        ObjectDisposedException.ThrowIf(_disposed, this);
        Use();
        var io = ImGui.GetIO();
        var now = _time.GetTimestamp();

        // ImGui needs a positive step; a first Frame, or a test that holds time still, gets a 60 Hz one.
        var delta = FramesBuilt == 0 ? 0f : (float)_time.GetElapsedTime(_lastBuild, now).TotalSeconds;
        _lastBuild = now;
        _input.Feed(io, _client.Events, delta > 0f ? delta : 1f / 60f);

        ImGui.NewFrame();
        for (var i = 0; i < _drawers.Count; i++)
        {
            _drawers[i].Draw();
        }

        ImGui.Render();
        _input.AfterFrame(io);
        ImGuiDrawData.Record(ImGui.GetDrawData(), recorder);
        FramesBuilt++;
    }

    /// <summary>Destroys the ImGui context. The renderer frees the GPU textures with the UI pass.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Use();

        // ImGui asks backends to mark every texture destroyed before the context goes (1.92 texture protocol).
        var textures = ImGui.GetPlatformIO().Textures.Span;
        foreach (var texture in textures)
        {
            texture.SetTexID(ImTextureID.Invalid);
            texture.SetStatus(ImTextureStatus.Destroyed);
        }

        _input.Dispose();
        ImGui.DestroyContext(_context);
    }

    // ImGui keeps one current context per process; tests run several hosts one after another.
    private void Use() => ImGui.SetCurrentContext(_context);
}
