using System.Collections.Immutable;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

/// <summary>What a terrain draws on one <see cref="SurfaceClass"/>.</summary>
/// <param name="Layer">Its textures.</param>
/// <param name="Colour">What it looks like from far, linear, each part from 0 to 1: from 800 m away it is all that shows.</param>
/// <example>
/// <code>
/// var lava = new ClassGround(new TerrainLayer(blackRock), new float3(0.03f, 0.03f, 0.03f));
/// var redSand = new ClassGround(new TerrainLayer(soil), new float3(0.35f, 0.16f, 0.08f)) { IsTinted = true };
/// </code>
/// </example>
public sealed record ClassGround(TerrainLayer Layer, float3 Colour)
{
    /// <summary>Whether <see cref="Colour"/> takes the place of the textures' own near by too, with their fine detail on it, so that one
    /// material serves ground of many colours. False by default.</summary>
    public bool IsTinted { get; init; }

    /// <summary>How much of the textures' fine detail shows on a tinted ground, from 0 to 1, the default: snow over soil has little.</summary>
    public float Relief { get; init; } = 1;

    /// <summary>Whether grass may stand there: from far <see cref="Colour"/> is the colour of its sward, and near by the ground between the blades
    /// takes it. False by default.</summary>
    public bool Grows { get; init; }

    /// <summary>Whether woods stand on it: past some 100 m their crowns show, in <see cref="Colour"/> with their own shade, and end one by one at its edge. Near
    /// by the ground beneath them takes the colour. It needs <see cref="GroundByClass.WithPatterns"/>. False by default.</summary>
    public bool IsWooded { get; init; }

    /// <summary>How its rock is weathered, near by and from far; null, the default, for rock that isn't.</summary>
    public RockWeathering? Weathering { get; init; }

    /// <summary>What grows on its rock; null, the default, for bare rock.</summary>
    public RockPlants? Plants { get; init; }
}

/// <summary>Dark streaks where water runs down a rock, paler patches where it broke off not long ago, and cracks.</summary>
/// <remarks>It changes how bright a <see cref="ClassGround"/> is, not its hue, and needs <see cref="GroundByClass.WithPatterns"/>. Where two classes meet their
/// <see cref="Strength"/> and <see cref="Cracks"/> are mixed, but the size of the streaks is the stronger one's: give classes that fade into each other
/// (<see cref="SurfaceClass.Fades"/>) the same <see cref="Width"/> and <see cref="Longer"/>, or an outline shows.</remarks>
/// <example>
/// <code>
/// var limestone = new ClassGround(rock, new float3(0.16f, 0.15f, 0.14f)) { IsTinted = true, Weathering = new RockWeathering() };
/// var mountain = limestone with { Weathering = new RockWeathering { Strength = 0.2f, Width = 60, Longer = 7, Cracks = 0 } };
/// </code>
/// </example>
public sealed record RockWeathering
{
    /// <summary>How strong the streaks are, from 0 to 2: 1, the default, makes the darkest a third and the palest three times as bright as rock without any.</summary>
    public float Strength { get; init; } = 1;

    /// <summary>The width of the widest, in metres, from 5 to 1,000: 20 by default. Narrower ones lie between them.</summary>
    public float Width { get; init; } = 20;

    /// <summary>How many times longer they are down the rock than wide, from 1 to 30: 6 by default.</summary>
    public float Longer { get; init; } = 6;

    /// <summary>How dark its cracks are, from 0 for none to 1: 0.4 by default.</summary>
    public float Cracks { get; init; } = 0.4f;
}

/// <summary>Bushes on rock too steep for a wood: most where a wall starts, above the body's height 0, and in its cracks.</summary>
/// <remarks>Where they stand goes by the place on the body alone, so it is the same at every Graphics Quality. From nearer than some 100 m, where they would look
/// painted, there is moss in their place. It needs <see cref="GroundByClass.WithPatterns"/>.</remarks>
/// <param name="Colour">Their colour with their own shade, linear, each part from 0 to 1.</param>
public sealed record RockPlants(float3 Colour)
{
    /// <summary>How much of the rock they cover at height 0, from 0 to 1: half of it by default.</summary>
    public float Foot { get; init; } = 0.5f;

