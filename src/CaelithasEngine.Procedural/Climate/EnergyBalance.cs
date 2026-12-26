using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Rails;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>What the balance of heat depends on besides where land lies.</summary>
/// <param name="Light">The star's light at the orbit's mean distance, in W/m².</param>
/// <param name="Eccentricity">Of the orbit around the star.</param>
/// <param name="Tilt">Between the pole and the orbit's normal, in radians.</param>
/// <param name="Midsummer">The angle on the orbit from periapsis to the north's midsummer, in radians.</param>
/// <param name="Year">In seconds.</param>
/// <param name="Air">Mass of air over a square metre, Earth's = 1.</param>
/// <param name="Greenhouse">How many times over the air absorbs what the ground radiates: the optical depth of grey air.</param>
/// <param name="Transport">How well the air carries heat between latitudes, Earth's = 1.</param>
/// <param name="HasWater">Whether there is anything to freeze.</param>
/// <param name="Mean">The yearly mean asked for, in kelvin; null for what the light and the air give.</param>
/// <param name="SeaBelow">How much warmer it is down at the sea than on the mean ground, in kelvin: much on a body that is mostly
/// land.</param>
internal readonly record struct BalanceInput(
    double Light, double Eccentricity, double Tilt, double Midsummer, double Year, double Air, double Greenhouse, double Transport, bool HasWater, double? Mean,
    double SeaBelow = 0);

/// <summary>A year's temperatures by latitude, over land and over sea, all at the height of the mean ground.</summary>
/// <remarks>
/// <para>
/// A seasonal balance of heat in bands of equal area, after North and Coakley 1979: the ground keeps sunlight, radiates
/// through the air, stores heat, little on land and much at sea, exchanges it between the two, and gets some from the bands
/// beside it. Their straight line for what is lost to space holds near Earth's temperatures only; here it is grey air's
/// <c>T⁴</c>, which holds from airless rock to a hothouse.
/// </para>
/// <para>
/// A mean that is asked for is met by giving the air whatever greenhouse it takes. So a frozen and a warm state under the same
/// light, which ice makes possible, don't compete: each has its own mean. Ice is then settled before the seasons and stays: over
/// a long year it could otherwise grow or melt past any correction.
/// </para>
/// <para>Serial, with fixed counts of bands, steps and years: the bits depend on the input alone.</para>
/// </remarks>
[Deterministic]
internal sealed class EnergyBalance
{
    /// <summary>Bands from the south pole to the north pole, even in the sine of the latitude.</summary>
    public const int Bands = 90;

    private const int Steps = 120;

    // First without seasons and with next to nothing stored, so that a year of any length starts from where it will settle.
    private const int Passes = 40;
    private const int Years = 8;
    private const double StefanBoltzmann = 5.670_374_419e-8;
    private const double JulianYear = 365.25 * 86_400;

    // W/m² for each kelvin, times years: land with the air above it, and 75 m of sea.
    private const double SoilStore = 0.05 * JulianYear;
    private const double AirStore = 0.40 * JulianYear;
    private const double SeaStore = 9.8 * JulianYear;
    private const double IceStore = 2.0 * JulianYear;
    private const double Exchange = 3.0;

    // Half of what crosses the middle latitudes in North's balance: grey air's loss is steeper than his line. Twice as much near
    // the equator, where the Hadley cells carry it.
    private const double Carried = 0.38;

    // What comes up from inside, as on Earth: all there is without a star.
    private const double FromWithin = 0.09;

    // Below this share land, or sea, is a few islands, or ponds, and follows the rest.
    private const double LeastShare = 0.02;

    private readonly double[] _light = new double[Bands * Steps];

    /// <summary>The yearly means over land, by band, in kelvin.</summary>
    public double[] Land { get; } = new double[Bands];

    /// <summary>The yearly means over sea.</summary>
    public double[] Sea { get; } = new double[Bands];

    /// <summary>The part of land's yearly swing that goes with the cosine of the year's phase, counted from periapsis.</summary>
    public double[] LandCosine { get; } = new double[Bands];

    /// <summary>The part that goes with its sine.</summary>
    public double[] LandSine { get; } = new double[Bands];

    /// <summary>As <see cref="LandCosine"/>, over sea.</summary>
    public double[] SeaCosine { get; } = new double[Bands];

    /// <summary>As <see cref="LandSine"/>, over sea.</summary>
    public double[] SeaSine { get; } = new double[Bands];

    /// <summary>The light that falls on the body over a year, in W/m² of its whole surface.</summary>
    public double MeanLight { get; private set; }

    /// <summary>The yearly mean of the whole body, in kelvin.</summary>
    public double Mean { get; private set; }

