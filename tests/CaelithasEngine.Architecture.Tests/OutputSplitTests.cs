using System.Reflection;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Architecture.Tests;

/// <summary>
/// Enforces ADR 0029's one-way rule: Visual Output may read Gameplay Output, never the other way round. No
/// <c>[GameplayOutput]</c> type reads a <c>[VisualOutput]</c> type or member.
/// </summary>
public sealed class OutputSplitTests
{
    // The Gameplay Output types the engine marks today. A package that adds one adds it here, so a dropped mark shows.
    private static readonly string[] Expected =
    [
        "CaelithasEngine.Physics.HullCollider",
        "CaelithasEngine.Physics.PhysicsDescription",
        "CaelithasEngine.Procedural.Atmospheres.GeneratedAtmosphere",
        "CaelithasEngine.Procedural.Bodies.BakeRegions",
        "CaelithasEngine.Procedural.Bodies.BakedRegion",
        "CaelithasEngine.Procedural.Bodies.BodyField",
        "CaelithasEngine.Procedural.Bodies.BodyGrid",
        "CaelithasEngine.Procedural.Bodies.BodyLayer",
        "CaelithasEngine.Procedural.Bodies.BodyLayer`1",
        "CaelithasEngine.Procedural.Bodies.BodyMap",
        "CaelithasEngine.Procedural.Bodies.BodyWaters",
        "CaelithasEngine.Procedural.Bodies.ClassEdges",
        "CaelithasEngine.Procedural.Bodies.FineSurface",
        "CaelithasEngine.Procedural.Bodies.HillsFoot",
        "CaelithasEngine.Procedural.Bodies.LakeField",
        "CaelithasEngine.Procedural.Bodies.RegionRivers",
        "CaelithasEngine.Procedural.Bodies.RiverArm",
        "CaelithasEngine.Procedural.Bodies.RiverArms",
        "CaelithasEngine.Procedural.Bodies.RiverBanks",
        "CaelithasEngine.Procedural.Bodies.RiverCells",
        "CaelithasEngine.Procedural.Bodies.RiverContact",
        "CaelithasEngine.Procedural.Bodies.RiverEnds",
        "CaelithasEngine.Procedural.Bodies.RiverField",
        "CaelithasEngine.Procedural.Bodies.RiverNetwork",
        "CaelithasEngine.Procedural.Bodies.RiverReach",
        "CaelithasEngine.Procedural.Bodies.RiverStretches",
        "CaelithasEngine.Procedural.Bodies.SurfaceClasses",
        "CaelithasEngine.Procedural.Climate.BodyClimate",
        "CaelithasEngine.Procedural.Climate.BodyReport",
        "CaelithasEngine.Procedural.Creatures.Animal",
        "CaelithasEngine.Procedural.Creatures.AnimalCrest",
        "CaelithasEngine.Procedural.Creatures.AnimalGait",
        "CaelithasEngine.Procedural.Creatures.AnimalHollow",
        "CaelithasEngine.Procedural.Creatures.AnimalHoof",
        "CaelithasEngine.Procedural.Creatures.AnimalJoint",
        "CaelithasEngine.Procedural.Creatures.AnimalLeg",
        "CaelithasEngine.Procedural.Creatures.AnimalLoose",
        "CaelithasEngine.Procedural.Creatures.AnimalPart",
        "CaelithasEngine.Procedural.Creatures.AnimalPlan",
        "CaelithasEngine.Procedural.Creatures.AnimalRecipe",
        "CaelithasEngine.Procedural.Creatures.AnimalSection",
        "CaelithasEngine.Procedural.Creatures.Bone",
        "CaelithasEngine.Procedural.Creatures.BoneNames",
        "CaelithasEngine.Procedural.Creatures.Gait",
        "CaelithasEngine.Procedural.Creatures.Leg",
        "CaelithasEngine.Procedural.Creatures.LoosePart",
        "CaelithasEngine.Procedural.Creatures.Skeleton",
        "CaelithasEngine.Procedural.Creatures.StoneWalker",
        "CaelithasEngine.Procedural.Creatures.Swing",
        "CaelithasEngine.Procedural.Creatures.WalkerStone",
        "CaelithasEngine.Procedural.Humans.Human",
        "CaelithasEngine.Procedural.Humans.HumanBody",
        "CaelithasEngine.Procedural.Humans.HumanRecipe",
        "CaelithasEngine.Procedural.Terrain.TerrainSurface",
        "CaelithasEngine.Procedural.Weather.AirSample",
        "CaelithasEngine.Procedural.Weather.BodyWeather",
        "CaelithasEngine.Procedural.Weather.GustPattern",
        "CaelithasEngine.Procedural.Weather.GustPatterns",
        "CaelithasEngine.Procedural.Weather.LightningSearch",
        "CaelithasEngine.Procedural.Weather.LightningStrike",
        "CaelithasEngine.Procedural.Weather.SteadyWind",
        "CaelithasEngine.Procedural.Weather.WeatherAtmosphere",
        "CaelithasEngine.Procedural.Weather.WeatherSample",
        "CaelithasEngine.Procedural.Weather.WindGround",
        "CaelithasEngine.Procedural.Wood.WoodPile",
        "CaelithasEngine.Universe.Galaxy.GalaxySector",
        "CaelithasEngine.Universe.Surfaces.SurfaceClass",
        "CaelithasEngine.Universe.Surfaces.SurfaceHollow",
        "CaelithasEngine.Universe.Surfaces.SurfacePatches",
        "CaelithasEngine.Universe.Systems.StarSystem",
    ];

