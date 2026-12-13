using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Stars;

namespace CaelithasEngine.Universe.Galaxy;

/// <summary>
/// The Stellar Population split by how bright a star can look: the Star Tiers. Brighter Tiers are generated in larger
/// Sector Blocks, so a sky query reaches a luminous giant 5,000 light-years away without visiting every Sector between.
/// </summary>
/// <remarks>
/// <para>
/// A star of the population is a point <c>(u_m, u_a)</c> of the unit square: its initial mass is
/// <see cref="StellarPopulation.InitialMass"/> of <c>u_m</c> and its age <c>u_a · </c><see cref="StellarPopulation.FormationSpan"/>.
/// The square is cut into rectangles: slices of 2% in mass, each split in age where it is all main sequence, where
/// giants are (with main-sequence stars and remnants either side of them), and where every star is dead. A rectangle's
/// brightest possible star, in solar visual luminosities (<see cref="Photometry"/>), puts it in a Tier: Tier 0 up to
/// <see cref="BaseLuminosity"/>, then Tier <c>t</c> up to <c>BaseLuminosity · 2^t</c>. Every rectangle is in exactly one
/// Tier, so the Tiers together are the population, and a star drawn uniformly from a Tier's rectangles is a draw from
/// the population given that Tier: no rejection, and the same star <see cref="StellarPopulation.AtAge"/> gives.
/// </para>
/// <para>
/// Tier <c>t</c>'s stars are scattered by Sector Block of <c>2^</c><see cref="BlockLevel"/> Sectors on an edge, about a
/// third of the distance its brightest star stays brighter than magnitude 6.5. A Star Id's index holds the Tier in its
/// top bits and the star's number in its Sector Block in the low <see cref="IndexBits"/> (<see cref="GalaxyGenerator"/>).
/// The table is built once, from <see cref="DetMath"/>, so every machine has the same Tiers; changing it changes every
/// Galaxy, so it is part of <see cref="GalaxyGenerator"/>'s Version.
/// </para>
/// </remarks>
[Deterministic]
public static class StarTiers
{
    /// <summary>The brightest Tier 0 star, in solar visual luminosities: it is brighter than magnitude 6.5 within 23 light-years.</summary>
    public const double BaseLuminosity = 0.1;

    /// <summary>The bits of a Star Id's index that number a star within its Sector Block; the Tier is above them.</summary>
    public const int IndexBits = 24;

    /// <summary>The most stars of one Tier a Sector Block holds.</summary>
    public const int MaxStarsPerBlock = 1 << IndexBits;

    /// <summary>The largest Sector Block: 2^10 Sectors, 8,192 light-years, on an edge.</summary>
    public const int MaxBlockLevel = 10;

    // Each Tier's Sector Block edge is 2^((t + LevelOffset) / 2) Sectors: its magnitude-6.5 reach is 3 to 4 edges.
    private const int LevelOffset = 0;

    // The mass slices are at most 2% wide, with breaks where a star's fate changes.
    private const double MassStep = 1.02;

    // Within a rectangle, light and lifetime are interpolated in u_m; a star whose age is within this share of a stage
    // boundary takes the exact path instead. The build checks the interpolation is four times better.
    private const double StageMargin = 1e-3;

    // How far, in dex, an interpolated main-sequence light or temperature may be from the exact one: 0.5%.
    private const double LightTolerance = 0.002;

    private const double Log10Of2 = 0.301_029_995_663_981_2;

    private static readonly double LogBase = Photometry.Log10(BaseLuminosity);
    private static readonly double LogGiantFloor = Photometry.Log10(50);
    private static readonly double GiantVisual = 0.4 * (Photometry.BolometricCorrection(4_600) - (Photometry.SolarBolometricMagnitude - Photometry.SolarVisualMagnitude));
    private static readonly double SupergiantVisual = 0.4 * (Photometry.BolometricCorrection(3_800) - (Photometry.SolarBolometricMagnitude - Photometry.SolarVisualMagnitude));
    private static readonly double LogGiantTemperature = Photometry.Log10(4_600);
    private static readonly double LogSupergiantTemperature = Photometry.Log10(3_800);