    /// <summary>In how many metres of height that falls to a third, from 1 to 10,000: 24 by default.</summary>
    public float Reach { get; init; } = 24;

    /// <summary>How much they cover everywhere, from 0 to 1: 0.03 by default.</summary>
    public float Share { get; init; } = 0.03f;
}

/// <summary>What a terrain draws on each <see cref="SurfaceClass"/> of its Surface, by name.</summary>
/// <remarks>
/// <para>
/// Set it as <see cref="TerrainMaterial.Classes"/>. The Surface's own table says where each class lies (<see cref="ISurface.Classes"/>), this
/// one what it looks like, so a game changes either alone. On a Surface without classes it has no effect.
/// </para>
/// <para>Immutable: <see cref="With"/> gives a new one.</para>
/// </remarks>
/// <example>
/// <code>
/// terrain.Material = usual with
/// {
///     Classes = new GroundByClass(other: new ClassGround(soil, new float3(0.2f, 0.15f, 0.1f)))
///         .With("temperate forest", new ClassGround(meadow, new float3(0.08f, 0.12f, 0.03f)) { Grows = true })
///         .With("salt", new ClassGround(salt, new float3(0.7f, 0.68f, 0.65f))),
/// };
/// </code>
/// </example>
public sealed class GroundByClass
{
    private readonly ImmutableDictionary<string, ClassGround> _byName;
    private readonly MaterialTexture _patterns;
    private readonly double _patternMetres;

    /// <summary>One ground for every class.</summary>
    /// <param name="other">What is drawn on each class that <see cref="With"/> names none for, and where the Surface has no class.</param>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
    public GroundByClass(ClassGround other)
        : this(other, ImmutableDictionary<string, ClassGround>.Empty, default, 1)
    {
    }

    private GroundByClass(ClassGround other, ImmutableDictionary<string, ClassGround> byName, MaterialTexture patterns, double patternMetres)
    {
        ArgumentNullException.ThrowIfNull(other);
        (Other, _byName, _patterns, _patternMetres) = (other, byName, patterns, patternMetres);
    }

    internal (MaterialTexture Texture, double Metres) Patterns => (_patterns, _patternMetres);

    /// <summary>What is drawn on a class without a ground of its own.</summary>
    public ClassGround Other { get; }

    /// <summary>What is drawn on a class.</summary>
    /// <param name="name">Its <see cref="SurfaceClass.Name"/>.</param>
    public ClassGround this[string name] => _byName.GetValueOrDefault(name) ?? Other;

