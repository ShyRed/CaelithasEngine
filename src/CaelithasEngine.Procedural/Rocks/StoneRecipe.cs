using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Scatter;

namespace CaelithasEngine.Procedural.Rocks;

/// <summary>One kind of stone among others on the ground.</summary>
/// <param name="Rock">What it looks like. Its size is a stone's of 1 m across; each stone is scaled from that.</param>
/// <param name="Share">How many of all stones are of this kind, relative to the others' shares, from 1.</param>
public sealed record StoneKind(RockRecipe Rock, int Share)
{
    /// <summary>How much they lean with the ground, from 0, upright, to 1, flat on it as slabs lie (<see cref="ScatterLayer.Lean"/>).</summary>
    public double Lean { get; init; }
}

/// <summary>
/// Stones that lie on the ground: which kinds, how large, how much of the ground they cover and where. It gives the layers of a
/// <see cref="ScatterRecipe"/> and the rocks they show, so a world can have several, such as scree below its cliffs and
/// boulders in its plains.
/// </summary>
/// <remarks>
/// Sizes follow what was measured on stony ground (Golombek and Rapp 1997): stones of a diameter D in metres and larger cover
/// <c>Cover · exp(−q · D)</c> of the ground, with <c>q = 1.79 + 0.152 / Cover</c>, so stonier ground has larger ones too.
/// <see cref="Falloff"/> sets q instead.
/// </remarks>
/// <example>
/// <code>
/// var desert = StoneRecipe.StonyDesert(body.Seed);
/// var sparse = desert with { Cover = 0.03, Largest = 1 };
/// var scatter = new ScatterRecipe(sparse.Seed, radius, sparse.Layers());
/// </code>
/// </example>
/// <param name="Seed">Picks the rocks' shapes, and where the stones lie.</param>
public sealed record StoneRecipe(Seed Seed)
{
    /// <summary>The most layers <see cref="Layers"/> gives: one for each doubling of the size.</summary>
    public const int MaxLayers = ScatterGenerator.MaxLayers;

    /// <summary>Different rocks of each kind.</summary>
    public const int ShapesPerKind = 3;

    // A Scatter's lattice needs some cells to a Node on any body.
    private const double MostSpacing = 20;

    /// <summary>The kinds, 1 to 8.</summary>
    public ImmutableArray<StoneKind> Kinds { get; init; } = [new(RockRecipe.From(RockShape.Boulder, default), 3), new(RockRecipe.From(RockShape.Slab, default), 1)];

    /// <summary>The smallest stones' diameter in metres, from 0.05.</summary>
    public double Smallest { get; init; } = 0.1;

    /// <summary>The largest stones' diameter in metres, at most 256 times <see cref="Smallest"/>.</summary>
    public double Largest { get; init; } = 3;

    /// <summary>The share of the ground stones of every size would cover where they lie, above 0 to 1: some 0.02 for a
    /// plain with few, 0.2 for a stony one. From about 0.5 they lie on one another. In clumps and below steeper ground it holds where they lie densest.</summary>
    public double Cover { get; init; } = 0.1;

    /// <summary>Their colour, linear: a grey rock's unless set. Take the ground's own rock, where that shows. Cavities are darker and
    /// tops paler.</summary>
    public Vector3 Colour { get; init; } = new(0.16f, 0.15f, 0.14f);

    /// <summary>The budgets of each rock's Detail Levels. Stones are many: the finest has a quarter of a single rock's triangles
    /// unless set.</summary>
    public DetailBudgets Details { get; init; } = new(2_000, 600, 180, 60);

    /// <summary>How fast larger stones grow rare, per metre of diameter; null, the default, for what was measured.</summary>
    public double? Falloff { get; init; }

    /// <summary>The least steep ground they lie on, in degrees.</summary>
    public double MinSlope { get; init; }

    /// <summary>The steepest ground they lie on, in degrees, to <see cref="ScatterGenerator.MaxFootprintSlope"/>.</summary>
    public double MaxSlope { get; init; } = 45;

    /// <summary>The clumps they gather in; null for even ground.</summary>
    public ScatterClumps? Clumps { get; init; }

    /// <summary>The steeper ground they lie below; null for anywhere.</summary>
    public ScatterBelow? Below { get; init; }

