using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>What a body's prevailing winds depend on besides its map.</summary>
/// <param name="Radius">Earth's = 1, held between 0.2 and 5.</param>
/// <param name="Belts">Belts of wind from the equator to a pole, 1 to 7: Earth has 3.</param>
internal readonly record struct WindInput(double Radius, double Belts)
{
    /// <summary>The winds of a body of this nature.</summary>
    /// <remarks>A belt is as wide as air gets towards the pole before the spin has turned it: it goes with the root of
    /// gravity over spin and radius (Kaspi and Showman 2015).</remarks>
    public static WindInput Of(in BodyRecipe recipe, in BodyNature nature)
    {
        var radius = Math.Clamp(recipe.Radius / 6_371_000, 0.2, 5);
        var turning = new BodyOrbit().Day / nature.Orbit.Day * radius / Math.Sqrt(Math.Max(0.01, nature.Gravity));
        return new(radius, Math.Clamp(3 * Math.Sqrt(turning), 1, 7));
    }
}

/// <summary>A body's prevailing winds near the ground, for any time of year: belts by latitude, and highs over the sea.</summary>
/// <remarks>
/// <para>
/// <b>Belts</b> are counted from where the trades meet: near the equator, a little to its warm side and towards the half with
/// more land. Air flows there along the ground from
/// both sides and lags behind the spin, so it comes from the east; the next belt has westerlies towards the pole, and so on
/// by turns. From the equator to a pole there are 1, 3, 5 or 7 of them, more on a large body and with a fast
/// spin; a body between two of these has some of each.
/// </para>
/// <para>
/// <b>Highs</b> lie over the seas of the lower latitudes and lows over the land: air runs round them, to the poles along the
/// east coasts of continents and to the equator along the west coasts. It is the flow round <see cref="SphereWaves"/> of the
/// sea's outline, so it neither gathers air nor thins it. A body with one belt turns too slowly for them.
/// </para>
/// <para>Not here: the monsoon, and the flow from day to night of a body that keeps one face to its star.</para>
/// </remarks>
[Deterministic]
internal sealed class Winds
{
    /// <summary>The times of year the Climate looks at.</summary>
    public const int Seasons = 8;

    // Metres a second: the trades and what lies beyond the westerlies, the westerlies, and each on its way north or south.
    // Stronger flow beyond the westerlies meets theirs in a line that shows in the rain round the whole body.
    private const double Easterlies = 5.5;
    private const double Westerlies = 8;
    private const double TradesInward = 1.75;
    private const double WesterliesOutward = 1;
    private const double BeyondInward = 0.6;

    // The trades meet this share of the way from the equator to the warmest places, which are those within a few degrees of the
    // very warmest.
    private const double Follows = 0.3;
    private const double WarmestWithin = 3;

    // And they lean to the half of the body with more land: by so many belts' widths for each part of its surface that is land
    // more than in the other half, up to so many degrees, or a quarter of a belt where that is less. That stands in for the warmer half, where
    // Earth's trades meet, and is fitted to Earth alone.
    private const double Leans = 0.5;
    private const double LeansAtMost = 8;

    // m²/s: air round the highs, on a body of Earth's radius, and up to which latitude.
    private const double Round = 1.6e7;
    private const double RoundUpTo = 65;

    // m²/s: what storms mix, everywhere and at its most. In belts from half way between the equator
    // and where the trades meet: where that is, and how far to
    // either side it has fallen to 1/e.
    private const double Mixed = 8e5;
    private const double MixedByStorms = 1e7;
    private const double StormsAt = 1.6;
    private const double StormsReach = 1.4;

    // Belts to either side of the equator over which its cool water fades to 1/e.
    private const double EquatorWidth = 0.22;

    // A radian of latitude to look at how the highs change northwards.
    private const double Beside = 0.002;

    private readonly WindInput _input;
    private readonly double[] _meeting = new double[Seasons];

