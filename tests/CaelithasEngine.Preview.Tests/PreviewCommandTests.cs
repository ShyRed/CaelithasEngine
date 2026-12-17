using System.Text.Json;
using CaelithasEngine.Core.Generation;
using CsCheck;

namespace CaelithasEngine.Preview.Tests;

/// <summary>The command line's contract: exit codes, the lock file's <c>--check</c>, and reports that do not depend on scheduling.</summary>
public sealed class PreviewCommandTests
{
    private const string Rock = """{"subdivisions": 2}""";

    public static TheoryData<string, int> Scenarios() => new()
    {
        { "fresh", ExitCode.Done },
        { "recipe edited", ExitCode.Stale },
        { "file edited", ExitCode.Stale },
        { "drawn a pixel apart", ExitCode.Done },
        { "look changed", ExitCode.Stale },
        { "look revision moved", ExitCode.Stale },
        { "look changed, then updated", ExitCode.Stale },
        { "look changed, then redrawn", ExitCode.Done },
        { "look changed, file deleted, then updated", ExitCode.Stale },
        { "mesh file a byte apart", ExitCode.Stale },
        { "over budget", ExitCode.Stale },
        { "unknown flag", ExitCode.BadUsage },
        { "unknown generator", ExitCode.BadUsage },
        { "out is a folder", ExitCode.Failed },
        { "bad json", ExitCode.BadRecipe },
        { "unknown field", ExitCode.BadRecipe },
        { "lock entry edited", ExitCode.Failed },
        { "generator throws", ExitCode.Failed },
    };

    // Each scenario records a single output and a sheet in a lock file, changes one thing, then runs the command
    // whose exit code it names: --check for changes after recording, the command itself for bad commands. A sheet
    // recorded a pixel apart, as another machine's float maths might draw it, stays within the FLIP Drift Bound; one
    // with every pixel greener is a look change without a Look Revision, which --update refuses to lock unless told
    // that Preview's own drawing changed, not even once the picture is deleted. A GLB has no bound.
    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Run_ReturnsTheDocumentedExitCode(string scenario, int expected)
    {
        using var folder = new TemporaryFolder();
        var recipe = folder.Combine("rock.json");
        var lockFile = folder.Combine("preview.lock.json");
        File.WriteAllText(recipe, Rock);
        Assert.Equal(ExitCode.Done, Run("stand-in-rock", "--recipe", recipe, "--seed", "1", "--out", folder.Combine("rock.png"), "--lock", lockFile));
        Assert.Equal(ExitCode.Done, Run("stand-in-rock", "--recipe", recipe, "--seeds", "0..1", "--sheet", "2x1", "--out", folder.Combine("rocks.png"), "--lock", lockFile));

        var code = scenario switch
        {
            "fresh" => Run("--check", "--lock", lockFile),
            "recipe edited" => Edit(recipe, """{"subdivisions": 2, "roughness": 0.3}""", () => Run("--check", "--lock", lockFile)),
            "file edited" => Copy(folder.Combine("rock.png"), folder.Combine("rocks.png"), () => Run("--check", "--lock", lockFile)),
            "drawn a pixel apart" => Drift(folder.Combine("rocks.png"), lockFile, image => image.Set(300, 128, Greener(image.Get(300, 128), 2))),
            "look changed" => Drift(folder.Combine("rocks.png"), lockFile, image => Repaint(image, 12)),
            "look changed, then updated" => Drift(folder.Combine("rocks.png"), lockFile, image => Repaint(image, 12), "--update"),
            "look changed, then redrawn" => Drift(folder.Combine("rocks.png"), lockFile, image => Repaint(image, 12), "--update", "--redraw"),
            "look changed, file deleted, then updated" => Deleted(folder.Combine("rocks.png"), lockFile),
            "mesh file a byte apart" => Mesh(folder.Combine("rock.glb"), recipe, lockFile),
            "look revision moved" => Edit(lockFile, File.ReadAllText(lockFile).Replace("\"sheet\": \"2x1\"", "\"sheet\": \"2x1\", \"lookRevision\": 3", StringComparison.Ordinal), () => Run("--check", "--lock", lockFile)),
            "over budget" => Edit(recipe, """{"subdivisions": 5}""", () => Run("stand-in-rock", "--recipe", recipe, "--seed", "1", "--out", folder.Combine("big.glb"))),
            "unknown flag" => Run("stand-in-rock", "--recipe", recipe, "--seed", "1", "--out", folder.Combine("x.png"), "--colour"),
            "unknown generator" => Run("oak", "--recipe", recipe, "--seed", "1", "--out", folder.Combine("x.png")),
            "out is a folder" => Run("stand-in-rock", "--recipe", recipe, "--seed", "1", "--out", Directory.CreateDirectory(folder.Combine("taken.png")).FullName),
            "bad json" => Edit(recipe, """{"subdivisions": 2""", () => Run("--check", "--lock", lockFile)),
            "unknown field" => Edit(recipe, """{"subdivisons": 2}""", () => Run("stand-in-rock", "--recipe", recipe, "--seed", "1", "--out", folder.Combine("x.png"))),
            "lock entry edited" => Edit(lockFile, File.ReadAllText(lockFile).Replace("\"2x1\"", "\"8x8\"", StringComparison.Ordinal), () => Run("--check", "--lock", lockFile)),
            "generator throws" => Run("broken", "--recipe", recipe, "--seeds", "0..1", "--stats"),
            _ => throw new ArgumentException(scenario, nameof(scenario)),
        };

        Assert.Equal(expected, code);
    }

