# CaelithasEngine.Rendering.Fsr

AMD FidelityFX Super Resolution 3.1 as an upscaler plug-in for the Vulkan renderer. TAA's own upscale (TAAU) stays the
default, and the fallback whenever this plug-in's native library is missing, fails to load, or the device cannot run it.
No frame generation.

```csharp
using var app = EngineApp.CreateBuilder(args)
    .UsePlatform()
    .UseAssets()
    .UseRendering()
    .UseFsr()        // adds the "fsr" upscaler
    .UseImGui()
    .Build();

// Later, from the game's graphics settings:
renderer.Settings = renderer.Settings with { TemporalAa = true, RenderScale = 0.67f, Upscaler = FsrUpscaler.Name };
```

FSR upscales the first View when it covers the output from its corner; any other View, such as an inset, is upscaled
by TAA. The native library `caelithas_fsr` ships for win-x64 and linux-x64; its licences are in `notices/`.

Part of [CaelithasEngine](https://github.com/ShyRed/CaelithasEngine). Design: `docs/design/render-scale.md`.
