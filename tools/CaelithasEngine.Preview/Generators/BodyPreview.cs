using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Preview.Generators;

/// <summary>
/// A body Recipe file: any field of <see cref="BodyRecipe"/>, <see cref="Tectonics"/> and <see cref="Landforms"/> left out keeps its default.
/// <c>Layer</c> is what the map shows, <c>Width</c> its width in pixels, an even number from 16 to 4096, and <c>Size</c> the
/// cells along a cube face's edge, 64 for the shape and 256 for the coarse map. <c>World</c> is a starting point:
/// <c>temperate</c>, <c>desert</c>, <c>ocean</c> or <c>frozen</c>. Any of <c>Light</c> to <c>Year</c> gives the body an orbit,
/// Earth's but for what is said: watts per square metre, degrees, hours and Earth's days. <c>Natural</c> gives it the volcanoes and
/// old ranges it would have by itself, but for what is said, and <c>Lakes</c> the lakes its Climate would.
/// </summary>
internal sealed record BodyFile(
    string Layer = "height",
    int Width = 512,
    int Size = 256,
    double? Radius = null,
    double? Relief = null,
    double? OceanShare = null,
    bool NoPlates = false,
    int? Plates = null,
    double? PlateSpread = null,
    double? Strength = null,
    double? Drift = null,
    double? Scatter = null,
    double? ShelfWidth = null,
    double? CoastRaggedness = null,
    string? World = null,
    double? Mass = null,
    double? Pressure = null,
    double? MeanTemperature = null,
    double? TemperatureContrast = null,
    double? SeasonSwing = null,
    double? Rainfall = null,
    double? RainFactor = null,
    double? SmallestRiver = null,
    double? SmallestValley = null,
    double? Valleys = null,
    double? VolcanoChains = null,
    double? VolcanoHeight = null,
    double? SteepVolcanoes = null,
    double? OldRanges = null,
    double? YoungRanges = null,
    bool Natural = false,
    bool Lakes = false,
    double? Light = null,
    double? Tilt = null,
    double? Eccentricity = null,
    double? Midsummer = null,
    double? Day = null,
    double? Year = null,
    double? Latitude = null,
    double? Longitude = null,
    int Places = 3);

/// <summary>
/// The Bake of a body: one of its layers as a map in Mollweide's projection, on which equal areas are equal. <c>height</c> in
/// the colours of an atlas with shaded hills, <c>plate</c> each plate in a colour of its own, lighter on land, with white
/// borders, <c>uplift</c> what the belts raised, on a grey map, and <c>water</c> the heights with lakes and with rivers, wider
/// the more land they drain. <c>temperature</c> is the yearly mean on the ground and <c>season</c> how far summer lies above it,
/// each with the coasts. <c>rain</c> is the year's rain and snow and <c>runoff</c> what rivers get of it, both with arrows for the
/// year's mean wind, longer the stronger it is. <c>hardness</c> is how well rock withstands rivers, light where it is hard.
/// <c>class</c> is the Surface Class, each of the default table in a colour like its ground's. <c>rivers</c> makes every Bake Region,
/// a minute of work, and shows all rivers as they are in the game, with each place where one loses water in red, larger the more.
/// <c>farRivers</c> looks straight down from 90 and from 1,200 km at <c>Places</c> places on rivers, the first at <c>Latitude</c> and <c>Longitude</c> if given, and
/// counts how much of the rivers wide enough to show isn't drawn. Its picture is that place's, or else from each height the one's where most is missing, with that in red.
/// </summary>
internal sealed class BodyPreview : PreviewGenerator<BodyFile>
{
    private static readonly JsonTypeInfo<BodyFile> File = new BodyFileJson(PreviewJson.RecipeOptions()).BodyFile;

    private const string Water = "water";
    private const string Season = "season";
    private const string AllRivers = "rivers";
    private const string FarRivers = "farRivers";

    // Regions made at once for that, beside the Seeds that run side by side.
    private const int RegionsAtOnce = 4;

    // Degrees Celsius: white at freezing, so blue is ice and yellow to red is warm.
    private static readonly (float Height, Rgba Colour)[] Warmth =
    [
        (-90, new(48, 18, 84)), (-60, new(74, 56, 150)), (-30, new(56, 112, 196)), (-10, new(140, 190, 230)), (0, new(244, 246, 248)), (10, new(214, 226, 150)),
        (20, new(246, 208, 92)), (30, new(238, 130, 52)), (45, new(190, 40, 40)), (65, new(96, 12, 40)),
    ];