    public static TheoryData<Type, string?> Fixtures() => new()
    {
        { typeof(ByField), "ByField._leaves holds" },
        { typeof(BySignature), "BySignature.Take takes" },
        { typeof(ByBody), "ByBody.Read uses" },
        { typeof(ByLambda), "uses" },
        { typeof(ByVisualMember), "ByVisualMember.Read uses" },
        { typeof(Clean), null },
    };

    [Fact]
    public void GameplayOutput_Reads_NoVisualOutput()
    {
        var gameplay = PackageLayeringTests.AllPackages()
            .Select(row => row.Data)
            .Where(package => !package.StartsWith("CaelithasEngine.Generators", StringComparison.Ordinal)) // Roslyn analyzers
            .Select(Assembly.Load)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsDefined(typeof(GameplayOutputAttribute), inherit: false))
            .ToArray();

        var reads = gameplay.SelectMany(OutputReads.VisualReadsOf).ToArray();

        Assert.True(reads.Length == 0, string.Join(Environment.NewLine, reads));
        Assert.Equal(Expected, gameplay.Select(type => type.FullName!).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Check_Finds_VisualOutputReadInEveryWay(Type gameplay, string? expected)
    {
        var reads = OutputReads.VisualReadsOf(gameplay);

        if (expected is null)
        {
            Assert.Empty(reads);
        }
        else
        {
            Assert.Contains(reads, read => read.Contains(expected, StringComparison.Ordinal) && read.Contains("[VisualOutput]", StringComparison.Ordinal));
        }
    }

    [VisualOutput]
    private sealed class Leaves
    {
        public static int Count { get; set; }

        public int Make() => Count + 1;
    }

    private sealed class Mixed
    {
        public int Plain { get; set; }

        [VisualOutput]
        public int Tint() => Plain * 2;
    }

    private readonly record struct Ground(int Height);

    [GameplayOutput]
    private sealed class ByField
    {
        private Leaves? _leaves;

        public bool Has => _leaves is not null;

        public void Keep(Leaves leaves) => _leaves = leaves;
    }

    [GameplayOutput]
    private sealed class BySignature
    {
        public static int Take(IReadOnlyList<Leaves> leaves) => leaves.Count;
    }

    [GameplayOutput]
    private sealed class ByBody
    {
        public static int Read() => Leaves.Count;
    }

    [GameplayOutput]
    private sealed class ByLambda
    {
        public static Func<int> Read() => static () => new Leaves().Make();
    }

    [GameplayOutput]
    private sealed class ByVisualMember
    {
        public static int Read(Mixed mixed) => mixed.Tint();
    }

    [GameplayOutput]
    private sealed class Clean
    {
        public static int Read(Mixed mixed, Ground ground) => mixed.Plain + ground.Height;
    }
}
