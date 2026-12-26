using Brutal.Numerics;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>One camera rendering into one target: here, an area of the main window's Scene Target.</summary>
/// <remarks>
/// <para>
/// Create one with <see cref="Renderer.AddView"/>. Every View draws the renderer's meshes with its own camera, in its
/// own area, in one Views pass that shares the Scene Target and the depth target: two Views side by side make a
/// splitscreen. Each View clears depth over its own area first, so a later View may overlap an earlier one, such as an
/// inset mirror. Owned by the main thread; the renderer reads it before and while recording the Frame.
/// </para>
/// <para>
/// Not yet: a View per window, VR eye or Editor panel, per-View Post Effects and resolution scale, and its own cull
/// (docs/design/views-and-depth.md).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var left = renderer.AddView(player1Camera, ViewArea.LeftHalf);
/// var right = renderer.AddView(player2Camera, ViewArea.RightHalf);
/// right.ShadingPreset = ShadingPreset.Anime;   // same materials, another art style
/// right.SkyColor = new float3(0.2f, 0.3f, 0.6f);
/// </code>
/// </example>
public sealed class View
{
    private Camera _camera;
    private ShadingPreset _shadingPreset = ShadingPreset.Photoreal;
    private bool _cut;
    private bool _cloudCut;

    internal View(Camera camera, ViewArea area)
    {
        _camera = camera;
        Area = area;
    }

    /// <summary>The camera the View looks through; several Views may share one.</summary>
    public Camera Camera
    {
        get => _camera;
        set => _camera = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>How the View shades its meshes: <see cref="ShadingPreset.Photoreal"/> by default.</summary>
    /// <remarks>Switching takes effect the next Frame, allocates nothing and compiles nothing: every preset's pipelines exist from the start.</remarks>
    public ShadingPreset ShadingPreset
    {
        get => _shadingPreset;
        set => _shadingPreset = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The part of the target the View fills.</summary>
    public ViewArea Area { get; set; }

    /// <summary>The colour the sky fill gives every pixel no mesh covers, in Scene Target units (1.0 = Paper White).</summary>
    /// <remarks>A stand-in until the Atmosphere draws the sky (slice 17); it draws at clip z = 0 as the sky will.</remarks>
    public float3 SkyColor { get; set; } = new(0.25f, 0.4f, 0.7f);

    /// <summary>Tells the renderer that the camera cut, so the next Frame shows nothing of the Frames before it.</summary>
    /// <remarks>
    /// Call it when the game switches cameras or teleports one. The next Frame's motion is 0, and TAA's history and the
    /// clouds' for the View start again from that Frame alone, at the first step of their cycles. The renderer cuts TAA's
    /// history by itself when the camera changes Reference Frame, turns more than 60 degrees in one Frame or jumps (its
    /// step in one Frame differs from the last one's by more than 64 m, so a fast vehicle does not cut), and when Views
    /// are added, removed or reordered.
    /// </remarks>
    /// <example>
    /// <code>
    /// view.Camera = cutsceneCamera;
    /// view.Cut();
    /// </code>
    /// </example>
    public void Cut() => (_cut, _cloudCut) = (true, true);

    // Whether Cut was called since the last Frame was prepared.
    internal bool IsCut => _cut;

    // The same, and clears it.
    internal bool TakeCut()
    {
        var cut = _cut;
        _cut = false;
        return cut;
    }

    // Whether Cut was called since the clouds last recorded; clears it. Apart from TakeCut, as a Frame can be prepared
    // and never recorded.
    internal bool TakeCloudCut()
    {
        var cut = _cloudCut;
        _cloudCut = false;
        return cut;
    }
}

/// <summary>The part of a target a View fills, as fractions of its width and height from the top left.</summary>
/// <param name="X">The left edge, 0 to 1.</param>
/// <param name="Y">The top edge, 0 to 1.</param>
/// <param name="Width">The width, 0 to 1.</param>
/// <param name="Height">The height, 0 to 1.</param>
public readonly record struct ViewArea(float X, float Y, float Width, float Height)
{
    /// <summary>The whole target.</summary>
    public static ViewArea Full => new(0, 0, 1, 1);

    /// <summary>The left half, for a two-player splitscreen.</summary>
    public static ViewArea LeftHalf => new(0, 0, 0.5f, 1);

    /// <summary>The right half.</summary>
    public static ViewArea RightHalf => new(0.5f, 0, 0.5f, 1);

    // The area in pixels of a target of size, at least one pixel, rounded so neighbouring areas share their edge.
    internal (int2 Offset, int2 Size) Pixels(int2 target)
    {
        var x0 = Math.Clamp((int)MathF.Round(X * target.X), 0, target.X - 1);
        var y0 = Math.Clamp((int)MathF.Round(Y * target.Y), 0, target.Y - 1);
        var x1 = Math.Clamp((int)MathF.Round((X + Width) * target.X), x0 + 1, target.X);
        var y1 = Math.Clamp((int)MathF.Round((Y + Height) * target.Y), y0 + 1, target.Y);
        return (new int2(x0, y0), new int2(x1 - x0, y1 - y0));
    }
}

/// <summary>The directional light the Views pass shades with when no Atmosphere draws, such as a sun in space.</summary>
/// <remarks>
/// Lambert plus a flat ambient term. <paramref name="Frame"/> is the Reference Frame whose axes
/// <paramref name="Direction"/> is written in; the default frame means each camera's own. While an Atmosphere draws, its
/// sun and moon light the surfaces and its Sky Light is their ambient, so this light, <paramref name="Ambient"/> with
/// it, is not used (docs/design/sky-ambient.md).
/// </remarks>
/// <param name="Frame">The Reference Frame of <paramref name="Direction"/>.</param>
/// <param name="Direction">The direction towards the light; any length but zero.</param>
/// <param name="Color">What a white surface facing the light shows, in Scene Target units (1.0 = Paper White).</param>
/// <param name="Ambient">The fraction of <paramref name="Color"/> every surface gets whatever way it faces; ignored while
/// an Atmosphere draws.</param>
public readonly record struct DirectionalLight(FrameId Frame, double3 Direction, float3 Color, float Ambient);
