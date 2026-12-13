using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Universe.Galaxy;

/// <summary>What a Sky Object is: a star drawn as a point, or a glow tile holding the light of stars too faint to draw.</summary>
public enum SkyObjectKind : byte
{
    /// <summary>One star: a real one of the Galaxy, with its own Star System.</summary>
    Star,

    /// <summary>One texel of the glow cube map: the summed light of every star in it fainter than the magnitude limit.</summary>
    Glow,
}

/// <summary>One thing in a sky, in 16 bytes: where it is, how much light reaches the observer, and its colour.</summary>
/// <remarks>
/// Laid out for a GPU buffer: a <c>float3</c> then a <c>uint</c> holding <see cref="LogFlux"/> as a half float in the low
/// 16 bits, then <see cref="Colour"/>, then <see cref="Kind"/>.
/// </remarks>
/// <param name="Direction">The unit direction from the observer, along the Galaxy's axes.</param>
/// <param name="LogFlux">log10 of the illuminance it gives the observer outside any atmosphere, in lux, after dust.</param>
/// <param name="Colour">Its <see cref="BlackbodyColour"/> entry.</param>
/// <param name="Kind">A star or a glow tile.</param>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct SkyObject(float3 Direction, Half LogFlux, byte Colour, SkyObjectKind Kind);

/// <summary>What a sky shows, beyond the Galaxy's shape: per ADR 0023, a game may ask for more than physics gives.</summary>
/// <param name="MagnitudeLimit">The faintest star drawn as a point, in apparent visual magnitude: 6.5 is the naked eye's limit.</param>
/// <param name="GlowStrength">A multiplier on the glow's physical light; 1 is physical.</param>
public readonly record struct SkyParameters(double MagnitudeLimit, double GlowStrength)
{
    /// <summary>The naked eye's sky: stars to magnitude 6.5 and the physical glow.</summary>
    public static SkyParameters Physical => new(6.5, 1);
}

/// <summary>How many Sky Objects a query wrote.</summary>
/// <param name="Glow">Glow tiles, always <see cref="GalaxySky.GlowTileCount"/>, first in the output.</param>
/// <param name="Stars">Stars, after the glow tiles.</param>
/// <param name="Missed">Stars bright enough that did not fit; 0 when the output was large enough.</param>
public readonly record struct SkyCounts(int Glow, int Stars, int Missed);

/// <summary>A Galaxy's night sky from any point in it: its stars brighter than a magnitude limit, and the glow of the rest.</summary>
/// <remarks>
/// <para>
/// <b>Stars.</b> For each Star Tier, the query visits the Sector Blocks within the distance at which the Tier's
/// brightest star fades to the limit, draws their candidates exactly as <see cref="GalaxyGenerator"/> does, and keeps
/// the stars that beat the limit after distance and dust: the visual magnitude from the star's luminosity and
/// temperature (<see cref="Photometry"/>), and the extinction of a dust layer integrated along the line of sight
/// (<see cref="GalaxyShape.Extinction"/>). So every star drawn is a real star of the Galaxy, with a Star System to
/// visit, and its light is that star's to within 1%. Stars closer than <see cref="ExclusionRadius"/> are left out: the
/// observer's own star comes from Rails.
/// </para>
/// <para>
/// <b>Caches.</b> The brightest Tiers, a few thousand stars in all, are drawn for the whole Galaxy at construction. Each
/// fainter Tier keeps the stars that could beat the limit from anywhere within an eighth of its reach, and draws them
/// again only when the observer leaves that sphere or the limit changes. A query from near the last one only moves
/// the kept stars: a quarter of a millisecond for the physical sky, where drawing every Tier afresh takes about ten.
/// </para>
/// <para>
/// <b>Glow.</b> A cube map of <see cref="GlowFaceSize"/>² texels per face, in Vulkan's face order (+x, −x, +y, −y, +z,
/// −z) and texel layout. Each texel sums, along its centre ray, the density times the light of the stars too faint to be
/// drawn at that distance, dimmed by the dust so far: the Milky Way's band. It is recomputed when the observer has
/// moved more than <see cref="GlowRefreshDistance"/> or the limit changed, and costs a few milliseconds then.
/// </para>
/// <para>
/// The output holds the glow tiles first, then the stars, brightest Tier first. Fluxes are physical lux, scaled by
/// <see cref="SkyParameters.GlowStrength"/> for the glow (ADR 0023); slice 18 applies exposure. Owned by one thread,
/// for its caches. A query allocates nothing, once the caches have grown to the sky's size.
/// </para>
/// </remarks>
[Deterministic]
public sealed class GalaxySky
{
    /// <summary>Glow texels on a cube face's edge.</summary>
    public const int GlowFaceSize = 16;

