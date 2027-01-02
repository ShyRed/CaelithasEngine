using System.Globalization;

namespace CaelithasEngine.Generators.Tests;

public sealed class PausePointInLockAnalyzerTests
{
    // Every row is a method's body and how many CE0009 reports it gets.
    [Theory]
    [InlineData("lock (_gate) { context.PausePoint(); }", 1)]
    [InlineData("lock (_gate) { if (_gate != null) { context.ThrowIfCancelled(); context.For(4, 1, (from, to) => { }); } }", 2)]
    [InlineData("using (_gate.EnterScope()) { context.PausePoint(); }", 1)]
    [InlineData("lock (_gate) { } context.PausePoint();", 0)]
    [InlineData("lock (_gate) { new Other().PausePoint(); }", 0)]
    [InlineData("lock (_gate) { _later = c => c.PausePoint(); }", 0)]
    public async Task Lock_Reports_EveryPausePointInsideAndOnlyThose(string body, int expected)
    {
        var source = $$"""
            using System;
            using System.Threading;
            using CaelithasEngine.Core.Generation;

            sealed class Other { public void PausePoint() { } }

            sealed class Maker
            {
                private readonly Lock _gate = new();
                private Action<GenContext>? _later;

                public void Make(GenContext context) { {{body}} }
            }
            """;

        var diagnostics = await AnalyzerHarness.RunAsync(new PausePointInLockAnalyzer(), source);

        Assert.True(diagnostics.Length == expected, string.Join(Environment.NewLine, diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture))));
    }
}
