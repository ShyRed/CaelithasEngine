using System.Runtime.InteropServices;

namespace CaelithasEngine.Rendering.Fsr.Interop;

// caelithas_fsr (../native/caelithas_fsr.h, built by .github/workflows/fsr.yml), shipped beside the app. Blittable structs
// and raw handles only, so LibraryImport binds it with no marshalling: NativeAOT and trim safe.
internal static unsafe partial class FsrNative
{
    // The interface this package was built against: caelithas_fsr.h's CAELITHAS_FSR_VERSION.
    public const int ExpectedVersion = 2;

    private const string Library = "caelithas_fsr";

    [LibraryImport(Library, EntryPoint = "caelithas_fsr_version")]
    public static partial int Version();

    [LibraryImport(Library, EntryPoint = "caelithas_fsr_effect_version")]
    public static partial int EffectVersion();

    [LibraryImport(Library, EntryPoint = "caelithas_fsr_create")]
    public static partial int Create(FsrDevice* device, FsrContextDescription* description, ulong* context);

    [LibraryImport(Library, EntryPoint = "caelithas_fsr_dispatch")]
    public static partial int Dispatch(ulong context, FsrDispatch* dispatch);

    [LibraryImport(Library, EntryPoint = "caelithas_fsr_destroy")]
    public static partial void Destroy(ulong context);

    // Loads the library and checks its interface version: FSR's version (30104 for 3.1.4), or why it cannot be used.
    public static int Load(out string? problem)
    {
        int version;
        try
        {
            version = Version();
        }
        catch (DllNotFoundException e)
        {
            problem = $"its native library {Library} is missing or cannot load ({e.Message}). Ship runtimes/<rid>/native from CaelithasEngine.Rendering.Fsr beside the app.";
            return 0;
        }
        catch (EntryPointNotFoundException e)
        {
            problem = $"{Library} is not the library this package expects ({e.Message}).";
            return 0;
        }
        catch (BadImageFormatException e)
        {
            problem = $"{Library} is built for another platform ({e.Message}).";
            return 0;
        }

        if (version != ExpectedVersion)
        {
            problem = $"{Library} has interface version {version} and this package expects {ExpectedVersion}: ship the library from the same package version.";
            return 0;
        }

        problem = null;
        return EffectVersion();
    }
}

// caelithas_fsr.h's structs, field for field.
[StructLayout(LayoutKind.Sequential)]
internal struct FsrDevice
{
    public nint Instance;
    public nint PhysicalDevice;
    public nint Device;
    public nint GetInstanceProcAddr;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FsrImage
{
    public ulong Image;
    public int Format;
    public int Width;
    public int Height;
    public int Usage;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FsrContextDescription
{
    public int MaxRenderWidth;
    public int MaxRenderHeight;
    public int OutputWidth;
    public int OutputHeight;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FsrDispatch
{
    public ulong CommandBuffer;
    public FsrImage Colour;
    public FsrImage Depth;
    public FsrImage Motion;
    public FsrImage Reactive;
    public FsrImage Output;
    public float JitterX;
    public float JitterY;
    public float MotionScaleX;
    public float MotionScaleY;
    public int RenderWidth;
    public int RenderHeight;
    public int UpscaleWidth;
    public int UpscaleHeight;
    public float Sharpness;
    public float FrameTimeMilliseconds;
    public float PreExposure;
    public int Reset;
    public float Near;
    public float VerticalFov;
}
