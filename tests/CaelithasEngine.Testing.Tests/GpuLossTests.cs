namespace CaelithasEngine.Testing.Tests;

// What the GPU tests do at a lost GPU (tests/Common/GpuLoss.cs), without a GPU.
public sealed class GpuLossTests
{
    [Theory]
    [InlineData("a checkout")]
    [InlineData("a worktree")]
    [InlineData("a worktree with relative paths")]
    public void Report_FromAnyWorktree_EndsTheProcessAndLeavesTheMarkThatRefusesTheTestsOfAll(string from)
    {
        using var folder = new TemporaryFolder();
        var checkout = folder.Combine("engine");
        var git = Path.Combine(checkout, ".git", "worktrees", "hills");
        var worktree = folder.Combine("engine", "trees", "hills");
        Directory.CreateDirectory(git);
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(git, "commondir"), "../..\n");
        File.WriteAllText(
            Path.Combine(worktree, ".git"),
            $"gitdir: {(from == "a worktree with relative paths" ? "../../.git/worktrees/hills" : git.Replace('\\', '/'))}\n");
        var codes = new List<int>();
        var lost = Process(from == "a checkout" ? checkout : worktree);
        var other = Process(checkout);
        Assert.Null(lost.Refusal);

        lost.Report("The GPU device Test GPU was lost, seen by vkQueueSubmit2.");

        var mark = Path.Combine(checkout, "artifacts", "gpu-lost.txt");
        Assert.Equal([GpuLoss.ExitCode], codes);
        Assert.Contains("seen by vkQueueSubmit2", File.ReadAllText(mark), StringComparison.Ordinal);
        Assert.Contains(nameof(Report_FromAnyWorktree_EndsTheProcessAndLeavesTheMarkThatRefusesTheTestsOfAll), File.ReadAllText(mark), StringComparison.Ordinal);
        Assert.Contains(mark, other.Refusal, StringComparison.Ordinal);

        // Only a person takes it away, and then the tests start again.
        File.Delete(mark);
        Assert.Null(other.Refusal);

        GpuLoss Process(string tree)
        {
            var output = Path.Combine(tree, "artifacts", "bin", "Some.Tests", "release");
            Directory.CreateDirectory(output);
            return new GpuLoss(GpuLoss.MarkFile(output), codes.Add);
        }
    }
}