    /// <summary>Glow tiles in a query's output: six faces of <see cref="GlowFaceSize"/>².</summary>
    public const int GlowTileCount = 6 * GlowFaceSize * GlowFaceSize;

    /// <summary>How far the observer moves, in metres, before the glow is recomputed: 32 Sectors, 256 light-years.</summary>
    public const double GlowRefreshDistance = 32 * UniversePosition.SectorEdge;

    /// <summary>Stars nearer than this, in metres, are not drawn: 1,000 AU, the observer's own Star System.</summary>
    public const double ExclusionRadius = 1_000 * 149_597_870_700.0;

    private const double Edge = UniversePosition.SectorEdge;
    private const int RaySamples = 48;
    private const double RayStart = 0.25; // Sectors

    // The brightest Tiers, from the first with at most this many stars in the whole Galaxy, are generated once and kept.
    private const double EverywhereStars = 8_000;

    // A fainter Tier keeps the stars that could beat the limit from anywhere within this share of its reach of where
    // they were drawn, and is drawn again when the observer leaves that sphere or the limit changes.
    private const double CacheMargin = 0.125;

    // log10 of the lux a star of one solar visual luminosity gives at one Sector.
    private static readonly double LogFluxAtOneSector =
        (-0.4 * (Photometry.SolarVisualMagnitude - Photometry.LuxZeroPoint)) - (2 * Photometry.Log10(Edge / (10 * GalaxyShape.Parsec)));

    private static readonly double3[] TileDirections = new double3[GlowTileCount];
    private static readonly double[] TileSolidAngles = new double[GlowTileCount];

    private readonly GalaxyModel _model;
    private readonly Seed _blockRoot;
    private readonly Seed _starRoot;
    private readonly double[] _reach;
    private readonly double[] _rayMiddle = new double[RaySamples];
    private readonly double[] _rayStep = new double[RaySamples];
    private readonly double[] _rayLog = new double[RaySamples];
    private readonly Half[] _glowFlux = new Half[GlowTileCount];
    private readonly byte[] _glowColour = new byte[GlowTileCount];
    private readonly double[] _reachRoot;
    private readonly int _firstEverywhere;
    private readonly TierCache[] _caches;
    private double _reachLimit = double.NaN;
    private double _glowLimit = double.NaN;
    private double3 _glowAt;

    static GalaxySky()
    {
        for (var face = 0; face < 6; face++)
        {
            for (var v = 0; v < GlowFaceSize; v++)
            {
                for (var u = 0; u < GlowFaceSize; u++)
                {
                    var s0 = (2.0 * u / GlowFaceSize) - 1;
                    var t0 = (2.0 * v / GlowFaceSize) - 1;
                    var s1 = (2.0 * (u + 1) / GlowFaceSize) - 1;
                    var t1 = (2.0 * (v + 1) / GlowFaceSize) - 1;
                    var index = (((face * GlowFaceSize) + v) * GlowFaceSize) + u;
                    var d = FaceDirection(face, (s0 + s1) / 2, (t0 + t1) / 2);
                    var length = Math.Sqrt((d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z));
                    TileDirections[index] = new double3(d.X / length, d.Y / length, d.Z / length);
                    TileSolidAngles[index] = CornerArea(s1, t1) - CornerArea(s0, t1) - CornerArea(s1, t0) + CornerArea(s0, t0);
                }
            }
        }
    }

    /// <summary>A sky of the Galaxy <paramref name="galaxy"/>, with the physical parameters.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value of the Galaxy's shape is out of range.</exception>
    public GalaxySky(in GalaxyRecipe galaxy)
        : this(galaxy, SkyParameters.Physical)
    {
    }