    // Kelvin above the mean.
    private static readonly (float Height, Rgba Colour)[] Swing =
        [(0, new(28, 30, 62)), (5, new(48, 84, 130)), (10, new(60, 140, 140)), (20, new(150, 196, 110)), (30, new(246, 214, 92)), (45, new(250, 250, 220))];

    // Metres of water a year, sand to blue as rain maps have it.
    private static readonly (float Height, Rgba Colour)[] Wetness =
    [
        (0, new(236, 220, 180)), (0.1f, new(226, 196, 130)), (0.25f, new(214, 206, 120)), (0.5f, new(150, 196, 110)), (1, new(60, 160, 120)), (1.5f, new(30, 120, 170)),
        (2.2f, new(30, 60, 150)), (4, new(60, 10, 90)), (8, new(220, 40, 160)), (16, new(255, 220, 250)),
    ];

    // By the rows of SurfaceClasses.Default.
    private static readonly Rgba[] Classes =
    [
        new(44, 98, 160), new(90, 160, 220), new(240, 246, 252), new(40, 34, 36), new(84, 66, 62), new(150, 144, 138), new(188, 184, 176), new(150, 160, 130), new(232, 200, 130),
        new(204, 180, 140), new(206, 190, 84), new(110, 160, 60), new(20, 96, 40), new(56, 100, 84), new(190, 200, 120), new(140, 160, 86), new(20, 120, 90), new(70, 136, 60),
    ];

    private static readonly Rgba ArrowColour = new(20, 20, 26);

    // Metres, and the colour there: an atlas's.
    private static readonly (float Height, Rgba Colour)[] Atlas =
    [
        (-9_000, new(8, 18, 60)), (-6_000, new(16, 40, 96)), (-4_500, new(26, 66, 130)), (-3_000, new(44, 98, 160)), (-1_500, new(74, 136, 188)),
        (-250, new(120, 180, 214)), (-0.01f, new(170, 214, 230)), (0, new(96, 150, 84)), (250, new(130, 170, 96)), (600, new(186, 190, 120)),
        (1_200, new(196, 164, 104)), (2_200, new(160, 116, 78)), (3_500, new(150, 120, 108)), (5_000, new(240, 240, 244)), (9_000, new(255, 255, 255)),
    ];

    private static readonly (float Height, Rgba Colour)[] Raised =
        [(0, new(150, 150, 150)), (300, new(214, 176, 120)), (1_500, new(196, 96, 60)), (4_000, new(120, 24, 40)), (9_000, new(60, 0, 40))];

    private static readonly Rgba LakeColour = new(36, 92, 170);
    private static readonly Rgba RiverColour = new(24, 70, 150);

    public override string Id => "body";

    // Any stage's Version moves it.
    public override int Version { get; } = BodyBakes.DefaultStages().Sum(stage => stage.Version);

    // The Bake is Gameplay Output: its picture must match exactly.
    public override bool ExactPictures => true;

    public override string Summary => """a generated body's map: {"layer": "height" | "plate" | "uplift" | "water" | "temperature" | "season" | "rain" | "runoff" | "hardness" | "class" | "rivers" | "farRivers", "width": 512, "size": 64 | 256, "relief": 1, "oceanShare": 0.7, "plates": 24, "drift": 0.8, "volcanoChains": 3, "steepVolcanoes": 1, "oldRanges": 1, "youngRanges": 1, ...} (any number of a BodyRecipe and its Tectonics; "noPlates": true for noise alone; "natural": true for the volcanoes and old ranges it would have; "lakes": true for its Climate's lakes; "world": "temperate" | "desert" | "ocean" | "frozen" | "rocky" to start from; "light", "tilt", "eccentricity", "midsummer", "day", "year" for an orbit)""";

    protected override JsonTypeInfo<BodyFile> FileType => File;