    /// <summary>The winds over a body.</summary>
    /// <param name="input">What they depend on besides the map.</param>
    /// <param name="map">The body's height and temperatures.</param>
    /// <param name="context">The run whose threads and memory it uses.</param>
    public Winds(WindInput input, BodyMap map, GenContext context)
    {
        _input = input;
        var grid = map.Grid;
        var height = map.Layer<float>(HeightStage.Layer).Memory;
        Sea = context.Rent<float>(grid.Count);
        Latitude = context.Rent<float>(grid.Count);
        context.For(grid.Count, 1024, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                Sea.Span[cell] = height.Span[cell] < 0 ? 1 : 0;
                Latitude.Span[cell] = (float)DetMath.Asin(grid.Direction(cell).Z);
            }
        });
        Waves = WavesOf(grid, Sea, context);
        Cool = new CoolSeas(grid, Sea, context);

        // A row at a time, so the sums have the same bits on any threads.
        var (mean, cosine, sine) = (map.Layer<float>(ClimateStage.Temperature).Memory, map.Layer<float>(ClimateStage.Cosine).Memory, map.Layer<float>(ClimateStage.Sine).Memory);
        var rows = 6 * grid.Size;
        var (first, second) = (new double[rows], new double[rows]);
        EachRow((cell, row, area) =>
        {
            first[row] += Sea.Span[cell] * area;
            second[row] += area;
        });
        SeaShare = first.Sum() / second.Sum();
        Array.Clear(first);
        EachRow((cell, row, area) => first[row] += (1 - Sea.Span[cell]) * area * Math.Sign(Latitude.Span[cell]));

        // Each half is 2 pi of the unit sphere.
        var lean = first.Sum() / (2 * Math.PI) * Leans * (90 / _input.Belts);
        var most = Math.Min(LeansAtMost, 90 / _input.Belts / 4);
        lean /= Math.Sqrt(1 + (lean / most * (lean / most)));
        Array.Clear(second);
        Array.Clear(first);
        EachRow((cell, row, area) =>
        {
            var north = Latitude.Span[cell] * area;
            first[row] += cosine.Span[cell] * north;
            second[row] += sine.Span[cell] * north;
        });
        Midsummer = DetMath.Atan2(second.Sum(), first.Sum());
        for (var season = 0; season < Seasons; season++)
        {
            var (cos, sin) = (DetMath.Cos(PhaseOf(season)), DetMath.Sin(PhaseOf(season)));
            Array.Fill(first, double.MinValue);
            EachRow((cell, row, _) => first[row] = Math.Max(first[row], At(cell)));
            var warmest = first.Max();
            Array.Clear(first);
            Array.Clear(second);
            EachRow((cell, row, area) =>
            {
                var weight = DetMath.Exp((At(cell) - warmest) / WarmestWithin) * area;
                first[row] += weight;
                second[row] += weight * Latitude.Span[cell];
            });
            _meeting[season] = (second.Sum() / first.Sum() * (180 / Math.PI) * Follows) + lean;

            double At(int cell) => mean.Span[cell] + (cosine.Span[cell] * cos) + (sine.Span[cell] * sin);
        }

        void EachRow(Action<int, int, double> visit) => context.For(rows, Math.Max(1, 2048 / grid.Size), (from, to) =>
        {
            for (var row = from; row < to; row++)
            {
                for (var cell = row * grid.Size; cell < (row + 1) * grid.Size; cell++)
                {
                    visit(cell, row, grid.Area(cell) * (1.0 / (1L << 40)));
                }
            }
        });
    }

    /// <summary>1 for a cell of sea, 0 for land.</summary>
    public Memory<float> Sea { get; }

    /// <summary>How much of the body is sea.</summary>
    public double SeaShare { get; }

    /// <summary>Each cell's latitude, in radians.</summary>
    public Memory<float> Latitude { get; }

    /// <summary>Where the sea is cool, under trades at their strongest.</summary>
    public CoolSeas Cool { get; }

    /// <summary>The seas' outline, smoothed.</summary>
    public SphereWaves Waves { get; }

    /// <summary>The year's phase when the north is warmest, as <see cref="BodyClimate.SeasonAt"/> counts it.</summary>
    public double Midsummer { get; }

    /// <summary>The year's phase of one of the <see cref="Seasons"/>: from the north's midsummer on, so that a year that starts
    /// at another day has the same rain.</summary>
    public double PhaseOf(int season) => Midsummer + (season * (2 * Math.PI / Seasons));

    /// <summary>The winds of a time of year, by latitude.</summary>
    public WindBelts Belts(int season)
    {
        // How many belts there are: an odd number and the next one, by shares.
        var fewer = Math.Min(5, (2 * (int)((_input.Belts - 1) / 2)) + 1);
        var between = (_input.Belts - fewer) / 2;
        between = between * between * (3 - (2 * between));
        var belts = new WindBelts(_input.Radius);
        for (var k = 0; k <= WindBelts.Steps; k++)
        {
            var latitude = ((double)k / WindBelts.Steps * 180) - 90;
            Add(belts, k, latitude, _meeting[season], fewer, 1 - between);
            Add(belts, k, latitude, _meeting[season], fewer + 2, between);
        }

        return belts;
    }

    /// <summary>The wind at a place, in m/s.</summary>
    /// <param name="belts">From <see cref="Belts"/>.</param>
    /// <param name="place">A unit direction.</param>
    public (double Eastward, double Northward) At(WindBelts belts, double3 place)
    {
        var across = Math.Max(1e-6, Math.Sqrt((place.X * place.X) + (place.Y * place.Y)));
        var north = new double3(-place.Z * place.X / across, -place.Z * place.Y / across, across);
        var waves = Waves.Sample(place, out var eastward);
        var further = Waves.Sample((place + (north * Beside)) * (1 / Math.Sqrt(1 + (Beside * Beside))), out _);
        var latitude = DetMath.Asin(place.Z);
        var here = WindBelts.Position(latitude);
        var slope = ((WindBelts.Read(belts.Swirl, WindBelts.Position(latitude + Beside)) * further) - (WindBelts.Read(belts.Swirl, here) * waves)) / Beside;
        return (WindBelts.Read(belts.Eastward, here) - (slope / belts.Metres), WindBelts.Read(belts.Northward, here) + (WindBelts.Read(belts.Swirl, here) * eastward / (across * belts.Metres)));
    }

    // From cells of 1.4 degrees, which is fine enough for waves of 30.
    private static SphereWaves WavesOf(BodyGrid grid, ReadOnlyMemory<float> sea, GenContext context)
    {
        if (grid.Size <= 64)
        {
            return new SphereWaves(grid, sea, context);
        }

        var coarse = BodyGrid.Whole(64);
        var step = grid.Size / coarse.Size;
        var share = context.Rent<float>(coarse.Count);
        context.For(coarse.Count, 512, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                var (face, x, y) = coarse.Place(cell);
                var wet = 0f;
                for (var k = 0; k < step * step; k++)
                {
                    wet += sea.Span[BodyGrid.Number(face, (x * step) + (k % step), (y * step) + (k / step), grid.Size)];
                }

                share.Span[cell] = wet / (step * step);
            }
        });
        return new SphereWaves(coarse, share, context);
    }

    private void Add(WindBelts to, int k, double latitude, double meeting, int count, double share)
    {
        var width = 90.0 / count;
        var summer = meeting >= 0 ? 1 : -1;
        var (at, meets) = (latitude * summer, Math.Min(Math.Abs(meeting), 80));

        // How far away the trades meet, in degrees of a body whose belts all have their full width. On the summer side they are
        // squeezed. On the other only the first is stretched: beyond it the belts lie as if the trades met at the equator.
        var isSummer = at >= meets;
        var away = isSummer ? (at - meets) * 90 / (90 - meets) : at >= -width ? width * (meets - at) / (meets + width) : -at;
        var belt = Math.Min((int)(away / width), count - 1);
        var wave = DetMath.Sin(Math.PI * away / width);
        var outwards = isSummer ? summer : -summer;
        to.Eastward[k] -= share * (belt % 2 == 1 ? Westerlies : Easterlies) * wave;
        to.Northward[k] -= share * (belt == 0 ? TradesInward : belt == 1 ? WesterliesOutward : BeyondInward) * wave * outwards;
        to.Mixing[k] += share * Mixed;

        // A body with one belt turns too slowly for all of this.
        if (count > 1)
        {
            to.Trades[k] += belt == 0 ? share * wave : 0;
            var equator = latitude / (width * EquatorWidth);
            to.Equator[k] += share * DetMath.Exp(-equator * equator);
            var ring = DetMath.Sin(Math.PI * Math.Min(1, Math.Abs(latitude) / RoundUpTo));
            to.Swirl[k] += share * Round * _input.Radius * Math.Sign(latitude) * ring * ring;
            var storms = ((Math.Abs(latitude - (meeting / 2)) / width) - StormsAt) / StormsReach;
            to.Mixing[k] += share * MixedByStorms * DetMath.Exp(-storms * storms);
        }
    }
}