    /// <summary>A sky of the Galaxy <paramref name="galaxy"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value of the Galaxy's shape or of the parameters is out of range.</exception>
    public GalaxySky(in GalaxyRecipe galaxy, SkyParameters parameters)
    {
        if (!double.IsFinite(parameters.MagnitudeLimit) || !(parameters.GlowStrength >= 0) || !double.IsFinite(parameters.GlowStrength))
        {
            throw new ArgumentOutOfRangeException(nameof(parameters), parameters, "The magnitude limit must be finite and the glow strength finite and not negative.");
        }

        _model = new GalaxyModel(galaxy.Shape);
        _blockRoot = SectorBlocks.Root(galaxy.Seed);
        _starRoot = StarId.StarRoot(galaxy.Seed);
        Parameters = parameters;
        _reach = new double[StarTiers.RectCount];
        _reachRoot = new double[StarTiers.RectCount];

        // The glow's rays: geometric bins from a quarter Sector to across the whole Galaxy.
        var end = 3 * _model.Radius;
        var ratio = DetMath.Log(end / RayStart) / RaySamples;
        for (var i = 0; i < RaySamples; i++)
        {
            var near = RayStart * DetMath.Exp(i * ratio);
            var far = RayStart * DetMath.Exp((i + 1) * ratio);
            _rayMiddle[i] = Math.Sqrt(near * far);
            _rayStep[i] = far - near;
            _rayLog[i] = Photometry.Log10(_rayMiddle[i] * _rayMiddle[i]);
        }

        _firstEverywhere = StarTiers.Count;
        var above = 0.0;
        while (_firstEverywhere > 0 && (above + StarTiers.Share(_firstEverywhere - 1)) * _model.TotalStars <= EverywhereStars)
        {
            _firstEverywhere--;
            above += StarTiers.Share(_firstEverywhere);
        }

        _caches = new TierCache[StarTiers.Count];
        for (var tier = 0; tier < _caches.Length; tier++)
        {
            _caches[tier] = new TierCache();
        }

        for (var tier = StarTiers.Count - 1; tier >= _firstEverywhere; tier--)
        {
            Everywhere(tier, _caches[tier]);
        }
    }

    /// <summary>The magnitude limit and glow strength.</summary>
    public SkyParameters Parameters { get; }

