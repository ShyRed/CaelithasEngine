using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bark;

/// <summary>
/// Draws a bark tile's maps: the cracks carved into a relief in metres, the fine layers on top, then colour, roughness,
/// moss and lichen from the relief and the masks, and the statistics from what was drawn.
/// </summary>
/// <remarks>
/// <para>
/// Layers, in order, each in metres of relief: the furrows along the trunk and the cross breaks, as V-shaped grooves
/// with rounded shoulders, widest and deepest for the cracks that opened first; each plate's crown, rising from its
/// edges; a scale's lifted lower edge; fibres, wrinkles and grain; flakes of the outer layer gone; lenticels.
/// </para>
/// <para>
/// Fields a few centimetres across or more are drawn on fixed grids and read bilinearly, and the cracks on a grid set by
/// the tile and the spacing alone, so the pattern is the same at every map size; fibres and grain are drawn per texel,
/// and a small map keeps only the octaves it can hold. Cracks narrower than a texel fade, and plates' labels and the
/// furrow statistics follow what a map can show.
/// </para>
/// </remarks>
[VisualOutput]
internal static class BarkRaster
{
    // The grids of the coarse fields (mottle, aged patches, plate values), of the moss and lichen patches, and of the
    // flakes and the cracks' ragged edges: fixed, so the pattern is the same at every map size.
    private const int Coarse = 128;
    private const int Patches = 256;
    private const int FlakeGrid = 256;

    // Fracture cells per furrow spacing, and the critical length per spacing: a line saturates with gaps of one to two
    // critical lengths times the strength, so about 1.5 of them times the mean strength, 1 − Weakness / 2.
    private const double CellsPerSpacing = 10;
    private const double SpacingPerCritical = 1.5;

    /// <summary>How far the bark has fractured, 0 none to 1 an old trunk's: the age past the crack onset, as a share of what is left.</summary>
    public static double Fractured(in BarkRecipe r) =>
        r.CrackOnset >= 1 ? 0 : Math.Clamp((r.Age - r.CrackOnset) / (1 - r.CrackOnset), 0, 1);

