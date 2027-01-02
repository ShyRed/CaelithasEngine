using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>Where long hair grows on an animal, how it lies and how it swings: a mane, a forelock, a tail, a brush at its end, tufts over the hooves.</summary>
/// <remarks>
/// Look only, and optional: it is no part of the <see cref="AnimalPlan"/>. The <see cref="HairGenerator"/> makes a mesh of its own of it, so an animal is as well without. The short coat that covers all of
/// the body is an <see cref="AnimalCoat"/>'s.
/// </remarks>
/// <example>
/// <code>
/// // A stiff mane that stands up, as a zebra has it.
/// var brush = new HairPlan { Tufts = [new("neck") { Length = 0.07f, Strips = 90, Rise = 1, Falls = 0, Tip = new(0.05f) }] };
/// </code>
/// </example>
[VisualOutput]
public sealed partial record HairPlan
{
    /// <summary>The most tufts of one animal.</summary>
    public const int MaxTufts = 16;

    /// <summary>Its tufts, in any order.</summary>
    public required ImmutableArray<HairTuft> Tufts { get; init; }

    // How thick a part is still drawn beneath hair that has its shape: 1 without any.
    internal float CoreOf(string part)
    {
        var core = 1f;
        foreach (var tuft in Tufts)
        {
            core = tuft.Part == part ? Math.Min(core, tuft.Core) : core;
        }

        return core;
    }

    /// <summary>The same hair with another colour on one part, such as dark fetlocks on dark legs.</summary>
    /// <param name="part">The part's name in the <see cref="AnimalPlan"/>.</param>
    /// <param name="root">Its colour at the root, as a linear albedo.</param>
    /// <param name="tip">Its colour at the tips.</param>
    public HairPlan Coloured(string part, Vector3 root, Vector3 tip) => this with { Tufts = [.. Tufts.Select(tuft => tuft.Part == part ? tuft with { Root = root, Tip = tip } : tuft)] };

    /// <summary>The same hair to the other side: a mane that falls to the right then falls to the left.</summary>
    public HairPlan Mirrored() => this with { Tufts = [.. Tufts.Select(static tuft => tuft with { Side = -tuft.Side, Around = tuft.Side == 0 ? tuft.Around : -tuft.Around })] };

    internal void Validate(AnimalPlan plan)
    {
        if (Tufts.IsDefaultOrEmpty || Tufts.Length > MaxTufts)
        {
            throw new ArgumentException($"Hair has 1 to {MaxTufts} tufts. An animal without any needs no Hair Plan.", nameof(plan));
        }

        foreach (var tuft in Tufts)
        {
            tuft.Validate(plan);
        }
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Tufts.Length);
        foreach (var tuft in Tufts)
        {
            tuft.Write(ref writer);
        }
    }
}

/// <summary>Hair that grows on one part of an animal, on both if there are two of it. Lengths are shares of the shoulder height.</summary>
/// <param name="Part">The part's name in the <see cref="AnimalPlan"/>.</param>
[VisualOutput]
public sealed record HairTuft(string Part)
{
    /// <summary>Where along the part it begins, counted in <see cref="AnimalPart.Sections"/>.</summary>
    public float From { get; init; }

    /// <summary>Where it ends; the part's end by default.</summary>
    public float To { get; init; } = 100;

    /// <summary>Where around the part its middle grows, in half turns: 0 above, or in front on a part that hangs down, and 1 below or behind.</summary>
    public float Around { get; init; }

    /// <summary>How far it reaches from there to each side, in half turns; 1 is all round. A narrow line, as of a mane, by default.</summary>
    public float Width { get; init; } = 0.05f;

    /// <summary>How long it is where it begins.</summary>
    public required float Length { get; init; }

    /// <summary>How long it is halfway, as a mane that is longest in the middle of the neck; between its ends' lengths if 0.</summary>
    public float MiddleLength { get; init; }

    /// <summary>How long it is where it ends; as at its beginning if 0.</summary>
    public float EndLength { get; init; }

    /// <summary>Over which share of its way from its beginning it grows to that length and thickness, as a mane that thins out at the withers. 0 for none.</summary>
    public float Thins { get; init; }

    /// <summary>How many strips of hair it has near by, at a <see cref="HairRecipe.Fineness"/> of 1. Farther off fewer and wider ones stand for them.</summary>
    public int Strips { get; init; } = 60;

    /// <summary>How wide a strip is.</summary>
    public float StripWidth { get; init; } = 0.028f;