    /// <summary>The same with a ground for one class, in place of the one it had.</summary>
    /// <param name="name">The class's <see cref="SurfaceClass.Name"/>. One the Surface doesn't have is never drawn.</param>
    /// <param name="ground">What is drawn there.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="ground"/> is null.</exception>
    public GroundByClass With(string name, ClassGround ground)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(ground);
        return new GroundByClass(Other, _byName.SetItem(name, ground), _patterns, _patternMetres);
    }

    /// <summary>The same with a rock for two classes, its walls and the loose stone below them, both from one colour.</summary>
    /// <remarks>Loose stone is a quarter brighter than the wall it fell from and half as weathered, as measured on photographs
    /// (docs/plans/worlds-results-mountains.md). <see cref="With"/> gives either class something else.</remarks>
    /// <example>
    /// <code>
    /// var red = grounds.WithRock("rock", "scree", rock, new float3(0.17f, 0.07f, 0.04f));
    /// </code>
    /// </example>
    /// <param name="wall">The walls' <see cref="SurfaceClass.Name"/>.</param>
    /// <param name="loose">The loose stone's.</param>
    /// <param name="layer">The textures of both, which take the colour (<see cref="ClassGround.IsTinted"/>).</param>
    /// <param name="colour">The walls' colour, linear.</param>
    /// <param name="weathering">The walls' weathering; null, the default, for that of a mountain.</param>
    /// <exception cref="ArgumentException">A name is empty.</exception>
    public GroundByClass WithRock(string wall, string loose, TerrainLayer layer, float3 colour, RockWeathering? weathering = null)
    {
        var worn = weathering ?? new RockWeathering { Strength = 0.55f, Width = 60, Longer = 7, Cracks = 0.35f };
        var rock = new ClassGround(layer, colour) { IsTinted = true, Weathering = worn };
        var brighter = colour * 1.27f;
        return With(wall, rock).With(loose, rock with
        {
            Colour = new float3(MathF.Min(1, brighter.X), MathF.Min(1, brighter.Y), MathF.Min(1, brighter.Z)),
            Weathering = worn with { Strength = worn.Strength * 0.5f, Cracks = worn.Cracks * 0.5f },
        });
    }

    /// <summary>The same with the texture that tells where woods end, how rock is weathered and where bushes stand (<see cref="ClassGround"/>). Without one every
    /// class is its plain self.</summary>
    /// <param name="texture">From <see cref="Renderer.CreateTexture"/>, of <see cref="Procedural.Textures.GroundPatterns.Texture"/>.</param>
    /// <param name="metres">How much ground it covers: <see cref="Procedural.Textures.GroundPatterns.Metres"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="texture"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="metres"/> is not above 0 and finite.</exception>
    public GroundByClass WithPatterns(Texture texture, double metres)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if (!(metres > 0 && double.IsFinite(metres)))
        {
            throw new ArgumentOutOfRangeException(nameof(metres), metres, "A tile of ground patterns covers a finite number of metres above 0.");
        }

        return new GroundByClass(Other, _byName, texture, metres);
    }

    internal void Validate()
    {
        Check("other", Other);
        foreach (var (name, ground) in _byName)
        {
            Check(name, ground);
        }

        static void Check(string name, ClassGround ground)
        {
            ground.Layer.Validate($"class '{name}'");
            if (!(ground.Colour is { X: >= 0 and <= 1, Y: >= 0 and <= 1, Z: >= 0 and <= 1 }))
            {
                throw new ArgumentOutOfRangeException(nameof(Classes), ground.Colour, $"The colour of class '{name}' is linear, each part from 0 to 1.");
            }

            if (!(ground.Relief is >= 0 and <= 1))
            {
                throw new ArgumentOutOfRangeException(nameof(Classes), ground.Relief, $"The relief of class '{name}' goes from 0 to 1.");
            }

            if (ground.Weathering is { } weather && !(weather is { Strength: >= 0 and <= 2, Width: >= 5 and <= 1_000, Longer: >= 1 and <= 30, Cracks: >= 0 and <= 1 }))
            {
                throw new ArgumentOutOfRangeException(nameof(Classes), weather, $"The weathering of class '{name}' has a strength from 0 to 2, a width from 5 to 1,000 metres, is 1 to 30 times longer and has cracks from 0 to 1.");
            }

            if (ground.Plants is { } plants && !(plants is { Colour: { X: >= 0 and <= 1, Y: >= 0 and <= 1, Z: >= 0 and <= 1 }, Foot: >= 0 and <= 1, Share: >= 0 and <= 1, Reach: >= 1 and <= 10_000 }))
            {
                throw new ArgumentOutOfRangeException(nameof(Classes), plants, $"The plants of class '{name}' have a linear colour, cover from 0 to 1 at height 0 and everywhere, and reach 1 to 10,000 metres up.");
            }
        }
    }

    private const string Classes = nameof(TerrainMaterial.Classes);
}

