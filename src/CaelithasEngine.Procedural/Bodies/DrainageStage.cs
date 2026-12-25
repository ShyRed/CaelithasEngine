using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What <see cref="DrainageStage"/> reads besides the height: the Seed of its own that breaks the grid's lines.</summary>
internal readonly record struct DrainageParameters(Seed Seed) : IRecipe
{
    public void Write(ref RecipeWriter writer) => writer.Write(Seed);
}

/// <summary>The Bake's last look at the ground: layer <c>downstream</c>, the neighbour each cell's water goes to, layer
/// <c>drained</c>, the area it comes from, and layer <c>lake</c>.</summary>
/// <remarks>
/// <para>
/// From every cell the water reaches the sea, over the hollows on its way: those are lakes, full to their lowest sill. So is a
/// small hole below 0 that land encloses; an enclosed sea from about the Caspian's size on takes water like the open one. On a
/// body without a sea the lowest cell takes all of it.
/// </para>
/// <para>Heights stay as they are. <see cref="Bodies.Lake.Of"/> reads each lake's level and way out from the layers.</para>
/// </remarks>
[Deterministic]
internal sealed class DrainageStage : BodyStage<DrainageParameters>
{
    /// <summary>The layer of ways: a slot of <see cref="BodyGrid.Neighbour"/>, or <see cref="Ends"/>.</summary>
    public const string Downstream = "downstream";

    /// <summary>The layer of the area above a cell with its own, in steradians; where water ends, all that arrives.</summary>
    public const string Drained = "drained";

    /// <summary>The layer of lakes: the lowest number of the lake's cells, or −1.</summary>
    public const string Lake = "lake";

    /// <summary>In <see cref="Downstream"/>: water ends here.</summary>
    public const byte Ends = 255;

    public override string Id => "body-drainage";

    public override int Version => 1;

    protected override DrainageParameters Read(BodyInput body) => new(body.Recipe.Seed.Derive("routing"));

    protected override BodyMap Run(DrainageParameters parameters, BodyStageInput input, GenContext context)
    {
        var grid = input.Grid;
        var height = input.Before.Layer<float>(HeightStage.Layer);
        var drainage = new Drainage(grid, parameters.Seed, context);
        var areas = context.Rent<long>(grid.Count);
        context.For(grid.Count, 4096, (from, to) =>
        {
            var area = areas.Span;
            for (var cell = from; cell < to; cell++)
            {
                area[cell] = grid.Area(cell);
            }
        });
        drainage.FindOutlets(height.Memory);
        drainage.Route(height.Memory);
        drainage.Accumulate(areas);

        var (downstream, drained) = (new byte[grid.Count], new float[grid.Count]);
        context.For(grid.Count, 2048, (from, to) =>
        {
            var receiver = drainage.Receiver.Span;
            var sums = drainage.Drained.Span;
            for (var cell = from; cell < to; cell++)
            {
                downstream[cell] = receiver[cell] == Drainage.Outlet ? Ends : SlotOf(grid, cell, receiver[cell]);
                drained[cell] = (float)(sums[cell] * (1.0 / (1L << 40)));
            }
        });
        return new BodyMap(
            grid,
            [new BodyLayer<byte>(Downstream, downstream), new BodyLayer<float>(Drained, drained), new BodyLayer<int>(Lake, drainage.Lakes(height.Values))]);
    }

    private static byte SlotOf(BodyGrid grid, int cell, int neighbour)
    {
        for (var slot = 0; slot < BodyGrid.Slots; slot++)
        {
            if (grid.Neighbour(cell, slot) == neighbour)
            {
                return (byte)slot;
            }
        }

        throw new InvalidOperationException($"Cell {neighbour} is no neighbour of cell {cell}.");
    }
}
