using System.Text;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Tests;

/// <summary>Cook's behaviours through its command line (<see cref="CookCommand.Run"/>), on real temporary folders.</summary>
public sealed class CookTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly List<string> _provenance = [];

    public CookTests()
    {
        Directory.CreateDirectory(Sources);
        AddSource("textures/bark.png", "a png, stored as it is");
        AddSource("data/crate.json", "a json file, compressed with zstd");
    }

    public void Dispose() => _folder.Dispose();

    private string Sources => _folder.Combine("assets");

    private string Pack => _folder.Combine("out", "game.cpack");

    // Cooking is deterministic and cached: the Pack holds every source, an unchanged second run imports nothing, and
    // a run with an empty Asset Cache writes the same bytes.
    [Fact]
    public void Cook_UnchangedSources_SecondRunImportsNothingAndWritesTheSameBytes()
    {
        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));
        Assert.True(code == 0, output);
        Assert.Contains("2 imported, 0 from the Asset Cache", output, StringComparison.Ordinal);
        var first = File.ReadAllBytes(Pack);
        using (var pack = new PackSource(Pack))
        {
            Assert.True(pack.TryFind(AssetName.Parse("data/crate.json"), out var crate));
            Assert.Equal(PackCompression.Zstandard, crate.Compression);
            Assert.True(pack.TryRead(AssetName.Parse("textures/bark.png"), out var bark));
            Assert.Equal("a png, stored as it is", Encoding.UTF8.GetString(bark));
        }

        (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));
        Assert.True(code == 0, output);
        Assert.Contains("0 imported, 2 from the Asset Cache", output, StringComparison.Ordinal);
        Assert.Equal(first, File.ReadAllBytes(Pack));

        var other = _folder.Combine("other", "game.cpack");
        (code, output) = Run("--out", other, "--cache", _folder.Combine("other-cache"));
        Assert.True(code == 0, output);
        Assert.Equal(first, File.ReadAllBytes(other));
    }

    // --check recomputes every key from the sources and the importers and compares it with cook.lock.json, without
    // writing anything. A Git LFS pointer counts as the content it stands for, so CI jobs without LFS can check.
    [Theory]
    [InlineData("nothing", "Up to date: 2 sources match cook.lock.json and")]
    [InlineData("lfs pointer", "Up to date: 2 sources match cook.lock.json and")]
    [InlineData("content", "textures/bark.png: stale, its content changed")]
    [InlineData("importer version", "textures/bark.png: stale, its importer changed from copy 1 to copy 2")]
    [InlineData("new source", "audio/wind.ogg: not cooked yet")]
    [InlineData("no provenance", "audio/wind.ogg: has no Provenance entry in provenance.json")]
    [InlineData("removed source", "data/crate.json: cooked, but the source is gone")]
    [InlineData("pack", "game.cpack: stale, holds 1 Assets where cook.lock.json lists 2")]
    [InlineData("pack entry", "game.cpack: stale, textures/bark.png differs from cook.lock.json in its content, length or compression")]
    [InlineData("settings", "textures/bark.png: stale, its settings changed from 'stored' to 'stored fast'")]
    [InlineData("damaged lfs pointer", "textures/bark.png: a damaged Git LFS pointer")]
    [InlineData("no importer", "textures/bark.png: no importer takes this extension")]
    [InlineData("lock duplicate", "cook.lock.json: lists data/crate.json twice")]
    [InlineData("lock null sources", "cook.lock.json is not valid")]
    [InlineData("provenance null path", "provenance.json is not valid")]
    public void Check_AfterCook_FailsOnlyOnStaleLockOrPackOrMissingProvenance(string change, string expected)
    {
        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));
        Assert.True(code == 0, output);
        var importers = ImporterSet.CreateDefault();
        switch (change)
        {
            case "lfs pointer":
                var bark = Path.Combine(Sources, "textures", "bark.png");
                var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(bark)));
                File.WriteAllText(bark, $"version https://git-lfs.github.com/spec/v1\noid sha256:{sha}\nsize 22\n");
                break;
            case "content":
                File.AppendAllText(Path.Combine(Sources, "textures", "bark.png"), "!");
                break;
            case "damaged lfs pointer":
                File.WriteAllText(
                    Path.Combine(Sources, "textures", "bark.png"),
                    "version https://git-lfs.github.com/spec/v1\noid sha256:" + new string('z', 64) + "\nsize 22\n");
                break;
            case "importer version":
                importers = new ImporterSet().Add(new ChangedCopyImporter(versionBump: 1, settingsSuffix: ""));
                break;
            case "settings":
                importers = new ImporterSet().Add(new ChangedCopyImporter(versionBump: 0, settingsSuffix: " fast"));
                break;
            case "no importer":
                importers = new ImporterSet().Add(new GlbOnlyImporter());
                break;
            case "lock duplicate":
                var lockFile = Path.Combine(Sources, "cook.lock.json");
                var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(lockFile))!;
                root["sources"]!.AsArray().Add(root["sources"]![0]!.DeepClone());
                File.WriteAllText(lockFile, root.ToJsonString());
                break;
            case "lock null sources":
                File.WriteAllText(Path.Combine(Sources, "cook.lock.json"), "{ \"version\": 1, \"sources\": null }");
                break;
            case "provenance null path":
                File.WriteAllText(Path.Combine(Sources, "provenance.json"), "{ \"files\": [ { \"path\": null } ] }");
                break;
            case "new source":
                AddSource("audio/wind.ogg", "an ogg");
                break;
            case "no provenance":
                AddSource("audio/wind.ogg", "an ogg", withProvenance: false);
                break;
            case "removed source":
                File.Delete(Path.Combine(Sources, "data", "crate.json"));
                break;
            case "pack" or "pack entry":
                using (var file = File.Create(Pack))
                {
                    var writer = new PackWriter(file);
                    writer.Add(AssetName.Parse("data/crate.json"), "a json file, compressed with zstd"u8, PackCompression.Zstandard);
                    if (change == "pack entry")
                    {
                        writer.Add(AssetName.Parse("textures/bark.png"), "another png"u8, PackCompression.Stored);
                    }

                    writer.Finish();
                }

                break;
        }

        var lockBefore = File.ReadAllBytes(Path.Combine(Sources, "cook.lock.json"));
        (code, output) = Run(importers, "--check", "--out", Pack);
        Assert.Contains(expected, output, StringComparison.Ordinal);
        Assert.Equal(expected.StartsWith("Up to date", StringComparison.Ordinal) ? 0 : 1, code);
        if (change != "removed source")
        {
            // Each problem is reported once: a present source that can't be checked is not also "gone".
            Assert.DoesNotContain("the source is gone", output, StringComparison.Ordinal);
        }

        Assert.Equal(lockBefore, File.ReadAllBytes(Path.Combine(Sources, "cook.lock.json")));
    }

    // Cooking needs the content: a Git LFS pointer is refused with what to do, and nothing is written.
    [Fact]
    public void Cook_LfsPointer_IsRefusedAndWritesNothing()
    {
        File.WriteAllText(
            Path.Combine(Sources, "textures", "bark.png"),
            "version https://git-lfs.github.com/spec/v1\noid sha256:" + new string('a', 64) + "\nsize 22\n");

        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));

        Assert.Equal(1, code);
        Assert.Contains("textures/bark.png: is a Git LFS pointer. Run 'git lfs pull' first", output, StringComparison.Ordinal);
        Assert.False(File.Exists(Pack));
        Assert.False(File.Exists(Path.Combine(Sources, "cook.lock.json")));
    }

    // Bad usage exits 2 and writes nothing: an option missing its value, or a Pack that would become a source.
    [Theory]
    [InlineData("--out", "--check")]
    [InlineData("--out", "{sources}/game.cpack")]
    [InlineData("--check", "--out", "{sources}/textures/game.cpack")]
    public void Run_BadUsage_ExitsTwoAndWritesNothing(params string[] options)
    {
        var (code, output) = Run([.. options.Select(o => o.Replace("{sources}", Sources, StringComparison.Ordinal))]);

        Assert.True(code == 2, output);
        Assert.Empty(Directory.GetFiles(_folder.Path, "*.cpack", SearchOption.AllDirectories));
        Assert.False(File.Exists(_folder.Combine("--check")));
        Assert.False(File.Exists(Path.Combine(Sources, "cook.lock.json")));
    }

    // A .gltf's .bin is a dependency: its content enters the .gltf's key, so changing only the .bin makes --check
    // report the .gltf stale, by name, and the next cook imports it again. A .bin adds nothing to the Pack itself.
    [Fact]
    public void Check_GltfWhoseBinChanged_IsStaleAndCooksAgain()
    {
        var json = GltfModels.Triangle();
        json["buffers"]![0]!["uri"] = "tri.bin";
        AddSource("props/tri.gltf", json.ToJsonString());
        AddSource("props/tri.bin", "");
        File.WriteAllBytes(Path.Combine(Sources, "props", "tri.bin"), GltfModels.TriangleBin());
        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));
        Assert.True(code == 0, output);
        using (var pack = new PackSource(Pack))
        {
            Assert.Equal(["data/crate.json", "props/tri.image0.png", "props/tri.mesh", "textures/bark.png"], pack.List().Select(n => n.Value));
        }

        var bin = GltfModels.TriangleBin();
        bin[0] ^= 0x40; // moves a vertex
        File.WriteAllBytes(Path.Combine(Sources, "props", "tri.bin"), bin);
        (code, output) = Run("--check");

        Assert.Equal(1, code);
        Assert.Contains("props/tri.gltf: stale, a source it reads changed: props/tri.bin", output, StringComparison.Ordinal);
        (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));
        Assert.True(code == 0, output);
        Assert.Contains("2 imported, 2 from the Asset Cache", output, StringComparison.Ordinal);
    }

    private void AddSource(string name, string content, bool withProvenance = true)
    {
        var path = Path.Combine(Sources, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (withProvenance)
        {
            _provenance.Add(name);
            var entries = _provenance.Select(p => $"{{ \"path\": \"{p}\", \"licence\": \"CC0-1.0\" }}");
            File.WriteAllText(Path.Combine(Sources, "provenance.json"), $"{{ \"files\": [ {string.Join(", ", entries)} ] }}");
        }
    }

    private (int Code, string Output) Run(params string[] options) => Run(ImporterSet.CreateDefault(), options);

    private (int Code, string Output) Run(ImporterSet importers, params string[] options)
    {
        using var output = new StringWriter();
        var code = CookCommand.Run([Sources, .. options], importers, output);
        return (code, output.ToString());
    }

    private sealed class ChangedCopyImporter(int versionBump, string settingsSuffix) : IImporter
    {
        private readonly CopyImporter _copy = new();

        public string Id => _copy.Id;

        public int Version => _copy.Version + versionBump;

        public IReadOnlyList<string> Extensions => _copy.Extensions;

        public string Settings(AssetName source) => _copy.Settings(source) + settingsSuffix;

        public void Import(ImportSource source, ImportOutput output) => _copy.Import(source, output);
    }

    private sealed class GlbOnlyImporter : IImporter
    {
        private readonly CopyImporter _copy = new();

        public string Id => _copy.Id;

        public int Version => _copy.Version;

        public IReadOnlyList<string> Extensions => [".glb"];

        public string Settings(AssetName source) => _copy.Settings(source);

        public void Import(ImportSource source, ImportOutput output) => _copy.Import(source, output);
    }
}