    /// <summary>Works out a year.</summary>
    /// <param name="input">The orbit and the air.</param>
    /// <param name="landShare">How much of each band is land.</param>
    /// <param name="context">For the pause points.</param>
    public static EnergyBalance Solve(in BalanceInput input, ReadOnlySpan<double> landShare, GenContext context)
    {
        var balance = new EnergyBalance();
        balance.FillLight(input);
        balance.Run(input, landShare, context);
        return balance;
    }

    /// <summary>The sine of the latitude at a band's middle.</summary>
    public static double Middle(int band) => -1 + ((band + 0.5) * (2.0 / Bands));

    /// <summary>A field between the bands' middles.</summary>
    /// <param name="field">One value a band.</param>
    /// <param name="sine">The sine of the latitude.</param>
    public static double At(ReadOnlySpan<double> field, double sine)
    {
        var x = Math.Clamp(((sine + 1) * (Bands / 2.0)) - 0.5, 0, Bands - 1);
        var band = Math.Min(Bands - 2, (int)x);
        return field[band] + ((x - band) * (field[band + 1] - field[band]));
    }

    // A day's mean of the sun's height, times π, from the sines of the latitude and of the sun's own.
    private static double DayMean(double sinLatitude, double sinSun)
    {
        var a = sinLatitude * sinSun;
        var b = Math.Sqrt(Math.Max(0, (1 - (sinLatitude * sinLatitude)) * (1 - (sinSun * sinSun))));
        if (a >= b)
        {
            return Math.PI * a; // it never sets
        }

        if (a <= -b)
        {
            return 0; // it never rises
        }

        var cosSunset = -a / b;
        var sinSunset = Math.Sqrt(1 - (cosSunset * cosSunset));
        return (DetMath.Atan2(sinSunset, cosSunset) * a) + (b * sinSunset);
    }

    private static double Fourth(double t) => t * t * (t * t);

    private static double FourthRoot(double t) => Math.Sqrt(Math.Sqrt(Math.Max(0, t)));

    /// <summary>What there is of an atmosphere's effects, from 0 without air to 1 with Earth's.</summary>
    /// <param name="air">Its mass over a square metre, Earth's = 1.</param>
    public static double Cover(double air) => Math.Min(1, 1.1 * air / (air + 0.1));

    // What is kept of the light: North's values under Earth's air and clouds, less of it towards the poles, but not on a body
    // tilted so far that the sun stands high there. Darker where bare rock lies open, bright where water freezes.
    private static double Kept(double sine, double ice, double cover, double slant)
    {
        var open = 0.88 + (cover * (0.70 - (0.08 * slant * ((1.5 * sine * sine) - 0.5)) - 0.88));
        return open + (ice * (0.38 - open));
    }

    // The share of snow and ice: none from 3 °C up, all from −7 °C down.
    private static double IceAt(double temperature)
    {
        var cold = Math.Clamp((276 - temperature) / 10, 0, 1);
        return cold * cold * (3 - (2 * cold));
    }

    // Steps are even in time, so slow where the body is far from its star.
    private void FillLight(in BalanceInput input)
    {
        var (e, sinTilt) = (input.Eccentricity, DetMath.Sin(input.Tilt));
        var (cosMidsummer, sinMidsummer) = (DetMath.Cos(input.Midsummer), DetMath.Sin(input.Midsummer));
        var sum = 0.0;
        for (var step = 0; step < Steps; step++)
        {
            var anomaly = KeplerSolver.Solve(2 * Math.PI * (step + 0.5) / Steps, e);
            var near = 1 / (1 - (e * DetMath.Cos(anomaly)));
            var cosTrue = (DetMath.Cos(anomaly) - e) * near;
            var sinTrue = Math.Sqrt((1 - e) * (1 + e)) * DetMath.Sin(anomaly) * near;
            var sinSun = sinTilt * ((cosTrue * cosMidsummer) + (sinTrue * sinMidsummer));
            for (var band = 0; band < Bands; band++)
            {
                var light = input.Light / Math.PI * near * near * DayMean(Middle(band), sinSun);
                _light[(step * Bands) + band] = light;
                sum += light;
            }
        }

        MeanLight = sum / (Bands * Steps);
    }