    public static BarkBundle Draw(in BarkRecipe r, in GenContext context)
    {
        var n = r.Size;
        var texels = n * n;
        var tile = r.TileMetres;
        var texel = tile / n;
        var seed = r.Seed;
        var fractured = Fractured(r);
        var spacing = r.FurrowSpacing.Young + ((r.FurrowSpacing.Old - r.FurrowSpacing.Young) * fractured);

        var carveV = new float[texels];
        var carveH = new float[texels];
        var lift = new float[texels];
        var open = new bool[texels];
        var rounding = r.PlateRounding;
        var crownRadius = 1.0;
        float[]? plateA = null;
        float[]? plateB = null;
        if (fractured > 0)
        {
            crownRadius = 0.4 * spacing;
            Fracture(r, fractured, spacing, carveV, carveH, lift, open, context);
            context.ThrowIfCancelled();
            var plateLength = spacing * Math.Max(r.PlateAspect, 1);
            var barrier = -0.0002;
            var labels = Plates(carveV, carveH, open, n, barrier);
            plateA = PlateRanks(labels, BarkField.Noise(seed.At(16), Coarse, Cells(tile / spacing), Cells(tile / plateLength), 2), n);
            plateB = PlateRanks(labels, BarkField.Noise(seed.At(17), Coarse, Cells(tile / spacing), Cells(tile / plateLength), 2), n);
        }

        context.ThrowIfCancelled();
        var edge = EdgeDistance(open, n, crownRadius / texel);
        context.PausePoint();
        var fibres = r.FibreDepth > 0 ? Fibres(r, seed.At(4)) : null;
        var wrinkles = r.Wrinkles > 0
            ? BarkField.Noise(seed.At(5), n, Cells(tile / (6 * r.WrinkleSpacing)), Cells(tile / r.WrinkleSpacing), 2, ridged: true)
            : null;
        context.PausePoint();
        var grain = BarkField.Noise(seed.At(6), n, Cells(tile / 0.004), Cells(tile / 0.004), 2);
        var crust = r.Crust * fractured;
        context.PausePoint();
        var lumps = crust > 0 ? BarkField.Noise(seed.At(18), n, Cells(tile / r.CrustSize), Cells(tile / r.CrustSize), 3) : null;
        context.PausePoint();
        var net = crust > 0 ? BarkField.Noise(seed.At(19), n, Cells(tile / (1.5 * r.CrustSize)), Cells(tile / (2 * r.CrustSize)), 2, ridged: true) : null;
        context.PausePoint();
        var wrinkleMask = BarkField.Noise(seed.At(15), Coarse, Cells(tile / 0.25), Cells(tile / 0.25), 2);
        var mottle = BarkField.Noise(seed.At(9), Coarse, Cells(tile / 0.15), Cells(tile / 0.15), 4);
        var agedField = BarkField.Noise(seed.At(10), Coarse, Cells(tile / (2.5 * r.FurrowSpacing.Old)), Cells(tile / (3.5 * r.FurrowSpacing.Old)), 4);
        var stainField = BarkField.Noise(seed.At(20), Coarse, Cells(tile / 0.2), Cells(tile / 0.3), 4);
        var stainAt = BarkField.Quantile(stainField.Values, 1 - r.StainCover);
        var agedShare = r.AgedCover * Math.Max(fractured, r.CrackOnset >= 1 ? r.Age : 0);
        var agedAt = BarkField.Quantile(agedField.Values, 1 - agedShare);
        BarkField? flakes = null;
        var flakeAt = 1f;
        if (r.FlakeCover > 0)
        {
            // Strips along the fibres where the bark is whole; patches within each plate where it fractures.
            var size = Cells(tile / r.FlakeSize);
            var (across, down) = fractured > 0 ? (size, size) : r.Fibres == BarkFibres.Across ? (Math.Max(1, size / 6), size) : (size, Math.Max(1, size / 3));
            flakes = BarkField.Noise(seed.At(7), FlakeGrid, across, down, 4);
            flakeAt = BarkField.Quantile(flakes.Values, 1 - (fractured > 0 ? r.FlakeCover / FlakePlates(r) : r.FlakeCover));
        }

        context.ThrowIfCancelled();
        var lenticel = new float[texels];
        var placed = r.LenticelDensity > 0 ? Lenticels(r, lenticel, seed.At(8)) : [];
        var drawn = new float[placed.Count];
        for (var i = 0; i < placed.Count; i++)
        {
            drawn[i] = lenticel[placed[i].Texel];
        }

        // The relief, before moss.
        var furrowDepth = Math.Max(r.FurrowDepth * Math.Max(fractured, 0.05), 1e-5);
        var height = new float[texels];
        var flakeMask = new float[texels];
        var agedMask = new float[texels];
        var furrowT = new float[texels];
        var tone = new float[texels];
        for (var y = 0; y < n; y++)
        {
            context.PausePoint();
            var v = (y + 0.5) / n;
            for (var x = 0; x < n; x++)
            {
                var u = (x + 0.5) / n;
                var t = (y * n) + x;
                var carve = Math.Min(carveV[t], carveH[t]);
                var e = edge[t] * texel;
                var plate = BarkField.Smooth(0, rounding, e);
                var rise = 1 - Math.Min(1, e / crownRadius);
                var a = plateA is null ? 0.5 : plateA[t];
                var b = plateB is null ? 0.5 : plateB[t];
                var h = carve + (fractured > 0 ? r.PlateCrown * (1 - (rise * rise)) : 0) + (lift[t] * plate);
                if (r.EdgeCurl > 0 && fractured > 0)
                {
                    // A thin scale's rim curls up from the crack, over the outer third of a spacing.
                    h += r.EdgeCurl * fractured * plate * (1 - BarkField.Smooth(rounding, rounding + (0.3 * spacing), e));
                }

                h += (r.PlateCrown + crust) * 2 * r.PlateVariation * (a - 0.5) * plate;
                if (fibres is not null)
                {
                    h += r.FibreDepth * (fibres.Values[t] - 0.5);
                }

                if (wrinkles is not null)
                {
                    h += r.Wrinkles * (wrinkles.Values[t] - 0.5) * BarkField.Smooth(0.45, 0.65, wrinkleMask.At(u, v));
                }

                var crack = 0.0;
                if (lumps is not null && net is not null)
                {
                    crack = BarkField.Smooth(0.84, 0.95, net.Values[t]) * plate;
                    h += crust * (((lumps.Values[t] - 0.5) * 2 * plate) - (1.5 * crack));
                }

                h += r.Grain * 2 * (grain.Values[t] - 0.5);

                // Aged bark by plate where the bark fractures, in soft patches where it does not.
                var aged = agedShare <= 0 ? 0
                    : plateA is null ? BarkField.Smooth(agedAt - 0.1, agedAt + 0.1, agedField.At(u, v))
                    : BarkField.Smooth(1 - agedShare - 0.12, 1 - agedShare + 0.12, (0.5 * b) + (0.5 * agedField.At(u, v)));
                var flake = 0.0;
                if (flakes is not null)
                {
                    var f = flakes.At(u, v);
                    flake = plateA is null
                        ? BarkField.Smooth(flakeAt - 0.02, flakeAt + 0.02, f)
                        : BarkField.Smooth(1 - FlakePlates(r) - 0.03, 1 - FlakePlates(r) + 0.03, 1 - b) * BarkField.Smooth(flakeAt - 0.02, flakeAt + 0.02, f);
                    flake *= plate;
                }

                h -= r.FlakeDepth * flake;
                var mark = lenticel[t] * (1 - aged) * (1 - flake) * plate;
                lenticel[t] = (float)mark;
                h -= 0.4 * r.LenticelHeight * mark;
                height[t] = (float)h;
                flakeMask[t] = (float)flake;
                agedMask[t] = (float)aged;
                furrowT[t] = (float)Math.Clamp((-carve / (0.5 * furrowDepth)) + (0.5 * crack), 0, 1);
                tone[t] = (float)(1 + (2 * r.PlateVariation * (a - 0.5)));
            }
        }

        context.ThrowIfCancelled();
        // Lichen grows in lobed colonies on the exposed bark, each its own tint and density; moss in cushions, in the
        // furrows first.
        var patchCells = Cells(tile / r.PatchSize);
        var (colonies, kinds) = BarkField.Colonies(seed.At(11).At(0), Patches, patchCells);
        var lichen = Cover(r.LichenCover, colonies, seed.At(11).At(1), r, furrowT, exposed: true);
        var moss = Cover(r.MossCover, BarkField.Noise(seed.At(12).At(0), Patches, patchCells, patchCells, 3), seed.At(12).At(1), r, furrowT, exposed: false);

        var albedo = new float[texels * 3];
        var roughness = new float[texels];
        var (top, bottom) = Relief(r);
        var depth = top - bottom;
        double sumR = 0, sumG = 0, sumB = 0;
        for (var y = 0; y < n; y++)
        {
            var v = (y + 0.5) / n;
            for (var x = 0; x < n; x++)
            {
                var u = (x + 0.5) / n;
                var t = (y * n) + x;
                var g = grain.Values[t];
                var mossT = moss is null ? 0 : moss[t];
                var lichenT = lichen is null ? 0 : lichen[t];
                height[t] = (float)(height[t] + (0.002 * mossT * (0.5 + g)) + (0.0001 * lichenT));

                var m = mottle.At(u, v);
                var colour = Lerp(r.Outer, r.Aged, agedMask[t]) * tone[t];
                if (r.StainCover > 0)
                {
                    colour = Lerp(colour, r.Stain * tone[t], 0.75 * BarkField.Smooth(stainAt - 0.08, stainAt + 0.08, stainField.At(u, v)));
                }

                colour *= 1 + (r.Mottle * 2 * (m - 0.5));
                colour = Lerp(colour, r.Under * (0.85 + (0.3 * m)), flakeMask[t]);
                colour = Lerp(colour, r.Furrow * (0.75 + (0.5 * m)), BarkField.Smooth(0.1, 1, furrowT[t]));
                colour *= 1 + (0.35 * (g - 0.5));
                colour = Lerp(colour, r.Lenticel, lenticel[t]);
                if (lichenT > 0)
                {
                    var kind = kinds.At(u, v);
                    // Each colony takes its own mix of the two colours and its own density, thinner in patches inside.
                    var density = (0.3 + (0.5 * ((kind * 3.7) - Math.Floor(kind * 3.7)))) * (0.55 + (0.9 * g));
                    colour = Lerp(colour, Lerp(r.Lichen, r.LichenTint, kind) * (0.85 + (0.3 * g)), Math.Min(1, density) * lichenT);
                }
                colour = Lerp(colour, r.Moss * (0.7 + (0.6 * g)), 0.9 * mossT);
                albedo[t * 3] = (float)Math.Clamp(colour.X, 0, 1);
                albedo[(t * 3) + 1] = (float)Math.Clamp(colour.Y, 0, 1);
                albedo[(t * 3) + 2] = (float)Math.Clamp(colour.Z, 0, 1);
                sumR += albedo[t * 3];
                sumG += albedo[(t * 3) + 1];
                sumB += albedo[(t * 3) + 2];

                var rough = r.Roughness + ((r.FurrowRoughness - r.Roughness) * Math.Max(BarkField.Smooth(0.1, 1, furrowT[t]), flakeMask[t]));
                rough += (0.9 - rough) * lichenT;
                rough += (0.95 - rough) * mossT;
                roughness[t] = (float)Math.Clamp(rough, 0, 1);
            }
        }

        var normal = Normals(height, n, texel);
        // A lenticel counts where it still shows: at its centre, at least half its cover left by aged bark, flakes and furrows.
        var lenticels = 0;
        var lenticelLength = 0.0;
        for (var i = 0; i < placed.Count; i++)
        {
            if (drawn[i] > 0 && lenticel[placed[i].Texel] >= 0.5 * drawn[i])
            {
                lenticels++;
                lenticelLength += placed[i].Length;
            }
        }

        lenticelLength = lenticels > 0 ? lenticelLength / lenticels : 0;
        var statistics = Measure(r, fractured, carveV, carveH, n, lenticels, lenticelLength, new double3(sumR, sumG, sumB) / texels);
        for (var t = 0; t < texels; t++)
        {
            height[t] = (float)Math.Clamp((height[t] - bottom) / depth, 0, 1);
        }

        return new BarkBundle(n, tile, depth, albedo, normal, height, roughness, moss ?? new float[texels], lichen ?? new float[texels], statistics);
    }