/// <summary>The winds of one time of year, tabled by latitude.</summary>
[Deterministic]
internal sealed class WindBelts(double radius)
{
    /// <summary>Steps from pole to pole.</summary>
    public const int Steps = 2048;

    /// <summary>The body's radius in metres, as far as it counts here.</summary>
    public double Metres { get; } = radius * 6_371_000;

    /// <summary>The belts' wind to the east, m/s.</summary>
    public double[] Eastward { get; } = new double[Steps + 1];

    /// <summary>The belts' wind to the north, m/s.</summary>
    public double[] Northward { get; } = new double[Steps + 1];

    /// <summary>How strong the trades are, from 0 to 1.</summary>
    public double[] Trades { get; } = new double[Steps + 1];

    /// <summary>How cool the sea can be along the equator, where the trades of both sides pull it apart.</summary>
    public double[] Equator { get; } = new double[Steps + 1];

    /// <summary>What storms mix, m²/s.</summary>
    public double[] Mixing { get; } = new double[Steps + 1];

    /// <summary>Times the sea's waves, the stream function of the air round highs and lows, m²/s.</summary>
    public double[] Swirl { get; } = new double[Steps + 1];

    /// <summary>Where a latitude in radians lies in the tables.</summary>
    public static double Position(double latitude) => Math.Clamp((latitude * (Steps / Math.PI)) + (Steps / 2.0), 0, Steps);

    /// <summary>A table's value at a <see cref="Position"/>.</summary>
    public static double Read(double[] table, double position)
    {
        var k = Math.Min((int)position, Steps - 1);
        return table[k] + ((position - k) * (table[k + 1] - table[k]));
    }
}