    protected override PreviewRecipe Prepare(BodyFile file)
    {
        if (file.Width is < 16 or > 4096 || file.Width % 2 != 0)
        {
            throw new RecipeException($"A body map's width is an even number from 16 to 4096, not {file.Width}.");
        }

        if (file.Size is not (64 or 256))
        {
            throw new RecipeException($"A body map has 64 or 256 cells along a cube face's edge, not {file.Size}.");
        }

        if (file.Layer is not (HeightStage.Layer or HeightStage.Uplift or PlateStage.Layer or Water or ClimateStage.Temperature or Season or RainStage.Rain or RainStage.Runoff or ErosionStage.Hardness or SurfaceClassStage.Layer or AllRivers or FarRivers))
        {
            throw new RecipeException($"A body map shows the layer 'height', 'plate', 'uplift', 'water', 'temperature', 'season', 'rain', 'runoff', 'hardness', 'class', 'rivers' or 'farRivers', not '{file.Layer}'.");
        }

        if (file.World is not (null or "temperate" or "desert" or "ocean" or "frozen" or "rocky"))
        {
            throw new RecipeException($"A body's world is 'temperate', 'desert', 'ocean', 'frozen' or 'rocky', not '{file.World}'.");
        }

        var recipe = new Recipe(file);
        try
        {
            // The Bake would take the nearest value; in a file one outside its range is most likely a mistake.
            var report = recipe.For(0).Check();
            if (report.Checks[(int)BodyConstraint.InRange].Outcome != CheckOutcome.Held)
            {
                throw new RecipeException($"A value lies outside its range. The nearest body is {report.Made}.");
            }
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new RecipeException(exception.Message, exception);
        }

        return recipe;
    }

    private sealed class Recipe(BodyFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed)
        {
            var writer = new RecipeWriter(stackalloc byte[256]);
            try
            {
                foreach (var stage in BodyBakes.DefaultStages())
                {
                    writer.Write(stage.Id);
                    writer.Write(stage.Version);
                }

                writer.Write(file.Size);
                For(seed).Write(ref writer);
                if (file.Layer == AllRivers)
                {
                    writer.Write(BodyRegions.Version);
                    writer.Write(new RegionErosionStage().Version);
                }

                return writer.Hash();
            }
            finally
            {
                writer.Dispose();
            }
        }

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var map = BodyBakes.BakeNow(For(seed), file.Size, scratch);
            if (file.Layer == FarRivers)
            {
                return LookFromAfar(seed, map);
            }

            var climate = new BodyClimate(map, For(seed));
            var sums = file.Layer == AllRivers ? RiverSums.Of(For(seed), map, RegionsAtOnce) : null;
            var image = Draw(map, climate, sums, WindInput.Of(For(seed), BodyNature.Of(For(seed))), new GenContext(scratch));
            var (rain, runoff) = (map.Layer<float>(RainStage.Rain), map.Layer<float>(RainStage.Runoff));
            var height = map.Layer<float>(HeightStage.Layer).Values;
            var (land, all, low, high) = (0L, 0L, float.MaxValue, float.MinValue);
            var (warmth, fallen, left) = (0.0, 0.0, 0.0);
            for (var cell = 0; cell < height.Length; cell++)
            {
                var area = map.Grid.Area(cell);
                all += area;
                land += height[cell] >= 0 ? area : 0;
                fallen += rain[cell] * (double)area;
                left += height[cell] >= 0 ? runoff[cell] * (double)area : 0;
                warmth += climate.MeanAt(map.Grid.Direction(cell), Math.Max(0, height[cell])) * area;
                (low, high) = (Math.Min(low, height[cell]), Math.Max(high, height[cell]));
            }