    private static readonly TierRect[] Rects;
    private static readonly int[] Starts;
    private static readonly double[] Shares;
    private static readonly double[] MaxLogLight;

    static StarTiers()
    {
        var rects = new List<TierRect>();
        // Slices break where a star's fate changes and at the kinks of its light: the main sequence's blends, and where
        // its temperature crosses the bolometric correction's clamp and pieces. So each slice interpolates a smooth piece.
        var knots = new List<double> { 0.08, 0.5, 8, 20, 150 };
        knots.AddRange(MainSequence.Kinks());
        foreach (var temperature in (ReadOnlySpan<double>)[Photometry.MinTemperature, DetMath.Exp(3.70 * Photometry.Ln10), DetMath.Exp(3.90 * Photometry.Ln10), Photometry.MaxTemperature])
        {
            knots.Add(MassAt(temperature));
        }

        knots.Sort();
        for (var k = 0; k + 1 < knots.Count; k++)
        {
            var steps = (int)Math.Ceiling(DetMath.Log(knots[k + 1] / knots[k]) / DetMath.Log(MassStep));
            var ratio = DetMath.Log(knots[k + 1] / knots[k]) / steps;
            for (var i = 0; i < steps; i++)
            {
                var m0 = i == 0 ? knots[k] : knots[k] * DetMath.Exp(i * ratio);
                var m1 = i + 1 == steps ? knots[k + 1] : knots[k] * DetMath.Exp((i + 1) * ratio);
                AddSlice(rects, m0 * Star.SolarMass, m1 * Star.SolarMass);
            }
        }

        // Order by Tier, keeping the build order inside each, and give every rectangle its running share.
        var tiers = 0;
        foreach (var rect in rects)
        {
            tiers = Math.Max(tiers, TierOf(rect.LogLightMax) + 1);
        }

        Rects = new TierRect[rects.Count];
        Starts = new int[tiers + 1];
        Shares = new double[tiers];
        MaxLogLight = new double[tiers];
        var next = 0;
        for (var t = 0; t < tiers; t++)
        {
            Starts[t] = next;
            MaxLogLight[t] = double.NegativeInfinity;
            foreach (var rect in rects)
            {
                if (TierOf(rect.LogLightMax) == t)
                {
                    Shares[t] += rect.Area;
                    MaxLogLight[t] = Math.Max(MaxLogLight[t], rect.LogLightMax);
                    Rects[next++] = rect with { Cumulative = Shares[t] };
                }
            }
        }

        Starts[tiers] = next;
    }

    /// <summary>The number of Tiers.</summary>
    public static int Count => Shares.Length;

    /// <summary>The share of the population in Tier <paramref name="tier"/>; the shares add up to 1.</summary>
    public static double Share(int tier) => Shares[Check(tier)];

    /// <summary>Tier <paramref name="tier"/>'s Sector Blocks are <c>2^level</c> Sectors on an edge.</summary>
    public static int BlockLevel(int tier) => Math.Min((Check(tier) + LevelOffset) / 2, MaxBlockLevel);

    /// <summary>The brightest star Tier <paramref name="tier"/> holds, in solar visual luminosities.</summary>
    public static double MaxVisualLuminosity(int tier) => DetMath.Exp(MaxLogLight[Check(tier)] * Photometry.Ln10);

    /// <summary>The star a Seed gives in Tier <paramref name="tier"/>: the same star <see cref="StellarPopulation.AtAge"/> gives at that mass and age.</summary>
    /// <param name="seed">The star's Seed, from its Star Id (<see cref="Systems.StarId.SeedIn"/>).</param>
    /// <param name="tier">From 0 to <see cref="Count"/> − 1.</param>
    /// <exception cref="ArgumentOutOfRangeException">The Tier does not exist.</exception>
    public static Star Sample(Seed seed, int tier)
    {
        ref readonly var rect = ref Rects[Pick(seed, Check(tier))];
        return Exact(rect, seed.At(1).ToUnitDouble(), seed.At(2).ToUnitDouble());
    }

