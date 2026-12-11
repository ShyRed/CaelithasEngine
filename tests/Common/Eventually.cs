using System.Diagnostics.CodeAnalysis;

namespace CaelithasEngine.Tests.Common;

/// <summary>Waits for work on other threads by its condition, never by the clock.</summary>
public static class Eventually
{
    /// <summary>Spins until <paramref name="condition"/> holds; fails the test after <paramref name="maxSpins"/> spins.</summary>
    [SuppressMessage("Design", "CA1031", Justification = "Test helper.")]
    public static void Until(Func<bool> condition, string what, int maxSpins = 50_000_000)
    {
        ArgumentNullException.ThrowIfNull(condition);
        var spinner = new SpinWait();
        for (var i = 0; i < maxSpins; i++)
        {
            if (condition())
            {
                return;
            }

            spinner.SpinOnce();
        }

        Assert.Fail($"Timed out waiting for: {what}");
    }
}