    /// <summary>A stony desert: boulders, blocks and slabs of every size, in clumps, wherever the ground isn't too steep.</summary>
    public static StoneRecipe StonyDesert(Seed seed) => new(seed)
    {
        Kinds =
        [
            new(RockRecipe.From(RockShape.Boulder, default) with { Size = new Vector3(1, 0.85f, 0.85f), Roundness = 0.4f, Roughness = 0.5f, Fractures = 8 }, 3),
            new(RockRecipe.From(RockShape.Slab, default) with { Size = new Vector3(1.1f, 0.5f, 0.85f), Roughness = 0.15f, Fractures = 8 }, 1) { Lean = 1 },
        ],
        Smallest = 0.08,
        Largest = 3.6,
        Cover = 0.18,
        Clumps = new ScatterClumps(55, 0.05),
    };

    // Where scree lies: the stones of Scree and the gravel under them (SurfaceClasses.Default) read the same numbers. In degrees and metres.
    internal const double ScreeFrom = 12;
    internal const double ScreeSteeper = 40;
    internal const double ScreeReach = 30;

    /// <summary>Scree: angular blocks close together at the foot of steep ground, and none elsewhere. <see cref="Rockfall"/> goes
    /// with it.</summary>
    public static StoneRecipe Scree(Seed seed) => new(seed)
    {
        Kinds =
        [
            new(RockRecipe.From(RockShape.Boulder, default) with { Size = new Vector3(1, 0.8f, 0.8f), Roundness = 0.12f, Roughness = 0.35f, Fractures = 8 }, 2),
            new(RockRecipe.From(RockShape.Slab, default) with { Size = new Vector3(1.1f, 0.5f, 0.8f), Roundness = 0.1f, Roughness = 0.15f, Fractures = 8 }, 2) { Lean = 1 },
        ],
        Smallest = 0.15,
        Largest = 2,
        Cover = 1,
        Falloff = 3,
        MinSlope = ScreeFrom,
        MaxSlope = 42,
        Clumps = new ScatterClumps(35, 0.3),
        Below = new ScatterBelow(ScreeSteeper, ScreeReach),
    };

    /// <summary>Rockfall: single large blocks that came down from steep ground and rolled out past its scree.</summary>
    public static StoneRecipe Rockfall(Seed seed) => Scree(seed) with
    {
        Smallest = 0.5,
        Largest = 4,
        Cover = 0.07,
        Falloff = 0.8,
        MinSlope = 0,
        MaxSlope = 35,
        Clumps = new ScatterClumps(45, 0.15),
        Below = new ScatterBelow(Steeper: 40, Reach: 110),
    };

    /// <summary>The rocks the stones show, each 1 m across: variant by variant of every layer.</summary>
    public ImmutableArray<RockRecipe> Rocks()
    {
        Check();
        var rocks = ImmutableArray.CreateBuilder<RockRecipe>(Kinds.Length * ShapesPerKind);
        for (var kind = 0; kind < Kinds.Length; kind++)
        {
            for (var shape = 0; shape < ShapesPerKind; shape++)
            {
                var seed = Seed.Derive("rocks").At((ulong)((kind * ShapesPerKind) + shape));
                rocks.Add(Kinds[kind].Rock with { Seed = seed, StrataSeed = seed.At(1), Details = Details });
            }
        }

        return rocks.MoveToImmutable();
    }

