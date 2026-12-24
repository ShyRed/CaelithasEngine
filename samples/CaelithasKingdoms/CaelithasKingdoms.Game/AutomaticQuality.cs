using CaelithasEngine.Rendering.Devices;

namespace CaelithasKingdoms.Game;

// The Graphics Quality while the player has chosen none (docs/design/sample-game.md, "The first start"): read from the GPU
// the renderer runs on at every start, never saved, and the lower one when unsure.
internal static class AutomaticQuality
{
    private const ulong GiB = 1UL << 30;

    // A Scripted Run gets High on every GPU, so what it draws depends on its command line and not on the machine.
    public static GraphicsQuality For(in DeviceInfo gpu, bool scriptedRun) => scriptedRun ? GraphicsQuality.High : For(gpu);

    // Memory counts on a GPU with its own alone: an integrated one reports the system's, 51 GiB on the AMD integrated GPU.
    // The limits are 8 and 24 GB, less what a driver keeps for itself.
    private static GraphicsQuality For(in DeviceInfo gpu) => gpu.Kind switch
    {
        DeviceKind.Discrete when gpu.DeviceLocalBytes >= 23 * GiB => GraphicsQuality.Ultra,
        DeviceKind.Discrete when gpu.DeviceLocalBytes >= 15 * GiB / 2 => GraphicsQuality.High,
        DeviceKind.Discrete => GraphicsQuality.Medium,
        DeviceKind.Cpu => GraphicsQuality.Lavapipe,
        _ => GraphicsQuality.Low,
    };
}
