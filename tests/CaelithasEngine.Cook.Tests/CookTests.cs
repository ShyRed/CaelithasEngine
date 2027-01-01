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
        AddSource("fonts/bark.ttf", "a font, compressed with zstd");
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
            Assert.True(pack.TryRead(AssetName.Parse("fonts/bark.ttf"), out var bark));
            Assert.Equal("a font, compressed with zstd", Encoding.UTF8.GetString(bark));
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
    [InlineData("content", "fonts/bark.ttf: stale, its content changed")]
    [InlineData("importer version", "fonts/bark.ttf: stale, its importer changed from copy 1 to copy 2")]
    [InlineData("new source", "audio/wind.ogg: not cooked yet")]
    [InlineData("no provenance", "audio/wind.ogg: has no Provenance entry in provenance.json")]
    [InlineData("no licence", "fonts/bark.ttf: its Provenance entry in provenance.json names no licence")]
    [InlineData("removed source", "data/crate.json: cooked, but the source is gone")]
    [InlineData("pack", "game.cpack: stale, holds 1 Assets where cook.lock.json lists 2")]
    [InlineData("pack entry", "game.cpack: stale, fonts/bark.ttf differs from cook.lock.json in its content, length or compression")]
    [InlineData("settings", "fonts/bark.ttf: stale, its settings changed from 'zstandard' to 'zstandard fast'")]
    [InlineData("damaged lfs pointer", "fonts/bark.ttf: a damaged Git LFS pointer")]
    [InlineData("no importer", "fonts/bark.ttf: no importer takes this extension")]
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
                var bark = Path.Combine(Sources, "fonts", "bark.ttf");
                var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(bark)));
                File.WriteAllText(bark, $"version https://git-lfs.github.com/spec/v1\noid sha256:{sha}\nsize {new FileInfo(bark).Length}\n");
                break;
            case "content":
                File.AppendAllText(Path.Combine(Sources, "fonts", "bark.ttf"), "!");
                break;
            case "damaged lfs pointer":
                File.WriteAllText(
                    Path.Combine(Sources, "fonts", "bark.ttf"),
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
            case "no licence":
                var entries = Path.Combine(Sources, "provenance.json");
                File.WriteAllText(entries, File.ReadAllText(entries).Replace("\"path\": \"fonts/bark.ttf\", \"licence\": \"CC0-1.0\"", "\"path\": \"fonts/bark.ttf\"", StringComparison.Ordinal));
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
                        writer.Add(AssetName.Parse("fonts/bark.ttf"), "another font"u8, PackCompression.Zstandard);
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

    // Images cook to KTX2 and Ogg Vorbis sounds go in unchanged; the Cook Lock records what each became, also when
    // the second run takes them from the Asset Cache. cook.settings.json overrides what a texture's name says.
    [Fact]
    public void Cook_ImagesAndSound_RecordWhatEachBecameInTheLockAlsoFromTheCache()
    {
        AddSource("textures/colour_64.png", TextureImporterTests.Fixture("colour_64.png"));
        AddSource("textures/cliff.png", TextureImporterTests.Fixture("rock_nor_gl_64.png"));
        AddSource("audio/tone.ogg", OggFixture("stereo-44100.ogg"));
        File.WriteAllText(Path.Combine(Sources, "cook.settings.json"), """{ "options": { "textures/cliff.png": "normal" } }""");

        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));

        Assert.True(code == 0, output);
        using (var pack = new PackSource(Pack))
        {
            Assert.True(pack.TryFind(AssetName.Parse("textures/colour_64.png.ktx2"), out var texture));
            Assert.Equal(PackCompression.Stored, texture.Compression);
            Assert.True(pack.TryFind(AssetName.Parse("audio/tone.ogg"), out var sound));
            Assert.Equal(PackCompression.Stored, sound.Compression);
        }

        var lockText = File.ReadAllText(Path.Combine(Sources, "cook.lock.json"));
        Assert.Contains("\"info\": \"Bc7Srgb, 64 x 64, 7 levels\"", lockText, StringComparison.Ordinal);
        Assert.Contains("\"settings\": \"normal bc5 renormalised-box-mips\"", lockText, StringComparison.Ordinal);
        Assert.Contains("\"info\": \"Bc5Unorm, 64 x 64, 7 levels\"", lockText, StringComparison.Ordinal);
        Assert.Contains("\"info\": \"Vorbis, stereo, 44100 Hz, 22050 frames\"", lockText, StringComparison.Ordinal);

        (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));

        Assert.True(code == 0, output);
        Assert.Contains("0 imported, 5 from the Asset Cache", output, StringComparison.Ordinal);
        Assert.Equal(lockText, File.ReadAllText(Path.Combine(Sources, "cook.lock.json")));
    }

    // A source its importer can't read, or an option it doesn't take, fails the cook naming it and why, and nothing is
    // written.
    [Theory]
    [InlineData("textures/bark.png", "not an image", "textures/bark.png: the texture importer refused it: stb_image can't read it")]
    [InlineData("textures/wide.png", "too wide", "textures/wide.png: the texture importer refused it: it is 65536 x 1; a texture side is at most 32768")]
    [InlineData("audio/wind.ogg", "not a sound", "audio/wind.ogg: the ogg importer refused it: No Ogg capture pattern")]
    [InlineData("audio/cut.ogg", "cut", "audio/cut.ogg: the ogg importer refused it: The page at byte")]
    [InlineData("audio/bad.ogg", "bad setup", "audio/bad.ogg: the ogg importer refused it: It does not decode")]
    [InlineData("textures/bark.png", "option sideways", "textures/bark.png: its option in cook.settings.json is refused: 'sideways' is not a texture kind")]
    [InlineData("textures/bark.png", "option colour+even:2", "textures/bark.png: its option in cook.settings.json is refused: 'colour+even:2' is not a texture kind")]
    [InlineData("audio/wind.ogg", "option normal", "audio/wind.ogg: its option in cook.settings.json is refused: the ogg importer takes no options")]
    [InlineData("textures/bark.png", "option elsewhere", "textures/gone.png: cook.settings.json gives it an option, but it is not a source")]
    public void Cook_DamagedSourceOrOption_IsRefusedNamingWhy(string name, string content, string expected)
    {
        var bytes = content switch
        {
            "cut" => OggFixture("mono-22050.ogg")[..3000],
            "bad setup" => OggFixture("mono-22050-bad-setup.ogg"),
            "too wide" => TextureImporterTests.Fixture("wide_65536x1.png"),
            _ when content.StartsWith("option", StringComparison.Ordinal) && name.EndsWith(".png", StringComparison.Ordinal) => TextureImporterTests.Fixture("colour_64.png"),
            _ when content.StartsWith("option", StringComparison.Ordinal) => OggFixture("mono-22050.ogg"),
            _ => Encoding.UTF8.GetBytes(content),
        };
        AddSource(name, bytes);
        if (content.StartsWith("option", StringComparison.Ordinal))
        {
            var (path, option) = content == "option elsewhere" ? ("textures/gone.png", "normal") : (name, content["option ".Length..]);
            File.WriteAllText(Path.Combine(Sources, "cook.settings.json"), $$"""{ "options": { "{{path}}": "{{option}}" } }""");
        }

        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));

        Assert.Equal(1, code);
        Assert.Contains(expected, output, StringComparison.Ordinal);
        Assert.False(File.Exists(Pack));
    }

    // Cooking needs the content: a Git LFS pointer is refused with what to do, and nothing is written.
    [Fact]
    public void Cook_LfsPointer_IsRefusedAndWritesNothing()
    {
        File.WriteAllText(
            Path.Combine(Sources, "fonts", "bark.ttf"),
            "version https://git-lfs.github.com/spec/v1\noid sha256:" + new string('a', 64) + "\nsize 22\n");

        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));

        Assert.Equal(1, code);
        Assert.Contains("fonts/bark.ttf: is a Git LFS pointer. Run 'git lfs pull' first", output, StringComparison.Ordinal);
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
        AddSource("props/tri.bin", GltfModels.TriangleBin());
        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));
        Assert.True(code == 0, output);
        using (var pack = new PackSource(Pack))
        {
            Assert.Equal(["data/crate.json", "fonts/bark.ttf", "props/tri.image0.ktx2", "props/tri.mesh"], pack.List().Select(n => n.Value));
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

    // Every texture a cooked mesh names is in the Pack: an embedded image cooks under the model's name, an external
    // one under its own. The material slot decides how an image cooks, not its name: bark_rough.png says linear data,
    // but as base colour it is sRGB colour. The lock records the option the model gave, so --check stays up to date.
    [Fact]
    public void Cook_GltfWithEmbeddedAndExternalImages_PackHoldsEveryTextureItsMeshNames()
    {
        AddTexturedModel("props/tri.gltf", "bark_rough.png");
        AddSource("props/bark_rough.png", TextureImporterTests.Fixture("colour_64.png"));

        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));

        Assert.True(code == 0, output);
        using (var pack = new PackSource(Pack))
        {
            Assert.True(pack.TryRead(AssetName.Parse("props/tri.mesh"), out var mesh));
            Assert.True(MeshFile.TryRead(mesh, out var header, out var problem), problem);
            var named = new List<string>();
            foreach (var texture in MeshFile.Textures(mesh, header))
            {
                named.Add(Encoding.ASCII.GetString(MeshFile.TextureName(mesh, header, texture)));
            }

            Assert.Equal(["props/tri.image0.ktx2", "props/bark_rough.png.ktx2"], named);
            Assert.All(named, name => Assert.True(pack.TryFind(AssetName.Parse(name), out _), $"{name} is not in the Pack"));
        }

        var lockText = File.ReadAllText(Path.Combine(Sources, "cook.lock.json"));
        Assert.Contains("\"settings\": \"colour bc7-srgb box-mips\"", lockText, StringComparison.Ordinal);
        Assert.Contains("\"options\": {\n        \"props/bark_rough.png\": \"colour\"\n      }", lockText, StringComparison.Ordinal);
        Assert.Contains("\"info\": \"Bc5Unorm, 1 x 1, 1 levels\"", lockText, StringComparison.Ordinal); // the embedded normal map
        var model = Path.Combine(Sources, "props", "tri.gltf");
        var pointer = $"version https://git-lfs.github.com/spec/v1\noid sha256:{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(model)))}\nsize {new FileInfo(model).Length}\n";
        File.WriteAllText(model, pointer); // --check takes the model's option from the lock
        (code, output) = Run("--check", "--out", Pack);
        Assert.True(code == 0, output);
    }

    // An image's kind comes from the model, so --check reports the image stale when the model's slot for it changes,
    // when the model is gone (its name decides again: "rough" is data), or when the lock's option for it is damaged.
    [Theory]
    [InlineData("slot", "props/bark_rough.png: stale, its settings changed from 'colour bc7-srgb box-mips' to 'normal bc5 renormalised-box-mips'")]
    [InlineData("model gone", "props/bark_rough.png: stale, its settings changed from 'colour bc7-srgb box-mips' to 'data bc7-linear box-mips'")]
    [InlineData("lock null option", "props/bark_rough.png: stale, its settings changed from 'colour bc7-srgb box-mips' to 'data bc7-linear box-mips'")]
    public void Check_GltfWhoseSlotChangedOrIsGone_ReportsItsImageStale(string change, string expected)
    {
        AddTexturedModel("props/tri.gltf", "bark_rough.png");
        AddSource("props/bark_rough.png", TextureImporterTests.Fixture("colour_64.png"));
        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));
        Assert.True(code == 0, output);
        var model = Path.Combine(Sources, "props", "tri.gltf");
        switch (change)
        {
            case "slot": // the image becomes the normal map, the embedded one the base colour
                AddTexturedModel("props/tri.gltf", "bark_rough.png", change: json =>
                {
                    GltfModels.Set(json, "materials[0].pbrMetallicRoughness.baseColorTexture", "{\"index\":0}");
                    GltfModels.Set(json, "materials[0].normalTexture", "{\"index\":1}");
                });
                break;
            case "model gone":
                File.Delete(model);
                break;
            case "lock null option": // with the model only an LFS pointer, its options come from the lock
                var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(model)));
                File.WriteAllText(model, $"version https://git-lfs.github.com/spec/v1\noid sha256:{sha}\nsize {new FileInfo(model).Length}\n");
                var lockFile = Path.Combine(Sources, "cook.lock.json");
                File.WriteAllText(lockFile, File.ReadAllText(lockFile).Replace("\"props/bark_rough.png\": \"colour\"", "\"props/bark_rough.png\": null", StringComparison.Ordinal));
                break;
        }

        (code, output) = Run("--check");

        Assert.Equal(1, code);
        Assert.Contains(expected, output, StringComparison.Ordinal);
    }

    // An image used as two kinds can't cook both ways, so the cook fails naming both uses, also when two URIs name
    // one file. So does a missing image that a texture shows, KTX2 or kindless ones too, or the Pack would lack a
    // texture the mesh names.
    [Theory]
    [InlineData("missing", "props/tri.gltf: uses props/bark.png, which is not a source in the folder")]
    [InlineData("settings", "props/bark.png: props/tri.gltf cooks it as 'colour', but cook.settings.json gives it 'normal'")]
    [InlineData("two models", "props/bark.png: props/a.gltf cooks it as 'normal' and props/tri.gltf as 'colour'")]
    [InlineData("one model", "props/tri.gltf: the gltf importer refused it: images[1] is colour for materials[0].pbrMetallicRoughness.baseColorTexture and a normal map for materials[0].normalTexture")]
    [InlineData("one file", "props/tri.gltf: the gltf importer refused it: images[1] and images[2] both name props/bark.png, one as 'colour' and one as 'normal'")]
    [InlineData("missing ktx2", "props/tri.gltf: uses props/bark.ktx2, which is not a source in the folder")]
    [InlineData("missing unused", "props/tri.gltf: uses props/other.png, which is not a source in the folder")]
    public void Cook_GltfImageUsedAsTwoKindsOrMissing_IsRefusedNamingWhy(string change, string expected)
    {
        AddTexturedModel("props/tri.gltf", "bark.png", change == "one model" ? 1 : 0, json =>
        {
            const string Images = "{\"bufferView\":4,\"mimeType\":\"image/png\"},{\"uri\":\"bark.png\"}";
            switch (change)
            {
                case "one file": // "./bark.png" as the normal map
                    GltfModels.Set(json, "images", $"[{Images},{{\"uri\":\"./bark.png\"}}]");
                    GltfModels.Set(json, "textures", "[{\"source\":0},{\"source\":1},{\"source\":2}]");
                    GltfModels.Set(json, "materials[0].normalTexture", "{\"index\":2}");
                    break;
                case "missing ktx2": // the base colour's KHR_texture_basisu image
                    GltfModels.Set(json, "images", $"[{Images},{{\"uri\":\"bark.ktx2\"}}]");
                    GltfModels.Set(json, "textures[1].extensions", "{\"KHR_texture_basisu\":{\"source\":2}}");
                    GltfModels.Set(json, "extensionsUsed", "[\"KHR_texture_basisu\"]");
                    break;
                case "missing unused": // a texture no material uses
                    GltfModels.Set(json, "images", $"[{Images},{{\"uri\":\"other.png\"}}]");
                    GltfModels.Set(json, "textures", "[{\"source\":0},{\"source\":1},{\"source\":2}]");
                    break;
            }
        });
        if (change != "missing")
        {
            AddSource("props/bark.png", TextureImporterTests.Fixture("colour_64.png"));
        }

        if (change == "settings")
        {
            File.WriteAllText(Path.Combine(Sources, "cook.settings.json"), """{ "options": { "props/bark.png": "normal" } }""");
        }

        if (change == "two models")
        {
            var json = GltfModels.Triangle();
            GltfModels.Set(json, "images", "[{\"uri\":\"bark.png\"}]");
            GltfModels.Set(json, "materials[0].pbrMetallicRoughness.baseColorTexture", "null");
            GltfModels.Set(json, "materials[0].normalTexture", "{\"index\":0}");
            json["buffers"]![0]!["uri"] = "tri.bin";
            AddSource("props/a.gltf", json.ToJsonString());
        }

        var (code, output) = Run("--out", Pack, "--cache", _folder.Combine("cache"));

        Assert.Equal(1, code);
        Assert.Contains(expected, output, StringComparison.Ordinal);
        Assert.False(File.Exists(Pack));
    }

    // props/<model> and props/tri.bin: the triangle with its embedded PNG as the normal map, and the external image as
    // base colour (and also as the normal map when normalImage is 1).
    private void AddTexturedModel(string name, string image, int normalImage = 0, Action<System.Text.Json.Nodes.JsonObject>? change = null)
    {
        var json = GltfModels.Triangle();
        json["buffers"]![0]!["uri"] = "tri.bin";
        GltfModels.Set(json, "images", $"[{{\"bufferView\":4,\"mimeType\":\"image/png\"}},{{\"uri\":\"{image}\"}}]");
        GltfModels.Set(json, "textures", "[{\"source\":0},{\"source\":1}]");
        GltfModels.Set(json, "materials[0].pbrMetallicRoughness.baseColorTexture", "{\"index\":1}");
        GltfModels.Set(json, "materials[0].normalTexture", $"{{\"index\":{normalImage}}}");
        change?.Invoke(json);
        AddSource(name, json.ToJsonString());
        AddSource("props/tri.bin", GltfModels.TriangleBin());
    }

    private static byte[] OggFixture(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "ogg", file));

    private void AddSource(string name, string content, bool withProvenance = true) => AddSource(name, Encoding.UTF8.GetBytes(content), withProvenance);

    private void AddSource(string name, byte[] content, bool withProvenance = true)
    {
        var path = Path.Combine(Sources, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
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
