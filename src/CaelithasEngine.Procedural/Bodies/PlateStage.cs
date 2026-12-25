using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What <see cref="PlateStage"/> reads: the plates' own Seed, and of <see cref="Tectonics"/> how they divide and move.
/// What only the heights need isn't here, so a change of it keeps the plates.</summary>
internal readonly record struct PlateParameters(Seed Seed, TectonicStyle Style, int? Plates, double Spread, double? Drift, double? Scatter) : IRecipe
{
    public static PlateParameters Of(BodyInput body)
    {
        var tectonics = body.Recipe.Tectonics;
        return new(body.Recipe.Seed.Derive("plates"), tectonics.Style, tectonics.Plates, tectonics.PlateSpread, tectonics.Drift, tectonics.Scatter);
    }

    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write((int)Style);
        writer.Write(Plates);
        writer.Write(Spread);
        writer.Write(Drift);
        writer.Write(Scatter);
    }
}

/// <summary>The Bake's first stage: layer <c>plate</c>, the number of the plate each cell lies on, from the largest wanted to
/// the smallest.</summary>
/// <remarks>It reads neither the radius nor the share of ocean, so a wetter or larger body keeps its plates from the cache.
/// Without plates every cell is on plate 0.</remarks>
[Deterministic]
internal sealed class PlateStage : BodyStage<PlateParameters>
{
    /// <summary>The layer it makes.</summary>
    public const string Layer = "plate";

    public override string Id => "body-plates";

    public override int Version => 1;

    protected override PlateParameters Read(BodyInput body) => PlateParameters.Of(body);

    protected override BodyMap Run(PlateParameters parameters, BodyStageInput input, GenContext context)
    {
        var grid = input.Grid;
        var plate = new byte[grid.Count];
        if (parameters.Style == TectonicStyle.Plates)
        {
            var model = PlateModel.Create(parameters);
            var fields = new PlateModel.Fields(parameters.Seed, raggedness: 0, grid.Size);
            context.For(plate.Length, 512, (from, to) =>
            {
                for (var cell = from; cell < to; cell++)
                {
                    plate[cell] = (byte)model.OwnerOf(fields.Edge(grid.Direction(cell))).Plate;
                }
            });
            Tidy(grid, plate, context);
        }

        return new BodyMap(grid, [new BodyLayer<byte>(Layer, plate)]);
    }

    // Borders bent more finely than a cell leave crumbs of one plate inside another, with borders of their own that would
    // raise and sink single cells. A cell joins the plate that holds three of the four around it.
    private static void Tidy(BodyGrid grid, byte[] plate, GenContext context)
    {
        const int Passes = 3;
        var before = context.Rent<byte>(plate.Length);
        for (var pass = 0; pass < Passes; pass++)
        {
            plate.CopyTo(before);
            context.For(plate.Length, 4096, (from, to) =>
            {
                var old = before.Span;
                for (var cell = from; cell < to; cell++)
                {
                    var (a, b) = (old[grid.Neighbour(cell, 0)], old[grid.Neighbour(cell, 1)]);
                    var (c, d) = (old[grid.Neighbour(cell, 2)], old[grid.Neighbour(cell, 3)]);

                    // Three of four alike: so two of the first three are, and that is the only one it can be.
                    var most = a == b || a == c ? a : b;
                    if ((a == most ? 1 : 0) + (b == most ? 1 : 0) + (c == most ? 1 : 0) + (d == most ? 1 : 0) >= 3)
                    {
                        plate[cell] = most;
                    }
                }
            });
        }
    }
}
