using Brutal.Logging;
using CaelithasEngine.Core.Logging;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Tests.Logging;

// Serial: BRUTAL's LogSystem is process-wide.
[Collection(SerialTests.Name)]
public sealed class BrutalLogRoutingTests
{
    [Theory]
    [InlineData("CoreTests", "Brutal.CoreTests")]
    [InlineData("Brutal.CoreTests", "Brutal.CoreTests")]
    public void BrutalMessages_WhileRouted_ReachTheEngineLoggerUnderABrutalCategory(string brutalCategory, string engineCategory)
    {
        var recorded = new RecordingLoggerProvider();
        using var factory = LoggerFactory.Create(b => b.AddProvider(recorded).SetMinimumLevel(LogLevel.Debug));
        var category = LogCategory.Make(brutalCategory);

        using (BrutalLogRouting.RouteTo(factory))
        {
            category.Log(LogLevel.Information, $"routed {42}");
            category.Log(LogLevel.Trace, $"below the engine's minimum level {1}");
        }

        category.Log(LogLevel.Information, $"after routing ended {2}");

        Assert.Equal([(engineCategory, LogLevel.Information, "routed 42")], recorded.Entries);
    }
}
