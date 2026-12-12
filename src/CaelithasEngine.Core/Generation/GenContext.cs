using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CaelithasEngine.Core.Generation;

/// <summary>What one Generator call may use besides its Recipe: cancellation and scratch memory within a budget.</summary>
/// <remarks>
/// It carries no clock, no random source and no global state, so it cannot change the output (ADR 0006). A
/// cancelled call stops at its next <see cref="ThrowIfCancelled"/>, at a stage boundary, and publishes nothing.
/// </remarks>
/// <param name="scratch">Scratch memory, owned by the calling thread.</param>
/// <param name="cancellation">Cancelled when the content is no longer needed.</param>
public readonly struct GenContext(GenScratch scratch, CancellationToken cancellation = default)
{
    /// <summary>Scratch memory for this call; its size is the call's memory budget.</summary>
    public GenScratch Scratch { get; } = scratch ?? throw new ArgumentNullException(nameof(scratch));

    /// <summary>Cancelled when the content is no longer needed.</summary>
    public CancellationToken Cancellation { get; } = cancellation;

    /// <summary>Stops the call if it was cancelled. Call it between stages.</summary>
    /// <exception cref="OperationCanceledException">The content is no longer needed.</exception>
    public void ThrowIfCancelled() => Cancellation.ThrowIfCancellationRequested();
}

/// <summary>Scratch memory for Generator calls: a bump allocator over one block, whose size is the memory budget.</summary>
/// <remarks>
/// <see cref="Take{T}"/> hands out zeroed, 16-byte aligned spans, so nothing a previous call left behind can reach
/// the output. <see cref="Reset"/> reclaims everything at once; spans taken before it must not be used after it.
/// Owned by one thread, such as one Generation worker, and reused for every call it runs. Allocates only in its
/// constructor.
/// </remarks>
public sealed class GenScratch
{
    private const int Alignment = 16;

    private readonly byte[] _block;
    private readonly int _start;
    private int _used;

    /// <summary>Creates scratch memory of <paramref name="budgetBytes"/> bytes.</summary>
    /// <param name="budgetBytes">The most bytes the calls using it may take, such as 4 MiB.</param>
    public unsafe GenScratch(int budgetBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(budgetBytes, Array.MaxLength - Alignment);
        _block = GC.AllocateUninitializedArray<byte>(budgetBytes + Alignment, pinned: true);
        var address = (nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(_block));
        _start = (int)((Alignment - (address % Alignment)) % Alignment);
        BudgetBytes = budgetBytes;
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
        var offset = (_used + (Alignment - 1)) & ~(Alignment - 1);
        var bytes = (long)count * Unsafe.SizeOf<T>();
        if (bytes > BudgetBytes - (long)offset)
        {
            throw new InvalidOperationException(
                $"The Generator scratch budget of {BudgetBytes} bytes is used up: {bytes} more bytes asked for, {_used} in use. Give the GenScratch a larger budget, or take less.");
        }

        var span = _block.AsSpan(_start + offset, (int)bytes);
        span.Clear();
        _used = offset + (int)bytes;
        return MemoryMarshal.Cast<byte, T>(span);
    }

    /// <summary>Reclaims everything taken, for the next call.</summary>
    public void Reset() => _used = 0;
}