    private void Run(in BalanceInput input, ReadOnlySpan<double> landShare, GenContext context)
    {
        Span<double> yearly = stackalloc double[Bands];
        yearly.Clear();
        for (var k = 0; k < _light.Length; k++)
        {
            yearly[k % Bands] += _light[k] / Steps;
        }

        // From each latitude's own balance, mixed with the body's, without ice: the warm one of the two states ice allows.
        var state = new State(input, landShare, stackalloc double[Bands * 4]);
        var start = FourthRoot(MeanLight * 0.7 / state.Loss);
        for (var band = 0; band < Bands; band++)
        {
            state.Land[band] = state.Sea[band] = Math.Max(3, 0.5 * (start + FourthRoot(yearly[band] * 0.7 / state.Loss)));
        }

        for (var pass = 0; pass < Passes; pass++)
        {
            state.Advance(yearly, input.Year);
            state.Settle(input.Mean);
        }

        state.HoldsIce = input.Mean.HasValue;
        context.PausePoint();
        for (var year = 0; year < Years; year++)
        {
            for (var step = 0; step < Steps; step++)
            {
                state.Advance(_light.AsSpan(step * Bands, Bands), input.Year / Steps, isSeasonal: true);
                if (year == Years - 1)
                {
                    Note(step, state.Land, state.Sea);
                }
            }

            Mean = state.Settle(input.Mean, moves: year < Years - 1);
        }
    }

    private void Note(int step, ReadOnlySpan<double> land, ReadOnlySpan<double> sea)
    {
        var (cos, sin) = (DetMath.Cos(2 * Math.PI * (step + 0.5) / Steps) * 2 / Steps, DetMath.Sin(2 * Math.PI * (step + 0.5) / Steps) * 2 / Steps);
        for (var band = 0; band < Bands; band++)
        {
            Land[band] += land[band] / Steps;
            LandCosine[band] += land[band] * cos;
            LandSine[band] += land[band] * sin;
            Sea[band] += sea[band] / Steps;
            SeaCosine[band] += sea[band] * cos;
            SeaSine[band] += sea[band] * sin;
        }
    }

    /// <summary>The temperatures now, and what they gained and lost since they were last settled.</summary>
    private ref struct State
    {
        private readonly BalanceInput _input;
        private readonly ReadOnlySpan<double> _landShare;
        private readonly double _cover;
        private readonly double _slant;
        private readonly Span<double> _landIce;
        private readonly Span<double> _seaIce;
        private double _kept;
        private double _lost;
        private double _sum;
        private int _steps;

        public State(in BalanceInput input, ReadOnlySpan<double> landShare, Span<double> room)
        {
            _input = input;
            _landShare = landShare;
            room.Clear();
            Land = room[..Bands];
            Sea = room.Slice(Bands, Bands);
            _landIce = room.Slice(2 * Bands, Bands);
            _seaIce = room[(3 * Bands)..];
            Loss = StefanBoltzmann / (1 + (0.75 * input.Greenhouse));
            _cover = Cover(input.Air);
            var tilt = Math.Min(input.Tilt, Math.PI - input.Tilt) * 180 / Math.PI;
            _slant = Math.Clamp((55 - tilt) / (55 - 23.5), 0, 1);
        }

        public Span<double> Land { get; }

        public Span<double> Sea { get; }

        /// <summary>Whether ice stays as it is now.</summary>
        public bool HoldsIce { get; set; }

        /// <summary>What a square metre loses to space at 1 K; it goes with the fourth power.</summary>
        public double Loss { get; private set; }

        /// <summary>One step under this light, by band.</summary>
        public void Advance(ReadOnlySpan<double> light, double seconds, bool isSeasonal = false)
        {
            const double Width = 2.0 / Bands;
            Span<double> across = stackalloc double[Bands + 1];
            Span<double> ratio = stackalloc double[Bands];
            Span<double> air = stackalloc double[Bands];
            Span<Local> locals = stackalloc Local[Bands];
            across.Clear();
            for (var edge = 1; edge < Bands; edge++)
            {
                var sine = -1 + (edge * Width);
                var rest = 1 - (sine * sine);
                across[edge] = Carried * _input.Transport * (1 + Fourth(rest)) * rest / (Width * Width);
            }

            // The band's mean air, as its own balance and what the bands beside it give decide: one row of three, from south
            // to north and back.
            for (var band = 0; band < Bands; band++)
            {
                var (share, sine) = (_landShare[band], Middle(band));
                if (!HoldsIce && _input.HasWater)
                {
                    (_landIce[band], _seaIce[band]) = (IceAt(Land[band]), IceAt(Sea[band] + _input.SeaBelow));
                }

                var keptLand = FromWithin + (light[band] * Kept(sine, _landIce[band], _cover, _slant));
                var keptSea = FromWithin + (light[band] * Kept(sine, _seaIce[band], _cover, _slant));
                _kept += (share * keptLand) + ((1 - share) * keptSea);

                // Sea under ice stores little, as the ice shuts it off.
                var frozen = Math.Clamp((271 - _input.SeaBelow - Sea[band]) / 5, 0, 1);
                var stored = isSeasonal ? 1 : 1e-3;
                var landStore = stored * (SoilStore + (AirStore * _input.Air)) / seconds;
                var seaStore = stored * (SeaStore + (frozen * (IceStore - SeaStore)) + (AirStore * _input.Air)) / seconds;
                var local = new Local(share, landStore, seaStore, Exchange * _cover, Land[band], Sea[band], keptLand, keptSea, Loss);
                locals[band] = local;
                var (below, above) = (across[band], across[band + 1]);
                var (ratioBefore, airBefore) = band == 0 ? (0, 0) : (ratio[band - 1], air[band - 1]);
                var pivot = 1 / (1 + (local.Gain * (below + above)) - (local.Gain * below * ratioBefore));
                ratio[band] = local.Gain * above * pivot;
                air[band] = (local.Alone + (local.Gain * below * airBefore)) * pivot;
            }

            for (var band = Bands - 2; band >= 0; band--)
            {
                air[band] += ratio[band] * air[band + 1];
            }

            for (var band = 0; band < Bands; band++)
            {
                var given = (band == 0 ? 0 : across[band] * (air[band - 1] - air[band]))
                    + (band == Bands - 1 ? 0 : across[band + 1] * (air[band + 1] - air[band]));
                (Land[band], Sea[band]) = locals[band].With(given);
                var share = _landShare[band];
                _lost += locals[band].Lost(Land[band], Sea[band]);
                _sum += (share * Land[band]) + ((1 - share) * Sea[band]);
            }

            _steps++;
        }

        /// <summary>Gives the mean since the last time. The sea would need decades to settle, but what was gained and lost says
        /// where to: with a mean asked for the greenhouse gives way, otherwise the temperature.</summary>
        public double Settle(double? asked, bool moves = true)
        {
            var mean = _sum / (Bands * _steps);
            if (moves && _lost > 0)
            {
                var shift = asked is { } wanted ? wanted / mean : FourthRoot(_kept / _lost);
                if (asked is not null)
                {
                    Loss *= _kept / (_lost * Fourth(shift));
                }

                for (var band = 0; band < Bands; band++)
                {
                    Land[band] *= shift;
                    Sea[band] *= shift;
                }
            }

            (_kept, _lost, _sum, _steps) = (0, 0, 0, 0);
            return mean;
        }
    }

