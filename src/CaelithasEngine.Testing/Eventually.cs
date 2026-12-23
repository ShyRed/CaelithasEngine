namespace CaelithasEngine.Testing;

/// <summary>Waits for work on other threads by its condition, never by the clock.</summary>
/// <remarks>The clock only guards against a hang: a wait still going after two minutes fails. A count of spins alone cannot,
/// as one takes from about 1 to 11 ms by machine. A wait whose condition holds in time is unaffected.</remarks>
/// <example>
/// <code>
/// Eventually.Until(() => worker.IsDone, "the worker finishes");
/// </code>
/// </example>
public static class Eventually
{
    // Longer than the slowest whole test takes on a software renderer in CI, and shorter than CI's hang dump.
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    /// <summary>Spins until <paramref name="condition"/> holds, or fails naming <paramref name="what"/>.</summary>
    /// <param name="condition">Checked between spins; read shared state with <see cref="Volatile"/> or a lock.</param>
    /// <param name="what">What the test waits for, in words: it appears in the failure.</param>
    /// <param name="maxSpins">The most checks to make, for a limit below two minutes, such as a number of Frames when
    /// each check runs one.</param>
    /// <exception cref="TimeoutException">The condition never held.</exception>
    public static void Until(Func<bool> condition, string what, int maxSpins = int.MaxValue) =>
        Until(condition, what, maxSpins, TimeProvider.System);

    // The same on a given clock, so a test of the limit doesn't take two minutes.
    internal static void Until(Func<bool> condition, string what, int maxSpins, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSpins);

        var start = time.GetTimestamp();
        var spinner = default(SpinWait);
        var spins = 0;
        for (var expired = false; spins < maxSpins && !expired; spins++)
        {
            // Read before the check, so a process that was paused past the limit still checks once more.
            expired = time.GetElapsedTime(start) >= Limit;
            if (condition())
            {
                return;
            }

            spinner.SpinOnce();
        }

        throw new TimeoutException($"Gave up after {time.GetElapsedTime(start).TotalSeconds:F0} s and {spins} spins waiting for: {what}.");
    }
}