/// <summary>A <see cref="GroundByClass"/> laid out by the numbers of one Surface's classes, as terrain.slang reads it from a Node's record.</summary>
internal sealed class ClassGrounds
{
    // terrain.slang's bits above a material's row and a class's number.
    private const uint GrowsBit = 1u << 24;
    private const uint TintedBit = 1u << 25;
    private const uint LargeBit = 1u << 26;

    // Four bits from here: a tinted ground's relief, in fifteenths.
    private const int ReliefShift = 27;

    // Woods, weather or plants: the class has a row of its own in the look (ClassLooks).
    private const uint LivelyBit = 1u << 31;

    // The pattern's origin wraps after so many tiles, so its other sizes are whole numbers of so many parts of it (terrain.slang's PatternPeriod).
    internal const int PatternPeriod = 64;

    // A width of streaks at which the pattern has its own size: as wide as the widest in it.
    private const float PatternWidth = 20;

    // The deepest level at which a Node often holds more than four classes: 5 in 100 of an Earth-like planet's Nodes with land do at level 6, 1 or 2 at
    // level 7.
    private const int LargeLevel = 6;

    // A smaller one is taken as large too where it holds more than four, as what the four leave out would show in its square, and its points lie so many
    // metres apart that it is never drawn where textures show.
    private const double LargeSpacing = 60;

    // What a meadow shows from right above, its tips and a little of its base, over its sward's colour: terrain.slang's sward worked out for
    // full cover.
    private static readonly float3 Meadow = new(0.992f, 1.039f, 0.685f);

    // In place of a class's number where a Node has fewer than four: no point has it.
    private const uint Nobody = 255;

    private readonly Material[] _materials;
    private readonly byte[] _materialOf = new byte[SurfaceChunk.NoClass + 1];
    private readonly uint[] _bits = new uint[SurfaceChunk.NoClass + 1];
    private readonly uint[] _colours = new uint[SurfaceChunk.NoClass + 1];

    // table: the classes by the terrain's numbers (TerrainClasses.Rows).
    public ClassGrounds(GroundByClass grounds, SurfaceClass?[] table, Dictionary<(Handle<Texture> Colour, Handle<Texture> Normal), Material> made)
    {
        (Grounds, Table) = (grounds, table);
        var materials = new List<Material>();
        var hasPatterns = grounds.Patterns.Texture.Exists;
        for (var number = 0; number <= SurfaceChunk.NoClass; number++)
        {
            var row = number < table.Length ? table[number] : null;
            var ground = row is null ? grounds.Other : grounds[row.Name];
            var material = ground.Layer.ToMaterial(made);
            var at = materials.IndexOf(material);
            if (at < 0)
            {
                at = materials.Count;
                materials.Add(material);
            }

            _materialOf[number] = (byte)at;
            _bits[number] = ((uint)number << 16) | (ground.Grows ? GrowsBit : 0) | (ground.IsTinted ? TintedBit : 0) | ((uint)MathF.Round(ground.Relief * 15) << ReliefShift);
            Liven(number, ground, hasPatterns);
            _colours[number] = Pack(ground.Colour);
            var far = FromFar;
            far[number / 4] = With(far[number / 4], number % 4, Pack(FromAbove(ground, hasPatterns)));
            FromFar = far;
            Sea = row?.Liquid == SurfaceLiquid.Sea && Sea == SurfaceChunk.NoClass ? number : Sea;
        }

        Patterns = hasPatterns ? new Material { BaseColorTexture = grounds.Patterns.Texture } : null;
        _materials = [.. materials];
        Rows = new uint[_materials.Length];
        SeaColour = (Sea < table.Length ? grounds[table[Sea]!.Name] : grounds.Other).Colour;
    }

    public GroundByClass Grounds { get; }

    /// <summary>What makes them lively (<see cref="GroundByClass.WithPatterns"/>); null without it.</summary>
    public Material? Patterns { get; }

    /// <summary>This Frame's row of it in the material table, and whether it is on the GPU.</summary>
    public uint PatternRow { get; set; }

    public bool HasPatterns { get; set; }

