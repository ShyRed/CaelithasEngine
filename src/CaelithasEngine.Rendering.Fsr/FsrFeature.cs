using CaelithasEngine.Core.Hosting;

namespace CaelithasEngine.Rendering.Fsr;

/// <summary>Adds AMD's FSR 3.1 to the renderer as the upscaler named <see cref="FsrUpscaler.Name"/>.</summary>
/// <remarks>
/// Nothing changes until <see cref="RenderingSettings.Upscaler"/> names it while TAA is on. Where FSR cannot load or run,
/// the renderer logs one warning and TAA's own upscale stays (docs/design/render-scale.md).
/// </remarks>
public sealed class FsrFeature : Feature
{
    /// <inheritdoc/>
    public override string UseCall => "UseFsr()";

    /// <inheritdoc/>
    public override ProcessRoles Roles => ProcessRoles.Client;

    /// <inheritdoc/>
    protected override void Validate(FeatureCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        check.Require<RenderingFeature>("UseRendering()");
    }

    /// <inheritdoc/>
    protected override void Start(GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.Rendering.AddUpscaler(FsrUpscaler.Name, device => new FsrUpscaler(device));
    }
}

/// <summary>The <c>Use…</c> call for FSR.</summary>
public static class FsrFeatures
{
    /// <summary>Adds AMD's FSR 3.1 as an upscaler, which <see cref="RenderingSettings.Upscaler"/> picks with <see cref="FsrUpscaler.Name"/>.</summary>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args)
    ///     .UsePlatform()
    ///     .UseAssets()
    ///     .UseRendering()
    ///     .UseFsr()
    ///     .UseImGui()
    ///     .Build();
    /// </code>
    /// </example>
    public static EngineAppBuilder UseFsr(this EngineAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new FsrFeature());
    }
}