            return new PreviewOutput
            {
                Image = image,
                Hash = ContentHash.Of(image),
                Metrics = sums is not null ? MetricsOf(sums) : [new("landPercent", Math.Round(land * 100.0 / all, 2)), new("highest", Math.Round(high)), new("lowest", Math.Round(low)), new("meanCelsius", Math.Round((warmth / all) - 273.15, 2)), new("meanRain", Math.Round(fallen / all, 3)), new("landRunoff", Math.Round(left / Math.Max(1, land), 3))],
            };
        }

        public BodyRecipe For(ulong seed)
        {
            var recipe = file.World switch
            {
                "temperate" => BodyRecipe.Temperate,
                "desert" => BodyRecipe.Desert,
                "ocean" => BodyRecipe.Ocean,
                "rocky" => BodyRecipe.Rocky,
                "frozen" => BodyRecipe.Frozen,
                _ => new BodyRecipe(),
            } with { Seed = Seed.From(seed) };
            const double Degree = Math.PI / 180;
            var earth = new BodyOrbit();
            var hasOrbit = file.Light.HasValue || file.Tilt.HasValue || file.Eccentricity.HasValue || file.Midsummer.HasValue || file.Day.HasValue || file.Year.HasValue;
            var tectonics = recipe.Tectonics;
            return recipe with
            {
                Radius = file.Radius ?? recipe.Radius,
                Relief = file.Relief ?? recipe.Relief,
                OceanShare = file.OceanShare ?? recipe.OceanShare,
                Mass = file.Mass,
                Pressure = file.Pressure ?? recipe.Pressure,
                MeanTemperature = file.MeanTemperature ?? recipe.MeanTemperature,
                TemperatureContrast = file.TemperatureContrast ?? recipe.TemperatureContrast,
                SeasonSwing = file.SeasonSwing ?? recipe.SeasonSwing,
                Rainfall = file.Rainfall ?? recipe.Rainfall,
                RainFactor = file.RainFactor ?? recipe.RainFactor,
                SmallestRiver = file.SmallestRiver ?? recipe.SmallestRiver,
                SmallestValley = file.SmallestValley ?? recipe.SmallestValley,
                Valleys = file.Valleys ?? recipe.Valleys,
                Landforms = new Landforms { VolcanoChains = file.VolcanoChains ?? (file.Natural ? null : 0), VolcanoHeight = file.VolcanoHeight ?? 1, SteepVolcanoes = file.SteepVolcanoes ?? (file.Natural ? null : 0), OldRanges = file.OldRanges ?? (file.Natural ? null : 0), YoungRanges = file.YoungRanges ?? (file.Natural ? null : 0) },
                Orbit = !hasOrbit ? null : earth with
                {
                    Light = file.Light ?? earth.Light,
                    Tilt = file.Tilt * Degree ?? earth.Tilt,
                    Eccentricity = file.Eccentricity ?? earth.Eccentricity,
                    Midsummer = file.Midsummer * Degree ?? earth.Midsummer,
                    Day = file.Day * 3_600 ?? earth.Day,
                    Year = file.Year * 86_400 ?? earth.Year,
                },
                Lakes = file.Lakes ? Procedural.Bodies.Lakes.Natural : recipe.Lakes,
                Tectonics = tectonics with
                {
                    Style = file.NoPlates ? TectonicStyle.None : TectonicStyle.Plates,
                    Plates = file.Plates,
                    PlateSpread = file.PlateSpread ?? tectonics.PlateSpread,
                    Strength = file.Strength ?? tectonics.Strength,
                    Drift = file.Drift,
                    Scatter = file.Scatter,
                    ShelfWidth = file.ShelfWidth ?? tectonics.ShelfWidth,
                    CoastRaggedness = file.CoastRaggedness ?? tectonics.CoastRaggedness,
                },
            };
        }

        // In kilometres: where small rivers begin to show, and where large ones alone do.
        private static readonly int[] Heights = [90, 1_200];

        private PreviewOutput LookFromAfar(ulong seed, BodyMap map)
        {
            var (recipe, random) = (For(seed), new Random((int)seed));
            var (places, heights, drained) = (new List<double3>(), map.Layer<float>(HeightStage.Layer), map.Layer<float>(DrainageStage.Drained));
            if (file.Latitude is { } latitude && file.Longitude is { } longitude)
            {
                var (up, around) = (latitude * Math.PI / 180, longitude * Math.PI / 180);
                places.Add(new double3(Math.Cos(up) * Math.Cos(around), Math.Cos(up) * Math.Sin(around), Math.Sin(up)));
            }

            // On land that drains more than most.
            var wet = Enumerable.Range(0, map.Grid.Count).Where(cell => heights[cell] > 0).OrderByDescending(cell => drained[cell]).ToArray();
            while (places.Count < file.Places)
            {
                places.Add(map.Grid.Direction(wet[random.Next(wet.Length / 8)]));
            }

            var sight = RiverSight.Of(recipe, map, places, 2 * Heights[^1] * 1_000.0 * 0.75, RegionsAtOnce);
            var image = new RgbaImage(Heights.Length * RiverSight.Lines, RiverSight.Lines);
            var pixels = Array.ConvertAll(Heights, _ => new byte[RiverSight.Lines * RiverSight.Lines]);
            var counts = new RiverSight.Count[Heights.Length * places.Count];
            Parallel.For(0, counts.Length, new ParallelOptions { MaxDegreeOfParallelism = RegionsAtOnce }, k =>
                counts[k] = sight.Look(places[k / Heights.Length], Heights[k % Heights.Length] * 1_000.0));

            // The place asked for, or from each height the one where most is missing.
            Parallel.For(0, Heights.Length, k =>
            {
                var place = file.Latitude is null ? Enumerable.Range(0, places.Count).MaxBy(at => counts[(at * Heights.Length) + k].Lost) : 0;
                counts[(place * Heights.Length) + k] = sight.Look(places[place], Heights[k] * 1_000.0, pixels[k]);
            });
            var metrics = new List<Metric>();
            for (var k = 0; k < Heights.Length; k++)
            {
                var all = new RiverSight.Count();
                for (var place = 0; place < places.Count; place++)
                {
                    all.Add(counts[(place * Heights.Length) + k]);
                }

                metrics.Add(new($"km{Heights[k]}Length", Math.Round(all.Length / 1_000)));
                metrics.Add(new($"km{Heights[k]}MissingPercent", Math.Round(100 * all.Lost, 2)));
                metrics.Add(new($"km{Heights[k]}FirstPercent", Math.Round(100 * counts[k].Lost, 2)));
                metrics.Add(new($"km{Heights[k]}Gaps", all.Gaps));
                metrics.Add(new($"km{Heights[k]}StrayPixels", all.Strays));
                foreach (var cause in Enum.GetValues<RiverSight.Cause>())
                {
                    metrics.Add(new($"km{Heights[k]}{cause}Percent", Math.Round(100 * all.Missing[(int)cause] / Math.Max(1, all.Length), 2)));
                }

                for (var level = 0; level < all.Levels.Length; level++)
                {
                    if (all.Nodes[level] > 0)
                    {
                        metrics.Add(new($"km{Heights[k]}Level{level}Nodes", Math.Round(all.Nodes[level] / (double)places.Count, 1)));
                    }

                    if (all.Levels[level] > 0)
                    {
                        metrics.Add(new($"km{Heights[k]}Level{level}Percent", Math.Round(100 * all.Levels[level] / all.Length, 1)));
                    }
                }

                for (var at = 0; at < pixels[k].Length; at++)
                {
                    image.Set((k * RiverSight.Lines) + (at % RiverSight.Lines), at / RiverSight.Lines, pixels[k][at] switch { 1 or 3 => RiverColour, 2 => new(220, 30, 30), 4 => new(250, 140, 0), _ => new(214, 220, 200) });
                }
            }

            return new PreviewOutput { Image = image, Hash = ContentHash.Of(image), Metrics = [.. metrics] };
        }

        private RgbaImage Draw(BodyMap map, BodyClimate climate, RiverSums? sums, WindInput wind, GenContext context)
        {
            var (width, lines) = (file.Width, file.Width / 2);
            var image = new RgbaImage(width, lines);
            image.Fill(0, 0, width, lines, new Rgba(18, 20, 24));
            var ground = new BodyField(map, HeightStage.Layer);
            var uplift = map.Layer<float>(HeightStage.Uplift);
            var plates = map.Layer<byte>(PlateStage.Layer);
            var hardness = map.Layer<byte>(ErosionStage.Hardness);
            var lakes = map.Layer<int>(DrainageStage.Lake);
            var classes = map.Layer<byte>(SurfaceClassStage.Layer);
            var heights = map.Layer<float>(HeightStage.Layer);
            var water = file.Layer is RainStage.Rain or RainStage.Runoff ? new BodyField(map, file.Layer) : null;
            for (var y = 0; y < lines; y++)
            {
                var up = 1 - (2 * (y + 0.5) / lines);
                var turn = DetMath.Asin(up);
                var sinLatitude = Math.Clamp(((2 * turn) + DetMath.Sin(2 * turn)) / Math.PI, -1, 1);
                var cosLatitude = Math.Sqrt(1 - (sinLatitude * sinLatitude));
                for (var x = 0; x < width; x++)
                {
                    var right = (2 * (x + 0.5) / width) - 1;
                    if ((right * right) + (up * up) >= 1)
                    {
                        continue;
                    }

                    var longitude = Math.PI * right / Math.Sqrt(1 - (up * up));
                    var (sin, cos) = (DetMath.Sin(longitude), DetMath.Cos(longitude));
                    var place = new double3(cosLatitude * cos, cosLatitude * sin, sinLatitude);
                    var metres = ground.Sample(place, out var slope);

                    // Lit from the north-west. The sea's floor is steeper than land, so it is shaded less.
                    var east = (slope.Y * cos) - (slope.X * sin);
                    var north = (slope.Z * cosLatitude) - (sinLatitude * ((slope.X * cos) + (slope.Y * sin)));
                    var light = Math.Clamp(1 + ((east - north) * (metres < 0 ? 1.4e-6 : 3.4e-6)), 0.55, 1.35);
                    var cell = map.Grid.CellAt(place);
                    image.Set(x, y, file.Layer switch
                    {
                        HeightStage.Layer => Lit(Ramp(Atlas, metres), light),
                        Water when lakes[cell] >= 0 => LakeColour,
                        ClimateStage.Temperature => Outlined(Ramp(Warmth, climate.MeanAt(place, Math.Max(0, metres)) - 273.15), IsCoast(map.Grid, heights, cell)),
                        Season => Outlined(Ramp(Swing, climate.SwingAt(place)), IsCoast(map.Grid, heights, cell)),
                        RainStage.Rain or RainStage.Runoff => Outlined(Ramp(Wetness, water!.Sample(place, out _)), IsCoast(map.Grid, heights, cell)),
                        Water or AllRivers => Lit(Ramp(Atlas, metres), light),
                        ErosionStage.Hardness => Outlined(new Rgba(hardness[cell], hardness[cell], hardness[cell]), IsCoast(map.Grid, heights, cell)),
                        SurfaceClassStage.Layer => Lit(Classes[classes[cell]], light),
                        HeightStage.Uplift => Lit(Ramp(Raised, uplift[cell]), metres < 0 ? 0.6 * light : light),
                        _ => IsBorder(map.Grid, plates, cell) ? new Rgba(255, 255, 255) : Lit(OfPlate(plates[cell]), metres < 0 ? 0.55 * light : light),
                    });
                }
            }

            if (sums is not null)
            {
                DrawSums(sums, BodyGrid.Whole(map.Grid.Size * BakeRegions.Fineness), image);
            }
            else if (file.Layer == Water)
            {
                DrawRivers(map, image);
            }
            else if (water is not null)
            {
                DrawWind(new Winds(wind, map, context), image);
            }

            return image;
        }

        // Losses by cause, and of those a player sees, a river a tenth narrower or more: how many, how long and how wide. And where one goes on a tenth, or
        // half, wider at once than all that comes to it.
        private static Metric[] MetricsOf(RiverSums sums)
        {
            var metrics = new List<Metric> { new("cellsSmall", sums.Cells.Small), new("cellsLarge", sums.Cells.Large), new("endDry", sums.Dry), new("crossings", sums.Crossings.Count), new("fromNothing", sums.Gaps.Count(gap => gap.Came == 0)) };
            foreach (var cause in Enum.GetValues<RiverSums.Cause>())
            {
                var name = char.ToLowerInvariant(cause.ToString()[0]) + cause.ToString()[1..];
                var losses = sums.Gaps.Where(gap => gap.Cause == cause && gap.IsLoss).ToArray();
                var seen = losses.Where(gap => gap.Width < 0.9 * gap.Widest).OrderBy(gap => gap.Width / gap.Widest).ToArray();
                metrics.Add(new($"{name}Losses", losses.Length));
                metrics.Add(new($"{name}Narrower", seen.Length));
                metrics.Add(new($"{name}Halved", seen.Count(gap => gap.Width < 0.5 * gap.Widest)));
                metrics.Add(new($"{name}NarrowerCells", seen.Sum(gap => gap.Length)));
                metrics.Add(new($"{name}WidestLost", losses.Length == 0 ? 0 : Math.Round(losses.Max(gap => gap.Widest - gap.Width), 1)));
                metrics.Add(new($"{name}Wider", sums.Gaps.Count(gap => gap.Cause == cause && !gap.IsEven && gap.Wider > 1.1)));
                metrics.Add(new($"{name}HalfWider", sums.Gaps.Count(gap => gap.Cause == cause && !gap.IsEven && gap.Wider > 1.5)));
            }

            return [.. metrics];
        }

        // Every river, and over them the places where one loses water.
        private static void DrawSums(RiverSums sums, BodyGrid grid, RgbaImage image)
        {
            foreach (var (cell, down, width, isLarge) in sums.Ways.OrderBy(way => way.Width))
            {
                var (x, y) = OnMap(grid.Direction(cell), image);
                var (toX, toY) = down < 0 ? (x, y) : OnMap(grid.Direction(down), image);
                if (Math.Abs(toX - x) < image.Width / 4)
                {
                    DrawLine(image, x, y, toX, toY, (isLarge ? 1.5 : 0.7) * image.Width / 2400.0, RiverColour);
                }
            }

            foreach (var gap in sums.Gaps.Where(gap => gap.IsLoss && gap.Width < 0.9 * gap.Widest))
            {
                var (x, y) = OnMap(grid.Direction(gap.Cell), image);
                DrawLine(image, x, y, x, y, Math.Clamp((gap.Widest - gap.Width) / 10, 2, 9) * image.Width / 2400.0, new Rgba(220, 30, 30));
            }
        }

        // From each cell that drains enough land to the next one, thin rivers first.
        private static void DrawRivers(BodyMap map, RgbaImage image)
        {
            var (grid, drained) = (map.Grid, map.Layer<float>(DrainageStage.Drained));
            var (downstream, lakes) = (map.Layer<byte>(DrainageStage.Downstream), map.Layer<int>(DrainageStage.Lake));

            // In steradians: on Earth about 60,000 km² for the thinnest, then four times as much for each step.
            for (var (width, least) = (1, 0.0015f); width <= 4; width++, least *= 4)
            {
                for (var cell = 0; cell < grid.Count; cell++)
                {
                    if (downstream[cell] != DrainageStage.Ends && lakes[cell] < 0 && drained[cell] >= least && (width == 4 || drained[cell] < least * 4))
                    {
                        var (x, y) = OnMap(grid.Direction(cell), image);
                        var (toX, toY) = OnMap(grid.Direction(grid.Neighbour(cell, downstream[cell])), image);

                        // Not across the map's rim, where the way goes on at the other end.
                        if (Math.Abs(toX - x) < image.Width / 4)
                        {
                            DrawLine(image, x, y, toX, toY, width * image.Width / 2400.0, RiverColour);
                        }
                    }
                }
            }
        }

        // An arrow every five degrees or so, for the mean of the year's winds there.
        private static void DrawWind(Winds winds, RgbaImage image)
        {
            const int Rows = 34;
            var belts = Array.ConvertAll(Enumerable.Range(0, Winds.Seasons).ToArray(), winds.Belts);
            for (var row = 1; row < Rows - 1; row++)
            {
                var latitude = (((row + 0.5) / Rows) - 0.5) * Math.PI;
                var (z, across) = (DetMath.Sin(latitude), DetMath.Cos(latitude));
                var columns = (int)(1.6 * Rows * across);
                for (var column = 0; column < columns; column++)
                {
                    var longitude = ((((column + (row % 2 * 0.5) + 0.25) / columns) * 2) - 1) * Math.PI;
                    var (cos, sin) = (DetMath.Cos(longitude), DetMath.Sin(longitude));
                    var place = new double3(across * cos, across * sin, z);
                    var (east, north) = (0.0, 0.0);
                    foreach (var season in belts)
                    {
                        var (eastward, northward) = winds.At(season, place);
                        (east, north) = (east + (eastward / belts.Length), north + (northward / belts.Length));
                    }

                    // 10 m/s are 0.1 of a radian long.
                    var way = new double3((-sin * east) - (z * cos * north), (cos * east) - (z * sin * north), across * north) * 0.005;
                    var (from, to) = (place - way, place + way);
                    var (x, y) = OnMap(from * (1 / Math.Sqrt(double3.Dot(from, from))), image);
                    var (toX, toY) = OnMap(to * (1 / Math.Sqrt(double3.Dot(to, to))), image);
                    var (right, down) = (toX - x, toY - y);
                    if (Math.Abs(right) > image.Width / 4)
                    {
                        continue;
                    }

                    var width = image.Width / 1100.0;
                    DrawLine(image, x, y, toX, toY, width, ArrowColour);
                    DrawLine(image, toX, toY, toX - (0.35 * right) + (0.2 * down), toY - (0.35 * down) - (0.2 * right), width, ArrowColour);
                    DrawLine(image, toX, toY, toX - (0.35 * right) - (0.2 * down), toY - (0.35 * down) + (0.2 * right), width, ArrowColour);
                }
            }
        }

        private static void DrawLine(RgbaImage image, double x, double y, double toX, double toY, double width, Rgba colour)
        {
            var steps = (int)Math.Ceiling(2 * Math.Max(Math.Abs(toX - x), Math.Abs(toY - y))) + 1;
            var reach = (int)Math.Ceiling(width / 2);
            for (var k = 0; k <= steps; k++)
            {
                var (atX, atY) = (x + ((toX - x) * k / steps), y + ((toY - y) * k / steps));
                for (var row = (int)atY - reach; row <= (int)atY + reach; row++)
                {
                    for (var column = (int)atX - reach; column <= (int)atX + reach; column++)
                    {
                        var (right, down) = (column + 0.5 - atX, row + 0.5 - atY);
                        var isNear = (right * right) + (down * down) <= Math.Max(0.5, width * width / 4);
                        if (isNear && column >= 0 && column < image.Width && row >= 0 && row < image.Height)
                        {
                            image.Set(column, row, colour);
                        }
                    }
                }
            }
        }

        // Mollweide forwards: the angle from the latitude, by Newton's steps.
        private static (double X, double Y) OnMap(double3 place, RgbaImage image)
        {
            var latitude = DetMath.Asin(Math.Clamp(place.Z, -1, 1));
            var turn = latitude;
            for (var step = 0; step < 12; step++)
            {
                turn -= ((2 * turn) + DetMath.Sin(2 * turn) - (Math.PI * place.Z)) / Math.Max(1e-6, 2 + (2 * DetMath.Cos(2 * turn)));
            }

            var right = DetMath.Atan2(place.Y, place.X) / Math.PI * DetMath.Cos(turn);
            return ((right + 1) * image.Width / 2, (1 - DetMath.Sin(turn)) * image.Height / 2);
        }

        private static bool IsBorder(BodyGrid grid, BodyLayer<byte> plates, int cell)
        {
            for (var slot = 0; slot < 4; slot++)
            {
                if (plates[grid.Neighbour(cell, slot)] != plates[cell])
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsCoast(BodyGrid grid, BodyLayer<float> heights, int cell)
        {
            for (var slot = 0; slot < 4 && heights[cell] >= 0; slot++)
            {
                if (heights[grid.Neighbour(cell, slot)] < 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static Rgba Outlined(Rgba colour, bool isLine) =>
            isLine ? new((byte)(colour.R * 0.45), (byte)(colour.G * 0.45), (byte)(colour.B * 0.45)) : colour;

        // Neighbouring numbers get far apart colours.
        private static Rgba OfPlate(int plate)
        {
            var hue = plate * 0.381966 % 1;
            return new Rgba(Channel(hue), Channel(hue + (1 / 3.0)), Channel(hue + (2 / 3.0)));

            static byte Channel(double t) => (byte)(150 + (80 * DetMath.Cos(2 * Math.PI * t)));
        }

        private static Rgba Ramp((float Height, Rgba Colour)[] stops, double metres)
        {
            for (var k = 1; k < stops.Length; k++)
            {
                if (metres < stops[k].Height)
                {
                    var (from, to) = (stops[k - 1], stops[k]);
                    var t = Math.Clamp((metres - from.Height) / (to.Height - from.Height), 0, 1);
                    return new Rgba(Mix(from.Colour.R, to.Colour.R, t), Mix(from.Colour.G, to.Colour.G, t), Mix(from.Colour.B, to.Colour.B, t));
                }
            }

            return stops[^1].Colour;

            static byte Mix(byte a, byte b, double t) => (byte)(a + ((b - a) * t));
        }

        private static Rgba Lit(Rgba colour, double light) =>
            new((byte)Math.Min(255, colour.R * light), (byte)Math.Min(255, colour.G * light), (byte)Math.Min(255, colour.B * light));
    }
}

// The adapter's own source-generated context, with the shared Recipe-file options: a new Generator adds nothing to PreviewJson.
[JsonSerializable(typeof(BodyFile))]
internal sealed partial class BodyFileJson : JsonSerializerContext
{
}
