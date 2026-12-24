using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// Reads of a Body Map's layer at 256² a face with their gradient, per read: <c>BodyMap.Sample</c> at directions all over
/// the body, <c>BodyMap.SampleChunk</c> at the 67 × 67 of one Surface Chunk inside a cell, as ground is built,
/// <c>BodyMap.SampleCorner</c> around a cube corner, the slowest place. <c>BodyMap.Range</c> bounds a Node inside a cell,
/// and <c>BodyMap.MakeField</c> makes the layer readable, once a map.
/// </summary>
internal sealed class BodyMapReads(string kind) : Benchmark
{
    private const int Size = 256;
    private const int Samples = SurfaceChunk.Samples + (2 * SurfaceChunk.Border);

    private static readonly BodyMap Map = MakeMap();

    private readonly BodyField _field = new(Map, "height");
    private readonly double3[] _directions = new double3[Samples * Samples];
    private NodeId[] _nodes = [];

    public override string Name => "BodyMap." + kind;

    public override int OperationsPerInvoke => kind == "MakeField" ? 1 : _directions.Length;

    public double Sum { get; private set; }

    public static Benchmark[] All() =>
        [new BodyMapReads("Sample"), new BodyMapReads("SampleChunk"), new BodyMapReads("SampleCorner"), new BodyMapReads("Range"), new BodyMapReads("MakeField")];

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        var node = new NodeId(2, 13, 2_345, 5_678);
        var scale = 1.0 / ((long)SurfaceChunk.Quads << node.Level);
        for (var k = 0; k < _directions.Length; k++)
        {
            var (i, j) = ((k % Samples) - SurfaceChunk.Border, (k / Samples) - SurfaceChunk.Border);
            _directions[k] = kind switch
            {
                "SampleChunk" => CubeSphere.Direction(node.Face, (((long)node.X * SurfaceChunk.Quads) + i) * scale, (((long)node.Y * SurfaceChunk.Quads) + j) * scale),
                "SampleCorner" => CubeSphere.Direction(random.Next(6), random.NextDouble() * 1.5 / Size, random.NextDouble() * 1.5 / Size),
                _ => CubeSphere.Direction(random.Next(6), random.NextDouble(), random.NextDouble()),
            };
        }

        _nodes = Array.ConvertAll(_directions, direction => CubeSphere.NodeAt(direction, 13));
    }

    public override void Invoke()
    {
        var sum = 0.0;
        switch (kind)
        {
            case "Range":
                foreach (var node in _nodes)
                {
                    sum += _field.Range(node).Max;
                }

                break;
            case "MakeField":
                sum = new BodyField(Map, "height").Sample(_directions[0]);
                break;
            default:
                foreach (var direction in _directions)
                {
                    sum += _field.Sample(direction, out var gradient) + gradient.X;
                }

                break;
        }

        Sum = sum;
    }

    private static BodyMap MakeMap()
    {
        var grid = BodyGrid.Whole(Size);
        var height = new float[grid.Count];
        for (var cell = 0; cell < height.Length; cell++)
        {
            height[cell] = (float)(Seed.From(3).At((ulong)cell).ToUnitDouble() * 5_000);
        }

        return new BodyMap(grid, [new BodyLayer<float>("height", height)]);
    }
}
