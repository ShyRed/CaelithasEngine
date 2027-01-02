using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>Ice on a body's water (<see cref="LastingIce"/>): where it lies, and who it carries.</summary>
public sealed class LastingIceTests
{
    // By the Climate alone: all of a frozen world's sea, the poles of a mild one, none of a hot one's. Thicker where it is colder, and nowhere thinner than asked for.
    [Theory]
    [InlineData("frozen", 1, 1)]
    [InlineData("mild", 0.02, 0.3)]
    [InlineData("hot", 0, 0)]
    public void Sea_IsIce_WhereNoSummerMeltsIt(string world, double least, double most)
    {
        var recipe = (world switch { "frozen" => BodyRecipe.Frozen, "mild" => BodyRecipe.Temperate, _ => BodyRecipe.Ocean with { MeanTemperature = 310 } }) with { Seed = 1, Ice = LastingIce.Natural };
        var (natural, warmer, none) = (ShareOf(recipe, 0.3), ShareOf(recipe with { Ice = recipe.Ice with { Melt = 3, Thinnest = 1 } }, 1), ShareOf(recipe with { Ice = new() }, 0));

        Assert.InRange(natural, least, most);
        Assert.Equal(0, none);
        Assert.True(world == "mild" ? warmer < natural : warmer == natural, $"{natural} of the sea is ice, and {warmer} where more melts.");

        static double ShareOf(BodyRecipe recipe, double thinnest)
        {
            var ground = new CoarseSurface(recipe, SharedBodies.Bake(recipe));
            var (sea, ice) = (0, 0);
            for (var k = 0; k < 3_000; k++)
            {
                var direction = Spread(k, 3_000);
                var (height, liquid) = (ground.Sample(direction).Height, ground.SampleLiquid(direction));
                if (liquid.Ice is > 0 and var thick)
                {
                    // It floats: a little of it stands out of the water.
                    Assert.InRange(thick, thinnest - 1e-6, recipe.Ice.Thickest);
                    Assert.Equal("water ice", ground.SampleClass(direction)?.Name);
                    Assert.InRange(height, -12, 0.33);
                    (sea, ice) = (sea + 1, ice + (height > 0 ? 1 : 0));
                }
                else
                {
                    sea += liquid.DepthAt(height) > 0 ? 1 : 0;
                }
            }

            return ice / (double)sea;
        }
    }

    // Where a mild world's sea ice ends its top goes down through the water's line as a slope, never by a step: a grid's line between ice and water would run in teeth.
    [Fact]
    public void Edge_OfTheIce_GoesDownIntoTheWaterAsASlope()
    {
        var recipe = BodyRecipe.Temperate with { Seed = 1, Ice = LastingIce.Natural };
        var (ground, crossed) = (new CoarseSurface(recipe, SharedBodies.Bake(recipe)), 0);
        for (var longitude = 0; longitude < 120; longitude++)
        {
            var (from, to) = (At(longitude, 89), At(longitude, 50));
            if (!(Top(from) > 0) || Top(to) > -50)
            {
                continue;
            }

            while ((to - from).Length() * ground.Radius > 0.5)
            {
                var middle = double3.Normalize(from + to);
                (from, to) = Top(middle) > 0 ? (middle, to) : (from, middle);
            }

            if (ground.SampleLiquid(from).Ice > 0)
            {
                crossed++;
                Assert.True(Top(from) - Top(to) < 0.4, $"At {longitude} degrees it falls from {Top(from):F2} to {Top(to):F2} m in half a metre.");
            }
        }

        Assert.InRange(crossed, 20, 120);

        // And farther on, where its edge's raggedness has run out and it gets thick, nobody meets a step. By edges that only wind, over more degrees, one would be a centimetre high and no roughness would hide it. Each 200 m are cut into sixteen, and the piece that rises most again, down to 5 cm: what
        // is left then is a step.
        recipe = recipe with { SurfaceClasses = SurfaceClasses.Default.With(new ClassEdges { Degrees = 6, Roughness = 0 }) };
        (ground, var worst) = (new CoarseSurface(recipe, SharedBodies.Bake(recipe)), 0.0);
        for (var longitude = 0; longitude < 120; longitude += 15)
        {
            for (var latitude = 56.0; latitude < 80; latitude += 0.0018)
            {
                var start = At(longitude, latitude);
                if (ground.SampleLiquid(start).Ice is not (> 1 and < 3.5f))
                {
                    latitude += 0.02;
                    continue;
                }

                var (from, length) = (latitude, 0.0018);
                while (length > 4e-7)
                {
                    var (most, at, before) = (-1.0, from, Top(At(longitude, from)));
                    for (var piece = 1; piece <= 16; piece++)
                    {
                        var next = Top(At(longitude, from + (piece * length / 16)));
                        (most, at, before) = Math.Abs(next - before) > most ? (Math.Abs(next - before), from + ((piece - 1) * length / 16), next) : (most, at, next);
                    }

                    (from, length) = (at, length / 16);
                }

                var (one, other) = (At(longitude, from), At(longitude, from + length));
                worst = ground.SampleLiquid(one).Ice > 0 && ground.SampleLiquid(other).Ice > 0 ? Math.Max(worst, Math.Abs(Top(one) - Top(other))) : worst;
            }
        }

        Assert.True(worst < 0.002, $"The ice has a step of {worst * 1_000:F1} mm.");

        double Top(double3 direction) => ground.Sample(direction).Height;

        static double3 At(double longitude, double latitude)
        {
            var (around, up) = (longitude * 3 * Math.PI / 180, latitude * Math.PI / 180);
            return new double3(Math.Cos(around) * Math.Cos(up), Math.Sin(around) * Math.Cos(up), Math.Sin(up));
        }
    }