    // Where the bark fractures, flakes fall from this share of the plates, in patches over the rest of the cover.
    private static double FlakePlates(in BarkRecipe r) => Math.Min(1, 2.5 * r.FlakeCover);

    /// <summary>The relief's highest and lowest possible points, in metres from the plates' surface: heights 1 and 0.</summary>
    public static (double Top, double Bottom) Relief(in BarkRecipe r)
    {
        // Plates, crust and scales only where the bark fractures.
        var fractured = Fractured(r);
        var cracked = fractured > 0 ? 1 : 0;
        var crust = r.Crust * fractured;
        var variation = cracked * (r.PlateCrown + crust) * r.PlateVariation;
        var top = (cracked * (r.PlateCrown + r.ScaleLift + (r.EdgeCurl * fractured))) + crust + variation + (0.5 * r.FibreDepth) + (0.5 * r.Wrinkles) + r.Grain + (r.MossCover > 0 ? 0.003 : 0) + (r.LichenCover > 0 ? 0.0002 : 0) + 0.0001;
        var bottom = -((1.25 * r.FurrowDepth * fractured) + (2.5 * crust) + variation + r.FlakeDepth + (0.4 * r.LenticelHeight) + (0.5 * r.FibreDepth) + (0.5 * r.Wrinkles) + r.Grain);
        return (top, bottom);
    }

