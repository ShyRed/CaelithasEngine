namespace CaelithasEngine.Core.Hosting;

/// <summary>The <c>Use…</c> calls for Core's Features.</summary>
public static class CoreFeatures
{
    /// <summary>Makes the app an Authority, which runs the Tick.</summary>
    public static EngineAppBuilder UseAuthority(this EngineAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new AuthorityFeature());
    }

    /// <summary>Makes the app a client, which runs Frames on the main thread, with the Local Player's Action Maps.</summary>
    /// <remarks>Headless on its own: add <c>UsePlatform()</c> for a window and devices, or a <see cref="Actions.ScriptedInput"/> in tests.</remarks>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args).UseClient(OnFoot.Map, Menu.Map).UsePlatform().Build();
    /// app.Run();
    /// </code>
    /// </example>
    public static EngineAppBuilder UseClient(this EngineAppBuilder builder, params ReadOnlySpan<Actions.ActionMap> maps)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new ClientFeature(maps.ToArray()));
    }

    /// <summary>The Features of a Dedicated Server: an Authority and no client. Keeps any of them the app already uses.</summary>
    /// <remarks>Grows as headless Features land, such as Networking. A game calls <c>UseGameDefaults()</c> instead.</remarks>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args).UseServerDefaults().Build();
    /// </code>
    /// </example>
    public static EngineAppBuilder UseServerDefaults(this EngineAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Has<AuthorityFeature>() ? builder : builder.UseAuthority();
    }
}
