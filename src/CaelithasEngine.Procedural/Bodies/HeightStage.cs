using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What <see cref="HeightStage"/> reads: the heights' own Seed, the plates, the share of ocean and what shapes belts
/// and coasts.</summary>
/// <param name="Seed">The body's Seed.</param>
/// <param name="Plates">As <see cref="PlateStage"/> reads them.</param>
/// <param name="OceanShare">0 to 1.</param>
/// <param name="Strength">Of belts and trenches.</param>
/// <param name="ShelfWidth">Of quiet coasts.</param>
/// <param name="CoastRaggedness">Of the coasts.</param>
/// <param name="Scale">What every height is multiplied by: the body's relief, and less on a body too small for it.</param>
internal readonly record struct HeightParameters(
    Seed Seed, PlateParameters Plates, double OceanShare, double Strength, double ShelfWidth, double CoastRaggedness, double Scale) : IRecipe
{
    /// <summary>What all heights are raised by afterwards, in metres: on a body without a sea or without land, so that little
    /// relief brings no ground nearer to the sea's level.</summary>
    public double Lift { get; init; }

    /// <summary>The volcanoes and old ranges asked for; null for none.</summary>
    public LandformParameters? Landforms { get; init; }

    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        Plates.Write(ref writer);
        writer.Write(OceanShare);
        writer.Write(Strength);
        writer.Write(ShelfWidth);
        writer.Write(CoastRaggedness);
        writer.Write(Scale);

        // Only where there is one, so that bodies of the usual relief keep the keys they had before there was another.
        if (Lift != 0)
        {
            writer.Write(Lift);
        }

        Landforms?.Write(ref writer);
    }
}