    // Labels the plates: texels joined to their neighbours (wrapped) unless a crack lies between, by union-find, each
    // label its smallest texel index; −1 in the cracks.
    private static int[] Plates(float[] carveV, float[] carveH, bool[] open, int n, double barrier)
    {
        var parent = new int[n * n];
        for (var t = 0; t < parent.Length; t++)
        {
            parent[t] = open[t] || Math.Min(carveV[t], carveH[t]) < barrier ? -1 : t;
        }

        for (var y = 0; y < n; y++)
        {
            for (var x = 0; x < n; x++)
            {
                var t = (y * n) + x;
                if (parent[t] < 0)
                {
                    continue;
                }

                var right = (y * n) + ((x + 1) % n);
                var below = (((y + 1) % n) * n) + x;
                if (parent[right] >= 0)
                {
                    Union(parent, t, right);
                }

                if (parent[below] >= 0)
                {
                    Union(parent, t, below);
                }
            }
        }

        for (var t = 0; t < parent.Length; t++)
        {
            if (parent[t] >= 0)
            {
                parent[t] = Find(parent, t);
            }
        }

        return parent;
    }

    private static int Find(int[] parent, int t)
    {
        while (parent[t] != t)
        {
            parent[t] = parent[parent[t]];
            t = parent[t];
        }

        return t;
    }

    private static void Union(int[] parent, int a, int b)
    {
        var ra = Find(parent, a);
        var rb = Find(parent, b);
        if (ra < rb)
        {
            parent[rb] = ra;
        }
        else if (rb < ra)
        {
            parent[ra] = rb;
        }
    }

    // Each plate's mean of a field, ranked among the plates' means, 0 to 1: a plate's own value, much the same at any
    // map size since a mean over a plate barely moves with its texels. Cracks keep the field's own value.
    private static float[] PlateRanks(int[] labels, BarkField field, int n)
    {
        var sum = new double[n * n];
        var count = new int[n * n];
        var values = new float[n * n];
        for (var y = 0; y < n; y++)
        {
            for (var x = 0; x < n; x++)
            {
                var t = (y * n) + x;
                values[t] = field.At((x + 0.5) / n, (y + 0.5) / n);
                if (labels[t] >= 0)
                {
                    sum[labels[t]] += values[t];
                    count[labels[t]]++;
                }
            }
        }

        var roots = 0;
        for (var t = 0; t < count.Length; t++)
        {
            roots += count[t] > 0 ? 1 : 0;
        }

        var keys = new double[roots];
        var ids = new int[roots];
        var k = 0;
        for (var t = 0; t < count.Length; t++)
        {
            if (count[t] > 0)
            {
                keys[k] = sum[t] / count[t];
                ids[k++] = t;
            }
        }

        // By mean, ties to the smaller label, so the order is total.
        var order = new int[roots];
        for (var i = 0; i < roots; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (p, q) => keys[p] != keys[q] ? keys[p].CompareTo(keys[q]) : ids[p].CompareTo(ids[q]));
        var rank = new float[n * n];
        for (var i = 0; i < roots; i++)
        {
            rank[ids[order[i]]] = roots > 1 ? (float)i / (roots - 1) : 0.5f;
        }

        for (var t = 0; t < values.Length; t++)
        {
            values[t] = labels[t] >= 0 ? rank[labels[t]] : values[t];
        }

        return values;
    }

    // At least one lattice cell per tile, the nearest whole number otherwise.
    private static int Cells(double perTile) => Math.Max(1, (int)(perTile + 0.5));

    private static double3 Lerp(double3 a, double3 b, double t) => a + ((b - a) * t);

