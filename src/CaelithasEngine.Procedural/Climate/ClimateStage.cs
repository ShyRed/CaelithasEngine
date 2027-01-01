using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>What <see cref="ClimateStage"/> reads besides the height.</summary>
/// <param name="Balance">Orbit and air; its mean is the ground's.</param>
/// <param name="Lapse">Colder by this with each metre of height.</param>
/// <param name="Contrast">Times the distance of each place from the mean.</param>
/// <param name="Swing">Times the seasons.</param>
internal readonly record struct ClimateParameters(BalanceInput Balance, double Lapse, double Contrast, double Swing) : IRecipe
{
    public static ClimateParameters Of(in BodyRecipe recipe, in BodyNature nature)
    {
        var orbit = nature.Orbit;
        return new(
            new BalanceInput(
                orbit.Light, orbit.Eccentricity, orbit.Tilt, orbit.Midsummer, orbit.Year, nature.Air, nature.Greenhouse, nature.Transport,
                nature.OceanShare > 0 && nature.Pressure >= BodyNature.TriplePoint, recipe.MeanTemperature),
            nature.Lapse, recipe.TemperatureContrast, recipe.SeasonSwing);
    }

    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Balance.Light);
        writer.Write(Balance.Eccentricity);
        writer.Write(Balance.Tilt);
        writer.Write(Balance.Midsummer);
        writer.Write(Balance.Year);
        writer.Write(Balance.Air);
        writer.Write(Balance.Greenhouse);
        writer.Write(Balance.Transport);
        writer.Write(Balance.HasWater);
        writer.Write(Balance.Mean);
        writer.Write(Lapse);
        writer.Write(Contrast);
        writer.Write(Swing);
    }
}

