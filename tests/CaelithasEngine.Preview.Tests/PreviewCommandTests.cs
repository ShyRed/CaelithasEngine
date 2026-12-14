using System.Text.Json;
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
        { "over budget", ExitCode.Stale },
        { "unknown flag", ExitCode.BadUsage },
        { "unknown generator", ExitCode.BadUsage },
        { "out is a folder", ExitCode.Failed },
        { "bad json", ExitCode.BadRecipe },
        { "unknown field", ExitCode.BadRecipe },
    };

    // Each scenario records a single output and a sheet in a lock file, changes one thing, then runs the command
    // whose exit code it names: --check for changes after recording, the command itself for bad commands.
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
            "over budget" => Edit(recipe, """{"subdivisions": 5}""", () => Run("stand-in-rock", "--recipe", recipe, "--seed", "1", "--out", folder.Combine("big.glb"))),
            "unknown flag" => Run("stand-in-rock", "--recipe", recipe, "--seed", "1", "--out", folder.Combine("x.png"), "--colour"),
            "unknown generator" => Run("oak", "--recipe", recipe, "--seed", "1", "--out", folder.Combine("x.png")),
            "out is a folder" => Run("stand-in-rock", "--recipe", recipe, "--seed", "1", "--out", Directory.CreateDirectory(folder.Combine("taken.png")).FullName),
            "bad json" => Edit(recipe, """{"subdivisions": 2""", () => Run("--check", "--lock", lockFile)),
            "unknown field" => Edit(recipe, """{"subdivisons": 2}""", () => Run("stand-in-rock", "--recipe", recipe, "--seed", "1", "--out", folder.Combine("x.png"))),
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

    private static int Run(params string[] args) => PreviewCommand.Run(args, PreviewCatalog.Create(), TextWriter.Null, TextWriter.Null);

    private static int Edit(string path, string content, Func<int> then)
    {
        File.WriteAllText(path, content);
        return then();
    }

    private static int Copy(string from, string to, Func<int> then)
    {
        File.Copy(from, to, overwrite: true);
        return then();
    }
}