    // Grows the furrows and cross breaks and carves them, with each scale's lifted edge, into the relief.
    private static void Fracture(in BarkRecipe r, double fractured, double spacing, float[] carveV, float[] carveH, float[] lift, bool[] open, in GenContext context)
    {
        var tile = r.TileMetres;
        var m = Math.Clamp(2 * (int)Math.Ceiling(CellsPerSpacing * tile / spacing / 2), 32, 512);
        var cell = tile / m;
        var meanStrength = 1 - (0.5 * r.Weakness);
        var critical = spacing / (SpacingPerCritical * meanStrength * cell);
        var across = Cells(tile / (2 * spacing));
        var down = Math.Max(1, (int)((across / r.WeaknessStretch) + 0.5));
        var weak = BarkField.Noise(r.Seed.At(0), m, across, down, 3);
        var strength = new float[m * m];
        for (var i = 0; i < strength.Length; i++)
        {
            strength[i] = (float)(1 - (r.Weakness * weak.Values[i]));
        }

        var furrows = BarkFracture.Grow(m, strength, critical, r.Interlace, [], r.Seed.At(1), context);
        context.ThrowIfCancelled();
        var widths = r.Seed.At(13);

        // Ragged edges: every crack is carved through a small displacement field, about 1 cm a wave.
        var wave = Cells(tile / 0.01);
        var warp = Warp.Of(
            BarkField.Noise(r.Seed.At(14).At(0), FlakeGrid, wave, wave, 2), BarkField.Noise(r.Seed.At(14).At(1), FlakeGrid, wave, wave, 2), 4 * r.EdgeJitter, r.Size);
        Carve(r, furrows, alongTrunk: true, cell, fractured, spacing, 0.5 * r.FurrowWidth, r.FurrowDepth, carveV, null, 0, open, widths.At(0), warp);

        if (r.PlateAspect > 0)
        {
            var plate = r.PlateAspect * spacing;
            var downH = Cells(tile / (2 * plate));
            var acrossH = Math.Max(1, (int)((downH / r.WeaknessStretch) + 0.5));
            var weakH = BarkField.Noise(r.Seed.At(2), m, acrossH, downH, 3);
            var strengthT = new float[m * m];
            var blockedT = new bool[m * m];
            for (var y = 0; y < m; y++)
            {
                for (var x = 0; x < m; x++)
                {
                    strengthT[(x * m) + y] = (float)(1 - (r.Weakness * weakH.Values[(y * m) + x]));
                    blockedT[(x * m) + y] = furrows.Distance[(y * m) + x] < 1;
                }
            }

            var breaks = BarkFracture.Grow(m, strengthT, plate / (SpacingPerCritical * meanStrength * cell), r.Interlace, blockedT, r.Seed.At(3), context);
            context.ThrowIfCancelled();
            Carve(r, breaks, alongTrunk: false, cell, fractured, spacing, 0.5 * r.FurrowWidth * r.BreakShare, r.FurrowDepth * r.BreakShare, carveH, lift, 0.35 * plate, open, widths.At(1), warp);
        }
    }

