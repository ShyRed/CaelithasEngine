using System.Buffers;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;
using static CaelithasEngine.Procedural.Tests.Bodies.BodyMapTests;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// The Body Map: its cells join up across faces, a read is smooth in value and slope everywhere and lands where it was
/// asked, a Node's range holds every read in it, neighbouring Bake Regions finish the same ground from the same solves
/// whatever arrived first, and the bytes for the Asset Cache give the same map back. Every place is sampled where it is
/// hardest: at face edges and cube corners.
/// </summary>
public sealed class BodyMapTests
{
    // The length of a cell at a cube corner, where cells are smallest, times the cells along a face: 8√2/9.
    private const double CornerCell = 1.2570787221094177;

    // Fine cells along a region's side, the finished rows around it, and the smallest coarse map's fine size.
    private const int Side = 128;

    public static TheoryData<int> Sizes => [16, 64, 256];

    [Theory]
    [InlineData(16)]
    [InlineData(64)]
    public void Neighbours_OfAnyCell_AreMutualAndNear_AndTheSameInARegionsWindow(int size)
    {
        var grid = BodyGrid.Whole(size);
        var missing = 0;
        var area = 0L;
        for (var cell = 0; cell < grid.Count; cell++)
        {
            area += grid.Area(cell);
            Assert.Equal(cell, grid.CellAt(grid.Direction(cell)));
            Assert.Equal(cell, grid.BodyCell(cell));
            var seen = new HashSet<int>();
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                var other = grid.Neighbour(cell, slot);
                if (other < 0)
                {
                    missing++;
                    Assert.True(slot >= 4, "Only a diagonal cell can be missing.");
                    continue;
                }

                Assert.True(seen.Add(other) && other != cell);
                Assert.Contains(cell, Enumerable.Range(0, BodyGrid.Slots).Select(back => grid.Neighbour(other, back)));
                Assert.InRange(double3.Distance(grid.Direction(cell), grid.Direction(other)) * size, 0.5, 4);
            }
        }

        Assert.Equal(24, missing); // three faces, eight corners
        Assert.Equal(1, area / (4 * Math.PI * (1L << 40)), 1.0 / (size * size)); // the whole sphere