    // A whole Node by a shore says the same as its places do, and lies within what it says of itself. Of a sea and of a lake, with rivers in the ground and without. And a table may tell the
    // sea's ice from a lake's: then the land by a shore goes over into the one that is there. The line between ice and land runs between the points where the shore is, also where they lie so far
    // apart that the next one on the ice is over deep water: of two it is the nearer to it that is of both.
    [Theory]
    [InlineData("sea", null)]
    [InlineData("sea", 0.0)]
    [InlineData("lake", null)]
    public void Node_AtAFrozenShore_IsLevelIceAndLand(string water, double? valleys)
    {
        var recipe = BodyRecipe.Frozen with { Seed = 1, Valleys = valleys, Lakes = water == "lake" ? Lakes.Natural : new Lakes(), SurfaceClasses = SurfaceClasses.Default.Before("water ice", new SurfaceClass("sea ice") { Liquid = SurfaceLiquid.Ice, OverSea = (null, 3) }) };
        var (kind, other) = water == "lake" ? ("water ice", "sea ice") : ("sea ice", "water ice");
        using var launch = new BodyRegionsTests.Launch();
        var ground = launch.Regions.Of(recipe, SharedBodies.Bake(recipe), 1);
        var (surface, node) = ShoreOf(launch, ground, water == "lake");

        var chunk = new SurfaceChunk();
        surface.Build(node, chunk);
        chunk.BuildLiquid(surface);
        chunk.BuildClasses(surface);
        var (bounds, ice, land) = (surface.Bounds(node), 0, 0);
        for (var k = 0; k < 65 * 65; k += 7)
        {
            var at = SurfaceChunk.IndexOf(k % 65, k / 65);
            var direction = CubeSphere.LatticeDirection(node, k % 65, k / 65, SurfaceChunk.Quads);
            var (height, liquid) = (surface.Sample(direction).Height, surface.SampleLiquid(direction));
            Assert.Equal((float)height, chunk.Heights[at]);
            Assert.InRange(height, bounds.Min, bounds.Max);
            Assert.Equal(0, liquid.DepthAt(height));
            var isIce = liquid.Ice > 0;
            Assert.Equal(isIce, surface.SampleClass(direction)?.Name == kind);
            var mix = SurfaceChunk.UnpackClasses(chunk.Classes[at]);
            Assert.Equal(isIce, surface.Classes[mix.First].Name == kind);
            Assert.False(mix.Share > 0 && surface.Classes[mix.Second].Name == other);
            (ice, land) = (ice + (isIce ? 1 : 0), land + (isIce ? 0 : 1));
        }

        Assert.Null(chunk.Liquid);
        Assert.True(ice > 10 && land > 10, $"{ice} places of ice and {land} of land.");

        var (shores, right) = (0, 0);
        for (var k = 0; k < 64 * 64; k++)
        {
            var (i, j, x) = (k % 64, k / 64, k % 2);
            var (one, next) = (CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads), CubeSphere.LatticeDirection(node, i + x, j + 1 - x, SurfaceChunk.Quads));
            if (IsIce(one) == IsIce(next))
            {
                continue;
            }

            var (near, far) = (0.0, 1.0);
            for (var step = 0; step < 12; step++)
            {
                var middle = (near + far) / 2;
                (near, far) = IsIce(double3.Normalize(one + ((next - one) * middle))) == IsIce(one) ? (middle, far) : (near, middle);
            }

            if (Math.Abs(near - 0.5) > 0.15)
            {
                shores++;
                right += SurfaceChunk.UnpackClasses(chunk.Classes[near < 0.5 ? SurfaceChunk.IndexOf(i, j) : SurfaceChunk.IndexOf(i + x, j + 1 - x)]).Share > 0 ? 1 : 0;
            }
        }

