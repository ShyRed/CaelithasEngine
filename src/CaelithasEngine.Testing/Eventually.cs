namespace CaelithasEngine.Testing;

/// <summary>Waits for work on other threads by its condition, never by the clock.</summary>
/// <example>
/// <code>
/// Eventually.Until(() => worker.IsDone, "the worker finishes");
/// </code>
/// </example>
public static class Eventually
{
    /// <summary>Spins until <paramref name="condition"/> holds, or fails naming <paramref name="what"/>.</summary>
    /// <param name="condition">Checked between spins; read shared state with <see cref="Volatile"/> or a lock.</param>
    /// <param name="what">What the test waits for, in words: it appears in the failure.</param>
    /// <param name="maxSpins">Spins before giving up. The default ends only a hung test.</param>
    /// <exception cref="TimeoutException">The condition never held.</exception>
    public static void Until(Func<bool> condition, string what, int maxSpins = 50_000_000)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSpins);

        var spinner = default(SpinWait);
        for (var i = 0; i < maxSpins; i++)
        {
            if (condition())
            {
                return;
            }

            spinner.SpinOnce();
        }

        throw new TimeoutException($"Gave up after {maxSpins} spins waiting for: {what}.");
    }
}