    // Carves each crack as a capsule per segment: a V-shaped groove with steep walls inside its opening and a rounded
    // shoulder outside it. Its opening and depth shrink with its birth and taper to its free tips.
    private static void Carve(
        in BarkRecipe r, BarkFracture cracks, bool alongTrunk, double cell, double fractured, double spacing, double halfWidth, double depth,
        float[] carve, float[]? lift, double liftLength, bool[] open, Seed widths, Warp warp)
    {
        var n = r.Size;
        var tile = r.TileMetres;
        var texel = tile / n;
        var taper = spacing;
        var crackIndex = 0;
        Span<double> along = stackalloc double[2];
        foreach (var crack in cracks.Cracks)
        {
            var jitter = 0.75 + (0.5 * widths.At((ulong)crackIndex++).ToUnitDouble());
            var age = (double)(BarkFracture.Steps - crack.Birth) / BarkFracture.Steps;
            var a0 = halfWidth * fractured * age * Math.Sqrt(age) * jitter;
            var d0 = depth * fractured * (0.3 + (0.7 * age)) * jitter;
            var shoulder = Math.Max(r.PlateRounding, 0.5 * texel);

            // The crack's length from its first point, to taper both free tips.
            var total = 0.0;
            for (var i = 1; i < crack.Count; i++)
            {
                total += Length(cracks, crack.Start + i - 1, crack.Start + i, cell);
            }

            var walked = 0.0;
            for (var i = 0; i < Math.Max(1, crack.Count - 1); i++)
            {
                var p = crack.Start + i;
                var q = crack.Count > 1 ? p + 1 : p;
                var step = crack.Count > 1 ? Length(cracks, p, q, cell) : 0;
                along[0] = Taper(walked, total - walked, crack, taper);
                along[1] = Taper(walked + step, total - walked - step, crack, taper);
                walked += step;
                var (px, py) = Point(cracks, p, cell, alongTrunk);
                var (qx, qy) = Point(cracks, q, cell, alongTrunk);
                var aMax = a0 * Math.Max(along[0], along[1]);
                var reach = aMax + shoulder + (lift is null || r.ScaleLift <= 0 ? 0 : liftLength) + (0.5 * warp.Scale);
                var x0 = (int)Math.Floor((Math.Min(px, qx) - reach) / texel);
                var x1 = (int)Math.Ceiling((Math.Max(px, qx) + reach) / texel);
                var y0 = (int)Math.Floor((Math.Min(py, qy) - reach) / texel);
                var y1 = (int)Math.Ceiling((Math.Max(py, qy) + reach) / texel);
                var dx = qx - px;
                var dy = qy - py;
                var length2 = (dx * dx) + (dy * dy);
                for (var ty = y0; ty <= y1; ty++)
                {
                    var cy = (ty + 0.5) * texel;
                    var row = BarkField.Wrap(ty, n) * n;
                    for (var tx = x0; tx <= x1; tx++)
                    {
                        var t = row + BarkField.Wrap(tx, n);
                        var cx = ((tx + 0.5) * texel) + warp.X[t];
                        var jy = warp.Y[t];
                        var s = length2 > 0 ? Math.Clamp((((cx - px) * dx) + ((cy + jy - py) * dy)) / length2, 0, 1) : 0;
                        var nx = px + (s * dx);
                        var ny = py + (s * dy);
                        var ox = cx - nx;
                        var oy = cy + jy - ny;
                        var d = Math.Sqrt((ox * ox) + (oy * oy));
                        var tip = along[0] + ((along[1] - along[0]) * s);
                        var a = a0 * tip;
                        var deep = d0 * Math.Max(tip, 0.3);
                        var sh = Math.Min(0.5 * deep, 0.5 * shoulder);
                        double profile;
                        if (d < a)
                        {
                            profile = -sh - ((deep - sh) * Math.Sqrt(1 - (d / a)));
                            open[t] = true;
                        }
                        else if (d < a + shoulder)
                        {
                            var k = 1 - ((d - a) / shoulder);
                            profile = -sh * k * k;
                        }
                        else
                        {
                            profile = 0;
                        }

                        if (profile < carve[t])
                        {
                            carve[t] = (float)profile;
                        }

                        // A cross break lifts the lower edge of the scale above it. The tree mesher's v, and the rows,
                        // run up the trunk, so the scale above is down the rows.
                        if (lift is not null && d >= a && oy > 0 && oy <= liftLength && (s is > 0 and < 1 || Math.Abs(ox) <= texel))
                        {
                            var raise = r.ScaleLift * (1 - (oy / liftLength)) * tip;
                            if (raise > lift[t])
                            {
                                lift[t] = (float)raise;
                            }
                        }
                    }
                }
            }
        }
    }

    // A displacement per texel, in metres, each component (value − 0.5) times the scale: typically an eighth of the
    // scale, at most half.
    private sealed record Warp(float[] X, float[] Y, double Scale)
    {
        public static Warp Of(BarkField x, BarkField y, double scale, int n)
        {
            var dx = new float[n * n];
            var dy = new float[n * n];
            for (var j = 0; j < n; j++)
            {
                var v = (j + 0.5) / n;
                for (var i = 0; i < n; i++)
                {
                    var u = (i + 0.5) / n;
                    dx[(j * n) + i] = (float)((x.At(u, v) - 0.5) * scale);
                    dy[(j * n) + i] = (float)((y.At(u, v) - 0.5) * scale);
                }
            }

            return new Warp(dx, dy, scale);
        }
    }

    // A crack's opening factor at a point: full, falling as the square root of the distance to a free tip.
    private static double Taper(double fromStart, double toEnd, in BarkCrack crack, double taper)
    {
        var factor = 1.0;
        if (crack.FreeStart)
        {
            factor = Math.Min(factor, Math.Sqrt(Math.Clamp(fromStart / taper, 0, 1)));
        }

        if (crack.FreeEnd)
        {
            factor = Math.Min(factor, Math.Sqrt(Math.Clamp(toEnd / taper, 0, 1)));
        }

        return Math.Max(factor, 0.15);
    }

    private static double Length(BarkFracture cracks, int p, int q, double cell)
    {
        var dl = cracks.Lines[q] - cracks.Lines[p];
        var dp = cracks.Places[q] - cracks.Places[p];
        return cell * Math.Sqrt((dl * dl) + (dp * dp));
    }

    // A crack point in tile metres, unwrapped: furrows' lines are rows, cross breaks' lines are columns.
    private static (double X, double Y) Point(BarkFracture cracks, int i, double cell, bool alongTrunk)
    {
        var line = (cracks.Lines[i] + 0.5) * cell;
        var place = (cracks.Places[i] + 0.5) * cell;
        return alongTrunk ? (place, line) : (line, place);
    }