    /// <summary>The solid angle, in steradians, of glow tile <paramref name="index"/>; its luminance is its flux over this.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is not a glow tile's.</exception>
    public static double GlowTileSolidAngle(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, GlowTileCount);
        return TileSolidAngles[index];
    }

    /// <summary>The sky from <paramref name="position"/> to the magnitude limit of <see cref="Parameters"/>.</summary>
    /// <inheritdoc cref="Query(in UniversePosition, double, Span{SkyObject})"/>
    public SkyCounts Query(in UniversePosition position, Span<SkyObject> output) => Query(position, Parameters.MagnitudeLimit, output);

    /// <summary>The sky from <paramref name="position"/>: the glow tiles, then every star brighter than <paramref name="magnitudeLimit"/>.</summary>
    /// <param name="position">The observer, in the Galaxy's frame: a Sector and an offset from its centre.</param>
    /// <param name="magnitudeLimit">The faintest apparent visual magnitude drawn as a point.</param>
    /// <param name="output">At least <see cref="GlowTileCount"/> long; 12,000 more holds the physical sky to 6.5.</param>
    /// <exception cref="ArgumentException">The output cannot hold the glow tiles.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The limit is not finite.</exception>
    public SkyCounts Query(in UniversePosition position, double magnitudeLimit, Span<SkyObject> output)
    {
        if (!double.IsFinite(magnitudeLimit))
        {
            throw new ArgumentOutOfRangeException(nameof(magnitudeLimit), magnitudeLimit, "The magnitude limit must be finite.");
        }

        if (output.Length < GlowTileCount)
        {
            throw new ArgumentException($"The output must hold the {GlowTileCount} glow tiles, and stars after them.", nameof(output));
        }

        var at = new double3(
            position.Sector.X + (position.Offset.X / Edge),
            position.Sector.Y + (position.Offset.Y / Edge),
            position.Sector.Z + (position.Offset.Z / Edge));
        var limit = -0.4 * (magnitudeLimit - Photometry.LuxZeroPoint);

        var dx = at.X - _glowAt.X;
        var dy = at.Y - _glowAt.Y;
        var dz = at.Z - _glowAt.Z;
        var refresh = GlowRefreshDistance / Edge;
        if (limit != _glowLimit || (dx * dx) + (dy * dy) + (dz * dz) > refresh * refresh)
        {
            Glow(at, limit);
        }

        for (var i = 0; i < GlowTileCount; i++)
        {
            output[i] = new SkyObject(new float3((float)TileDirections[i].X, (float)TileDirections[i].Y, (float)TileDirections[i].Z), _glowFlux[i], _glowColour[i], SkyObjectKind.Glow);
        }

        if (limit != _reachLimit)
        {
            for (var i = 0; i < _reach.Length; i++)
            {
                _reach[i] = Reach(StarTiers.Rect(i).LogLightMax, limit);
                _reachRoot[i] = Math.Sqrt(_reach[i]);
            }

            _reachLimit = limit;
        }

        var stars = output[GlowTileCount..];
        var written = 0;
        var missed = 0;
        var dust = new Dust(_model, at);
        for (var tier = StarTiers.Count - 1; tier >= 0; tier--)
        {
            var cache = _caches[tier];
            if (tier < _firstEverywhere)
            {
                var cx = at.X - cache.Centre.X;
                var cy = at.Y - cache.Centre.Y;
                var cz = at.Z - cache.Centre.Z;
                if (limit != cache.Limit || (cx * cx) + (cy * cy) + (cz * cz) > cache.Margin * cache.Margin)
                {
                    Fill(tier, at, limit, cache);
                }
            }

            Project(cache, at, limit, dust, stars, ref written, ref missed);
        }

        return new SkyCounts(GlowTileCount, written, missed);
    }

    // d² in Sectors² within which a star of 10^logLight solar visual luminosities beats the limit, before dust.
    private static double Reach(double logLight, double limit) => DetMath.Exp((logLight + LogFluxAtOneSector - limit) * Photometry.Ln10);

    // Vulkan cube-map faces: the direction of face coordinates (s, t) in [−1, 1].
    private static double3 FaceDirection(int face, double s, double t) => face switch
    {
        0 => new double3(1, -t, -s),
        1 => new double3(-1, -t, s),
        2 => new double3(s, 1, t),
        3 => new double3(s, -1, -t),
        4 => new double3(s, -t, 1),
        _ => new double3(-s, -t, -1),
    };

    // The solid angle of a cube face from its centre to (s, t): atan(s t / √(s² + t² + 1)).
    private static double CornerArea(double s, double t) => DetMath.Atan2(s * t, Math.Sqrt((s * s) + (t * t) + 1));

    // Draws a Tier's stars that could beat the limit from anywhere within its margin of the observer: the Sector Blocks
    // within reach, their candidates exactly as GalaxyGenerator draws them, thinned to the density.
    private void Fill(int tier, double3 at, double limit, TierCache cache)
    {
        var reach = Math.Sqrt(Reach(StarTiers.LogMaxLight(tier), limit));
        var margin = CacheMargin * reach;
        var outer = reach + margin;
        var outer2 = outer * outer;
        var level = StarTiers.BlockLevel(tier);
        var size = 1 << level;
        var share = StarTiers.Share(tier);
        var volume = (double)size * size * size;
        cache.Count = 0;
        cache.Centre = at;
        cache.Limit = limit;
        cache.Margin = margin;

        // Block b covers b·size − ½ to (b + 1)·size − ½ on each axis.
        var x0 = (long)Math.Floor((at.X - outer + 0.5) / size);
        var x1 = (long)Math.Floor((at.X + outer + 0.5) / size);
        var y0 = (long)Math.Floor((at.Y - outer + 0.5) / size);
        var y1 = (long)Math.Floor((at.Y + outer + 0.5) / size);
        var z0 = (long)Math.Floor((at.Z - outer + 0.5) / size);
        var z1 = (long)Math.Floor((at.Z + outer + 0.5) / size);
        for (var bx = x0; bx <= x1; bx++)
        {
            var lx = (bx * size) - 0.5;
            var gx = Gap(at.X, lx, lx + size);
            for (var by = y0; by <= y1; by++)
            {
                var ly = (by * size) - 0.5;
                var gy = Gap(at.Y, ly, ly + size);
                if ((gx * gx) + (gy * gy) > outer2)
                {
                    continue;
                }

                for (var bz = z0; bz <= z1; bz++)
                {
                    var lz = (bz * size) - 0.5;
                    var gz = Gap(at.Z, lz, lz + size);
                    if ((gx * gx) + (gy * gy) + (gz * gz) > outer2)
                    {
                        continue;
                    }

                    _model.Bounds(lx, ly, lz, lx + size, ly + size, lz + size, out var upper, out var lower);
                    var seed = SectorBlocks.Of(_blockRoot, tier, bx, by, bz);
                    var count = SectorBlocks.Count(seed, upper * volume * share);
                    var origin = new long3(bx * size, by * size, bz * size);
                    for (var j = 0; j < count; j++)
                    {
                        var candidate = SectorBlocks.Candidate(seed, j);
                        SectorBlocks.Place(candidate, origin, size, out var sector, out var offset);
                        var x = sector.X + offset.X;
                        var y = sector.Y + offset.Y;
                        var z = sector.Z + offset.Z;
                        var ox = x - at.X;
                        var oy = y - at.Y;
                        var oz = z - at.Z;
                        var d2 = (ox * ox) + (oy * oy) + (oz * oz);
                        if (d2 > outer2)
                        {
                            continue;
                        }

                        var starSeed = StarId.SeedFrom(_starRoot, sector.X, sector.Y, sector.Z, (tier << StarTiers.IndexBits) | j);
                        var rect = StarTiers.Pick(starSeed, tier);
                        var rectReach = _reachRoot[rect] + margin;
                        if (d2 > rectReach * rectReach || !SectorBlocks.Keep(_model, candidate, sector, offset, upper, lower))
                        {
                            continue;
                        }

                        StarTiers.Light(rect, starSeed, out var logLight, out var logTemperature);
                        var own = Reach(logLight, limit);
                        var ownReach = Math.Sqrt(own) + margin;
                        if (d2 <= ownReach * ownReach)
                        {
                            cache.Add(x, y, z, own, logLight + LogFluxAtOneSector, _model.DustProfile(z), logTemperature);
                        }
                    }
                }
            }
        }
    }

    // A Tier's kept stars from the observer: drawn if, after distance and dust, they beat the limit.
    private void Project(TierCache cache, double3 at, double limit, in Dust dust, Span<SkyObject> stars, ref int written, ref int missed)
    {
        const double Exclusion2 = ExclusionRadius / Edge * (ExclusionRadius / Edge);
        var kept = cache.Stars.AsSpan(0, cache.Count);
        for (var i = 0; i < kept.Length; i++)
        {
            ref readonly var star = ref kept[i];
            var ox = star.X - at.X;
            var oy = star.Y - at.Y;
            var oz = star.Z - at.Z;
            var d2 = (ox * ox) + (oy * oy) + (oz * oz);
            if (d2 > star.Reach2 || d2 < Exclusion2)
            {
                continue;
            }

            var flux = star.Flux - Photometry.Log10(d2);
            if (!(flux >= limit))
            {
                continue;
            }

            var distance = Math.Sqrt(d2);
            flux -= 0.4 * dust.Extinction(_model, star.Z, star.AtStar, distance);
            if (!(flux >= limit))
            {
                continue;
            }

            if (written == stars.Length)
            {
                missed++;
                continue;
            }

            stars[written++] = new SkyObject(new float3((float)(ox / distance), (float)(oy / distance), (float)(oz / distance)), (Half)flux, star.Colour, SkyObjectKind.Star);
        }
    }

    // Every star of a Tier in the whole Galaxy, seen from everywhere.
    private void Everywhere(int tier, TierCache cache)
    {
        var level = StarTiers.BlockLevel(tier);
        var size = 1 << level;
        var volume = (double)size * size * size;
        var share = StarTiers.Share(tier);
        var low = (long)Math.Floor((-_model.Radius + 0.5) / size);
        var high = (long)Math.Floor((_model.Radius + 0.5) / size);
        for (var bx = low; bx <= high; bx++)
        {
            for (var by = low; by <= high; by++)
            {
                for (var bz = low; bz <= high; bz++)
                {
                    var lx = (bx * size) - 0.5;
                    var ly = (by * size) - 0.5;
                    var lz = (bz * size) - 0.5;
                    _model.Bounds(lx, ly, lz, lx + size, ly + size, lz + size, out var upper, out var lower);
                    var seed = SectorBlocks.Of(_blockRoot, tier, bx, by, bz);
                    var count = SectorBlocks.Count(seed, upper * volume * share);
                    var origin = new long3(bx * size, by * size, bz * size);
                    for (var j = 0; j < count; j++)
                    {
                        var candidate = SectorBlocks.Candidate(seed, j);
                        SectorBlocks.Place(candidate, origin, size, out var sector, out var offset);
                        if (!SectorBlocks.Keep(_model, candidate, sector, offset, upper, lower))
                        {
                            continue;
                        }

                        var starSeed = StarId.SeedFrom(_starRoot, sector.X, sector.Y, sector.Z, (tier << StarTiers.IndexBits) | j);
                        StarTiers.Light(StarTiers.Pick(starSeed, tier), starSeed, out var logLight, out var logTemperature);
                        if (!double.IsNegativeInfinity(logLight))
                        {
                            var z = sector.Z + offset.Z;
                            cache.Add(sector.X + offset.X, sector.Y + offset.Y, z, double.PositiveInfinity, logLight + LogFluxAtOneSector, _model.DustProfile(z), logTemperature);
                        }
                    }
                }
            }
        }
    }

    // One kept star: where it is, in Sectors; its d² reach at the limit it was kept for; log10 of its lux at one
    // Sector; its dust profile; its colour.
    private struct CachedStar
    {
        public double X;
        public double Y;
        public double Z;
        public double Reach2;
        public double Flux;
        public double AtStar;
        public byte Colour;
    }

    // A Tier's kept stars, and where and for what limit they were drawn.
    private sealed class TierCache
    {
        public CachedStar[] Stars = new CachedStar[64];
        public int Count;
        public double3 Centre;
        public double Limit = double.NaN;
        public double Margin;

        public void Add(double x, double y, double z, double reach2, double flux, double atStar, double logTemperature)
        {
            if (Count == Stars.Length)
            {
                Array.Resize(ref Stars, Count * 2);
            }

            Stars[Count++] = new CachedStar
            {
                X = x,
                Y = y,
                Z = z,
                Reach2 = reach2,
                Flux = flux,
                AtStar = atStar,
                Colour = (byte)BlackbodyColour.IndexOf(DetMath.Exp(logTemperature * Photometry.Ln10)),
            };
        }
    }

    // The dust between the observer and its stars: the midplane density at its radius, and its height.
    private readonly struct Dust(GalaxyModel model, double3 at)
    {
        private readonly double _midplane = model.MidplaneDust(Math.Sqrt((at.X * at.X) + (at.Y * at.Y)));
        private readonly double _height = at.Z;
        private readonly double _atObserver = model.DustProfile(at.Z);

        public double Extinction(GalaxyModel model, double z1, double atStar, double distance) =>
            model.Extinction(_midplane, _height, _atObserver, z1, atStar, distance);
    }

    // The glow: each texel's centre ray, through the density, the light of the stars too faint at each distance, and dust.
    private void Glow(double3 at, double limit)
    {
        var fluxPerStar = DetMath.Exp(LogFluxAtOneSector * Photometry.Ln10);
        for (var i = 0; i < GlowTileCount; i++)
        {
            var d = TileDirections[i];
            double sum = 0, colour = 0, dust = 0;
            for (var k = 0; k < RaySamples; k++)
            {
                var s = _rayMiddle[k];
                var x = at.X + (d.X * s);
                var y = at.Y + (d.Y * s);
                var z = at.Z + (d.Z * s);
                var local = _model.Dust(x, y, z) * _rayStep[k];
                var extinction = dust + (local / 2);
                dust += local;
                var density = _model.Density(x, y, z);
                if (density <= 0)
                {
                    continue;
                }

                UnresolvedLight.Below(limit - LogFluxAtOneSector + _rayLog[k] + (0.4 * extinction), out var light, out var tint);
                var weight = density * _rayStep[k] * DetMath.Exp(-0.4 * Photometry.Ln10 * extinction);
                sum += weight * light;
                colour += weight * tint;
            }

            var flux = sum * fluxPerStar * TileSolidAngles[i] * Parameters.GlowStrength;
            _glowFlux[i] = flux > 0 ? (Half)Photometry.Log10(flux) : Half.NegativeInfinity;
            _glowColour[i] = (byte)(sum > 0 ? BlackbodyColour.IndexOf(DetMath.Exp(colour / sum * Photometry.Ln10)) : 0);
        }

        _glowAt = at;
        _glowLimit = limit;
    }

    // The distance from v to the interval [lo, hi], 0 inside it.
    private static double Gap(double v, double lo, double hi) => v < lo ? lo - v : v > hi ? v - hi : 0;
}