    internal static double LogMaxLight(int tier) => MaxLogLight[tier];

    // The rectangle a star's Seed picks within its Tier, by share.
    internal static int Pick(Seed seed, int tier)
    {
        var target = seed.At(0).ToUnitDouble() * Shares[tier];
        int lo = Starts[tier], hi = Starts[tier + 1] - 1;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (Rects[mid].Cumulative > target)
            {
                hi = mid;
            }
            else
            {
                lo = mid + 1;
            }
        }

        return lo;
    }

    internal static int RectCount => Rects.Length;

    internal static ref readonly TierRect Rect(int index) => ref Rects[index];

    /// <summary>
    /// The light of the star a Seed gives in rectangle <paramref name="index"/>: log10 of its visual luminosity in solar
    /// units and log10 of its temperature. Interpolated quadratically within the rectangle for main-sequence stars and
    /// giants, to 0.002 dex (0.5%), checked at every slice's quarter points when the Tiers are built; exact near a stage
    /// boundary and for dead stars. A dark remnant is <see cref="double.NegativeInfinity"/>.
    /// </summary>
    internal static void Light(int index, Seed seed, out double logLight, out double logTemperature) =>
        Light(index, seed.At(1).ToUnitDouble(), seed.At(2).ToUnitDouble(), out logLight, out logTemperature);

    // The same, at fractions f of the rectangle's mass range and x of its age range.
    internal static void Light(int index, double f, double x, out double logLight, out double logTemperature)
    {
        ref readonly var r = ref Rects[index];
        var stage = StarStage.MainSequence;
        if ((r.Kinds & ~TierRect.MainSequence) != 0)
        {
            var age = r.A0 + ((r.A1 - r.A0) * x);
            var life = DetMath.Exp(Lerp(r.LnLife0, r.LnLife1, f));
            var giantEnd = life * (1 + StellarPopulation.GiantShare);
            stage = age < life * (1 - StageMargin) ? StarStage.MainSequence
                : age >= life * (1 + StageMargin) && age < giantEnd * (1 - StageMargin) ? StarStage.Giant
                : StarStage.Remnant; // dead or close to a boundary: exact
        }

        if (stage == StarStage.Remnant)
        {
            var star = Exact(r, f, x);
            logLight = VisualLog(star);
            logTemperature = star.Temperature > 0 ? Photometry.Log10(star.Temperature) : 0;
            return;
        }

        if (stage == StarStage.MainSequence)
        {
            logLight = Quadratic(r.LogVisual0, r.LogVisualMid, r.LogVisual1, f);
            logTemperature = Quadratic(r.LogTemperature0, r.LogTemperatureMid, r.LogTemperature1, f);
            return;
        }

        var bolometric = Math.Max(LogGiantFloor, Log10Of2 + Quadratic(r.LogBolometric0, r.LogBolometricMid, r.LogBolometric1, f));
        logLight = bolometric + (r.Supergiant ? SupergiantVisual : GiantVisual);
        logTemperature = r.Supergiant ? LogSupergiantTemperature : LogGiantTemperature;
    }

    // log10 of a star's visual luminosity in solar units; −∞ when dark.
    internal static double VisualLog(in Star star) => star.Luminosity > 0
        ? -0.4 * (Photometry.AbsoluteVisualMagnitude(star.Luminosity, star.Temperature) - Photometry.SolarVisualMagnitude)
        : double.NegativeInfinity;

    // The star at fractions f of the rectangle's mass range and x of its age range.
    private static Star Exact(in TierRect r, double f, double x) =>
        StellarPopulation.AtAge(StellarPopulation.InitialMass(r.U0 + ((r.U1 - r.U0) * f)), (r.A0 + ((r.A1 - r.A0) * x)) * StellarPopulation.FormationSpan);

    private static int TierOf(double logLight) =>
        logLight <= LogBase ? 0 : (int)Math.Ceiling((logLight - LogBase) / Log10Of2);

    private static int Check(int tier)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tier);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(tier, Shares.Length);
        return tier;
    }

    private static double Lerp(double a, double b, double f) => a + ((b - a) * f);

    // The main-sequence mass, in solar masses, of a temperature, by bisection in log mass.
    private static double MassAt(double temperature)
    {
        double lo = DetMath.Log(0.08), hi = DetMath.Log(150);
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            if (MainSequence.Of(DetMath.Exp(mid) * Star.SolarMass).Temperature < temperature)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return DetMath.Exp((lo + hi) / 2);
    }

    // The parabola through (0, a), (½, mid) and (1, b).
    private static double Quadratic(double a, double mid, double b, double f) =>
        a + (f * ((4 * mid) - (3 * a) - b)) + (f * f * 2 * (a + b - (2 * mid)));

    // One mass slice: all main sequence while every star in it is younger than its life, the giants' band, then dead.
    private static void AddSlice(List<TierRect> rects, double m0, double m1)
    {
        var u0 = m0 <= MainSequence.MinMass ? 0 : StellarPopulation.MassQuantile(m0);
        var u1 = m1 >= MainSequence.MaxMass ? 1 : StellarPopulation.MassQuantile(m1);
        var span = StellarPopulation.FormationSpan;
        var lifeShort = MainSequence.Lifetime(m1) / span;
        var lifeLong = MainSequence.Lifetime(m0) / span;
        var a1 = Math.Min(1, lifeShort * (1 - 1e-9));
        var a2 = Math.Min(1, lifeLong * (1 + StellarPopulation.GiantShare) * (1 + 1e-9));

        // Just inside the slice: the bolometric correction jumps at 5,012 K, where a slice may end.
        var low = MainSequence.Of(m0 * (1 + 1e-9));
        var high = MainSequence.Of(m1 * (1 - 1e-9));
        var middle = MainSequence.Of(StellarPopulation.InitialMass((u0 + u1) / 2));
        var template = new TierRect
        {
            U0 = u0,
            U1 = u1,
            LogVisual0 = VisualLog(low),
            LogVisual1 = VisualLog(high),
            LogVisualMid = VisualLog(middle),
            LogBolometric0 = Photometry.Log10(low.Luminosity / Star.SolarLuminosity),
            LogBolometric1 = Photometry.Log10(high.Luminosity / Star.SolarLuminosity),
            LogBolometricMid = Photometry.Log10(middle.Luminosity / Star.SolarLuminosity),
            LogTemperature0 = Photometry.Log10(low.Temperature),
            LogTemperature1 = Photometry.Log10(high.Temperature),
            LogTemperatureMid = Photometry.Log10(middle.Temperature),
            LnLife0 = DetMath.Log(lifeLong),
            LnLife1 = DetMath.Log(lifeShort),
            Supergiant = m0 >= 8 * Star.SolarMass,
        };

        CheckLight(template, m0, m1);
        if (a1 > 0)
        {
            rects.Add(Bounded(template, 0, a1, TierRect.MainSequence));
        }

        if (a2 > a1)
        {
            CheckInterpolation(template, m0, m1);
            rects.Add(Bounded(template, a1, a2, TierRect.MainSequence | TierRect.Giant | TierRect.Dead));
        }

        if (a2 < 1)
        {
            rects.Add(Bounded(template, a2, 1, TierRect.Dead));
        }
    }

    private static TierRect Bounded(TierRect r, double a0, double a1, byte kinds)
    {
        var max = double.NegativeInfinity;
        if ((kinds & TierRect.MainSequence) != 0)
        {
            var mid = VisualLog(MainSequence.Of(StellarPopulation.InitialMass((r.U0 + r.U1) / 2)));
            max = Math.Max(max, Math.Max(Math.Max(r.LogVisual0, r.LogVisual1), mid));
        }

        if ((kinds & TierRect.Giant) != 0)
        {
            var bolometric = Math.Max(LogGiantFloor, Log10Of2 + Math.Max(r.LogBolometric0, r.LogBolometric1));
            max = Math.Max(max, bolometric + (r.Supergiant ? SupergiantVisual : GiantVisual));
        }

        if ((kinds & TierRect.Dead) != 0)
        {
            // The youngest dead star of each end mass: a white dwarf fades from its first 10 Myr, a remnant is dark.
            foreach (var u in (ReadOnlySpan<double>)[r.U0, r.U1])
            {
                var mass = StellarPopulation.InitialMass(u);
                var dead = StellarPopulation.AtAge(mass, MainSequence.Lifetime(mass) * (1 + StellarPopulation.GiantShare) * (1 + 1e-9));
                max = Math.Max(max, VisualLog(dead));
            }
        }

        // 1% of headroom: twice the interpolation's tolerance, and a parabola's peak between its nodes.
        return r with { A0 = a0, A1 = a1, Kinds = kinds, Area = (r.U1 - r.U0) * (a1 - a0), LogLightMax = max + 0.0043 };
    }

    // At a slice's quarter points, the interpolated main-sequence light and temperature must match the exact ones.
    private static void CheckLight(in TierRect r, double m0, double m1)
    {
        foreach (var f in (ReadOnlySpan<double>)[0.25, 0.75])
        {
            var star = MainSequence.Of(StellarPopulation.InitialMass(r.U0 + ((r.U1 - r.U0) * f)));
            var light = Quadratic(r.LogVisual0, r.LogVisualMid, r.LogVisual1, f) - VisualLog(star);
            var temperature = Quadratic(r.LogTemperature0, r.LogTemperatureMid, r.LogTemperature1, f) - Photometry.Log10(star.Temperature);
            if (!(Math.Abs(light) <= LightTolerance && Math.Abs(temperature) <= LightTolerance))
            {
                throw new InvalidOperationException($"The Star Tier slice from {m0 / Star.SolarMass} to {m1 / Star.SolarMass} solar masses interpolates light {light} dex or temperature {temperature} dex off.");
            }
        }
    }

    // The lifetime at a slice's middle must match the interpolation to a quarter of the stage margin.
    private static void CheckInterpolation(in TierRect r, double m0, double m1)
    {
        var mid = StellarPopulation.InitialMass((r.U0 + r.U1) / 2);
        var exact = DetMath.Log(MainSequence.Lifetime(mid) / StellarPopulation.FormationSpan);
        if (Math.Abs(exact - Lerp(r.LnLife0, r.LnLife1, 0.5)) > StageMargin / 4)
        {
            throw new InvalidOperationException($"The Star Tier slice from {m0 / Star.SolarMass} to {m1 / Star.SolarMass} solar masses is too wide to interpolate lifetimes.");
        }
    }
}

/// <summary>One rectangle of the population's unit square, in one Star Tier, with what the sky needs to light its stars fast.</summary>
[Deterministic]
internal readonly record struct TierRect
{
    public const byte MainSequence = 1;
    public const byte Giant = 2;
    public const byte Dead = 4;

    public double U0 { get; init; }

    public double U1 { get; init; }

    public double A0 { get; init; }

    public double A1 { get; init; }

    public double Area { get; init; }

    public double Cumulative { get; init; }

    public byte Kinds { get; init; }

    public bool Supergiant { get; init; }

    public double LogLightMax { get; init; }

    public double LogVisual0 { get; init; }

    public double LogVisual1 { get; init; }

    public double LogVisualMid { get; init; }

    public double LogBolometric0 { get; init; }

    public double LogBolometric1 { get; init; }

    public double LogBolometricMid { get; init; }

    public double LogTemperature0 { get; init; }

    public double LogTemperature1 { get; init; }

    public double LogTemperatureMid { get; init; }

    public double LnLife0 { get; init; }

    public double LnLife1 { get; init; }
}