    /// <summary>The Scatter layers, largest stones first, each half the size of the one before. An instance's scale is its
    /// diameter in metres and its variant one of <see cref="Rocks"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its documented range.</exception>
    public ImmutableArray<ScatterLayer> Layers()
    {
        Check();
        var layers = ImmutableArray.CreateBuilder<ScatterLayer>(MaxLayers);
        var weights = ImmutableArray.CreateBuilder<int>(Kinds.Length * ShapesPerKind);
        var footprints = ImmutableArray.CreateBuilder<double>(Kinds.Length * ShapesPerKind);
        var leans = ImmutableArray.CreateBuilder<double>(Kinds.Length * ShapesPerKind);
        foreach (var kind in Kinds)
        {
            for (var shape = 0; shape < ShapesPerKind; shape++)
            {
                weights.Add(kind.Share);
                footprints.Add(0.3);
                leans.Add(kind.Lean);
            }
        }

        var falloff = Falloff ?? (1.79 + (0.152 / Cover));
        var high = Largest;
        for (var i = 0; i < MaxLayers && high > Smallest; i++)
        {
            // The last takes what would be a sliver of a layer too.
            var low = high / 2 < Smallest * 1.2 ? Smallest : high / 2;
            var cover = Cover * (DetMath.Exp(-falloff * low) - DetMath.Exp(-falloff * high));

            // Diameters are spread evenly in a layer, so a stone covers π/4 of the mean of their squares.
            var stone = Math.PI / 4 * ((low * low) + (low * high) + (high * high)) / 3;
            var count = cover / stone;

            // Under this spacing thinning keeps 0.4 of the most it can, so stones lie close to each other, but in no order.
            var spacing = Math.Clamp(Math.Sqrt(0.4 / (Math.PI * count)), ScatterGenerator.MinSpacing, MostSpacing);
            layers.Add(new ScatterLayer(Names[i], spacing)
            {
                PerSquareMetre = count,
                MinScale = (float)low,
                MaxScale = (float)high,
                Sink = 0.14,
                MinSlope = MinSlope,
                MaxSlope = MaxSlope,
                Clumps = Clumps,
                Below = Below,
                Weights = weights.ToImmutable(),
                Footprints = footprints.ToImmutable(),
                Lean = Kinds.Any(kind => kind.Lean != 0) ? leans.ToImmutable() : [],
            });
            high = low;
        }

        return layers.ToImmutable();
    }

    /// <summary>Makes one of <see cref="Rocks"/>, painted: a vertex's colour is the stone's.</summary>
    /// <param name="rock">Its place in <see cref="Rocks"/>.</param>
    /// <param name="context">Scratch memory of 16 MB, and cancellation.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rock"/> is none of them, or a value is outside its documented
    /// range.</exception>
    public MeshBundle Make(int rock, in GenContext context)
    {
        var rocks = Rocks();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)rock, (uint)rocks.Length, nameof(rock));
        return new RockGenerator().Generate(rocks[rock], context).Recolour(vertex => Paint(vertex.Color));
    }

    // From the rock's masks: up, cavity and band of strata.
    private uint Paint(uint masks)
    {
        var up = (masks & 0xFF) / 255f;
        var cavity = ((masks >> 8) & 0xFF) / 255f;
        var band = (masks >> 16) & 1;
        var colour = Colour * (1.05f + (up * 0.25f)) * (1 - (cavity * 0.5f) - (band * 0.1f));
        return Byte(colour.X) | (Byte(colour.Y) << 8) | (Byte(colour.Z) << 16) | 0xFF00_0000u;

        static uint Byte(float value) => (uint)Math.Clamp(MathF.Round(value * 255), 0, 255);
    }

    private static readonly string[] Names = ["stones 1", "stones 2", "stones 3", "stones 4", "stones 5", "stones 6", "stones 7", "stones 8"];

    private void Check()
    {
        if (Kinds.IsDefaultOrEmpty || Kinds.Length > 8 || Kinds.Any(kind => kind.Share is < 1 or > 1_000))
        {
            throw new ArgumentOutOfRangeException(nameof(Kinds), "Expected 1 to 8 kinds of stone, each with a share from 1 to 1,000.");
        }

        if (!(Smallest >= 0.05 && Largest > Smallest && Largest <= 256 * Smallest))
        {
            throw new ArgumentOutOfRangeException(nameof(Smallest), (Smallest, Largest), "Expected a smallest diameter from 0.05 m and a larger largest one, at most 256 times it.");
        }

        if (!(Cover > 0 && Cover <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(Cover), Cover, "Expected stones to cover above 0 to 1 of the ground.");
        }

        if (Falloff is { } falloff && !(falloff > 0 && falloff <= 1_000))
        {
            throw new ArgumentOutOfRangeException(nameof(Falloff), falloff, "Expected a falloff above 0 to 1,000 per metre.");
        }

        if (!(MinSlope >= 0 && MaxSlope >= MinSlope && MaxSlope <= ScatterGenerator.MaxFootprintSlope))
        {
            throw new ArgumentOutOfRangeException(nameof(MaxSlope), (MinSlope, MaxSlope), $"Expected slopes from 0 to {ScatterGenerator.MaxFootprintSlope} degrees, the least first.");
        }
    }
}
