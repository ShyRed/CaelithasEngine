using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Views;

// The upscaler plug-ins added to the renderer (Renderer.AddUpscaler), by name, and which one is created. A plug-in whose
// creation throws InvalidOperationException (its native library missing, say), and one taken out after it could not
// bind, are logged once and unavailable for the rest of the run: TAA's own resolve upscales. A name nobody added yet is
// logged once too, but a plug-in added under it later is still created, so the order Features start in does not matter.
// Owned by the main thread; consulted only when the settings or the plan change.
internal sealed partial class UpscalerPlugins(ILogger logger)
{
    private readonly List<(string Name, Func<UpscalerDevice, IUpscaler> Create)> _added = [];
    private readonly HashSet<string> _unavailable = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unknown = new(StringComparer.Ordinal);

    // The plug-in created last, and its name: the one in use, or the one the settings named before.
    public IUpscaler? Current { get; private set; }

    public string CurrentName { get; private set; } = "";

    public void Add(string name, Func<UpscalerDevice, IUpscaler> create)
    {
        foreach (var (added, _) in _added)
        {
            if (added == name)
            {
                throw new ArgumentException($"An upscaler named '{name}' is already added. Give each plug-in its own name.", nameof(name));
            }
        }

        _added.Add((name, create));
    }

    // The plug-in the name picks, created on the device the first time: null for an empty name (TAA's own resolve), or
    // when it is unavailable. A plug-in it replaces as Current comes back in replaced, for the caller to dispose once the
    // GPU is done with it.
    public IUpscaler? Choose(string name, Func<UpscalerDevice> device, out IUpscaler? replaced)
    {
        replaced = null;
        if (name.Length == 0 || _unavailable.Contains(name))
        {
            return null;
        }

        if (Current is not null && CurrentName == name)
        {
            return Current;
        }

        Func<UpscalerDevice, IUpscaler>? create = null;
        foreach (var (added, factory) in _added)
        {
            if (added == name)
            {
                create = factory;
            }
        }

        if (create is null)
        {
            if (_unknown.Add(name))
            {
                LogUnavailable(logger, name, $"no upscaler is added under that name. Call renderer.AddUpscaler(\"{name}\", ...), or the Use call of the package that adds it");
            }

            return null;
        }

        IUpscaler created;
        try
        {
            created = create(device());
        }
        catch (InvalidOperationException e)
        {
            TakeOut(name, e.Message);
            return null;
        }

        replaced = Current;
        (Current, CurrentName) = (created, name);
        return created;
    }

    // Makes a plug-in unavailable for the rest of the run, with one warning.
    public void TakeOut(string name, string reason)
    {
        if (_unavailable.Add(name))
        {
            LogUnavailable(logger, name, reason);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Upscaler '{Name}' is unavailable, so TAA upscales instead: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string name, string reason);
}
