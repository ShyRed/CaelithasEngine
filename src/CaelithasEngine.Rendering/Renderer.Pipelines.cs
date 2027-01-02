using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering;

// Every pipeline at once, for the tests that read what a driver makes of each (Devices/ShaderCode.cs): a pass makes its own at its first use otherwise.
public sealed unsafe partial class Renderer
{
    // Call it once a View, an Atmosphere, grass, an Effect, a UI and AutoExposure are there, which bring the pipelines of theirs. A pass added
    // later joins here if none of those makes it: ShaderCodeTests names each entry point that no pipeline used.
    internal void MakeEveryPipeline()
    {
        MakeTerrainPipelines();
        _views!.ClearWaterShaders = NeedClearWater();
        _views.MakeEveryPipeline(_posingShader);
        GetScatter().MakeProbing();
        GetUpscalerInputs();
        _output.MakePipeline(MainSwapchain.Format.Format);
    }

    private GpuScatter GetScatter() => _content.Scatter ??= new GpuScatter(Gpu, _scatterShader, _pipelineCache.Handle, _instances, _content);

    private UpscalerInputs GetUpscalerInputs() =>
        _inputs ??= new UpscalerInputs(Gpu, _inputsShader, _inputsFleetingShader, _pipelineCache.Handle, _views!, UpscalerTargets, GBuffer.Materials);

    private UpscalerTargets UpscalerTargets => new(SceneTarget, DepthTarget, GBuffer.Motion, ReactiveTarget, PostTarget);
}