        // Windows at two cube corners, at an edge and inside a face have the whole body's neighbours in the same slots.
        var fine = BodyGrid.Whole(4 * Side);
        var regions = new BakeRegions(4 * Side / BakeRegions.Fineness);
        foreach (var (window, atCorner) in ((BodyGrid, bool)[])[(regions.SolveGrid(0), true), (regions.FinishedGrid(regions.Count - 1), true), (regions.FinishedGrid(4), false), (regions.FinishedGrid(5), false)])
        {
            var gap = 0;
            for (var cell = 0; cell < window.Count; cell++)
            {
                var body = window.BodyCell(cell);
                if (body < 0)
                {
                    gap++;
                    Assert.Equal(-1, window.Neighbour(cell, 0));
                    continue;
                }

                var direction = window.Direction(cell);
                Assert.Equal(fine.Direction(body), direction);
                Assert.Equal(cell, window.CellAt(direction));
                for (var slot = 0; slot < BodyGrid.Slots; slot++)
                {
                    var inWindow = window.Neighbour(cell, slot);
                    var onBody = fine.Neighbour(body, slot);
                    Assert.Equal(onBody < 0 ? -1 : window.CellAt(fine.Direction(onBody)), inWindow);
                }
            }

            var rows = (window.Side - Side) / 2;
            Assert.Equal(atCorner ? rows * rows : 0, gap);
        }
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void Sample_AnyDirection_IsSmoothInValueAndSlope_AndLandsWhereItWasAsked(int size)
    {
        var grid = BodyGrid.Whole(size);
        var field = Field(grid, Noise(grid, 3));
        BodyField[] axes = [Field(grid, d => d.X), Field(grid, d => d.Y), Field(grid, d => d.Z)];
        var random = new Random(size);
        var cell = CornerCell / size;
        var values = Noise(grid, 3);
        Span<int> cells = stackalloc int[BodyField.MostCells];
        Span<double> weights = stackalloc double[BodyField.MostCells];
        for (var n = 0; n < 6000; n++)
        {
            var p = Place(random, size, n % 4);

            // Who asks for the cells and their weights reads the same.
            var (count, sum, all) = (BodyField.CellsAt(grid, p, cells, weights), 0.0, 0.0);
            for (var k = 0; k < count; k++)
            {
                (sum, all) = (sum + (weights[k] * values[cells[k]]), all + weights[k]);
            }

            Assert.Equal((1, field.Sample(p)), (Math.Round(all, 12), sum), (one, other) => one.Item1 == other.Item1 && Math.Abs(one.Item2 - other.Item2) < 1e-9);
            var along = Tangent(p, random.NextDouble() * 2 * Math.PI);
            foreach (var step in (ReadOnlySpan<double>)[1e-2, 1e-4])
            {
                // Values lie in −1 to 1: a range of 2. Over a step of e cells the slope may change by 10 e of it.
                var before = Normalise(p - (along * (step * cell)));
                var after = Normalise(p + (along * (step * cell)));
                var low = field.Sample(before, out var slopeBefore);
                var high = field.Sample(after, out var slopeAfter);
                Assert.True(Length(slopeAfter - slopeBefore) * cell <= 10 * 2 * 2 * step, $"slope jumps by {Length(slopeAfter - slopeBefore) * cell} a cell over {2 * step} cells at {p}");

                // The gradient is the values' slope, and lies along the ground.
                var middle = field.Sample(p, out var gradient);
                Assert.Equal(Dot(gradient, along) * cell, (high - low) / (2 * step), 20 * step);
                Assert.Equal(0, Dot(gradient, p) * cell, 1e-9);
                Assert.Equal(middle, field.Sample(p));
            }

            // A field of places reads back its own place: folding or bending it wrongly would move the ground.
            var read = new double3(axes[0].Sample(p), axes[1].Sample(p), axes[2].Sample(p));
            var off = Length(read - (p * Dot(read, p))) / cell;
            var fromCorner = Length(p - (new double3(Math.CopySign(1, p.X), Math.CopySign(1, p.Y), Math.CopySign(1, p.Z)) * (1 / Math.Sqrt(3)))) / cell;
            Assert.True(off < (fromCorner < 2.15 ? 0.12 : 0.03), $"read {off} cells from {p}, {fromCorner} cells from a cube corner");
        }
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void Range_AnyNode_HoldsEveryReadInIt_AndShrinksWithTheNode(int size)
    {
        var grid = BodyGrid.Whole(size);

        // Rough everywhere, and flat with rare peaks: there a cell the range forgot shows even at the smallest weight.
        BodyField[] fields = [Field(grid, Noise(grid, 5)), Field(grid, Fill(grid, cell => Hash(cell, 6) > 0.9 ? 1 : 0))];
        var random = new Random(size);
        for (var n = 0; n < 4000; n++)
        {
            var field = fields[n / 4 % 2];
            var level = random.Next(0, NodeId.MaxLevel + 1);
            var node = CubeSphere.NodeAt(Place(random, size, n % 4), level);
            var (min, max) = field.Range(node);
            Assert.InRange(min, -1.001, max);
            Assert.InRange(max, min, 1.001);
            for (var k = 0; k < 40; k++)
            {
                // Its corners and edges too, where the face rule may take the direction to the next face.
                var s = Math.Min(1, random.NextDouble() * 1.2);
                var t = k < 20 ? Math.Min(1, random.NextDouble() * 1.2) : k & 1;
                var scale = 1.0 / (1 << level);
                Assert.InRange(field.Sample(CubeSphere.Direction(node.Face, (node.X + s) * scale, (node.Y + t) * scale)), min, max);
            }

            // Inside a cell it shrinks with the Node: at most the steepest slope there is, 1.6 of the range of 2 a cell.
            var across = (double)size / (1 << level);
            Assert.True(across > 0.5 || max - min <= 2 * 1.6 * 3 * across, $"{node}: {max - min} over {across} cells");
        }
    }

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(2048)]
    public void Regions_FromTheSameSolves_HoldTheSameGround_WhateverArrivedFirst(int coarse)
    {
        var regions = new BakeRegions(coarse);
        var solves = new Dictionary<int, BodyMap>();
        BodyMap Solve(int region)
        {
            if (!solves.TryGetValue(region, out var solve))
            {
                // Every solve has ground of its own, but one level in half of the cells, as rivers and lakes have.
                var grid = regions.SolveGrid(region);
                solves[region] = solve = new BodyMap(grid, [new BodyLayer<float>("height", Fill(grid, cell => cell % 2 == 0 ? 7 : Hash(cell, region + 1)))]);
            }

            return solve;
        }

        // A region at a cube corner, and everything it touches.
        int[] needs = regions.Needs(0);
        Assert.Equal(coarse == 32 ? 5 : 8, needs.Length);
        var finished = needs.ToDictionary(region => region, region => regions.Finish(region, "height", Array.ConvertAll(regions.Needs(region), Solve)!));
        var random = new Random(1);
        var refused = 0;
        foreach (var region in needs.AsSpan(0, 4))
        {
            Assert.True(finished[region].TryComplete(out var whole));
            Assert.Equal(solves[region].Grid.BodyCell(0) < 0, whole.Grid.BodyCell(0) < 0);
            foreach (var other in needs.Where(other => other != region))
            {
                Assert.True(finished[other].TryComplete(out var beside));
                var here = whole.Layer<float>("height").Values;
                var there = beside.Layer<float>("height").Values;
                for (var cell = 0; cell < here.Length; cell++)
                {
                    var at = whole.Grid.BodyCell(cell) is >= 0 and var body ? beside.Grid.CellAt(whole.Grid.Direction(cell)) : -1;
                    if (at >= 0)
                    {
                        Assert.Equal(BitConverter.SingleToInt32Bits(here[cell]), BitConverter.SingleToInt32Bits(there[at]));
                        Assert.True(whole.Grid.BodyCell(cell) % 2 != 0 || here[cell] == 7, "level water moved");
                    }
                }
            }

            // Solves arrive one by one in any order. A Node's ground is refused until the solves it needs are there, and
            // never changes afterwards.
            var needed = regions.Needs(region);
            var arrived = new BodyMap?[needed.Length];
            var order = Enumerable.Range(0, needed.Length).OrderBy(_ => random.Next()).ToArray();
            NodeId[] nodes = [.. NodesOf(regions, region, random)];
            foreach (var next in order)
            {
                arrived[next] = Solve(needed[next]);
                var partial = regions.Finish(region, "height", arrived);
                Assert.Equal(!arrived.Contains(null), partial.TryComplete(out _));
                foreach (var node in nodes)
                {
                    var wants = regions.Needs(node);
                    Assert.InRange(wants.Length, 1, node.Level > regions.NodeOf(region).Level ? 4 : needed.Length);
                    var ready = wants.All(want => arrived[Array.IndexOf(needed, want)] is not null);
                    Assert.True(finished[region].TryGround(node, out var final));
                    Assert.Equal(ready, partial.TryGround(node, out var ground));
                    if (!ready)
                    {
                        // Ground given for another Node never passes for exact here: it is final after all, or NaN.
                        var stray = nodes.Select(given => partial.TryGround(given, out var other) ? other : null).FirstOrDefault(found => found is not null);
                        if (stray is not null)
                        {
                            var direction = DirectionsIn(node, random).First();
                            var read = stray.Sample(direction);
                            Assert.True(double.IsNaN(read) || read == final.Sample(direction));
                            var range = stray.Range(node);
                            Assert.True((double.IsNaN(range.Min) && double.IsNaN(range.Max)) || range == final.Range(node));
                            refused += double.IsNaN(read) ? 1 : 0;
                        }
                    }
                    else
                    {
                        Assert.Equal(final.Range(node), ground!.Range(node));
                        foreach (var direction in DirectionsIn(node, random))
                        {
                            Assert.Equal(final.Sample(direction, out var slope), ground.Sample(direction, out var early));
                            Assert.Equal(slope, early);
                            var (min, max) = ground.Range(node);
                            Assert.InRange(ground.Sample(direction), min, max);
                        }
                    }
                }
            }

            // The border samples of a Node lie outside it, some on the region beside: both give the same reads there.
            foreach (var node in nodes)
            {
                Assert.True(finished[region].TryGround(node, out var ground));
                var step = 1.0 / ((long)SurfaceChunk.Quads << node.Level);
                foreach (var (i, j) in (ReadOnlySpan<(int, int)>)[(-1, 5), (SurfaceChunk.Quads + 1, 40), (31, -1), (3, SurfaceChunk.Quads + 1), (-1, -1)])
                {
                    var direction = CubeSphere.Direction(node.Face, (node.X * (double)SurfaceChunk.Quads + i) * step, (node.Y * (double)SurfaceChunk.Quads + j) * step);
                    var home = CubeSphere.NodeAt(direction, 20);
                    if (finished.TryGetValue(regions.RegionOf(home), out var owner) && owner.TryGround(home, out var beside))
                    {
                        Assert.Equal(beside.Sample(direction, out var slope), ground.Sample(direction, out var mine));
                        Assert.Equal(slope, mine);
                    }
                }
            }
        }

        Assert.True(refused > 0, "no read ever met a cell that isn't final");

        // A solve that went wrong must not pass for ground that isn't final yet.
        var broken = needs.Select(Solve).ToArray();
        broken[0] = new BodyMap(broken[0].Grid, [new BodyLayer<float>("height", Fill(broken[0].Grid, _ => float.NaN))]);
        Assert.Contains($"region {needs[0]} holds NaN", Assert.Throws<ArgumentException>(() => regions.Finish(0, "height", broken)).Message, StringComparison.Ordinal);

        // Shares add up to one at every cell, however many regions meet there.
        var most = 0;
        Span<int> who = stackalloc int[BakeRegions.MostSharing];
        Span<double> share = stackalloc double[BakeRegions.MostSharing];
        for (var y = 0; y < Side + 20; y++)
        {
            for (var x = 0; x < Math.Min(Side + 20, coarse * 4); x++)
            {
                var count = regions.Shares((Math.Min(y, (coarse * 4) - 1) * coarse * 4) + x, who, share);
                var sum = 0.0;
                for (var k = 0; k < count; k++)
                {
                    sum += share[k];
                    Assert.True(share[k] > 0 && (k == 0 || who[k] > who[k - 1]));
                }

                Assert.Equal(1, sum, 1e-15);
                most = Math.Max(most, count);
            }
        }

        Assert.Equal(coarse == 32 ? 3 : 4, most);
    }

