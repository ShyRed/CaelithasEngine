using CaelithasEngine.Core.Settings;
using CaelithasEngine.Rendering;

namespace CaelithasKingdoms.Game;

// --settings Quality=Low,Upscaler=fsr: settings for the whole run, over the player's, by the settings file's own names as
// --measure-segment takes them (docs/design/sample-measuring.md, "Settings for a whole run"). They hold from the first
// Frame, so start-up, screenshots and recordings draw with them, and a run that names any never writes the settings file.
internal sealed class RunSettings
{
    private const string Flag = "--settings";

    private readonly KeyValuePair<string, string>[] _settings;

    private RunSettings(KeyValuePair<string, string>[] settings) => _settings = settings;

    // Whether the command line named any.
    public bool IsSet => _settings.Length > 0;

    // Read before anything starts, so a wrong name or value opens no window.
    public static RunSettings Parse(IReadOnlyList<string> args)
    {
        const string Example = "--settings Quality=Low,Upscaler=fsr";
        KeyValuePair<string, string>[] settings = [];
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] != Flag)
            {
                continue;
            }

            var value = i + 1 < args.Count ? args[i + 1] : "";
            if (settings.Length > 0)
            {
                throw new ArgumentException($"{Flag} is given twice: name every setting in one, such as {Example}.", nameof(args));
            }

            settings = value.StartsWith("--", StringComparison.Ordinal) ? [] : [.. SegmentSettings.Pairs(Flag, value, Example)];
            if (settings.Length == 0)
            {
                throw new ArgumentException($"{Flag} needs settings, such as {Example}, not '{value}'.", nameof(args));
            }
        }

        SegmentSettings.Over(new KingdomsGraphics(), new RenderingSettings(), settings, flag: Flag);
        return new RunSettings(settings);
    }

    // Puts them over what the settings file gave, before the renderer reads its section.
    public void Apply(AppSettings settings)
    {
        if (!IsSet)
        {
            return;
        }

        var graphics = settings.Section(KingdomsGraphicsJson.Default.KingdomsGraphics);
        var rendering = settings.Section(MeasureJson.Default.RenderingSettings);
        (graphics.Value, rendering.Value) = SegmentSettings.Named(graphics.Value, rendering.Value, _settings, Flag);
    }

    // The renderer's settings the run names, over a Quality's: they hold whatever Quality is applied.
    public RenderingSettings Over(RenderingSettings rendering) =>
        SegmentSettings.Named(new KingdomsGraphics(), rendering, _settings, Flag).Rendering;

    public override string ToString() => SegmentSettings.Text(_settings);
}

// The player's settings file, read and never written or deleted.
internal sealed class ReadOnlySettingsStore(ISettingsStore store) : ISettingsStore
{
    public string Description => store.Description;

    public string? Read() => store.Read();

    public void Write(string json)
    {
    }

    public void Delete()
    {
    }
}
