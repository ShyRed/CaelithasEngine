using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What <see cref="HeightStage"/> reads: the body's Seed.</summary>
internal readonly record struct HeightParameters(Seed Seed) : IRecipe
{
    public void Write(ref RecipeWriter writer) => writer.Write(Seed);
}

/// <summary>The Bake's first stage: layer <c>height</c>, metres above the radius, from the noise of today's
/// <see cref="TerrainGenerator"/>.</summary>
/// <remarks>
/// It takes the octaves whose lattice cells are at least two grid cells wide; finer ones would only alias. On an Earth-sized
/// body that is the large form of the ground <see cref="TerrainRecipe"/>'s defaults give for the same Seed. On others the
/// wavelengths grow and shrink with the radius: in fixed metres a small body would lie inside one lattice cell and be flat.
/// So the heights depend on the Seed alone.
/// </remarks>
[Deterministic]
internal sealed class HeightStage : BodyStage<HeightParameters>
{
    /// <summary>The layer it makes.</summary>
    public const string Layer = "height";

    // TerrainRecipe's defaults, held here: were they read from there, a change of a default would alter this stage's
    // output under an unchanged key.
    private const double EarthRadius = 6_371_000;
    private const double ContinentWavelength = 5_000_000;
    private const int ContinentOctaves = 4;
    private const double ContinentHeight = 3_000;
    private const double DetailWavelength = 100_000;
    private const int DetailOctaves = 16;
    private const double DetailHeight = 1_500;

    public override string Id => "body-height";

    public override int Version => 1;

    protected override HeightParameters Read(BodyInput body) => new(body.Recipe.Seed);

    protected override BodyMap Run(HeightParameters parameters, BodyStageInput input, GenContext context)
    {
        var grid = input.Grid;
        var continents = Octaves(parameters.Seed.Derive("continents"), EarthRadius / ContinentWavelength, ContinentOctaves, ContinentHeight, grid.Size);
        var detail = Octaves(parameters.Seed.Derive("detail"), EarthRadius / DetailWavelength, DetailOctaves, DetailHeight, grid.Size);
        var height = new float[grid.Count];
        context.For(height.Length, 1024, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                var direction = grid.Direction(cell);
                height[cell] = (float)(continents.Sample(direction) + detail.Sample(direction));
            }
        });
        return new BodyMap(grid, [new BodyLayer<float>(Layer, height)]);
    }

    // A face spans a quarter turn, so two grid cells are π / size radians wide.
    private static Fbm Octaves(Seed seed, double frequency, int octaves, double amplitude, int size)
    {
        var kept = 0;
        while (kept < octaves && frequency * (1L << kept) * Math.PI <= size)
        {
            kept++;
        }

        return new Fbm(seed, kept, frequency, amplitude);
    }
}
