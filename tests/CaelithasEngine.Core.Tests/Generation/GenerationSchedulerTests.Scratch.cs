using CaelithasEngine.Core.Generation;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Core.Tests.Generation;

public sealed partial class GenerationSchedulerTests
{
    // A scheduler's ScratchBytes is a limit: a run is lent what its Generator takes. However it ends, the next run on the pool gets the same memory, clean, also
    // another scheduler's, and what nobody took for a while is let go: each of a game's fifteen schedulers once kept 64 MiB and more for every thread.
    [Theory]
    [InlineData("ends")]
    [InlineData("throws")]
    [InlineData("is cancelled")]
    public void Scratch_IsLentAsFarAsAsked_GoesToTheNextRunOfAnyScheduler_AndIsLetGoUnused(string how)
    {
        const int Large = 6 << 20;

        // No block was made. Not 0: a collection meanwhile counts the rest of the thread's allocation buffer, up to 8 KB, as allocated.
        const int NoBlock = Large / 96;
        var time = new FakeTimeProvider();
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 1, Priority = ThreadPriority.Normal, Time = time });
        using var one = new GenerationScheduler(OneThread with { ScratchBytes = 64 << 20 }, pool: pool);
        using var other = new GenerationScheduler(OneThread with { ScratchBytes = 128 << 20 }, pool: pool);
        var generator = new ScratchGenerator();
        var (queue, otherQueue) = (one.Add(generator, new RecordingSink()), other.Add(generator, new RecordingSink()));

        Run(queue, 1, 10_000);
        Assert.InRange(generator.Allocated[0], 0, 2 << 20);

        generator.Ends = how;
        Run(queue, 2, Large);
        Assert.InRange(generator.Allocated[1], Large, 2 * Large);

        generator.Ends = "ends";
        Run(otherQueue, 3, Large);
        Assert.InRange(generator.Allocated[2], 0, NoBlock);

        time.Advance(TimeSpan.FromSeconds(4));
        Run(queue, 4, Large);
        Assert.InRange(generator.Allocated[3], 0, NoBlock);

        for (var second = 0; second < 10; second++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
        }

        Run(queue, 5, Large);
        Assert.InRange(generator.Allocated[4], Large, 2 * Large);
        Assert.True(generator.WasClean, "A run got memory that another one had left full.");

        void Run(GeneratorRequests<BytesRecipe, byte[]> queue, int seed, int bytes)
        {
            queue.Request(new BytesRecipe(Seed.From((ulong)seed), bytes), 1f, out var request);
            if (generator.Ends == "is cancelled")
            {
                Eventually.Until(() => generator.Allocated.Count == seed, "it took its memory");
                queue.Withdraw(request);
            }

            Eventually.Until(() => generator.Left == seed && pool.Stats.Running == 0, "the run ends");
        }
    }

    /// <summary>Takes as many bytes as the Recipe's length in four parts, notes what that allocated, and leaves them full.</summary>
    private sealed class ScratchGenerator : Generator<BytesRecipe, byte[]>
    {
        private int _left;

        public override string Id => "scratch";

        public override int Version => 1;

        public string Ends { get; set; } = "ends";

        public List<long> Allocated { get; } = [];

        public bool WasClean { get; private set; } = true;

        public int Left => Volatile.Read(ref _left);

        public override byte[] Generate(in BytesRecipe recipe, in GenContext context)
        {
            try
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var part = 0; part < 4; part++)
                {
                    var bytes = context.Scratch.Take<byte>(recipe.Length / 4);
                    WasClean &= !bytes.ContainsAnyExcept((byte)0);
                    bytes.Fill(0xCD);
                }

                Allocated.Add(GC.GetAllocatedBytesForCurrentThread() - before);
                if (Ends == "throws")
                {
                    throw new InvalidOperationException("A broken Recipe.");
                }

                while (Ends == "is cancelled")
                {
                    context.ThrowIfCancelled();
                    Thread.Yield();
                }

                return [1];
            }
            finally
            {
                Interlocked.Increment(ref _left);
            }
        }
    }
}