/// <summary>The Bake's Climate, first part: layer <c>temperature</c>, the yearly mean, and layers <c>season-cosine</c> and
/// <c>season-sine</c>, the yearly wave around it.</summary>
/// <remarks>
/// <para>
/// All are in kelvin and hold for height 0, on the body's radius: ground is colder by its own height, which later stages still
/// change, and which fine ground knows better. <see cref="BodyClimate"/> reads them for any height and time.
/// </para>
/// <para>
/// <see cref="EnergyBalance"/> gives each latitude a temperature over land and one over sea. A cell mixes the two by how much
/// sea lies around it, so the inside of a continent has hot summers and cold winters, and coasts have neither.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class ClimateStage : BodyStage<ClimateParameters>
{
    /// <summary>The layer of yearly means.</summary>
    public const string Temperature = "temperature";

    /// <summary>The layer of the part of the year's wave that goes with the cosine of the year's phase.</summary>
    public const string Cosine = "season-cosine";

    /// <summary>The layer of the part that goes with its sine.</summary>
    public const string Sine = "season-sine";

    // How far the sea is felt, as a share of the radius: about 900 km on Earth.
    private const double Reach = 0.14;

    private const int Grain = 4096;

    public override string Id => "body-climate";

    public override int Version => 2;

    protected override ClimateParameters Read(BodyInput body) => ClimateParameters.Of(body.Recipe, body.Nature);

    protected override BodyMap Run(ClimateParameters parameters, BodyStageInput input, GenContext context)
    {
        var grid = input.Grid;
        var height = input.Before.Layer<float>(HeightStage.Layer).Memory;
        var (sines, areas) = (context.Rent<float>(grid.Count), context.Rent<long>(grid.Count));
        context.For(grid.Count, Grain, (from, to) =>
        {
            var (sine, area) = (sines, areas);
            for (var cell = from; cell < to; cell++)
            {
                (sine.Span[cell], area.Span[cell]) = ((float)grid.Direction(cell).Z, grid.Area(cell));
            }
        });
        Span<double> landShare = stackalloc double[EnergyBalance.Bands];
        var above = Land(height.Span, sines.Span, areas.Span, landShare);
        var balance = EnergyBalance.Solve(parameters.Balance with { SeaBelow = parameters.Lapse * above }, landShare, context);
        var sea = SeaAround(grid, height, areas, context);

        var (mean, cosine, sine) = (new float[grid.Count], new float[grid.Count], new float[grid.Count]);
        context.For(grid.Count, 1024, (from, to) =>
        {
            var at = sines.Span;
            for (var cell = from; cell < to; cell++)
            {
                var wet = Math.Clamp(sea.Sample(grid.Direction(cell), out _), 0, 1);
                double z = at[cell];
                mean[cell] = (float)Mix(balance.Land, balance.Sea, z, wet);
                cosine[cell] = (float)(Mix(balance.LandCosine, balance.SeaCosine, z, wet) * parameters.Swing);
                sine[cell] = (float)(Mix(balance.LandSine, balance.SeaSine, z, wet) * parameters.Swing);
            }
        });

        // The balance is the ground's, so height 0 is warmer by what the ground stands above it. The cells' own mean differs from
        // the bands' by the little that mixing changed, and from the one asked for by the little the balance left.
        var now = MeanOf(mean, areas.Span);
        var wanted = (parameters.Balance.Mean ?? balance.Mean) + (parameters.Lapse * above);
        context.For(grid.Count, Grain, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                // Neither factor takes a place below what empty space has. A wave that would is made smaller, as cut off it would leave the
                // year another mean.
                var here = Math.Max(BodyClimate.Least, wanted + ((mean[cell] - now) * parameters.Contrast));
                double c = cosine[cell], s = sine[cell];
                var (swing, room) = (Math.Sqrt((c * c) + (s * s)), here - BodyClimate.Least);
                mean[cell] = (float)here;
                if (swing > room)
                {
                    (cosine[cell], sine[cell]) = ((float)(c * (room / swing)), (float)(s * (room / swing)));
                }
            }
        });
        return new BodyMap(grid, [new BodyLayer<float>(Temperature, mean), new BodyLayer<float>(Cosine, cosine), new BodyLayer<float>(Sine, sine)]);
    }

    private static double Mix(double[] land, double[] sea, double sine, double wet)
    {
        var dry = EnergyBalance.At(land, sine);
        return dry + (wet * (EnergyBalance.At(sea, sine) - dry));
    }

    // The mean height of the ground, the sea's surface counting as 0, and each band's share of land.
    private static double Land(ReadOnlySpan<float> height, ReadOnlySpan<float> sine, ReadOnlySpan<long> area, Span<double> share)
    {
        Span<long> all = stackalloc long[EnergyBalance.Bands];
        Span<long> land = stackalloc long[EnergyBalance.Bands];
        all.Clear();
        land.Clear();
        var (lifted, whole) = (0.0, 0L);
        for (var cell = 0; cell < height.Length; cell++)
        {
            var band = Math.Clamp((int)((sine[cell] + 1) * (EnergyBalance.Bands / 2.0)), 0, EnergyBalance.Bands - 1);
            all[band] += area[cell];
            whole += area[cell];
            if (height[cell] >= 0)
            {
                land[band] += area[cell];
                lifted += (double)height[cell] * area[cell];
            }
        }

        for (var band = 0; band < share.Length; band++)
        {
            share[band] = all[band] > 0 ? (double)land[band] / all[band] : 0;
        }

        // Air mixes over some degrees of latitude. Without this a coast that runs east and west shows as a stripe round the body.
        for (var pass = 0; pass < 6; pass++)
        {
            var before = share[0];
            for (var band = 0; band < share.Length; band++)
            {
                var here = share[band];
                share[band] = (0.25 * before) + (0.5 * here) + (0.25 * share[Math.Min(band + 1, share.Length - 1)]);
                before = here;
            }
        }

        return lifted / whole;
    }

    private static double MeanOf(ReadOnlySpan<float> values, ReadOnlySpan<long> area)
    {
        var (sum, whole) = (0.0, 0L);
        for (var cell = 0; cell < values.Length; cell++)
        {
            sum += (double)values[cell] * area[cell];
            whole += area[cell];
        }

        return sum / whole;
    }

    // The share of sea around each place, most of it over the whole reach and some of it close by: on cells of 1.4 degrees, which
    // is fine enough for both.
    private static BodyField SeaAround(BodyGrid grid, ReadOnlyMemory<float> height, ReadOnlyMemory<long> areas, GenContext context)
    {
        var coarse = grid.Size > 64 ? BodyGrid.Whole(64) : grid;
        var step = grid.Size / coarse.Size;
        var (near, far, next) = (new float[coarse.Count], context.Rent<float>(coarse.Count), context.Rent<float>(coarse.Count));
        context.For(coarse.Count, 512, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                var (face, x, y) = coarse.Place(cell);
                var (wet, all) = (0L, 0L);
                for (var row = y * step; row < (y + 1) * step; row++)
                {
                    for (var column = x * step; column < (x + 1) * step; column++)
                    {
                        var fine = BodyGrid.Number(face, column, row, grid.Size);
                        all += areas.Span[fine];
                        wet += height.Span[fine] < 0 ? areas.Span[fine] : 0;
                    }
                }

                near[cell] = far.Span[cell] = (float)((double)wet / all);
            }
        });

        // Each pass spreads by 0.4 cells², so this many give the reach.
        var cells = Reach * coarse.Size / (Math.PI / 2);
        for (var pass = (int)(cells * cells / 0.4); pass > 0; pass--)
        {
            context.For(coarse.Count, 2048, (from, to) =>
            {
                var (value, mean) = (far, next);
                for (var cell = from; cell < to; cell++)
                {
                    mean.Span[cell] = (value.Span[cell] + value.Span[coarse.Neighbour(cell, 0)] + value.Span[coarse.Neighbour(cell, 1)]
                        + value.Span[coarse.Neighbour(cell, 2)] + value.Span[coarse.Neighbour(cell, 3)]) / 5;
                }
            });
            (far, next) = (next, far);
        }

        for (var cell = 0; cell < near.Length; cell++)
        {
            near[cell] = (0.3f * near[cell]) + (0.7f * far.Span[cell]);
        }

        return new BodyField(new BodyMap(coarse, [new BodyLayer<float>("sea", near)]), "sea");
    }
}
