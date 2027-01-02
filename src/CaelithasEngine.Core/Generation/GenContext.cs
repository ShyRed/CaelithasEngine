using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Core.Generation;

/// <summary>What one Generator call may use besides its Recipe: cancellation, scratch memory within a budget, and working
/// memory that all threads of the run share.</summary>
/// <remarks>
/// It carries no clock, no random source and no global state, so it cannot change the output (ADR 0006). A
/// cancelled call stops at its next <see cref="ThrowIfCancelled"/>, at a stage boundary, and publishes nothing.
/// </remarks>
/// <param name="scratch">Scratch memory, owned by the calling thread.</param>
/// <param name="cancellation">Cancelled when the content is no longer needed.</param>
public readonly struct GenContext(GenScratch scratch, CancellationToken cancellation = default)
{
    private readonly PoolRun? _run;
    private readonly GenWorkingMemory? _memory;

    internal GenContext(GenScratch scratch, PoolRun? run, GenWorkingMemory memory, CancellationToken cancellation)
        : this(scratch, cancellation) => (_run, _memory) = (run, memory);

    /// <summary>Scratch memory for this call; its size is the call's memory budget.</summary>
    public GenScratch Scratch { get; } = scratch ?? throw new ArgumentNullException(nameof(scratch));

    /// <summary>Cancelled when the content is no longer needed.</summary>
    public CancellationToken Cancellation { get; } = cancellation;

    /// <summary>Stops the call if it was cancelled, and is a <see cref="PausePoint"/>: where a call may end it may also wait.
    /// Call it between stages.</summary>
    /// <exception cref="OperationCanceledException">The content is no longer needed.</exception>
    public void ThrowIfCancelled() => PausePoint();

    /// <summary>The same call with other scratch memory, such as a block of its own for a part that is tried again and again and
    /// reset in between. Unlike a context made anew, it still pauses, shares its loops and lends memory (<see cref="Rent"/>).</summary>
    /// <param name="scratch">Scratch memory, owned by the calling thread.</param>
    public GenContext With(GenScratch scratch) => _memory is { } memory ? new(scratch, _run, memory, Cancellation) : new(scratch, Cancellation);

    /// <summary>Takes zeroed memory for <paramref name="count"/> values that a loop's body (<see cref="For"/>) can capture,
    /// such as a large working array that all threads of the run write.</summary>
    /// <remarks>
    /// It goes back by itself when the run ends, also when that throws or is cancelled, and a later run gets it: so it never
    /// belongs in the output, and using it afterwards throws. Read
    /// <see cref="Memory{T}.Span"/> once a chunk, not once a value. Outside a <see cref="GenerationScheduler"/>'s threads, as in
    /// a test or a tool, it is an array of its own. For small spans on the calling thread, <see cref="Scratch"/> is cheaper.
    /// </remarks>
    /// <typeparam name="T">A value without references.</typeparam>
    /// <example>
    /// <code>
    /// var distance = context.Rent&lt;float&gt;(grid.Count);
    /// context.For(grid.Count, 4096, (from, to) =>
    /// {
    ///     var values = distance.Span;
    ///     for (var cell = from; cell &lt; to; cell++) { values[cell] = Measure(cell); }
    /// });
    /// </code>
    /// </example>
    public Memory<T> Rent<T>(int count)
        where T : unmanaged
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return _memory is { } memory ? memory.Take<T>(count) : new T[count];
    }

    /// <summary>Runs <paramref name="body"/> over 0 to <paramref name="count"/> in chunks, on as many threads as the pool can
    /// spare just now, this one among them.</summary>
    /// <remarks>
    /// <para>
    /// The chunks follow from <paramref name="count"/> and <paramref name="grain"/> alone, never from the threads, so the
    /// output has the same bits on any number of them as long as each chunk writes only what is its own: its cells, or its
    /// part of a sum that is added up in order afterwards. Chunks run in any order.
    /// </para>
    /// <para>
    /// Between chunks the run gives threads to more urgent work, and stops when cancelled: make a chunk last 0.05 to 5 ms.
    /// Several threads need <see cref="GenerationOptions.Team"/>; elsewhere, as in a test or a tool, and inside another
    /// loop's body, the chunks run one after the other. No chunk runs any more once it returns or throws.
    /// </para>
    /// </remarks>
    /// <param name="count">How many, such as a grid's cells; nothing runs for 0.</param>
    /// <param name="grain">How many a chunk, above zero.</param>
    /// <param name="body">Gets the first index and the one after the last.</param>
    /// <exception cref="OperationCanceledException">The content is no longer needed.</exception>
    /// <example>
    /// <code>
    /// context.For(height.Length, 4096, (from, to) =>
    /// {
    ///     for (var cell = from; cell &lt; to; cell++)
    ///     {
    ///         height[cell] = (float)noise.Sample(grid.Direction(cell));
    ///     }
    /// });
    /// </code>
    /// </example>
    public void For(int count, int grain, Action<int, int> body)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(grain);
        ArgumentNullException.ThrowIfNull(body);
        if (_run is { } run)
        {
            run.For(count, grain, body, Cancellation);
        }
        else
        {
            TeamRun.Loop.RunSerially(count, grain, body, Cancellation);
        }
    }

    /// <summary>Lets more urgent work in and stops the call if it was cancelled. A long part outside <see cref="For"/>
    /// calls it at least twice a second.</summary>
    /// <remarks>
    /// While work of a higher <see cref="GenerationBand"/> waits for this thread, the call sleeps here with all it holds, its
    /// <see cref="Scratch"/> too, and goes on when its turn comes again. So never call it while holding a lock that other
    /// work may want. Nothing it reads can have changed, so the output keeps its bits. Where nothing waits it takes a fraction of a
    /// microsecond: once a row of a picture is fine, once a texel isn't. Inside a loop's body it only looks for a cancel.
    /// </remarks>
    /// <exception cref="OperationCanceledException">The content is no longer needed.</exception>
    public void PausePoint()
    {
        if (_run is { } run)
        {
            run.PausePoint(Cancellation);
        }
        else
        {
            Cancellation.ThrowIfCancellationRequested();
        }
    }
}