    /// <summary>In how many layers its strips lie on each other, 1 to 4: those that grow higher up over those below.</summary>
    public int Layers { get; init; } = 2;

    /// <summary>How steeply it leaves the skin: 0 lies on it, 1 stands on end.</summary>
    public float Rise { get; init; } = 0.3f;

    /// <summary>How soon it gives way to its weight: 0 for bristles that stay as they stand, 1 for hair that hangs from its root on.</summary>
    public float Falls { get; init; } = 0.35f;

    /// <summary>To which side it leaves its root: 1 to the left, −1 to the right. With <see cref="Ahead"/> 0 too, each strip goes down from where it grows.</summary>
    public float Side { get; init; }

    /// <summary>How far ahead it leaves its root, as a forelock does: 1 ahead, −1 back.</summary>
    public float Ahead { get; init; }

    /// <summary>Which share of the strips falls to the other side.</summary>
    public float Astray { get; init; }

    /// <summary>In how many locks it hangs together, each as long as it likes and leaning its own way. 0 for none.</summary>
    public int Locks { get; init; }

    /// <summary>How much longer or shorter than the others a lock or a strip may be, as a share.</summary>
    public float Uneven { get; init; } = 0.15f;

    /// <summary>By how much its strips differ in width, as a share either way.</summary>
    public float UnevenWidth { get; init; }

    /// <summary>How far it waves to and fro, as a share of its length: hardly at the root, most at the tips, and a lock as one.</summary>
    public float Wave { get; init; } = 0.02f;

    /// <summary>Its colour at the root, as a linear albedo.</summary>
    public Vector3 Root { get; init; } = new(0.4f);

    /// <summary>Its colour at the tips.</summary>
    public Vector3 Tip { get; init; } = new(0.5f);

    /// <summary>Over which share of its length it goes over from the coat's colour to its own, so that a short tuft has no edge. 0 for hair of another colour from the root on.</summary>
    public float FromCoat { get; init; }

    /// <summary>How thick the part beneath is still drawn, as a share, where the plan gives it the shape of its hair, as a tail: 1 leaves it as it is.</summary>
    public float Core { get; init; } = 1;

    /// <summary>The chains it swings by, or null for hair that goes with the skin or with the part's own bones, as on a tail.</summary>
    public HairSwing? Swing { get; init; }

    internal void Validate(AnimalPlan plan)
    {
        if (!plan.Parts.Any(part => part.Name == Part))
        {
            throw new ArgumentException($"Hair grows on \"{Part}\", and the plan has no such part. It has {string.Join(", ", plan.Parts.Select(static part => part.Name))}.", nameof(plan));
        }

        var isRight = From >= 0 && To > From && Width is >= 0 and <= 1 && float.IsFinite(Around) && Length is > 0 and <= 2 && EndLength is >= 0 and <= 2 && MiddleLength is >= 0 and <= 2 && Thins is >= 0 and <= 1
            && Strips is >= 1 and <= 1_000 && StripWidth is > 0 and <= 0.2f && Layers is >= 1 and <= 4 && Rise is >= 0 and <= 1 && Falls is >= 0 and <= 1 && Side is >= -1 and <= 1 && Ahead is >= -1 and <= 1 && Astray is >= 0 and <= 1 && UnevenWidth is >= 0 and <= 0.9f
            && Locks is >= 0 and <= 60 && Uneven is >= 0 and <= 0.6f && Wave is >= 0 and <= 0.3f && FromCoat is >= 0 and <= 1 && Core is >= 0.2f and <= 1;
        if (!isRight)
        {
            throw new ArgumentException($"The hair on \"{Part}\" has a number out of range: {this}.", nameof(plan));
        }

        if (Swing is { } swing && !(swing.Chains is >= 1 and <= 16 && swing.Bones is >= 1 and <= 6 && swing.PullBack is >= 0 and <= 15 && swing.Hangs is >= 0 and <= 1 && swing.Drag is >= 0 and <= 60 && swing.Air is >= 0 and <= 10))
        {
            throw new ArgumentException($"The hair on \"{Part}\" swings by 1 to 16 chains of 1 to 6 bones, with a pull back of 0 to 15, a drag of 0 to 60 and air of 0 to 10, not {swing}.", nameof(plan));
        }
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Part);
        foreach (var number in (ReadOnlySpan<float>)[From, To, Around, Width, Length, MiddleLength, EndLength, Thins, StripWidth, Rise, Falls, Side, Ahead, Astray, Uneven, UnevenWidth, Wave, Root.X, Root.Y, Root.Z, Tip.X, Tip.Y, Tip.Z, FromCoat, Core])
        {
            writer.Write(number);
        }

