namespace CaelithasEngine.Tests.Common;

/// <summary>
/// The compiled shaders the tests of one process share. Every Renderer compiles the engine's whole shader set when it
/// starts, 5 to 13 s with an empty Asset Cache, so <see cref="TemporaryFolder.GpuCache"/> starts each test's own cache
/// with what earlier tests of the process compiled.
/// </summary>
/// <remarks>
/// <para>
/// Only the Asset Cache's <c>shaders</c> section is shared, whose keys hold every input of a compile (ShaderCompiler).
/// Generator output, Impostors and the driver's pipeline cache stay each test's own, so no test sees that another ran.
/// A shader that fails to compile is never cached, so it fails every test that needs it. The section would also hold
/// ShaderCompiler.SavePermutations' table, under one fixed key: leave that out here if the Renderer ever saves one.
/// </para>
/// <para>
/// It lives as long as the process: the first test compiles everything from the sources in this build, and nothing is
/// kept for a later run. Tests of the caches themselves, or of a cold start, use a folder of their own instead.
/// </para>
/// </remarks>
internal static class SharedShaders
{
    private const string Section = "shaders";
    private static readonly Lock Gate = new();
    private static TemporaryFolder? shared;

    /// <summary>Copies the shaders compiled so far into the Asset Cache at <paramref name="cache"/>.</summary>
    public static void CopyTo(string cache)
    {
        lock (Gate)
        {
            if (shared is not null)
            {
                CopyMissing(shared.Path, Path.Combine(cache, Section));
            }
        }
    }

    /// <summary>Keeps the shaders that a test compiled into the Asset Cache at <paramref name="cache"/>.</summary>
    public static void CollectFrom(string cache)
    {
        var compiled = Path.Combine(cache, Section);
        if (!Directory.Exists(compiled))
        {
            return;
        }

        lock (Gate)
        {
            if (shared is null)
            {
                shared = new TemporaryFolder();
                AppDomain.CurrentDomain.ProcessExit += static (_, _) => shared?.Dispose();
            }

            CopyMissing(compiled, shared.Path);
        }
    }

    // An entry is <hh>/<hash>; anything with an extension is a write that never finished.
    private static void CopyMissing(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            if (!Path.HasExtension(file) && !File.Exists(target))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
    }
}