/// <summary>Scratch memory for Generator calls: a bump allocator whose budget is the most a call may take.</summary>
/// <remarks>
/// <see cref="Take{T}"/> hands out zeroed, 16-byte aligned spans, so nothing a previous call left behind can reach
/// the output. <see cref="Reset"/> reclaims everything at once; spans taken before it must not be used after it.
/// Owned by one thread, such as one Generation worker, and reused for every call it runs. The budget is a limit and costs
/// nothing by itself: memory comes in blocks, as far as calls ask, so a caller that takes the same again after a
/// <see cref="Reset"/> or two allocates nothing. Its blocks stay until it is collected; those of a
/// <see cref="GenerationScheduler"/>'s runs go back to the <see cref="GenerationPool"/> when the run ends.
/// </remarks>
public sealed class GenScratch
{
    private const int Alignment = 16;
    private const int LeastBlock = 1 << 20;

    // Blocks double up to here, so that a run that takes little more than a full one doesn't hold twice as much.
    private const int LargestDoubled = 16 << 20;

    private readonly GenBlockPool? _lender;
    private readonly List<byte[]> _blocks = [];

    // Of the last block, where spans come from: its first aligned byte, and what is taken from there on.
    private int _start;
    private int _taken;
    private int _used;

    // What the blocks had together before the last Reset merged them: the next one has room for all of it.
    private int _merged;

    /// <summary>Creates scratch memory of at most <paramref name="budgetBytes"/> bytes.</summary>
    /// <param name="budgetBytes">The most bytes the calls using it may take, such as 4 MiB.</param>
    public GenScratch(int budgetBytes)
        : this(budgetBytes, lender: null)
    {
    }

    // With blocks of lender's, which get them back at Release.
    internal GenScratch(int budgetBytes, GenBlockPool? lender)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(budgetBytes, Array.MaxLength - Alignment);
        BudgetBytes = budgetBytes;
        _lender = lender;
    }

    /// <summary>The most bytes that can be taken between resets.</summary>
    public int BudgetBytes { get; }

    /// <summary>The bytes taken since the last reset, including alignment.</summary>
    public int UsedBytes => _used;

    /// <summary>Takes zeroed space for <paramref name="count"/> values of <typeparamref name="T"/>.</summary>
    /// <exception cref="InvalidOperationException">The budget is used up.</exception>
    public Span<T> Take<T>(int count)
        where T : unmanaged
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        // Counted as if it were all one block, so whether a call fits its budget never depends on where the blocks end.
        var offset = (_used + (Alignment - 1)) & ~(Alignment - 1);
        var bytes = (long)count * Unsafe.SizeOf<T>();
        if (bytes > BudgetBytes - (long)offset)
        {
            throw new InvalidOperationException(
                $"The Generator scratch budget of {BudgetBytes} bytes is used up: {bytes} more bytes asked for, {_used} in use. Give the GenScratch a larger budget, or take less.");
        }

        var span = Room((int)bytes);
        span.Clear();
        _used = offset + (int)bytes;
        return MemoryMarshal.Cast<byte, T>(span);
    }

    /// <summary>Reclaims everything taken, for the next call. A span taken before may be another run's memory from here on.</summary>
    public void Reset()
    {
        _used = 0;
        if (_blocks.Count > 1)
        {
            // One for all of it from now on: calls that take other sizes would pass over blocks too small for them, and more would pile up.
            long whole = 0;
            foreach (var block in _blocks)
            {
                whole += block.Length;
            }

            GiveBack();
            _merged = (int)Math.Min(whole, BudgetBytes);
        }

        _taken = 0;
    }

    // The run that used it ended by any path: nothing of it is held.
    internal void Release()
    {
        GiveBack();
        (_used, _merged, _taken) = (0, 0, 0);
    }

    private void GiveBack()
    {
        foreach (var block in _blocks)
        {
            _lender?.Give(block);
        }

        _blocks.Clear();
    }

    private Span<byte> Room(int bytes)
    {
        if (bytes == 0)
        {
            return [];
        }

        var at = (_taken + (Alignment - 1)) & ~(Alignment - 1);
        if (_blocks.Count == 0 || bytes > _blocks[^1].Length - _start - at)
        {
            // As much again as there is, and never less than asked, whatever the blocks before left unused.
            long held = 0;
            foreach (var block in _blocks)
            {
                held += block.Length;
            }

            var size = Math.Max(bytes, Math.Min(Math.Max(_merged, Math.Clamp(held, LeastBlock, LargestDoubled)), BudgetBytes)) + Alignment;
            var made = _lender?.Take((int)size) ?? GenBlockPool.New((int)size);
            _blocks.Add(made);
            (_start, _merged, at) = (Start(made), 0, 0);
        }

        _taken = at + bytes;
        return _blocks[^1].AsSpan(_start + at, bytes);
    }

    private static unsafe int Start(byte[] block) =>
        (int)((Alignment - ((nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(block)) % Alignment)) % Alignment);
}