    /// <summary>A band's land and sea over one step, before the bands beside it give or take: two equations, solved for any
    /// heat from outside.</summary>
    private readonly struct Local
    {
        private readonly double _land;
        private readonly double _sea;
        private readonly double _landGain;
        private readonly double _seaGain;
        private readonly double _share;
        private readonly (double Slope, double Offset) _landLoss;
        private readonly (double Slope, double Offset) _seaLoss;

        public Local(
            double share, double landStore, double seaStore, double exchange, double land, double sea, double keptLand, double keptSea, double loss)
        {
            // Both sides give and take the same, also where one is only a sliver.
            var (toLand, toSea) = (exchange / Math.Max(share, LeastShare), exchange / Math.Max(1 - share, LeastShare));
            toLand *= Math.Min(1, (1 - share) / LeastShare);
            toSea *= Math.Min(1, share / LeastShare);
            (_share, _landLoss, _seaLoss) = (share, Radiates(land, keptLand, loss), Radiates(sea, keptSea, loss));
            var a = landStore + _landLoss.Slope + toLand;
            var b = seaStore + _seaLoss.Slope + toSea;
            var given = (landStore * land) + keptLand - _landLoss.Offset;
            var taken = (seaStore * sea) + keptSea - _seaLoss.Offset;
            var one = 1 / ((a * b) - (toLand * toSea));
            _land = ((given * b) + (toLand * taken)) * one;
            _sea = ((taken * a) + (toSea * given)) * one;
            _landGain = (b + toLand) * one;
            _seaGain = (a + toSea) * one;
            Alone = (share * _land) + ((1 - share) * _sea);
            Gain = (share * _landGain) + ((1 - share) * _seaGain);
        }

        /// <summary>The band's mean if nothing came from beside it.</summary>
        public double Alone { get; }

        /// <summary>How much each W/m² from there warms it.</summary>
        public double Gain { get; }

        public (double Land, double Sea) With(double given) => (_land + (_landGain * given), _sea + (_seaGain * given));

        /// <summary>What the step radiated, along the lines it was worked out with: so a year in balance has kept what it
        /// lost.</summary>
        public double Lost(double land, double sea) =>
            (_share * ((_landLoss.Slope * land) + _landLoss.Offset)) + ((1 - _share) * ((_seaLoss.Slope * sea) + _seaLoss.Offset));

        // The loss as a line through where it is now and where it would settle with this light. So a step of any length ends
        // between the two, also at dawn after a polar night, when the line that touches the curve would lead far past.
        private static (double Slope, double Offset) Radiates(double now, double kept, double loss)
        {
            var settled = FourthRoot(kept / loss);
            var slope = loss * (now + settled) * ((now * now) + (settled * settled));
            return (slope, (loss * Fourth(now)) - (slope * now));
        }
    }
}