        foreach (var number in (ReadOnlySpan<int>)[Strips, Layers, Locks, Swing is null ? 0 : 1, Swing?.Chains ?? 0, Swing?.Bones ?? 0])
        {
            writer.Write(number);
        }

        foreach (var number in (ReadOnlySpan<float>)[Swing?.PullBack ?? 0, Swing?.Drag ?? 0, Swing?.Air ?? 0, Swing?.Hangs ?? 0])
        {
            writer.Write(number);
        }
    }
}

/// <summary>How a <see cref="HairTuft"/> swings: chains side by side along it, which the Animation package moves (<c>ChainPlan.Of</c>). Each strip hangs on the two nearest.</summary>
/// <param name="Chains">How many.</param>
/// <param name="Bones">How many bones each has.</param>
/// <param name="PullBack">The swings a second it would make about the way it lies: 1 to 2 for long hair, 5 for a short one.</param>
/// <param name="Drag">How fast a swing dies out, a second.</param>
/// <param name="Air">How strongly the air takes it along, a metre.</param>
/// <param name="Hangs">How much it goes on hanging downwards when what it grows on tilts, as the neck of a horse that grazes: 0 for hair that goes along with it, 1 for hair that always hangs.</param>
[VisualOutput]
public sealed record HairSwing(int Chains, int Bones, float PullBack = 1.5f, float Drag = 3, float Air = 0.6f, float Hangs = 0.6f);

/// <summary>The input of the <see cref="HairGenerator"/>: an animal, its hair and its coat, which hair may begin in.</summary>
/// <param name="Animal">The animal, as the <see cref="AnimalGenerator"/> takes it.</param>
/// <param name="Hair">Its hair.</param>
/// <param name="Coat">The coat it grows from, or null for none.</param>
[VisualOutput]
public readonly record struct HairRecipe(AnimalRecipe Animal, HairPlan Hair, AnimalCoat? Coat = null) : IRecipe
{
    /// <summary>How many more strips it has than usual near by, each as much narrower, from 0.5 to 2. Triangles grow with it.</summary>
    public float Fineness { get; init; } = 1;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        Animal.Write(ref writer);
        Hair.Write(ref writer);
        writer.Write(Coat is not null);
        Coat?.Write(ref writer);
        writer.Write(Fineness);
    }
}

/// <summary>Hair as a mesh, the bones it swings by and what it bumps against, from a <see cref="HairGenerator"/>.</summary>
/// <param name="Mesh">The strips, on the bones of <paramref name="Skeleton"/>. The vertex colour is the hair's, linear; the material is a cut-out of <c>MaterialTemplate.Hair</c>, double-sided.</param>
/// <param name="Skeleton">The animal's bones, unchanged and first, and after them the hair's.</param>
/// <param name="Names">What they are all called.</param>
/// <param name="Chains">The hair's own chains; none if no tuft swings by itself.</param>
/// <param name="Loose">What hangs loose by the animal's plan and is covered with hair, such as a tail: the wind takes it.</param>
/// <param name="Body">Neck, head, trunk and legs as capsules on their bones, as far as hair can reach them.</param>
public sealed record HairBundle(MeshBundle Mesh, Skeleton Skeleton, BoneNames Names, ImmutableArray<HairChain> Chains, ImmutableArray<LooseHair> Loose, ImmutableArray<BodyCapsule> Body);

/// <summary>A <see cref="LoosePart"/> that is covered with hair.</summary>
/// <param name="Bone">Its first bone.</param>
/// <param name="Radii">How far each of its bones keeps off the body, in metres, as for a <see cref="HairChain"/>.</param>
public readonly record struct LooseHair(string Bone, ImmutableArray<float> Radii);

/// <summary>Bones of an animal's hair that hang one on another, from the root on.</summary>
/// <param name="Bones">Their names.</param>
/// <param name="Tip">From the last one's joint to its end.</param>
/// <param name="How">How they swing.</param>
/// <param name="Radii">How far each bone keeps off the body, in metres: as thick as the hair about it is, but no farther than it hangs at rest, or it would be pushed all the time.</param>
public sealed record HairChain(ImmutableArray<string> Bones, Vector3 Tip, HairSwing How, ImmutableArray<float> Radii);