    // Chamfer distance in texels from each texel to the nearest open crack, wrapped, capped at the crown's reach.
    private static float[] EdgeDistance(bool[] open, int n, double cap)
    {
        const float diagonal = 1.41421356f;
        var limit = (float)Math.Max(cap, 1);
        var d = new float[n * n];
        for (var t = 0; t < d.Length; t++)
        {
            d[t] = open[t] ? 0 : limit;
        }

        for (var round = 0; round < 2; round++)
        {
            for (var y = 0; y < n; y++)
            {
                var row = y * n;
                var up = BarkField.Wrap(y - 1, n) * n;
                for (var x = 0; x < n; x++)
                {
                    var left = BarkField.Wrap(x - 1, n);
                    var right = BarkField.Wrap(x + 1, n);
                    ref var c = ref d[row + x];
                    c = Math.Min(c, Math.Min(d[row + left] + 1, Math.Min(d[up + x] + 1, Math.Min(d[up + left] + diagonal, d[up + right] + diagonal))));
                }
            }

            for (var y = n - 1; y >= 0; y--)
            {
                var row = y * n;
                var below = BarkField.Wrap(y + 1, n) * n;
                for (var x = n - 1; x >= 0; x--)
                {
                    var left = BarkField.Wrap(x - 1, n);
                    var right = BarkField.Wrap(x + 1, n);
                    ref var c = ref d[row + x];
                    c = Math.Min(c, Math.Min(d[row + right] + 1, Math.Min(d[below + x] + 1, Math.Min(d[below + left] + diagonal, d[below + right] + diagonal))));
                }
            }
        }

        return d;
    }

    // Ridged fibres along or around the trunk, eight times longer than they are apart.
    private static BarkField Fibres(in BarkRecipe r, Seed seed)
    {
        var tile = r.TileMetres;
        var apart = Cells(tile / r.FibreSpacing);
        var runs = Cells(tile / (8 * r.FibreSpacing));
        return r.Fibres == BarkFibres.Along
            ? BarkField.Noise(seed, r.Size, apart, runs, 2, ridged: true)
            : BarkField.Noise(seed, r.Size, runs, apart, 2, ridged: true);
    }

    // Lenticels on a jittered grid, one a cell at most: lens-shaped dashes around the trunk that the girth's growth has
    // stretched. Writes each texel's cover; returns each one's centre texel and length.
    private static List<(int Texel, double Length)> Lenticels(in BarkRecipe r, float[] cover, Seed seed)
    {
        var n = r.Size;
        var tile = r.TileMetres;
        var texel = tile / n;
        var side = 1 / Math.Sqrt(r.LenticelDensity);
        var cells = Cells(tile / side);
        var pitch = tile / cells;
        var placed = new List<(int Texel, double Length)>();
        for (var j = 0; j < cells; j++)
        {
            for (var i = 0; i < cells; i++)
            {
                var s = seed.At((ulong)((j * cells) + i));
                if (s.At(0).ToUnitDouble() > 0.9)
                {
                    continue;
                }

                var cx = (i + s.At(1).ToUnitDouble()) * pitch;
                var cy = (j + s.At(2).ToUnitDouble()) * pitch;
                var length = (r.LenticelLength.Min + ((r.LenticelLength.Max - r.LenticelLength.Min) * s.At(3).ToUnitDouble())) * (1 + (r.LenticelStretch * r.Age));
                var tall = r.LenticelHeight * (0.7 + (0.6 * s.At(4).ToUnitDouble()));
                placed.Add(((BarkField.Wrap((int)Math.Floor(cy / texel), n) * n) + BarkField.Wrap((int)Math.Floor(cx / texel), n), length));
                var hx = 0.5 * length;
                var hy = 0.5 * tall;
                var x0 = (int)Math.Floor((cx - hx) / texel) - 1;
                var x1 = (int)Math.Ceiling((cx + hx) / texel) + 1;
                var y0 = (int)Math.Floor((cy - hy) / texel) - 1;
                var y1 = (int)Math.Ceiling((cy + hy) / texel) + 1;
                for (var ty = y0; ty <= y1; ty++)
                {
                    var oy = Math.Abs((((ty + 0.5) * texel) - cy) / hy);
                    var row = BarkField.Wrap(ty, n) * n;
                    for (var tx = x0; tx <= x1; tx++)
                    {
                        var ox = (((tx + 0.5) * texel) - cx) / hx;
                        // A lens: its half-height falls as 1 − x² towards its pointed ends; soft over half a texel.
                        var inside = (1 - (ox * ox)) - oy;
                        var soft = Math.Clamp(inside * hy / (0.5 * texel), 0, 1);
                        ref var c = ref cover[row + BarkField.Wrap(tx, n)];
                        if (soft > c)
                        {
                            c = (float)soft;
                        }
                    }
                }
            }
        }

        return placed;
    }