        Assert.True(shores > 20 && right > 0.85 * shores, $"At {right} of {shores} places the shore lies between the points where it is.");

        bool IsIce(double3 direction) => surface.SampleLiquid(direction).Ice > 0;
    }

    // From space a river is a line that its Node is told of, whatever its samples find. Where its water is ice none is drawn: all of a frozen world's, and some of a cool one's, the same as a place by such a river finds from close by.
    [Theory]
    [InlineData("frozen", 0)]
    [InlineData("cool", 50)]
    public void FarNode_ShowsNoRiver_WhereItIsIce(string world, int least)
    {
        var recipe = (world == "frozen" ? BodyRecipe.Frozen : BodyRecipe.Temperate with { MeanTemperature = 274, TemperatureContrast = 3 }) with { Seed = 1, Radius = 0.0625 * 6_371_000, Ice = LastingIce.Natural };
        var (icy, open) = (SightOf(recipe), SightOf(recipe with { Ice = new() }));
        var (with, without) = (new LiquidSample[SurfaceChunk.TileLength], new LiquidSample[SurfaceChunk.TileLength]);
        var (kept, hidden, near, other) = (0, 0, 0, 0);
        foreach (var place in open.Places(new Random(3)).Take(60))
        {
            var node = CubeSphere.NodeAt(place, 5);
            icy.Ground.BuildLiquid(node, with);
            open.Ground.BuildLiquid(node, without);
            for (var k = 0; k < SurfaceChunk.Samples * SurfaceChunk.Samples; k++)
            {
                var at = SurfaceChunk.IndexOf(k % SurfaceChunk.Samples, k / SurfaceChunk.Samples);
                if (!(without[at].RiverWidth > 0))
                {
                    // None, or one that is known and not drawn yet.
                    Assert.False(with[at].RiverWidth > 0);
                    continue;
                }

                var direction = CubeSphere.LatticeDirection(node, k % SurfaceChunk.Samples, k / SurfaceChunk.Samples, SurfaceChunk.Quads);
                var isDrawn = with[at].RiverWidth > 0;
                if (open.Ground.SampleLiquid(direction).RiverWidth > 0)
                {
                    (near, other) = (near + 1, other + (icy.Ground.SampleLiquid(direction).RiverWidth > 0 == isDrawn ? 0 : 1));
                }

                if (isDrawn)
                {
                    Assert.Equal((without[at].RiverWidth, without[at].Across), (with[at].RiverWidth, with[at].Across));
                    kept++;
                }
                else
                {
                    hidden++;
                }
            }
        }

        Assert.True(hidden > 50 && (least == 0 ? kept == 0 : kept > least), $"{hidden} samples by rivers are under ice, and {kept} aren't.");
        Assert.True(near > 100 && other * 100 < near, $"Of {near} places by a river {other} say otherwise from close by.");

        static RiverSight SightOf(BodyRecipe recipe) => RiverSight.Of(recipe, SharedBodies.Bake(recipe), [], 0, threads: 1);
    }

    // On the same place of the same body, with ice and without: ice carries a person and a horse, and lets them slide some metres before they stop, where a game's firm ground
    // doesn't. Open water carries neither. Where snow lies on the ice in patches it holds: who lets go 1.5 m before one stops on it.
    [Theory]
    [InlineData("person", true, false, 4.2)]
    [InlineData("person", true, true, 0.5)]
    [InlineData("person onto snow", true, false, 2.2)]
    [InlineData("horse", true, false, 6.9)]
    [InlineData("horse", true, true, 4.05)]
    [InlineData("person", false, false, 0)]
    [InlineData("horse", false, false, 0)]
    public void Sea_CarriesAPersonAndAHorse_OnlyWhereItIsIce(string who, bool hasIce, bool isFirm, double metres)
    {
        var isOntoSnow = who == "person onto snow";
        var recipe = BodyRecipe.Frozen with { Seed = 1, Ice = hasIce ? LastingIce.Natural : new() };
        recipe = isOntoSnow ? recipe with { SurfaceClasses = SurfaceClasses.Default.Before("water ice", new SurfaceClass("drift") { Liquid = SurfaceLiquid.Ice, Patches = new SurfacePatches(0.2, 6) { Drawn = 3 } }) } : recipe;
        using var launch = new BodyRegionsTests.Launch();
        var ground = launch.Regions.Of(recipe, SharedBodies.Bake(recipe), 1);
        var place = OnTheSea(recipe);
        launch.UntilExact(ground, CubeSphere.NodeAt(place, ground.CoarsestLevel));
        var (top, east) = (place * recipe.Radius, double3.Normalize(double3.Cross(new double3(0, 0, 1), place)));

        // Some 30 m before the first patch to the east with bare ice in front of it.
        var start = top;
        for (var ahead = 30.0; isOntoSnow && !IsBefore(top + (east * ahead)); ahead += 0.1)
        {
            start = top + (east * (ahead - 29));
        }

        using var scene = new PhysicsScene(At(start), Gravity.OnSurface(recipe.Radius, 9.81));
        var colliders = scene.AddGround(ground, launch.Pool, new GroundColliderOptions { Friction = isFirm ? GroundFriction.Firm : GroundFriction.Default });
        var person = who != "horse" ? scene.AddCharacter(At(start + (place * 0.3))) : null;
        var horse = person is null ? scene.AddLongBody(At(start + (place * 0.3)), east) : null;
        Go(person is null ? 4.5 : 3.5, 8);
        for (var tries = 0; isOntoSnow && !IsBefore(Where()); tries++)
        {
            Assert.True(tries < 300, "No patch came.");
            Go(3.5, 1.0 / PhysicsScene.StepsPerSecond);
        }

        var (from, over) = (Where(), Where().Length() - recipe.Radius);
        if (!hasIce)
        {
            Assert.True(over < -1, $"Its feet are {over:F2} m over the sea.");
            return;
        }

        Assert.InRange(over, 0.1, 0.33);

        // The water counts as far below: seen from space nothing of it may shine through.
        Assert.True(ground.TryGround(CubeSphere.NodeAt(place, ground.CoarsestLevel), out var surface) && surface.SampleLiquid(place).Level < over - 10);
        Assert.Equal(0, person?.LiquidDepth ?? horse!.LiquidDepth);
        Go(0, 8);
        Assert.Equal(metres, (Where() - from).Length(), 0.05 * metres + 0.03);

        double3 Where() => (person?.Position ?? horse!.Position).Offset;

        bool IsBefore(double3 at) => IsBare(at, -2) && IsBare(at, 0) && IsBare(at, 1.4) && !IsBare(at, 1.6) && !IsBare(at, 4);

        bool IsBare(double3 at, double ahead) => ground.TryGround(CubeSphere.NodeAt(place, ground.CoarsestLevel), out var ice) && ice.SampleClass(double3.Normalize(at + (east * ahead)))!.Name == "water ice";

        void Go(double speed, double seconds)
        {
            for (var i = 0; i < seconds * PhysicsScene.StepsPerSecond; i++)
            {
                launch.Until(() => { scene.Advance(TimeSpan.Zero); return colliders.Readiness == Readiness.Placed; }, "the ground around them");
                person?.Input = new CharacterInput { Move = east * speed, Run = speed > 0 };
                horse?.Input = new LongBodyInput { Way = speed > 0 ? east : horse.Heading, Speed = (float)speed };
                scene.Step();
            }
        }
    }

    private static UniversePosition At(double3 place) => new(default, place);

    // A place with a kilometre of water below the sea's level, for some kilometres around.
    private static double3 OnTheSea(BodyRecipe recipe)
    {
        var ground = new CoarseSurface(recipe with { Ice = new() }, SharedBodies.Bake(recipe with { Ice = new() }));
        return Enumerable.Range(0, 1_000).Select(k => Spread(k, 1_000)).First(place => Math.Abs(place.Z) < 0.5 && ground.Sample(place).Height < -1_000);
    }

    private static double3 Spread(int k, int count)
    {
        var z = 1 - (2 * (k + 0.5) / count);
        var (across, angle) = (Math.Sqrt(1 - (z * z)), k * 2.399963229728653);
        return new double3(across * Math.Cos(angle), across * Math.Sin(angle), z);
    }

    // A Node of 10 km across a shore, found by going over the exact ground of some places near one.
    private static (ISurface Surface, NodeId Node) ShoreOf(BodyRegionsTests.Launch launch, BodyGround ground, bool isLake)
    {
        for (var k = 0; k < 400; k++)
        {
            var region = CubeSphere.NodeAt(Spread(k, 400), ground.CoarsestLevel);
            launch.UntilExact(ground, region);
            Assert.True(ground.TryGround(region, out var surface));
            for (var place = 0; place < 64; place++)
            {
                var node = CubeSphere.NodeAt(CubeSphere.LatticeDirection(region, (place % 8 * 2) + 1, (place / 8 * 2) + 1, 16), 11);
                var ice = 0;
                for (var at = 0; at < 25; at++)
                {
                    var direction = CubeSphere.LatticeDirection(node, at % 5, at / 5, 4);
                    var liquid = surface.SampleLiquid(direction);
                    ice += liquid.IsLake == isLake && liquid.Ice > 0 ? 1 : 0;
                }

                if (ice is > 5 and < 20)
                {
                    return (surface, node);
                }
            }
        }

        throw new InvalidOperationException("No shore found.");
    }
}
