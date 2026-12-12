using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;

namespace CaelithasEngine.UI;

/// <summary>The <c>UseGameDefaults()</c> call: everything a game client needs, with the engine's defaults.</summary>
public static class GameDefaults
{
    /// <summary>
    /// The Features of a game client: <c>UseClient()</c>, <c>UsePlatform()</c>, <c>UseAssets()</c>, <c>UseRendering()</c>
    /// and <c>UseImGui()</c>. Keeps any of them the app already uses, so a game sets options by calling that one first.
    /// </summary>
    /// <remarks>
    /// Lives in the UI package because it is the top client package with code. It grows as client Features land, such as
    /// Audio. A Dedicated Server calls <c>UseServerDefaults()</c> instead.
    /// </remarks>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args)
    ///     .UseClient(OnFoot.Map)
    ///     .UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = "My Game" } })
    ///     .UseGameDefaults()
    ///     .Build();
    /// </code>
    /// </example>
    public static EngineAppBuilder UseGameDefaults(this EngineAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!builder.Has<ClientFeature>())
        {
            builder.UseClient();
        }

        if (!builder.Has<PlatformFeature>())
        {
            builder.UsePlatform();
        }

        if (!builder.Has<AssetsFeature>())
        {
            builder.UseAssets();
        }

        if (!builder.Has<RenderingFeature>())
        {
            builder.UseRendering();
        }

        return builder.Has<ImGuiFeature>() ? builder : builder.UseImGui();
    }
}