    // Seeds run on worker threads into one slot each, so the report (timings aside) is the same for any thread count
    // and any order the Seeds are handed out in.
    [Fact]
    public void Report_IsTheSame_WhateverSeedOrderAndThreadCount()
    {
        var generator = new Generators.StandInRockPreview();
        var recipe = generator.Parse("""{"subdivisions": 1}"""u8);
        ulong[] seeds = [.. Enumerable.Range(0, 12).Select(i => (ulong)i)];
        var expected = Json(SeedRunner.Run(recipe, seeds, 1));

        Gen.Shuffle(seeds).Select(Gen.Int[1, 4]).Sample(
            (order, threads) => Assert.Equal(expected, Json(SeedRunner.Run(recipe, order, threads))),
            iter: 20);

        string Json(SeedResult[] results) => JsonSerializer.Serialize(
            SeedRunner.Report(generator, "rock.json", recipe, new SeedRange(0, 11), results, null) with { Timings = null },
            PreviewJson.Default.PreviewReport);
    }

    // An outlier is far above what most Seeds do, beyond 5 MAD and 5% of the median: when most Seeds agree exactly, a
    // few triangles more is not one.
    [Theory]
    [InlineData(10_004, false)]
    [InlineData(10_600, true)]
    public void Report_FlagsOnlySeedsFarAboveTheMedian(double odd, bool outlier)
    {
        var generator = new Generators.StandInRockPreview();
        var recipe = generator.Parse("""{"subdivisions": 1}"""u8);
        SeedResult[] results = [.. Enumerable.Range(0, 16).Select(i => new SeedResult((ulong)i, "00", [new Metric("triangles", i < 13 ? 10_000 : odd)], 1, null))];

        var report = SeedRunner.Report(generator, "rock.json", recipe, new SeedRange(0, 15), results, null);

        Assert.Equal(outlier ? 3 : 0, report.Outliers.Count);
    }

    private static int Run(params string[] args) => PreviewCommand.Run(args, [.. PreviewCatalog.Create(), new Broken()], TextWriter.Null, TextWriter.Null);

    private static int Edit(string path, string content, Func<int> then)
    {
        File.WriteAllText(path, content);
        return then();
    }

    // Redraws a checked-in picture with a change and locks the result, as if it had been recorded so: the picture the
    // Generator draws now then differs from the lock by exactly that change.
    private static int Drift(string png, string lockFile, Action<RgbaImage> change, params string[] command)
    {
        var image = PngFiles.Decode(File.ReadAllBytes(png));
        var locked = ContentHash.Of(image);
        change(image);
        File.WriteAllBytes(png, PngFiles.Encode(image));
        File.WriteAllText(lockFile, File.ReadAllText(lockFile).Replace(locked, ContentHash.Of(image), StringComparison.Ordinal));
        string[] then = command.Length == 0 ? ["--check"] : command;
        return Run([.. then, "--lock", lockFile]);
    }

    // A look change --update refused, then the picture deleted: with nothing to measure against, --update still refuses.
    private static int Deleted(string png, string lockFile)
    {
        Drift(png, lockFile, image => Repaint(image, 12));
        File.Delete(png);
        return Run("--update", "--lock", lockFile);
    }

    // Records a GLB, then changes its last byte and locks that, as if another machine had written it.
    private static int Mesh(string glb, string recipe, string lockFile)
    {
        Run("stand-in-rock", "--recipe", recipe, "--seed", "1", "--out", glb, "--lock", lockFile);
        var bytes = File.ReadAllBytes(glb);
        var locked = ContentHash.Of(bytes);
        bytes[^1] ^= 1;
        File.WriteAllBytes(glb, bytes);
        File.WriteAllText(lockFile, File.ReadAllText(lockFile).Replace(locked, ContentHash.Of(bytes), StringComparison.Ordinal));
        return Run("--check", "--lock", lockFile);
    }

    private static void Repaint(RgbaImage image, int green)
    {
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                image.Set(x, y, Greener(image.Get(x, y), green));
            }
        }
    }

    private static Rgba Greener(Rgba colour, int by) => colour with { G = (byte)Math.Min(colour.G + by, 255) };

    private static int Copy(string from, string to, Func<int> then)
    {
        File.Copy(from, to, overwrite: true);
        return then();
    }

    // A Generator with a bug: every Seed throws an exception no Generator documents.
    private sealed class Broken : PreviewGenerator
    {
        public override string Id => "broken";

        public override int Version => 1;

        public override string Summary => "throws on every Seed";

        public override PreviewRecipe Parse(ReadOnlySpan<byte> json) => new Recipe();

        private sealed class Recipe : PreviewRecipe
        {
            public override UInt128 Key(ulong seed) => seed;

            public override PreviewOutput Generate(ulong seed, GenScratch scratch) => throw new KeyNotFoundException($"Seed {seed}");
        }
    }
}
