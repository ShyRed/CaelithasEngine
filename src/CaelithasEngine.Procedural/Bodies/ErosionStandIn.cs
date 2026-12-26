using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What a stand-in for erosion draws its noise from.</summary>
internal readonly record struct ErosionStandInParameters(Seed Seed, double Radius) : IRecipe
{
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Radius);
    }
}

/// <summary>A stand-in for the erosion of Bake Regions (W5c): it changes heights by as much, and as unevenly, as that will, so
/// that the change from coarse to exact ground can be looked at before there is erosion. It is no erosion and looks like
/// none.</summary>
/// <remarks>
/// <para>
/// The sizes are near those the spike W0b measured between a region's erosion and coarse ground
/// (<c>docs/plans/worlds-results-regions.md</c>): there 16 to 39 m in the middle of all places and 204 to 431 m for 95% of
/// them, here 14 to 21 m and 318 to 501 m on land (two bodies, 23 regions each), both with a tail of kilometres, cut off
/// here at 2.5. More where the ground is steep, down to single cells, a little differently in each region's solve, as
/// neighbours' erosion is. Water wears land down to the sea and no farther, so land stays land, the sea floor stays, and with
/// them the coast.
/// </para>
/// <para>
/// Only <see cref="BodyRegions.HasErosionStandIn"/> turns it on. Its entries in the Asset Cache have a name of their own.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class ErosionStandIn : RegionStage<ErosionStandInParameters>
{
    /// <summary>The most it changes a height, in metres.</summary>
    public const double Most = 2_500;

    // Valleys of 160 km down to those of two cells on Earth's size. So many that a solve takes as long as the spike's did.
    private const int Layers = 3_072;

    public override string Id => "stand-in-for-erosion";

    public override int Version => 1;

    protected override ErosionStandInParameters Read(BodyInput body) => new(body.Recipe.Seed.Derive("stand-in-for-erosion"), body.Recipe.Radius);

    // Cell by cell it may go from one end to the other.
    protected override ChangeLimit Limit(ErosionStandInParameters parameters) => new(2 * Largest(parameters), Largest(parameters));

    protected override BodyMap Run(ErosionStandInParameters parameters, RegionStageInput input, GenContext context)
    {
        var grid = input.Grid;
        var before = input.Before.Layer<float>(HeightStage.Layer);
        var side = grid.Side;
        var most = Largest(parameters);
        var height = new float[grid.Count];
        var own = NoiseKey.From(parameters.Seed.At((ulong)input.Region));
        var keys = new NoiseKey[Layers];
        for (var k = 0; k < Layers; k++)
        {
            keys[k] = NoiseKey.From(parameters.Seed.Derive("valleys").At((ulong)k));
        }

        context.For(height.Length, 256, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                height[cell] = before[cell];
                if (grid.BodyCell(cell) < 0 || before[cell] <= 0)
                {
                    continue;
                }

                // How far the ground around it rises and falls: that is what erosion has to work with.
                var (low, high) = ((double)before[cell], (double)before[cell]);
                var (x, y) = (cell % side, cell / side);
                for (var j = Math.Max(y - 2, 0); j <= Math.Min(y + 2, side - 1); j++)
                {
                    for (var i = Math.Max(x - 2, 0); i <= Math.Min(x + 2, side - 1); i++)
                    {
                        if (grid.BodyCell((j * side) + i) >= 0)
                        {
                            (low, high) = (Math.Min(low, before[(j * side) + i]), Math.Max(high, before[(j * side) + i]));
                        }
                    }
                }

                var direction = grid.Direction(cell);
                var (sum, weights) = (0.0, 0.0);
                for (var k = 0; k < Layers; k++)
                {
                    var cells = 40.0 * (1 << (k % 4));
                    var weight = 1.0 / (1 << (k % 4));
                    sum += weight * GradientNoise.Sample(keys[k], direction * cells);
                    weights += weight * weight;
                }

                var neighbour = GradientNoise.Sample(own, direction * 80);
                var land = Math.Min(before[cell] / 200, 1);
                var change = (high - low) * land * land * (3 - (2 * land)) * ((1.7 * sum / Math.Sqrt(weights)) + (0.3 * neighbour));
                height[cell] = (float)(before[cell] + Math.Clamp(change, Math.Max(-0.999 * most, -0.9 * before[cell]), 0.999 * most));
            }
        });
        return new BodyMap(grid, [new BodyLayer<float>(HeightStage.Layer, height)]);
    }

    // On a small body all relief is smaller.
    private static double Largest(in ErosionStandInParameters parameters) => Math.Min(Most, 0.01 * parameters.Radius);
}
