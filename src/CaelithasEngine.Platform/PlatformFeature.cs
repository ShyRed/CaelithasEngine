using System.Text.Json.Serialization;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform.Sdl3;

namespace CaelithasEngine.Platform;

/// <summary>Display values the operating system doesn't report. Read from the settings file's <c>PlatformSettings</c> section.</summary>
/// <remarks>Linux has no portable source for paper white or peak, so these apply there. Windows reads both from the display.</remarks>
public sealed record PlatformSettings
{
    /// <summary>Paper white in nits where the OS reports none. Defaults to 203, the BT.2408 reference white Wayland uses.</summary>
    public float DefaultPaperWhiteNits { get; init; } = 203;

    /// <summary>Peak luminance in nits where the OS reports none. Defaults to 1000.</summary>
    public float DefaultPeakNits { get; init; } = 1000;
}

/// <summary>Gives the app windows, displays and input devices: SDL3, or the <see cref="IPlatform"/> passed in, such as a <see cref="FakePlatform"/>.</summary>
/// <remarks>
/// Requires <c>UseClient(...)</c>. Adds the platform as a device event source of the client, polled at the start of each
/// Frame, and requests a stop when the platform reports a quit. Game code reaches it as <c>game.Platform</c>.
/// A Scripted Run makes it deaf (<see cref="IPlatform.IsDeaf"/>), and so does a <c>RuntimeHostConfigurationOption</c> named
/// <c>CaelithasEngine.DeviceInput</c> set to <c>false</c>, as a game's tests should: their windows
/// then leave the focus alone. That option means the machine's devices, so it leaves a platform passed in as it is.
/// Create the app on the main thread: SDL3 needs its windows and events there. A Steam game calls
/// <c>SteamAPI_InitEx</c> before <c>Build()</c>, so SDL3 sees Steam Input's real pad types.
/// </remarks>
/// <param name="platform">The platform to use, or <see langword="null"/> for SDL3.</param>
public sealed class PlatformFeature(IPlatform? platform) : Feature
{
    /// <inheritdoc/>
    public override string UseCall => "UsePlatform()";

    /// <inheritdoc/>
    public override ProcessRoles Roles => ProcessRoles.Client;

    /// <inheritdoc/>
    protected override void Validate(FeatureCheck check) => check.Require<ClientFeature>("UseClient(...)");

    /// <inheritdoc/>
    protected override void Start(GameContext game)
    {
        var settings = game.Settings.Section(PlatformSettingsJson.Default.PlatformSettings).Value;
        var chosen = platform ?? new SdlPlatform(settings, game.Logging.CreateLogger("CaelithasEngine.Platform"));
        game.Services.Add(chosen);
        var isSwitchedOff = platform is null && AppContext.TryGetSwitch("CaelithasEngine.DeviceInput", out var on) && !on;

        // A window opened in a Feature's Start must know it already, or it takes the focus.
        chosen.IsDeaf |= isSwitchedOff || game.ScriptedRun.IsDeaf;
        game.Client.AddSource(new PlatformSource(chosen, game));
    }

    // Polls the platform for the Frame and turns a quit request into a stop request.
    private sealed class PlatformSource(IPlatform platform, GameContext game) : IDeviceEventSource
    {
        private bool _polled;

        public void Poll(DeviceEventBuffer events)
        {
            if (!_polled)
            {
                // The steps are read after every Feature started, so the first Frame is the first to know of them all.
                _polled = true;
                platform.IsDeaf |= game.ScriptedRun.IsDeaf;
            }

            platform.Poll(events);
            if (platform.IsQuitRequested)
            {
                game.RequestStop();
            }
        }
    }
}

/// <summary>The <c>Use…</c> call for the Platform Feature.</summary>
public static class PlatformFeatures
{
    /// <summary>Gives the app windows and input devices through SDL3, or through <paramref name="platform"/> when one is passed.</summary>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args).UseClient(Menu.Map).UsePlatform().Build();
    /// var window = app.Context.Platform.CreateWindow(new WindowOptions { Title = "Caelithas" });
    /// app.Run();
    /// </code>
    /// </example>
    public static EngineAppBuilder UsePlatform(this EngineAppBuilder builder, IPlatform? platform = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new PlatformFeature(platform));
    }
}

/// <summary>The Platform services on the <see cref="GameContext"/>.</summary>
public static class PlatformServices
{
    extension(GameContext game)
    {
        /// <summary>The app's windows, displays and input devices. Get it in a Feature's <c>Start</c> and keep it.</summary>
        /// <exception cref="InvalidOperationException">The app doesn't use the Platform Feature.</exception>
        public IPlatform Platform => game.Services.TryGet<IPlatform>(out var platform)
            ? platform
            : throw new InvalidOperationException(
                "The app has no Platform. Call builder.UsePlatform(), and require PlatformFeature in Validate.");
    }
}

[JsonSerializable(typeof(PlatformSettings))]
internal sealed partial class PlatformSettingsJson : JsonSerializerContext;