    private const string Stored =
        "AgAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAGAAAAaGVpZ2h0BAAAAKsAAAAotS/9YAAXDQUAdAP/AP8APz8/P39/f3//gICAgEBAQECgICALMjIy"
        + "MjlkZKAJwmb2lmRkNDIyMjIcGRl3AQD7AAQANiDwdeY7KzwJT8J+NSgdJUZJKB0lRklYOkqMklA6SoySUDpKjJJQOkqMJaF0lBgloXSUGCWhdJQYJaF0LDFK"
        + "QukoMUpC6SgxSsKnjhKjJCwdJUZJKB0lRiRJB5OgL6ugf1DBJDxJYwEEAAAAbGFrZQIAAAAXAAAAKLUv/WAAF20AABgBAgACAPwBerHfD7A=";

    [Fact]
    public void Map_KeepsItsLayers_ThroughBytesAndJoins_AndNamesWhatIsWrong()
    {
        var grid = BodyGrid.Whole(16);
        var first = new BodyMap(grid, [new BodyLayer<float>("height", Fill(grid, cell => Hash(cell, 1))), new BodyLayer<byte>("class", new byte[grid.Count])]);
        var second = new BodyMap(BodyGrid.Whole(16), [new BodyLayer<long>("upstream", [.. Enumerable.Range(0, grid.Count).Select(c => (long)c << 33)]), new BodyLayer<int>("downstream", [.. Enumerable.Range(-1, grid.Count)])]);
        var map = first.With(second);
        var window = new BakeRegions(64).SolveGrid(5);
        var region = new BodyMap(window, [new BodyLayer<float>("height", Fill(window, cell => Hash(cell, 2)))]);
        foreach (var original in (BodyMap[])[map, region])
        {
            var bytes = Write(original);
            var back = BodyMap.Codec.Read(bytes);
            Assert.Equal(original.Grid, back.Grid);
            Assert.Equal(original.Layers.Select(layer => layer.Name), back.Layers.Select(layer => layer.Name));
            Assert.Equal(bytes, Write(back));
            Assert.Equal(original.Layer<float>("height").Values, back.Layer<float>("height").Values);
            foreach (var cut in (byte[][])[bytes[..^1], [.. bytes, 0], [9, .. bytes[1..]], bytes[..3], []])
            {
                Assert.Throws<InvalidDataException>(() => BodyMap.Codec.Read(cut));
            }
        }

        // A map as it was once stored: entries of an earlier build have to be read right, or not at all.
        var small = new BodyMap(grid, [new BodyLayer<float>("height", [.. Enumerable.Range(0, grid.Count).Select(cell => (cell / 64 * 100.5f) - 1_000)]), new BodyLayer<int>("lake", [.. Enumerable.Range(-1, grid.Count)])]);
        var stored = BodyMap.Codec.Read(Convert.FromBase64String(Stored));
        Assert.True(small.Layer<float>("height").Values.SequenceEqual(stored.Layer<float>("height").Values) && small.Layer<int>("lake").Values.SequenceEqual(stored.Layer<int>("lake").Values));

        // A whole body has no rows around it.
        var strayRows = Write(map);
        strayRows[12] = 8;
        Assert.Throws<InvalidDataException>(() => BodyMap.Codec.Read(strayRows));

        Assert.Equal((5L << 33, 4), (map.Layer<long>("upstream")[5], map.Layer<int>("downstream")[5]));

        // What somebody who adds a stage gets wrong first.
        (Action Act, string[] Says)[] mistakes =
        [
            (() => map.Layer<float>("rain"), ["'rain'", "'height' (float)", "'class' (byte)", "'upstream' (long)"]),
            (() => map.Layer<int>("height"), ["'height'", "holds float", "not int"]),
            (() => map.With(new BodyLayer<int>("height", new int[grid.Count])), ["already", "'height'"]),
            (() => map.With(first), ["already", "'height'"]),
            (() => map.With(new BodyLayer<int>("rain", new int[7])), ["'rain'", "7", "1536"]),
            (() => map.With(region), ["same cells"]),
            (() => _ = new BodyLayer<double>("rain", new double[1]), ["double", "float"]),
            (() => _ = BodyGrid.Whole(48), ["power of two"]),
            (() => _ = new BodyField(new BodyMap(grid, [new BodyLayer<float>("height", Fill(grid, cell => cell == 77 ? float.NaN : 0))]), "height"), ["'height'", "77"]),
            (() => new BodyField(region, "height").Sample(new double3(0, 0, -1)), ["outside"]),
        ];
        Assert.All(mistakes, mistake =>
        {
            var message = Assert.ThrowsAny<ArgumentException>(mistake.Act).Message;
            Assert.All(mistake.Says, part => Assert.Contains(part, message, StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Generate_FixedCells_PinsReadsRangesAndAMixedRegion()
    {
        using var hash = new GoldenHash();
        var grid = BodyGrid.Whole(64);
        var map = new BodyMap(grid, [new BodyLayer<float>("height", Noise(grid, 7))]);
        hash.Add<byte>(SharedBodies.Plain(map));
        var random = new Random(4);
        var regions = new BakeRegions(64);
        var needs = regions.Needs(3);
        var mixed = regions.Finish(3, "height", Array.ConvertAll(needs, region =>
        {
            var window = regions.SolveGrid(region);
            return new BodyMap(window, [new BodyLayer<float>("height", Fill(window, cell => Hash(cell, region)))]);
        })!);
        Assert.True(mixed.TryComplete(out var finished));
        hash.Add<float>(finished.Layer<float>("height").Values);
        var field = new BodyField(map, "height");
        for (var n = 0; n < 2000; n++)
        {
            var p = Place(random, grid.Size, n % 4);
            hash.Add(field.Sample(p, out var gradient)).Add(gradient.X).Add(gradient.Y).Add(gradient.Z);
            var (min, max) = field.Range(CubeSphere.NodeAt(p, n % 16));
            hash.Add(min).Add(max);
        }

        Assert.Equal("240cb1c6af087bb747599ecc7590fb22", hash.ToString());
    }

    internal static BodyField Field(BodyGrid grid, float[] values) => new(new BodyMap(grid, [new BodyLayer<float>("height", values)]), "height");

    private static BodyField Field(BodyGrid grid, Func<double3, double> of) => Field(grid, [.. Enumerable.Range(0, grid.Count).Select(cell => (float)of(grid.Direction(cell)))]);

    internal static float[] Noise(BodyGrid grid, int seed) => Fill(grid, cell => Hash(cell, seed));

    // Values by a cell's number on the body, so two windows agree or differ as the caller likes; 0 where no cell is.
    private static float[] Fill(BodyGrid grid, Func<int, float> of)
    {
        var values = new float[grid.Count];
        for (var cell = 0; cell < values.Length; cell++)
        {
            values[cell] = grid.BodyCell(cell) is >= 0 and var body ? of(body) : 0;
        }

        return values;
    }

    // −1 to 1, unrelated from cell to cell: the roughest map there is.
    private static float Hash(int cell, int seed) => (float)((Seed.From((ulong)seed).At((ulong)cell).ToUnitDouble() * 2) - 1);

    internal static byte[] Write(BodyMap map)
    {
        var writer = new ArrayBufferWriter<byte>();
        BodyMap.Codec.Write(map, writer);
        return writer.WrittenSpan.ToArray();
    }

    // 0: anywhere; 1: on or beside a face edge; 2: around a cube corner; 3: on an edge, near a corner.
    internal static double3 Place(Random random, int size, int kind)
    {
        var face = random.Next(6);
        double Near(double cells) => random.Next(2) == 0 ? random.NextDouble() * cells / size : 1 - (random.NextDouble() * cells / size);
        return kind switch
        {
            0 => CubeSphere.Direction(face, random.NextDouble(), random.NextDouble()),
            1 => random.Next(2) == 0
                ? CubeSphere.Direction(face, random.Next(3) == 0 ? 1 : Near(1.5), 0.25 + (random.NextDouble() * 0.5))
                : CubeSphere.Direction(face, 0.25 + (random.NextDouble() * 0.5), random.Next(3) == 0 ? 0 : Near(1.5)),
            2 => CubeSphere.Direction(face, Near(3), Near(3)),
            _ => CubeSphere.Direction(face, random.Next(2), Near(4)),
        };
    }

    // Nodes of every size in a region: the whole of it, its corners, its edges and its middle.
    private static IEnumerable<NodeId> NodesOf(BakeRegions regions, int region, Random random)
    {
        var top = regions.NodeOf(region);
        yield return top;
        for (var n = 0; n < 24; n++)
        {
            var node = top;
            var towards = random.Next(4);
            var depth = random.Next(1, 25);
            for (var k = 0; k < depth; k++)
            {
                node = node.Child(n % 3 == 0 ? random.Next(4) : towards);
            }

            yield return node;
        }
    }

    private static IEnumerable<double3> DirectionsIn(NodeId node, Random random)
    {
        var scale = 1.0 / (1 << node.Level);
        for (var k = 0; k < 6; k++)
        {
            yield return CubeSphere.Direction(node.Face, (node.X + Math.Min(1, random.NextDouble() * 1.3)) * scale, (node.Y + Math.Min(1, random.NextDouble() * 1.3)) * scale);
        }
    }

    private static double3 Tangent(double3 p, double angle)
    {
        var east = Normalise(Cross(Math.Abs(p.Z) < 0.8 ? new double3(0, 0, 1) : new double3(1, 0, 0), p));
        return (east * Math.Cos(angle)) + (Cross(p, east) * Math.Sin(angle));
    }

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 a) => Math.Sqrt(Dot(a, a));

    private static double3 Normalise(double3 a) => a / Length(a);
}

/// <summary>A Body Map is read without allocating, measured alone so other tests' allocations do not count.</summary>
[Collection(SerialTests.Name)]
public sealed class BodyMapAllocationTests
{
    [Fact]
    public void SampleAndRange_AllocateNothing()
    {
        var grid = BodyGrid.Whole(64);
        var field = Field(grid, BodyMapTests.Noise(grid, 9));
        var regions = new BakeRegions(64);
        var places = Enumerable.Range(0, 64).Select(n => Place(new Random(n), 64, n % 4)).ToArray();
        var sum = 0.0;
        Allocations.AssertNone(() =>
        {
            Span<int> who = stackalloc int[BakeRegions.MostSharing];
            Span<double> share = stackalloc double[BakeRegions.MostSharing];
            for (var n = 0; n < places.Length; n++)
            {
                sum += field.Sample(places[n]) + field.Sample(places[n], out var gradient) + gradient.X;
                sum += field.Range(CubeSphere.NodeAt(places[n], n % 20)).Max + grid.Neighbour(grid.CellAt(places[n]), n % 8);
                sum += regions.Shares(n, who, share);
            }
        }, runs: 5);
        Assert.True(double.IsFinite(sum));
    }
}