/// <summary>The Bake's second stage: layer <c>height</c>, metres above the sea, and layer <c>uplift</c>, the metres of it that
/// belts and arcs raised.</summary>
/// <remarks>
/// <para>
/// The sea lies at height 0, on the body's radius, where the asked share of the surface is lower. With no sea, or no land, it
/// lies <see cref="Clear"/> below the lowest ground or above the highest.
/// </para>
/// <para>
/// Height without uplift is the ground as it would be without mountains: erosion takes the land's own level from it. All
/// lengths are shares of the radius, so heights depend on the radius only where a
/// small body couldn't bear them.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class HeightStage : BodyStage<HeightParameters>
{
    /// <summary>The layer of heights.</summary>
    public const string Layer = "height";

    /// <summary>The layer of what belts raised.</summary>
    public const string Uplift = "uplift";

    /// <summary>How far the sea stays from any ground on a body without a sea or without land, in metres before
    /// <see cref="HeightParameters.Scale"/>.</summary>
    public const double Clear = 1_000;

    // Lengths are given as on Earth and used as chords of the unit sphere.
    private const double Km = 1 / 6_371.0;

    // Slower ones neither fold nor open: the plates slide past each other.
    private const double LeastSpeed = 0.12;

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

    public override int Version => 2;

    protected override HeightParameters Read(BodyInput body)
    {
        var tectonics = body.Recipe.Tectonics;
        return new(
            body.Recipe.Seed, PlateParameters.Of(body), body.Nature.OceanShare, tectonics.Strength, tectonics.ShelfWidth, tectonics.CoastRaggedness, ScaleOf(body))
        {
            Lift = LiftOf(body),
            Landforms = LandformParameters.Of(body),
        };
    }

    private static double LiftOf(BodyInput body)
    {
        var usual = MostScale(body);
        var side = body.Nature.OceanShare switch { <= 0 => 1, >= 1 => -1, _ => 0 };
        return side * Clear * Math.Max(0, Math.Min(1, usual) - ScaleOf(body));
    }

    /// <summary>What heights are multiplied by on this body: its relief, and less where a small one couldn't bear it.</summary>
    internal static double ScaleOf(BodyInput body) => Math.Min(body.Recipe.Relief, MostScale(body));

    private static double MostScale(BodyInput body)
    {
        // No height reaches this, and it must stay below half the radius.
        var tectonics = body.Recipe.Tectonics;
        var hasPlates = tectonics.Style == TectonicStyle.Plates;
        var most = hasPlates ? 9_000 + (9_000 * tectonics.Strength) : 16_000;
        var room = (0.45 * body.Recipe.Radius) - CraterGround.RoomOf(body);
        if (LandformParameters.Of(body) is not { } landforms)
        {
            return room / most;
        }

        // Those with a height of their own keep it on a body of any scale, so they take their part of the room first.
        most += landforms.HasVolcanoes ? (hasPlates ? Volcanoes.Most : Volcanoes.MostAlone) * landforms.Height : 0;
        most += landforms.HasRanges ? OldRanges.Most : 0;
        return (room - (1.5 * landforms.MostPinned)) / most;
    }

    protected override BodyMap Run(HeightParameters parameters, BodyStageInput input, GenContext context)
    {
        var grid = input.Grid;
        var (height, uplift) = (new float[grid.Count], new float[grid.Count]);
        var areas = context.Rent<long>(grid.Count);
        context.For(grid.Count, 4096, (from, to) =>
        {
            var area = areas.Span;
            for (var cell = from; cell < to; cell++)
            {
                area[cell] = grid.Area(cell);
            }
        });
        PlateModel? model = null;
        var behind = parameters.Landforms is { Steep: > 0 } && parameters.Plates.Style == TectonicStyle.Plates ? new float[grid.Count] : null;
        if (parameters.Plates.Style == TectonicStyle.Plates)
        {
            model = FromPlates(parameters, input, areas, height, uplift, behind, context);
        }
        else
        {
            FromNoise(parameters.Seed, grid, height, context);
        }

        var sea = LevelAbove(height, areas, parameters.OceanShare, Clear, context);
        byte[]? young = null;
        byte[]? core = null;
        int[]? steep = null;
        byte[]? drowned = null;
        if (parameters.Landforms is { } landforms)
        {
            var isAllSea = parameters.OceanShare >= 1;
            var plain = height.AsSpan().ToArray();
            if (landforms.HasRanges)
            {
                var before = new BodyField(new BodyMap(grid, new BodyLayer<float>(Layer, plain)), Layer, unfinished: false, isForSamples: true);
                var (level, belts) = (sea, uplift.AsSpan().ToArray());
                // They look for their places on the ground, and the shape's is a little different, so they would lie elsewhere there and
                // wander when the coarse map comes. They are low and come with it. Pinned ones are where they are.
                var hasPlaces = grid.Size >= 256;
                var ranges = new OldRanges(parameters.Seed);
                ranges.Place(hasPlaces ? landforms.Ranges : 0, landforms.Pins, landforms.Radius, parameters.Scale, parameters.Seed, place => before.Sample(place) - level, place => belts[grid.CellAt(place)], MeanLand(grid, plain, level));
                core = ranges.Raise(grid, height, uplift, context);
                sea = Settle(uplift.AsSpan().ToArray());
            }

            // The share of sea stays as asked, so it rises for what volcanoes take of it: by a few metres, and by hundreds for the giants
            // of a body without plates. Islands stand by the sea as it is then, so they are placed twice.
            var volcanoes = new Volcanoes(landforms, parameters.Scale, parameters.Seed);
            var fields = new PlateModel.Fields(parameters.Plates.Seed, raggedness: 0, 256);
            var (bare, raised) = (height.AsSpan().ToArray(), uplift.AsSpan().ToArray());
            var ground = new BodyField(new BodyMap(grid, new BodyLayer<float>(Layer, bare)), Layer, unfinished: false, isForSamples: true);
            var rounds = !landforms.HasVolcanoes ? 0 : isAllSea ? 1 : 2;
            for (var round = 1; round <= rounds; round++)
            {
                bare.CopyTo(height, 0);
                raised.CopyTo(uplift, 0);
                volcanoes.Place(
                    parameters.Seed, model, place => model?.OwnerOf(fields.Edge(place)).Plate ?? 0, ground.Sample, sea,
                    isAllSea ? -Clear : double.PositiveInfinity);
                young = volcanoes.Raise(grid, height, uplift, isExact: round == rounds, context);
                sea = Settle(raised);
            }

            if (landforms.HasSteep)
            {
                var least = uplift.AsSpan().ToArray();
                steep = new SteepVolcanoes(landforms, parameters.Scale, parameters.Seed).Raise(grid, height, uplift, sea, behind);
                sea = Settle(least);
            }

            // Last, as they stand by the sea as it is then. All their cells stay under it, so it stays where it is. In a sea without shores
            // and on a body without a sea there are none.
            if (landforms.HasArchipelagos && parameters.OceanShare is > 0 and < 1)
            {
                drowned = Archipelagos.Place(grid, landforms, parameters.Scale, parameters.Seed, height, sea, areas.Span);
            }

            // Without any land the sea lies over the highest ground as before, and nothing rises above that.
            double Settle(float[] least)
            {
                for (var cell = 0; cell < height.Length && isAllSea; cell++)
                {
                    var over = (float)Math.Max(0, height[cell] - Math.Max(plain[cell], sea - Clear));
                    (height[cell], uplift[cell]) = (height[cell] - over, Math.Max(least[cell], uplift[cell] - over));
                }

                return LevelAbove(height, areas, parameters.OceanShare, Clear, context);
            }
        }

        context.For(grid.Count, 4096, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                height[cell] = (float)(((height[cell] - sea) * parameters.Scale) + parameters.Lift);
                uplift[cell] = (float)(uplift[cell] * parameters.Scale);
            }
        });
        var map = new BodyMap(grid, [new BodyLayer<float>(Layer, height), new BodyLayer<float>(Uplift, uplift)]);
        map = young is null ? map : map.With(new BodyLayer<byte>(Volcanoes.Young, young));
        map = core is null ? map : map.With(new BodyLayer<byte>(OldRanges.Core, core));
        map = steep is null ? map : map.With(new BodyLayer<int>(SteepVolcanoes.Layer, steep));
        return drowned is null ? map : map.With(new BodyLayer<byte>(Archipelagos.Layer, drowned));
    }

    private static PlateModel FromPlates(HeightParameters parameters, BodyStageInput input, ReadOnlyMemory<long> areas, float[] height, float[] uplift, float[]? behind, GenContext context)
    {
        var grid = input.Grid;
        var plates = input.Before.Layer<byte>(PlateStage.Layer);
        var model = PlateModel.Create(parameters.Plates);
        var fields = new PlateModel.Fields(parameters.Plates.Seed, parameters.CoastRaggedness, grid.Size);
        var (directions, inland) = (context.Rent<double3>(grid.Count), context.Rent<float>(grid.Count));
        context.For(grid.Count, 512, (from, to) =>
        {
            var place = directions.Span;
            var far = inland.Span;
            for (var cell = from; cell < to; cell++)
            {
                place[cell] = grid.Direction(cell);
                far[cell] = (float)model.Inland(LargeOf(plates[cell], place[cell]), place[cell], fields);
            }
        });

        var coast = LevelAbove(inland, areas, parameters.OceanShare, 1, context);
        var borders = Borders(grid, plates, directions, model, fields, coast, parameters, context);
        Smooth(borders, context);
        var (belt, toBelt) = (context.Rent<int>(grid.Count), context.Rent<float>(grid.Count));
        var search = new NearestEdge(grid, directions, context);
        var closing = Nearest(borders, border => border.Speed > LeastSpeed, belt, toBelt);
        var (ridge, toRidge) = (context.Rent<int>(grid.Count), context.Rent<float>(grid.Count));
        var opening = Nearest(borders, border => border.Speed < -LeastSpeed, ridge, toRidge);

        // Behind a bend the nearest point of a border jumps, which would cut a plateau into sectors.
        var broad = context.Rent<float>(grid.Count);
        context.For(grid.Count, 512, (from, to) =>
        {
            var rise = broad.Span;
            var edges = belt.Span;
            var all = closing.Span;
            var away = toBelt.Span;
            var place = directions.Span;
            for (var cell = from; cell < to; cell++)
            {
                rise[cell] = edges[cell] is >= 0 and var b ? (float)Ground.Broad(all[b].From(place[cell], plates[cell]), away[cell]) : 0;
            }
        });
        var spare = context.Rent<float>(grid.Count);
        Blur(grid, broad, spare, context);

        var ground = new Ground(parameters, grid.Size);
        context.For(grid.Count, 512, (from, to) =>
        {
            var place = directions.Span;
            var far = inland.Span;
            var rise = broad.Span;
            var belts = belt.Span;
            var allBelts = closing.Span;
            var awayFromBelt = toBelt.Span;
            var ridges = ridge.Span;
            var allRidges = opening.Span;
            var awayFromRidge = toRidge.Span;
            for (var cell = from; cell < to; cell++)
            {
                height[cell] = (float)ground.Height(
                    place[cell], plates[cell], far[cell] - coast,
                    belts[cell] is >= 0 and var b ? allBelts[b] : default, awayFromBelt[cell], rise[cell],
                    ridges[cell] is >= 0 and var r ? allRidges[r] : default, awayFromRidge[cell], out var raised);
                uplift[cell] = (float)raised;
                if (behind is not null)
                {
                    behind[cell] = belts[cell] is >= 0 and var trench && Ground.IsBehindTrench(allBelts[trench].From(place[cell], plates[cell])) ? awayFromBelt[cell] : -1;
                }
            }
        });
        Shallow(grid, height, spare, context);
        return model;

        int LargeOf(int plate, double3 place) => plate < model.Large ? plate : model.OwnerOf(fields.Edge(place)).Large;

        Memory<Border> Nearest(Memory<Border> all, Func<Border, bool> wanted, Memory<int> nearest, Memory<float> distance)
        {
            var count = 0;
            foreach (ref readonly var border in all.Span)
            {
                count += wanted(border) ? 1 : 0;
            }

            var (some, points, homes) = (context.Rent<Border>(count), context.Rent<double3>(count), context.Rent<int>(count));
            count = 0;
            var mine = some.Span;
            var at = points.Span;
            var home = homes.Span;
            foreach (ref readonly var border in all.Span)
            {
                if (wanted(border))
                {
                    (mine[count], at[count], home[count]) = (border, border.Point, border.Home);
                    count++;
                }
            }

            search.Find(points, homes, nearest, distance);
            return some;
        }
    }

    // Every side between two cells of different plates, once, seen from the cell with the lower number.
    private static Memory<Border> Borders(
        BodyGrid grid, BodyLayer<byte> plates, Memory<double3> directions, PlateModel model, PlateModel.Fields fields, double coast,
        HeightParameters parameters, GenContext context)
    {
        var count = 0;
        for (var cell = 0; cell < grid.Count; cell++)
        {
            for (var slot = 0; slot < 4; slot++)
            {
                var other = grid.Neighbour(cell, slot);
                count += other > cell && plates[other] != plates[cell] ? 1 : 0;
            }
        }

        var borders = context.Rent<Border>(count);
        var others = context.Rent<int>(count);
        count = 0;
        for (var cell = 0; cell < grid.Count; cell++)
        {
            for (var slot = 0; slot < 4; slot++)
            {
                var other = grid.Neighbour(cell, slot);
                if (other > cell && plates[other] != plates[cell])
                {
                    borders.Span[count].Home = cell;
                    others.Span[count++] = other;
                }
            }
        }

        var swell = PlateModel.Fields.Octaves(parameters.Seed.Derive("belt-swell"), 5, 1, 3, 64);
        context.For(count, 64, (from, to) =>
        {
            for (var k = from; k < to; k++)
            {
                ref var border = ref borders.Span[k];
                var other = others.Span[k];
                var (mine, theirs) = (plates[border.Home], plates[other]);
                var middle = directions.Span[border.Home] + directions.Span[other];
                middle *= 1 / Math.Sqrt((middle.X * middle.X) + (middle.Y * middle.Y) + (middle.Z * middle.Z));
                var edge = fields.Edge(middle);
                border.Point = middle;
                border.Speed = (float)model.Closing(mine, theirs, middle, edge, out border.Across);
                (border.Plate, border.Behind) = (mine, theirs);
                border.Own = (float)Step((model.Inland(model.LargeOf(mine, edge), middle, fields) - coast + (60 * Km)) / (120 * Km));
                border.Other = (float)Step((model.Inland(model.LargeOf(theirs, edge), middle, fields) - coast + (60 * Km)) / (120 * Km));
                border.Swell = (float)Math.Max(0, 0.72 + (1.5 * swell.Sample(middle)));

                // Which of two gives way is the pair's, the same all along.
                var (low, high) = (Math.Min(mine, theirs), Math.Max(mine, theirs));
                border.Above = (parameters.Plates.Seed.At(((ulong)low << 8) | high).Value & 1) == (mine == low ? 0UL : 1UL) ? 1 : 0;
            }
        });
        return borders;
    }

    // Each closing border takes the mean of those around: a belt then tapers off at its end, and changes from one kind to the
    // next over some hundred km, where it would stop as if cut.
    private static void Smooth(Memory<Border> borders, GenContext context)
    {
        const double Reach = 420 * Km;
        var count = borders.Length;
        var before = context.Rent<Border>(count);
        borders.CopyTo(before);
        context.For(count, 32, (from, to) =>
        {
            var all = before.Span;
            for (var k = from; k < to; k++)
            {
                ref var border = ref borders.Span[k];
                if (border.Speed <= LeastSpeed)
                {
                    continue;
                }

                var (sum, push, own, other, above, swell) = (0.0, 0.0, 0.0, 0.0, 0.0, 0.0);
                foreach (ref readonly var near in all)
                {
                    var away = near.Point - border.Point;
                    var square = (away.X * away.X) + (away.Y * away.Y) + (away.Z * away.Z);
                    if (square >= Reach * Reach)
                    {
                        continue;
                    }

                    var weight = 1 - (square / (Reach * Reach));
                    var isTurned = (near.Across.X * border.Across.X) + (near.Across.Y * border.Across.Y) + (near.Across.Z * border.Across.Z) < 0;
                    sum += weight;
                    push += weight * Math.Max(0, near.Speed);
                    own += weight * (isTurned ? near.Other : near.Own);
                    other += weight * (isTurned ? near.Own : near.Other);
                    above += weight * (isTurned ? 1 - near.Above : near.Above);
                    swell += weight * near.Swell;
                }

                (border.Push, border.Own, border.Other) = ((float)(push / sum), (float)(own / sum), (float)(other / sum));
                (border.Above, border.Swell) = ((float)(above / sum), (float)(swell / sum));
            }
        });
    }

    // A gap in the coast one cell wide would reach the depth of the trench in front of it, a hole of 2 km in the land. Earth has
    // none over 1 km on such a grid.
    private static void Shallow(BodyGrid grid, float[] height, Memory<float> before, GenContext context)
    {
        const float Most = 500;
        height.CopyTo(before);
        context.For(grid.Count, 4096, (from, to) =>
        {
            var old = before.Span;
            for (var cell = from; cell < to; cell++)
            {
                var lowest = Math.Min(
                    Math.Min(old[grid.Neighbour(cell, 0)], old[grid.Neighbour(cell, 1)]), Math.Min(old[grid.Neighbour(cell, 2)], old[grid.Neighbour(cell, 3)]));
                height[cell] = Math.Max(old[cell], lowest - Most);
            }
        });
    }

    // Means of neighbours, over about 70 km on Earth at any size of map; at 64² a cell is wider than that.
    private static void Blur(BodyGrid grid, Memory<float> values, Memory<float> next, GenContext context)
    {
        for (var pass = 8 * grid.Size * grid.Size / (256 * 256); pass > 0; pass--)
        {
            context.For(grid.Count, 2048, (from, to) =>
            {
                var value = values.Span;
                var mean = next.Span;
                for (var cell = from; cell < to; cell++)
                {
                    mean[cell] = (value[cell] + value[grid.Neighbour(cell, 0)] + value[grid.Neighbour(cell, 1)]
                        + value[grid.Neighbour(cell, 2)] + value[grid.Neighbour(cell, 3)]) / 5;
                }
            });
            next.CopyTo(values);
        }
    }

    // How high land lies over the sea.
    private static double MeanLand(BodyGrid grid, float[] height, double sea)
    {
        var (sum, all) = (0.0, 0L);
        for (var cell = 0; cell < height.Length; cell++)
        {
            if (height[cell] >= sea)
            {
                (sum, all) = (sum + ((height[cell] - sea) * grid.Area(cell)), all + grid.Area(cell));
            }
        }

        return all == 0 ? 0 : sum / all;
    }

    // From 0 to 1, level at both ends.
    private static double Step(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - (2 * t));
    }

    /// <summary>The level that leaves <paramref name="share"/> of the area below it, by counting: whole numbers and a fixed
    /// number of halvings, so any threads find the same one.</summary>
    private static double LevelAbove(ReadOnlyMemory<float> values, ReadOnlyMemory<long> areas, double share, double clear, GenContext context)
    {
        const int Grain = 16_384;
        var parts = (values.Length + Grain - 1) / Grain;
        var (sums, lows, highs) = (context.Rent<long>(parts), context.Rent<float>(parts), context.Rent<float>(parts));
        context.For(values.Length, Grain, (from, to) =>
        {
            var value = values.Span;
            var area = areas.Span;
            var (low, high, sum) = (float.MaxValue, float.MinValue, 0L);
            for (var cell = from; cell < to; cell++)
            {
                (low, high) = (Math.Min(low, value[cell]), Math.Max(high, value[cell]));
                sum += area[cell];
            }

            (lows.Span[from / Grain], highs.Span[from / Grain], sums.Span[from / Grain]) = (low, high, sum);
        });
        var (least, most, total) = ((double)float.MaxValue, (double)float.MinValue, 0L);
        for (var part = 0; part < parts; part++)
        {
            (least, most, total) = (Math.Min(least, lows.Span[part]), Math.Max(most, highs.Span[part]), total + sums.Span[part]);
        }

        if (share <= 0)
        {
            return least - clear;
        }

        if (share >= 1)
        {
            return most + clear;
        }

        var wanted = (long)(share * total);
        for (var halving = 0; halving < 32; halving++)
        {
            var middle = 0.5 * (least + most);
            context.For(values.Length, Grain, (from, to) =>
            {
                var value = values.Span;
                var area = areas.Span;
                var sum = 0L;
                for (var cell = from; cell < to; cell++)
                {
                    sum += value[cell] < middle ? area[cell] : 0;
                }

                sums.Span[from / Grain] = sum;
            });
            var below = 0L;
            for (var part = 0; part < parts; part++)
            {
                below += sums.Span[part];
            }

            (least, most) = below < wanted ? (middle, most) : (least, middle);
        }

        return least;
    }

    // Today's ground: the octaves whose lattice cells are at least two grid cells wide.
    private static void FromNoise(Seed seed, BodyGrid grid, float[] height, GenContext context)
    {
        var continents = PlateModel.Fields.Octaves(seed.Derive("continents"), EarthRadius / ContinentWavelength, ContinentHeight, ContinentOctaves, grid.Size);
        var detail = PlateModel.Fields.Octaves(seed.Derive("detail"), EarthRadius / DetailWavelength, DetailHeight, DetailOctaves, grid.Size);
        context.For(height.Length, 1024, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                var direction = grid.Direction(cell);
                height[cell] = (float)(continents.Sample(direction) + detail.Sample(direction));
            }
        });
    }

    /// <summary>A point on the border of two plates, seen from one of them.</summary>
    private struct Border
    {
        public double3 Point;
        public double3 Across;
        public int Home;
        public byte Plate;
        public byte Behind;

        /// <summary>How fast they close; below 0 where they part.</summary>
        public float Speed;

        /// <summary>The same around, for a border that closes.</summary>
        public float Push;

        /// <summary>1 where this plate carries land, 0 where it carries sea floor.</summary>
        public float Own;

        /// <summary>The same for the plate behind.</summary>
        public float Other;

        /// <summary>How strong the belt is here along its edge: 0 where it breaks.</summary>
        public float Swell;

        /// <summary>1 when the other plate sinks beneath this one, if both are sea floor.</summary>
        public float Above;

        /// <summary>The border from the side a place lies on. A third plate close by takes the side it lies towards, so that a
        /// belt doesn't stop at that plate's border.</summary>
        public readonly Border From(double3 place, byte plate)
        {
            var away = place - Point;
            var isBehind = plate == Behind || (plate != Plate && (away.X * Across.X) + (away.Y * Across.Y) + (away.Z * Across.Z) > 0);
            return isBehind ? this with { Own = Other, Other = Own, Above = 1 - Above } : this;
        }
    }

    /// <summary>Turns a place's distances into its height.</summary>
    [Deterministic]
    private sealed class Ground(HeightParameters parameters, int size)
    {
        private readonly Fbm _deep = Octaves(parameters, "deep", 4, 280, 5, size);
        private readonly Fbm _banks = Octaves(parameters, "banks", 3.7, 1, 4, size);
        private readonly Fbm _shelf = Octaves(parameters, "shelf", 4, 1, 3, size);
        private readonly Fbm _upland = Octaves(parameters, "upland", 2, 1, 5, size);
        private readonly Fbm _rolling = Octaves(parameters, "rolling", 9, 1, 5, size);
        private readonly Fbm _ridges = Octaves(parameters, "ridges", 22, 1, 3, size);
        private readonly Fbm _islands = Octaves(parameters, "islands", 13, 1, 3, size);

        public double Height(double3 place, byte plate, double inland, in Border nearest, double toBelt, double broad, in Border ridge, double toRidge, out double raised)
        {
            // Continental crust: down the slope, over the shelf, then up from the coast.
            var wide = Math.Max(0.12, 0.95 + (2.6 * _shelf.Sample(place)));
            var shelf = Math.Max(1 * Km, 165 * Km * wide * parameters.ShelfWidth);
            var crust = Step((inland + shelf + (380 * Km)) / (380 * Km));
            var rolling = _rolling.Sample(place);
            var height = 0.0;
            if (crust < 1)
            {
                // The floor sinks as it cools on its way from the ridge: the nearest one on any plate, so that it has no step
                // where plates only slide.
                var age = Math.Min(1, toRidge / (2_700 * Km));
                height = -2_500 - (2_050 * Math.Sqrt(age)) + _deep.Sample(place) + (5_000 * Math.Max(0, _banks.Sample(place) - 0.42));
            }

            if (crust > 0)
            {
                var plain = -170 * Math.Min(1, -inland / shelf);
                if (inland > 0)
                {
                    var upland = Math.Max(0, 0.22 + (1.5 * _upland.Sample(place)));
                    upland *= upland;
                    upland = 1.5 * upland / (1 + (0.9 * upland));
                    var ramp = inland / (inland + (650 * Km));
                    plain = (ramp * ramp * 520) + (inland / (inland + (220 * Km)) * 1_500 * upland)
                        + (Math.Min(1, inland / (250 * Km)) * rolling * (150 + (400 * upland)));
                }

                height += crust * (plain - height);
            }

            raised = 0;
            if (toBelt < 1_500 * Km)
            {
                var belt = nearest.From(place, plate);

                var push = Push(belt);
                var strength = parameters.Strength;
                var rugged = 0.7 + (0.5 * Math.Abs(_ridges.Sample(place)));
                var (own, other) = ((double)belt.Own, (double)belt.Other);

                // Sea floor sinks beneath land: a belt some way inland, and ground that drops to the trench in front of it.
                var front = own * (1 - other);
                var land = Math.Max(crust, 1 - Step(toBelt / (300 * Km)));
                raised += land * front * 4_300 * strength * push * rugged * Bell((toBelt - (230 * Km)) / ((120 + (110 * push)) * Km));

                // Land meets land.
                raised += land * broad * 4_300 * strength * (0.45 + (0.55 * rugged));

                // Sea floor beneath sea floor: a ribbon of islands.
                var arc = (1 - own) * (1 - other);
                raised += arc * belt.Above * 6_000 * strength * push * (arc > 0 ? Math.Clamp(0.55 + (1.5 * _islands.Sample(place)), 0.2, 1.15) : 0) * Bell((toBelt - (210 * Km)) / ((70 + (90 * push)) * Km));

                var trench = Math.Min(1.2, strength * Math.Min(1, belt.Push / 0.5));
                height -= ((1 - own) * other + (arc * (1 - belt.Above))) * 3_000 * trench * Bell(toBelt / (120 * Km));
                height -= (front + (arc * belt.Above)) * (height + 5_500) * Math.Min(1, trench) * (1 - Step(toBelt / (Math.Max(60, 130 + (110 * rolling)) * Km)));
                height += raised;
            }

            if (ridge.Speed < 0 && toRidge < 500 * Km)
            {
                // Land that parts: a valley between raised shoulders.
                var rift = ridge.Own * ridge.Other * Math.Min(1, -ridge.Speed * 2) * parameters.Strength * Math.Min(1.2, ridge.Swell);
                height += rift * ((1_100 * (0.5 + rolling) * Bell(toRidge / (380 * Km))) - (900 * Bell(toRidge / (75 * Km))));
            }

            return height;
        }

        /// <summary>Whether sea floor sinks beneath this side fast enough to melt.</summary>
        public static bool IsBehindTrench(in Border belt) => belt.Own * (1 - belt.Other) > 0.5 && belt.Push * belt.Swell > 0.15;

        /// <summary>How strongly land that meets land rises here, broad and high, more of it on one side.</summary>
        public static double Broad(in Border belt, double toBelt)
        {
            var push = Push(belt);
            var width = (130 + (430 * belt.Above)) * push * push * Km;
            return belt.Own * belt.Other * push * (1 - Step((toBelt - (0.6 * width)) / ((200 * Km) + (0.7 * width))));
        }

        // Grows fast at first: slow edges have belts too, and fast ones don't pile up without end.
        private static double Push(in Border belt)
        {
            var push = belt.Push * belt.Swell / 0.6;
            return push * 1.35 / (0.35 + push);
        }

        private static double Bell(double t)
        {
            var rest = Math.Max(0, 1 - (t * t));
            return rest * rest;
        }

        private static Fbm Octaves(HeightParameters parameters, string name, double frequency, double amplitude, int most, int size) =>
            PlateModel.Fields.Octaves(parameters.Seed.Derive(name), frequency, amplitude, most, size);
    }
}