    /// <summary>How each class with <see cref="LivelyBit"/> is wooded, weathered and overgrown, by its number.</summary>
    public ClassLooks Looks { get; private set; }

    public SurfaceClass?[] Table { get; }

    /// <summary>Each material once.</summary>
    public ReadOnlySpan<Material> Materials => _materials;

    /// <summary>This Frame's row of each of them in the material table.</summary>
    public uint[] Rows { get; }

    /// <summary>The class of the sea's floor, which shows through shallow water; <see cref="SurfaceChunk.NoClass"/> without one.</summary>
    public int Sea { get; } = SurfaceChunk.NoClass;

    public float3 SeaColour { get; }

    public uint SeaRow => Rows[_materialOf[Sea]];

    /// <summary>What each class looks like from so far that no texture shows, for large Nodes (<see cref="Of"/>).</summary>
    public ClassColours FromFar { get; }

    /// <summary>What a Node's record says of its ground: four classes with their materials' rows, and their colours. Or that it is a large one, each of
    /// whose points takes its own class's colour, and no texture: where there are more than four, or often are.</summary>
    /// <param name="node">The Node.</param>
    /// <param name="own">Its classes (<see cref="NodeClasses"/>).</param>
    /// <param name="parents">Its parent's, by whose points it is drawn from some distance on. One that the Node lacks would show as a square.</param>
    /// <param name="radius">The body's, in metres.</param>
    [HotPath]
    public (uint4 Layers, float4 Colours) Of(NodeId node, ulong own, ulong parents, double radius)
    {
        var both = NodeClasses.With(own, parents);
        var isLarge = DetailView.Spacing(radius, node.Level) > LargeSpacing && (node.Level <= LargeLevel || NodeClasses.At(both, 4) >= 0);
        Span<uint> layers = stackalloc uint[4];
        Span<uint> colours = stackalloc uint[4];
        for (var k = 0; k < 4; k++)
        {
            // The last takes what no other has. In a Node with fewer than four that is what most of it has.
            var number = NodeClasses.At(both, k);
            var from = number < 0 ? Math.Max(0, NodeClasses.At(both, 0)) : number;
            layers[k] = Rows[_materialOf[from]] | (number < 0 ? (_bits[from] & ~(255u << 16)) | (Nobody << 16) : _bits[from]) | (isLarge ? LargeBit : 0);
            colours[k] = _colours[from];
        }

        return (new uint4(layers[0], layers[1], layers[2], layers[3]), new float4(Bits(colours[0]), Bits(colours[1]), Bits(colours[2]), Bits(colours[3])));

        static float Bits(uint packed) => BitConverter.UInt32BitsToSingle(packed);
    }

    // From so far that only a colour shows, a rock's plants are mixed into its own.
    private static float3 FromAbove(ClassGround ground, bool hasPatterns)
    {
        var plants = hasPatterns ? ground.Plants : null;
        var colour = ground.Grows && !ground.IsWooded ? ground.Colour * Meadow : ground.Colour;
        return plants is null ? colour : colour + ((plants.Colour - colour) * plants.Share);
    }

    // x: the weather's strength over 2, its size against the pattern's own in parts of PatternPeriod, how much longer in eighths, and its cracks, 8 bits each;
    // y: the plants' share at height 0 and everywhere, 8 bits each, and their reach in metres, 16 bits; z: their colour; w: 1 where woods stand.
    private void Liven(int number, ClassGround ground, bool hasPatterns)
    {
        if (!hasPatterns || !(ground.IsWooded || ground.Weathering is not null || ground.Plants is not null))
        {
            return;
        }

        _bits[number] |= LivelyBit;
        var looks = Looks;
        var row = default(uint4);
        if (ground.Weathering is { } weather)
        {
            row.X = Bits(weather.Strength / 2) | (Math.Clamp((uint)MathF.Round(PatternPeriod * PatternWidth / weather.Width), 1, 255) << 8)
                | ((uint)MathF.Round(weather.Longer * 8) << 16) | (Bits(weather.Cracks) << 24);
        }

        if (ground.Plants is { } plants)
        {
            (row.Y, row.Z) = (Bits(plants.Foot) | (Bits(plants.Share) << 8) | ((uint)MathF.Round(plants.Reach) << 16), Pack(plants.Colour));
        }

        row.W = ground.IsWooded ? 1u : 0;
        looks[number] = row;
        Looks = looks;

        static uint Bits(float share) => (uint)MathF.Round(share * 255);
    }

