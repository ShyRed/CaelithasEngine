using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Terrain;

/// <summary>Building a Surface Chunk, and every query selection and gameplay make of the terrain, allocates nothing.</summary>
[Collection(SerialTests.Name)]
public sealed class TerrainAllocationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryQuery_AllocatesNothing(bool isFromAMap)
    {
        ISurface surface = isFromAMap
            ? CoarseSurfaceTests.Make(new BodyRecipe { Seed = 3 })
            : new TerrainGenerator().Generate(new TerrainRecipe { Seed = Seed.From(3) }, new GenContext(new GenScratch(0)));
        var chunk = new SurfaceChunk();
        var liquid = new LiquidSample[SurfaceChunk.TileLength];
        var level = 0;
        var sum = 0.0;

        Allocations.AssertNone(() =>
        {
            var node = new NodeId(level % 6, level % 20, 0, 0);
            level++;
            surface.Build(node, chunk);
            surface.BuildLiquid(node, liquid);
            sum += liquid[0].Level + surface.SampleLiquid(new double3(0, 0.6, 0.8)).Level;
            sum += surface.Bounds(node).Max + surface.Estimate(node).MeanHeight + surface.Sample(new double3(0, 0.6, 0.8)).Height;
        }, runs: 20);

        Assert.True(double.IsFinite(sum));
    }
}
