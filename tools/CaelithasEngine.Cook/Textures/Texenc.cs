using System.Runtime.InteropServices;

namespace CaelithasEngine.Cook.Textures;

// caelithas_texenc, Cook's native block encoders (native/, built by .github/workflows/texenc.yml). Each call encodes a
// run of 4 x 4 blocks whose texels lie block after block: 16 RGBA8 texels (64 bytes) or 16 RGBA float texels.
internal static unsafe partial class Texenc
{
    /// <summary>The version this Cook was built against: texenc.cpp's TexencVersion.</summary>
    public const int ExpectedVersion = 1;

    private const string Library = "caelithas_texenc";

    [LibraryImport(Library, EntryPoint = "texenc_version")]
    public static partial int Version();

    [LibraryImport(Library, EntryPoint = "texenc_init")]
    public static partial void Init();

    [LibraryImport(Library, EntryPoint = "texenc_bc7")]
    public static partial void Bc7(byte* texels, int blocks, byte* output);

    [LibraryImport(Library, EntryPoint = "texenc_bc5")]
    public static partial void Bc5(byte* texels, int blocks, byte* output);

    [LibraryImport(Library, EntryPoint = "texenc_bc6h")]
    public static partial void Bc6h(float* texels, int blocks, byte* output);

    [LibraryImport(Library, EntryPoint = "texenc_decode_bc7")]
    public static partial void DecodeBc7(byte* input, int blocks, byte* texels);

    [LibraryImport(Library, EntryPoint = "texenc_decode_bc5")]
    public static partial void DecodeBc5(byte* input, int blocks, byte* texels);

    [LibraryImport(Library, EntryPoint = "texenc_decode_bc6h")]
    public static partial void DecodeBc6h(byte* input, int blocks, float* texels);

    private static readonly Lock Gate = new();
    private static bool _ready;

    /// <summary>Loads the library, checks its version and builds its tables, once.</summary>
    /// <exception cref="InvalidOperationException">The library is another version than this Cook expects.</exception>
    public static void EnsureReady()
    {
        lock (Gate)
        {
            if (_ready)
            {
                return;
            }

            var version = Version();
            if (version != ExpectedVersion)
            {
                throw new InvalidOperationException(
                    $"caelithas_texenc is version {version}, but this Cook expects {ExpectedVersion}. Rebuild it from tools/CaelithasEngine.Cook/native.");
            }

            Init();
            _ready = true;
        }
    }
}