    private static uint4 With(uint4 four, int at, uint value) => at switch
    {
        0 => new uint4(value, four.Y, four.Z, four.W),
        1 => new uint4(four.X, value, four.Z, four.W),
        2 => new uint4(four.X, four.Y, value, four.W),
        _ => new uint4(four.X, four.Y, four.Z, value),
    };

    // Three times 10 bits of the square root, finer where it is dark, as terrain.slang's classColour unpacks them. It crosses the shaders as a float
    // and must be an ordinary one: the second highest bit is set and the eight below it never all are.
    private static uint Pack(float3 colour)
    {
        return (1u << 30) | (Part(colour.X, 1015) << 20) | (Part(colour.Y, 1023) << 10) | Part(colour.Z, 1023);

        static uint Part(float value, uint most) => Math.Min((uint)MathF.Round(MathF.Sqrt(Math.Clamp(value, 0, 1)) * 1023), most);
    }
}

/// <summary>The classes that cover most of a Node, up to eight, in one number: a byte each, what covers most first.</summary>
internal static class NodeClasses
{
    /// <summary>For a Node without any.</summary>
    public const ulong None = ulong.MaxValue;

    private const int Most = 8;

    /// <summary>A built Node's, by its terrain's numbers (<see cref="TerrainClasses.Numbers"/>).</summary>
    [HotPath]
    public static ulong Of(SurfaceChunk chunk, ReadOnlySpan<byte> numbers)
    {
        var classes = chunk.Classes;
        if (classes.IsEmpty)
        {
            return None;
        }

        // In fifteenths of a point.
        Span<int> cover = stackalloc int[SurfaceChunk.NoClass + 1];
        cover.Clear();
        for (var j = 0; j < SurfaceChunk.Samples; j++)
        {
            foreach (var packed in classes.Slice(SurfaceChunk.IndexOf(0, j), SurfaceChunk.Samples))
            {
                var share = packed >> 12;
                cover[numbers[packed & 63]] += 15 - share;
                cover[numbers[(packed >> 6) & 63]] += share;
            }
        }

        var node = None;
        for (var k = 0; k < Most; k++)
        {
            var most = 0;
            for (var number = 1; number < cover.Length; number++)
            {
                most = cover[number] > cover[most] ? number : most;
            }

            if (cover[most] == 0)
            {
                break;
            }

            cover[most] = 0;
            node = (node & ~(255UL << (8 * k))) | ((ulong)most << (8 * k));
        }

        return node;
    }

    /// <summary>A Node's, and after them those of another that it lacks, as far as there is room.</summary>
    [HotPath]
    public static ulong With(ulong node, ulong other)
    {
        var count = 0;
        while (count < Most && At(node, count) >= 0)
        {
            count++;
        }

        for (var k = 0; k < Most && count < Most && At(other, k) is >= 0 and var number; k++)
        {
            var has = false;
            for (var i = 0; i < count; i++)
            {
                has |= At(node, i) == number;
            }

            if (!has)
            {
                node = (node & ~(255UL << (8 * count))) | ((ulong)number << (8 * count));
                count++;
            }
        }

        return node;
    }

    /// <summary>The number of the class at a place from 0; −1 where there are fewer.</summary>
    [HotPath]
    public static int At(ulong node, int place)
    {
        var number = (int)((node >> (8 * place)) & 255);
        return number == 255 ? -1 : number;
    }
}