    // Lichen on the most exposed bark or moss in the furrows first, from a field of patches, over the given share of the
    // tile. Lichen's edges are wider and more frayed than moss's.
    private static float[]? Cover(double share, BarkField patches, Seed seed, in BarkRecipe r, float[] furrowT, bool exposed)
    {
        if (share <= 0)
        {
            return null;
        }

        var n = r.Size;
        var cells = Cells(r.TileMetres / r.PatchSize);
        var fine = BarkField.Noise(seed, Patches, 3 * cells, 3 * cells, 2);
        var score = new float[n * n];
        for (var y = 0; y < n; y++)
        {
            var v = (y + 0.5) / n;
            for (var x = 0; x < n; x++)
            {
                var t = (y * n) + x;
                var bias = exposed ? 0.25 * (1 - furrowT[t]) : 0.35 * furrowT[t];
                var u = (x + 0.5) / n;
                var wander = exposed ? 0.08 : 0.25;
                score[t] = (float)Math.Clamp((patches.At(u, v) + (wander * (fine.At(u, v) - 0.5)) + bias + 0.1) / 1.5, 0, 1);
            }
        }

        // A soft edge across a band of scores around the share, lichen's wider; the band's centre is found by bisection
        // so the mask's mean is the share however the scores bunch there.
        var spread = exposed ? 0.7 : 0.25;
        double lowShare = 0, highShare = Math.Min(1, 2 * share);
        float low = 0, high = 1;
        for (var step = 0; step < 14; step++)
        {
            var centre = 0.5 * (lowShare + highShare);
            low = BarkField.Quantile(score, 1 - Math.Min(1, centre * (1 + spread)));
            high = BarkField.Quantile(score, 1 - (centre * (1 - spread)));
            var mean = 0.0;
            foreach (var value in score)
            {
                mean += BarkField.Smooth(low, high, value);
            }

            if (mean / score.Length < share)
            {
                lowShare = centre;
            }
            else
            {
                highShare = centre;
            }
        }

        for (var t = 0; t < score.Length; t++)
        {
            score[t] = (float)BarkField.Smooth(low, high, score[t]);
        }

        return score;
    }

    // The tangent-space normal from the relief in metres, by central differences, wrapped; +Y towards row 0, against v,
    // as glTF's normal maps and TextureGraphRunner's HeightToNormal have it.
    private static float[] Normals(float[] height, int n, double texel)
    {
        var normal = new float[n * n * 2];
        var scale = 1 / (2 * texel);
        for (var y = 0; y < n; y++)
        {
            var row = y * n;
            var up = BarkField.Wrap(y - 1, n) * n;
            var down = BarkField.Wrap(y + 1, n) * n;
            for (var x = 0; x < n; x++)
            {
                var sx = (height[row + BarkField.Wrap(x + 1, n)] - height[row + BarkField.Wrap(x - 1, n)]) * scale;
                var sy = (height[down + x] - height[up + x]) * scale;
                var length = Math.Sqrt((sx * sx) + (sy * sy) + 1);
                normal[(row + x) * 2] = (float)(-sx / length);
                normal[((row + x) * 2) + 1] = (float)(sy / length);
            }
        }

        return normal;
    }

    // Furrow spacing, plate length and furrow depth from the carved relief; see BarkStatistics.
    private static BarkStatistics Measure(
        in BarkRecipe r, double fractured, float[] carveV, float[] carveH, int n, int lenticels, double lenticelLength, double3 meanAlbedo)
    {
        var tile = r.TileMetres;
        if (fractured <= 0)
        {
            return new BarkStatistics(0, 0, 0, lenticels, lenticelLength, meanAlbedo, 0);
        }

        var furrowAt = -Math.Max(0.0005, 0.2 * r.FurrowDepth * fractured);
        var breakAt = -Math.Max(0.0003, 0.2 * r.FurrowDepth * r.BreakShare * fractured);
        long furrowRuns = 0;
        long plateRuns = 0;
        long cut = 0;
        var deepest = 0.0;
        for (var y = 0; y < n; y++)
        {
            // Start each row at a texel outside every furrow, so a run that wraps across the edge is one run.
            var row = y * n;
            var s0 = 0;
            while (s0 < n && carveV[row + s0] < furrowAt)
            {
                s0++;
            }

            var inRun = false;
            var low = 0.0;
            for (var k = 0; k <= n && s0 < n; k++)
            {
                var c = k < n ? carveV[row + ((s0 + k) % n)] : 0f;
                if (c < furrowAt)
                {
                    if (!inRun)
                    {
                        furrowRuns++;
                        inRun = true;
                        low = c;
                    }

                    low = Math.Min(low, c);
                }
                else if (inRun)
                {
                    deepest -= low;
                    inRun = false;
                }
            }

            for (var x = 0; x < n; x++)
            {
                if (carveV[row + x] < furrowAt || carveH[row + x] < breakAt)
                {
                    cut++;
                }
            }
        }

        for (var x = 0; x < n; x++)
        {
            var was = carveV[((n - 1) * n) + x] < furrowAt || carveH[((n - 1) * n) + x] < breakAt;
            for (var y = 0; y < n; y++)
            {
                var t = (y * n) + x;
                var isCut = carveV[t] < furrowAt || carveH[t] < breakAt;
                if (isCut && !was)
                {
                    plateRuns++;
                }

                was = isCut;
            }
        }

        var spacing = furrowRuns > 0 ? tile * n / furrowRuns : 0;
        var length = plateRuns > 0 ? tile * n / plateRuns : 0;
        var depth = furrowRuns > 0 ? deepest / furrowRuns : 0;
        return new BarkStatistics(spacing, length, depth, lenticels, lenticelLength, meanAlbedo, (double)cut / (n * (double)n));
    }
}
