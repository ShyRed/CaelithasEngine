using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CaelithasEngine.Core.Generation;

/// <summary>Blocks for <see cref="GenContext.Rent{T}"/>, kept between runs so that a Bake's working arrays don't become
/// garbage: they are large enough that collecting them stops the game.</summary>
/// <remarks>Any thread. Keeps at most <paramref name="mostKept"/> bytes and lets the blocks go that lay unused longest.</remarks>
internal sealed class GenBlockPool(long mostKept)
{
    private readonly Lock _gate = new();

    // Longest unused first. A chain of stages asks for few sizes, so the list stays short.
    private readonly List<byte[]> _free = [];
    private long _kept;

    /// <summary>A block of at least this many bytes, with whatever its last user left in it.</summary>
    public byte[] Take(int bytes)
    {
        lock (_gate)
        {
            var best = -1;
            for (var i = _free.Count - 1; i >= 0; i--)
            {
                // Not one more than twice as large: a small ask would keep a large block from who needs it.
                if (_free[i].Length >= bytes && _free[i].Length / 2 <= bytes && (best < 0 || _free[i].Length < _free[best].Length))
                {
                    best = i;
                }
            }

            if (best >= 0)
            {
                var block = _free[best];
                _free.RemoveAt(best);
                _kept -= block.Length;
                return block;
            }
        }

        return GC.AllocateUninitializedArray<byte>(bytes);
    }

    public void Give(byte[] block)
    {
        lock (_gate)
        {
            _free.Add(block);
            _kept += block.Length;
            while (_kept > mostKept)
            {
                _kept -= _free[0].Length;
                _free.RemoveAt(0);
            }
        }
    }
}

/// <summary>The working memory one run at a time holds.</summary>
/// <remarks>Any thread of the run may take some: a helper inside a loop's body as well as its own.</remarks>
internal sealed class GenWorkingMemory(GenBlockPool pool)
{
    private readonly Lock _gate = new();
    private readonly List<IBlock> _held = [];

    private interface IBlock
    {
        byte[] End();
    }

    public Memory<T> Take<T>(int count)
        where T : unmanaged
    {
        var block = new Block<T>(pool.Take(checked(count * Unsafe.SizeOf<T>())), count);
        lock (_gate)
        {
            _held.Add(block);
        }

        block.GetSpan().Clear();
        return block.Memory;
    }

    /// <summary>The run ended by any path, so none of its threads is inside a loop's body: every block goes back.</summary>
    public void EndRun()
    {
        foreach (var block in _held)
        {
            pool.Give(block.End());
        }

        _held.Clear();
    }

    // Memory handed out points here and not at the array, so what outlives its run finds nothing rather than another run's
    // values.
    [SuppressMessage("Design", "CA2213:Disposable fields should be disposed", Justification = "Holds no unmanaged resource.")]
    private sealed class Block<T>(byte[] bytes, int count) : MemoryManager<T>, IBlock
        where T : unmanaged
    {
        private byte[]? _bytes = bytes;

        public byte[] End()
        {
            var block = Bytes;
            Volatile.Write(ref _bytes, null);
            return block;
        }

        public override Span<T> GetSpan() => MemoryMarshal.Cast<byte, T>(Bytes.AsSpan(0, count * Unsafe.SizeOf<T>()));

        public override MemoryHandle Pin(int elementIndex = 0) => Bytes.AsMemory(elementIndex * Unsafe.SizeOf<T>()).Pin();

        public override void Unpin()
        {
        }

        protected override void Dispose(bool disposing)
        {
        }

        private byte[] Bytes => Volatile.Read(ref _bytes)
            ?? throw new ObjectDisposedException(nameof(GenContext), "This working memory went back when its Generator's run ended: copy what must last into the output.");
    }
}
