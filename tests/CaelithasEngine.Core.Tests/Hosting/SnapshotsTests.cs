using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Hosting;

namespace CaelithasEngine.Core.Tests.Hosting;

public sealed class SnapshotsTests
{
    private readonly record struct Row(long Id, double Place);

    // As long as a row may be, so that a copy takes long enough to be lapped.
    [InlineArray(Snapshots<long>.MaxRowBytes / sizeof(long))]
    private struct LongRow
    {
        public long First;
    }

    // Snapshots at 100 (place 1), 200 (place 3) and 300 (place 4): the state between two is blended by how far the time is
    // between them, and before the first and after the last one there is nothing to blend.
    [Theory]
    [InlineData(150, 2.0)]
    [InlineData(200, 3.0)]
    [InlineData(275, 3.75)]
    [InlineData(20, 1.0)]
    [InlineData(1_000, 4.0)]
    public void A_time_between_two_snapshots_is_blended_and_a_dry_exchange_holds(long time, double place)
    {
        var snapshots = new Snapshots<Row>(2);
        Assert.True(snapshots.Read(150).To.IsEmpty);
        snapshots.Write(100, [new Row(7, 1)]);
        snapshots.Write(200, [new Row(7, 3)]);
        snapshots.Write(300, [new Row(7, 4)]);

        var seen = snapshots.Read(time);

        Assert.Equal(place, double.Lerp(seen.From[0].Place, seen.To[0].Place, seen.Part), 1e-12);
    }

    // A writer as fast as it can go, which laps the reader again and again: every set the reader gets is one that was written,
    // whole, and none is older than it may be.
    [Fact]
    public async Task A_reader_that_is_lapped_never_sees_half_a_snapshot()
    {
        const int Writes = 40_000;
        const int Rows = 64;
        var snapshots = new Snapshots<LongRow>(Rows);
        var writer = Task.Run(
            () =>
            {
                var rows = new LongRow[Rows];
                for (var n = 1L; n <= Writes; n++)
                {
                    MemoryMarshal.Cast<LongRow, long>(rows).Fill(n);
                    snapshots.Write(n, rows.AsSpan(0, 1 + (int)(n % Rows)));
                }
            },
            TestContext.Current.CancellationToken);

        var last = 0L;
        while (last < Writes)
        {
            // A little in the past, where the sets are that the writer comes to next.
            var seen = snapshots.Read(writer.IsCompleted ? long.MaxValue : last);
            if (seen.To.IsEmpty)
            {
                continue;
            }

            Whole(seen.From);
            var id = Whole(seen.To);
            Assert.True(id >= last, $"{id} after {last}");
            last = id;
        }

        await writer;

        static long Whole(ReadOnlySpan<LongRow> rows)
        {
            var id = rows[0].First;
            Assert.Equal(1 + (int)(id % Rows), rows.Length);
            Assert.Equal(-1, MemoryMarshal.Cast<LongRow, long>(rows).IndexOfAnyExcept(id));
            return id;
        }
    }
}
