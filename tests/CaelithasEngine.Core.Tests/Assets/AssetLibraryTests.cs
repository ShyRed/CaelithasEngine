using System.Numerics;
using System.Text;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Core.Tests.Assets;

// Serial: holds an allocation test (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class AssetLibraryTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly RecordingLoggerProvider _recorded = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Load_LooseFile_HandleShowsTheFallbackUntilAnApplyAfterTheWorkerFinished()
    {
        WriteFile("text/greeting.txt", "hello");
        using var library = Open(Folder());

        var handle = library.Load<Text>("text/greeting.txt");
        var before = (handle.IsReady, handle.HasFailed, handle.Value, handle.Version);
        WaitUntilReady(library, handle);

        Assert.Equal((false, false, TextLoader.Fallback, 0), before);
        Assert.False(handle.HasFailed);
        Assert.Equal(("hello", 1), (handle.Value.Content, handle.Version));
        Assert.Equal(handle, library.Load<Text>("text/greeting.txt"));
        Assert.Equal(new AssetStats { Loaded = 1 }, library.Stats);
    }

    // A content problem never throws in a running game: the handle keeps the fallback, one warning names the Asset,
    // and the count lets a test fail on fallbacks.
    [Theory]
    [InlineData("text/missing.txt", false)]
    [InlineData("text/broken.txt", true)]
    [InlineData("text/capital.txt", true)] // the file is text/Capital.txt: Linux misses it, Windows must refuse it
    [InlineData("Text/Upper.txt", false)]
    [InlineData("../outside.txt", false)]
    public void Load_AssetThatCannotLoad_KeepsTheFallbackAndWarnsOnceNamingIt(string name, bool failureNamesTheSource)
    {
        WriteFile("text/broken.txt", TextLoader.Unloadable);
        WriteFile("text/Capital.txt", "capital");
        using var library = Open(Folder());

        var handle = library.Load<Text>(name);
        Eventually.Until(() => library.Apply() == 0 && library.Stats.Pending == 0 && library.Stats.Fallbacks == 1, "the load fails");
        library.Load<Text>(name);
        library.Apply();

        Assert.Equal((false, true, TextLoader.Fallback), (handle.IsReady, handle.HasFailed, handle.Value));
        var warning = Assert.Single(_recorded.Entries, entry => entry.Level >= LogLevel.Warning);
        Assert.Contains(name, warning.Message, StringComparison.Ordinal);
        if (failureNamesTheSource && !(OperatingSystem.IsLinux() && name == "text/capital.txt"))
        {
            Assert.Contains(_folder.Combine("assets"), warning.Message, StringComparison.Ordinal);
        }
    }

    // Sources are searched in order, so a game's folder can replace an engine Asset embedded in a package, and a
    // shipped pack sits between them.
    [Fact]
    public void Load_NameInTwoSources_TheEarlierSourceWins()
    {
        WriteFile("hello.txt", "from the folder");
        WriteFile("a.txt", "from the folder");
        using var pack = new PackSource(Path.Combine(AppContext.BaseDirectory, "Assets", "packs", "golden.cpack"));
        using var library = Open(Folder(), pack, new EmbeddedAssetSource(typeof(AssetLibraryTests).Assembly));

        var overridden = library.Load<Text>("hello.txt");
        var overriddenPacked = library.Load<Text>("a.txt");
        var packed = library.Load<Text>("meshes/barrel.bin"); // zstd in the pack
        var embedded = library.Load<Text>("nested/embedded.txt");
        WaitUntilReady(library, overridden);
        WaitUntilReady(library, overriddenPacked);
        WaitUntilReady(library, packed);
        WaitUntilReady(library, embedded);

        Assert.Equal(("from the folder", "from the folder"), (overridden.Value.Content, overriddenPacked.Value.Content));
        Assert.Equal(string.Concat(Enumerable.Range(0, 1000).Select(i => (char)(i % 13))), packed.Value.Content);
        Assert.Equal("embedded in the test assembly\n", embedded.Value.Content.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("props/barrel.glb", true)]
    [InlineData("a", true)]
    [InlineData("engine/fonts/default-regular_2.ttf", true)]
    [InlineData("", false)]
    [InlineData("Props/barrel.glb", false)]
    [InlineData("props\\barrel.glb", false)]
    [InlineData("/props/barrel.glb", false)]
    [InlineData("props/", false)]
    [InlineData("props//barrel.glb", false)]
    [InlineData("props/../barrel.glb", false)]
    [InlineData("./barrel.glb", false)]
    [InlineData("props/bärrel.glb", false)]
    [InlineData("props/barrel glb", false)]
    public void TryParse_Name_AcceptsOnlyLowerCaseSlashSeparatedPathsInsideTheSource(string name, bool valid)
    {
        Assert.Equal(valid, AssetName.TryParse(name, out var parsed));
        Assert.Equal(valid ? name : "", parsed.Value);
    }

    // Apply runs once per Frame on the main thread.
    [Fact]
    public void Apply_AfterLoadsFinished_AllocatesNothing()
    {
        WriteFile("a.txt", "a");
        using var library = Open(Folder());
        WaitUntilReady(library, library.Load<Text>("a.txt"));

        Allocations.AssertNone(() => library.Apply());
    }

    // The loose folder overrides the shipped Packs, read in ordinal order: b.cpack's copy of "b.txt" loses to a.cpack's.
    [Fact]
    public void UseAssets_WithNoCacheArgument_LoadsFromTheAssetsFolderThenThePacksLeavesTheCacheOffAndFramesApplyLoads()
    {
        WriteFile("a.txt", "a");
        WriteFile("no.clip", "no movement");
        var clip = new ClipFile(["tail"], [Quaternion.Identity, Quaternion.Identity], [default, default], 2, isLoop: false, 0.9f, [], ["wag"]);
        File.WriteAllBytes(_folder.Combine("assets", "wag.clip"), clip.ToBytes());
        Directory.CreateDirectory(_folder.Combine("packs"));
        foreach (var (pack, entries) in (ValueTuple<string, string[]>[])[("b.cpack", ["a.txt", "b.txt"]), ("a.cpack", ["b.txt"])])
        {
            using var file = File.Create(_folder.Combine("packs", pack));
            var writer = new PackWriter(file);
            foreach (var entry in entries)
            {
                writer.Add(AssetName.Parse(entry), Encoding.UTF8.GetBytes($"{entry} in {pack}"), PackCompression.Zstandard);
            }

            writer.Finish();
        }

        var builder = EngineApp.CreateBuilder(["--no-cache"]);
        builder.ConfigureLogging(logging => logging.ClearProviders());
        var options = new AssetOptions
        {
            AssetsDirectory = _folder.Combine("assets"), PacksDirectory = _folder.Combine("packs"), CacheDirectory = _folder.Combine("cache"),
        };

        using var app = builder.UseAssets(options).UseClient().Build();
        var assets = app.Context.Assets;
        assets.AddLoader(new TextLoader());
        var loose = assets.Load<Text>("a.txt");
        var packed = assets.Load<Text>("b.txt");
        var (wag, broken) = (assets.Load<ClipFile>("wag.clip"), assets.Load<ClipFile>("no.clip"));
        Eventually.Until(() => { app.Context.Client.RunFrame(); return loose.IsReady && packed.IsReady && wag.IsReady && broken.HasFailed; }, "a Frame applies the loads");

        Assert.Equal(("a", "b.txt in a.cpack"), (loose.Value.Content, packed.Value.Content));
        Assert.Equal(("wag", 2f, false), (wag.Value.Tags[0], wag.Value.Seconds, broken.IsReady));
        Assert.Equal((false, false), (assets.Cache.IsEnabled, Directory.Exists(_folder.Combine("cache"))));
    }

    private AssetLibrary Open(params IAssetSource[] sources)
    {
        var cache = new AssetCache(new AssetCacheOptions { Directory = _folder.Combine("cache") }, NullLogger.Instance, new FakeTimeProvider());
        var library = new AssetLibrary(sources, cache, _recorded.CreateLogger("Assets"), ThreadPriority.Normal);
        library.AddLoader(new TextLoader());
        return library;
    }

    private LooseFileSource Folder() => new(_folder.Combine("assets"));

    private void WriteFile(string name, string content)
    {
        var path = _folder.Combine("assets", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static void WaitUntilReady<T>(AssetLibrary library, Handle<T> handle)
        where T : class =>
        Eventually.Until(() => { library.Apply(); return handle.IsReady; }, "the Asset loads");

    private sealed record Text(string Content);

    private sealed class TextLoader : IAssetLoader<Text>
    {
        public const string Unloadable = "not text";

        public static readonly Text Fallback = new("?");

        Text IAssetLoader<Text>.Fallback => Fallback;

        public Text Load(AssetName name, ReadOnlySpan<byte> bytes)
        {
            var text = Encoding.UTF8.GetString(bytes);
            return text == Unloadable ? throw new InvalidDataException($"{name} is not text.") : new Text(text);
        }
    }
}
