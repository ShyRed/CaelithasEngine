using CaelithasEngine.Rendering;
using Brutal.Numerics;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.UI;

/// <summary>
/// The kit's HDR calibration Screen: peak brightness against a test pattern, then paper white against the UI itself.
/// Each slider applies at once through <see cref="Renderer.Settings"/>; save the settings file when the player leaves Settings.
/// </summary>
/// <remarks>
/// Ranges and order follow <c>docs/research/hdr-calibration.md</c>: peak 400 to 10,000 nits in steps of 50, with an
/// inner block at the setting on an outer block at 10,000 nits (<see cref="CalibrationPattern"/>); paper white 80 to 500
/// nits in steps of 10, at most half the peak. "Use system values" clears both, so the display's own values apply.
/// When the window is not in HDR it explains how to turn HDR on and shows no pattern. Its text is English.
/// </remarks>
/// <example>
/// <code>
/// if (ui.Button("Calibrate HDR")) ui.Show(new HdrCalibrationScreen(game.Rendering));
/// </code>
/// </example>
public sealed class HdrCalibrationScreen : IScreen
{
    internal const float MinPeak = 400f;
    internal const float MaxPeak = 10000f;
    internal const float MinPaperWhite = 80f;
    internal const float MaxPaperWhite = 500f;

    // The pattern's height, in Skin units, like a Skin metric.
    private const float PatternHeight = 220f;

    private readonly IHdrDisplay _display;
    private bool _paperWhiteStep;
    private bool _read;
    private float _peak;
    private float _paperWhite;

    /// <summary>A Screen that calibrates <paramref name="renderer"/>'s main window.</summary>
    /// <param name="renderer">The renderer whose settings and calibration pattern the Screen sets, usually <c>game.Rendering</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="renderer"/> is <see langword="null"/>.</exception>
    public HdrCalibrationScreen(Renderer renderer)
        : this(new RendererDisplay(renderer ?? throw new ArgumentNullException(nameof(renderer))))
    {
    }

    internal HdrCalibrationScreen(IHdrDisplay display) => _display = display;

    /// <inheritdoc/>
    public void Draw(Ui ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ui.Title("HDR calibration");
        var output = _display.Output;
        if (output.Encoding is not (OutputEncoding.Pq or OutputEncoding.ScRgb))
        {
            ui.Text("The game is not showing HDR. Turn on HDR in the system's display settings, then choose an HDR mode in Settings to calibrate it.");
            if (ui.Button("Back"))
            {
                ui.Back();
            }

            return;
        }

        if (!_read)
        {
            // The values in use, which are the display's own until the player sets them.
            _peak = Math.Clamp(output.PeakNits, MinPeak, MaxPeak);
            _paperWhite = Math.Clamp(output.PaperWhiteNits, MinPaperWhite, MaxPaperWhiteFor(_peak));
            _read = true;
        }

        if (!_paperWhiteStep)
        {
            ui.Text("Raise the slider until the small square just disappears into the large one, then stop.");
            var area = ui.Area(PatternHeight);
            _display.Pattern = Pattern(area, _peak);
            if (ui.Slider("Peak brightness (nits)", ref _peak, MinPeak, MaxPeak, 50f))
            {
                Apply();
            }

            if (ui.Button("Next"))
            {
                _paperWhiteStep = true;
            }
        }
        else
        {
            ui.Text("Set the brightness of menus and text. White should look like white paper: bright, never glaring.");
            if (ui.Slider("Paper white (nits)", ref _paperWhite, MinPaperWhite, MaxPaperWhiteFor(_peak), 10f))
            {
                Apply();
            }

            if (ui.Button("Done"))
            {
                ui.Back();
            }
        }

        if (ui.Button("Use system values"))
        {
            _display.Settings = _display.Settings with { PeakNits = 0f, PaperWhiteNits = 0f };
            _read = false;
        }

        if (ui.Button("Back"))
        {
            ui.Back();
        }
    }

    // Paper white stays at most half the peak, so the scene keeps a stop of headroom above the UI.
    private static float MaxPaperWhiteFor(float peak) => Math.Clamp(peak / 2f, MinPaperWhite + 10f, MaxPaperWhite);

    // A large block at 10,000 nits filling the area, and a small one in its middle third at the peak setting.
    private static CalibrationPattern Pattern(float4 area, float peak)
    {
        var third = new float2((area.Z - area.X) / 3f, (area.W - area.Y) / 3f);
        var side = MathF.Min(third.X, third.Y * 2f);
        var middle = (area.X + area.Z) / 2f;
        var inner = new float4(middle - (side / 2f), area.Y + third.Y, middle + (side / 2f), area.W - third.Y);
        return new CalibrationPattern(area, MaxPeak, inner, peak);
    }

    private void Apply()
    {
        _paperWhite = MathF.Min(_paperWhite, MaxPaperWhiteFor(_peak));
        _display.Settings = _display.Settings with { PeakNits = _peak, PaperWhiteNits = _paperWhite };
    }

    // The renderer as the Screen sees it; tests give it a display in HDR without a GPU.
    private sealed class RendererDisplay(Renderer renderer) : IHdrDisplay
    {
        public OutputSettings Output => renderer.Output;

        public RenderingSettings Settings
        {
            get => renderer.Settings;
            set => renderer.Settings = value;
        }

        public CalibrationPattern? Pattern
        {
            set => renderer.CalibrationPattern = value;
        }
    }
}

// What the HDR calibration Screen reads and sets on the renderer.
internal interface IHdrDisplay
{
    OutputSettings Output { get; }

    RenderingSettings Settings { get; set; }

    CalibrationPattern? Pattern { set; }
}
