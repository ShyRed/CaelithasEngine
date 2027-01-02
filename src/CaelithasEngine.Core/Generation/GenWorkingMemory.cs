using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CaelithasEngine.Core.Generation;

/// <summary>The blocks a <see cref="GenerationPool"/> lends its runs, for <see cref="GenContext.Rent{T}"/> and for their
/// <see cref="GenScratch"/>, kept between runs so that working memory doesn't become garbage: it is large enough that
/// collecting it stops the game.</summary>
/// <remarks>
/// Any thread. A block belongs to the run that took it until that ends, also while it sleeps, and to this pool otherwise. It keeps at most
/// <see cref="MostKept"/> bytes and lets the blocks go that lay unused longest, and every block that lay unused for 5 to 10 seconds. Let go means that
/// nothing holds it: the next full collection frees it.
/// </remarks>
internal sealed class GenBlockPool : IDisposable
{
    /// <summary>A Bake's largest stage works with about 33 MB and a person's mesh with 59 MB, so these fit side by side.</summary>
    internal const long MostKept = 128L << 20;

    private static readonly TimeSpan Period = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();

    // Longest unused first, each with the period it came back in. A chain of stages asks for few sizes, so the list stays short.
    private readonly List<(byte[] Bytes, int Since)> _free = [];
    private readonly ITimer _timer;
    private int _period;
    private bool _isTimed;
    private bool _isDisposed;
    private long _kept;

    public GenBlockPool(TimeProvider time) => _timer = time.CreateTimer(static pool => ((GenBlockPool)pool!).EndPeriod(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

    /// <summary>The bytes that lie here unused.</summary>
    internal long KeptBytes
    {
        get
        {
            lock (_gate)
            {
                return _kept;
            }
        }
    }

    /// <summary>A new block. Pinned, as a <see cref="GenScratch"/> aligns what it hands out.</summary>
    public static byte[] New(int bytes) => GC.AllocateUninitializedArray<byte>(bytes, pinned: true);

    /// <summary>A block of at least this many bytes, with whatever its last user left in it.</summary>
    public byte[] Take(int bytes)
    {
        lock (_gate)
        {
            var best = -1;
            for (var i = _free.Count - 1; i >= 0; i--)
            {
                // Not one more than twice as large: a small ask would keep a large block from who needs it.
                var length = _free[i].Bytes.Length;
                if (length >= bytes && length / 2 <= bytes && (best < 0 || length < _free[best].Bytes.Length))
                {
                    best = i;
                }
            }

            if (best >= 0)
            {
                var block = _free[best].Bytes;
                _free.RemoveAt(best);
                _kept -= block.Length;
                return block;
            }
        }

        return New(bytes);
    }

    public void Give(byte[] block)
    {
        lock (_gate)
        {
            if (_isDisposed)
            {
                return;
            }

            _free.Add((block, _period));
            _kept += block.Length;
            while (_kept > MostKept)
            {
                DropOldest();
            }

            if (!_isTimed && _free.Count > 0)
            {
                _isTimed = _timer.Change(Period, Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _isDisposed = true;
            _free.Clear();
            _kept = 0;
        }

        _timer.Dispose();
    }

    private void DropOldest()
    {
        _kept -= _free[0].Bytes.Length;
        _free.RemoveAt(0);
    }

    // What lay here for the whole of the period goes. By periods and not by the clock, which may stand still while a run steps it.
    private void EndPeriod()
    {
        lock (_gate)
        {
            while (_free.Count > 0 && _free[0].Since < _period)
            {
                DropOldest();
            }

            _period++;
            _isTimed = !_isDisposed && _free.Count > 0 && _timer.Change(Period, Timeout.InfiniteTimeSpan);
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
