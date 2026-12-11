namespace CaelithasEngine.Tests.Common;

/// <summary>Tests that measure allocations or touch process-wide state run here, one at a time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
#pragma warning disable xUnit1073 // Compiled into every test project; not every project has serial tests.
public sealed class SerialTests
#pragma warning restore xUnit1073
{
    /// <summary>The collection name for <c>[Collection(SerialTests.Name)]</c>.</summary>
    public const string Name = "Serial";
}
