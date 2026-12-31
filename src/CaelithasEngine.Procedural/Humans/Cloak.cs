using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>A cloak: cloth that is held at the throat, lies on the shoulders and hangs free from there on bones of its own.</summary>
/// <example>
/// <code>
/// // A short red one, open alike on both sides.
/// var cape = Cloak.Traveller with { Colour = new(0.2f, 0.02f, 0.015f), Reach = 0.3f, Strips = [-2.2f, -1.6f, -1.1f, 0, 1.1f, 1.6f, 2.2f] };
/// </code>
/// </example>
[VisualOutput]
public sealed record Cloak
{
    /// <summary>The colour of the cloth, linear, from 0 to 1.</summary>
    public required Vector3 Colour { get; init; }

    /// <summary>The colour of the brooch at the throat.</summary>
    public Vector3 Clasp { get; init; } = new(0.30f, 0.17f, 0.05f);

    /// <summary>How far down it hangs: 0 to the hips, 1 to the knees, 2 to the ankles.</summary>
    public float Reach { get; init; } = 1;

    /// <summary>
    /// Where its strips of bones hang, round from the right edge by the middle of the back, 0, to the left edge, in radians: 2 to 12 of them. An
    /// edge at less than a quarter turn leaves that arm free, for a torch or a sword. Between two strips cloth hangs straight, so one belongs
    /// where an elbow swings back, at about 1.15.
    /// </summary>
    public ImmutableArray<float> Strips { get; init; } = [-1.5f, -1.1f, -0.42f, 0.42f, 1.12f, 1.62f, 2.2f];

    /// <summary>How much farther from the body it hangs for each metre down.</summary>
    public float Flare { get; init; } = 0.12f;

    /// <summary>How deep its folds are at the hem, in metres. They are narrow valleys between broad panels, and deepen evenly from where they begin.</summary>
    public float Folds { get; init; } = 0.06f;

    /// <summary>How many of them lie side by side, not quite evenly.</summary>
    public int FoldCount { get; init; } = 9;

    /// <summary>Where they begin, each a little higher or lower: 0 at the collar, 1 at the hem. Heavy cloth cut full begins to fold right below the shoulders.</summary>
    public float FoldsFrom { get; init; } = 0.2f;

    /// <summary>How wide a valley is at the hem, as a share of the way to the next: 0.4 for thin cloth pressed into pleats, near 1 for thick soft cloth.</summary>
    public float FoldWidth { get; init; } = 0.75f;

    /// <summary>How many bones each strip has: 2 to 8.</summary>
    public int Bones { get; init; } = 5;

    /// <summary>To the knees, of blue wool in one colour, open over the right arm.</summary>
    public static Cloak Traveller { get; } = new() { Colour = new(0.045f, 0.075f, 0.125f) };

    internal void Validate()
    {
        var strips = Strips.IsDefault ? [] : Strips;
        var isRound = strips.Length is >= 2 and <= 12 && strips[0] >= -3 && strips[^1] <= 3;
        for (var i = 1; i < strips.Length; i++)
        {
            isRound &= strips[i] - strips[i - 1] is >= 0.05f and <= 3;
        }

        if (!(isRound && Reach is >= 0 and <= 2 && Flare is >= 0 and <= 1 && Folds is >= 0 and <= 0.1f && FoldCount is >= 0 and <= 40 && FoldsFrom is >= 0 and <= 0.9f && FoldWidth is >= 0.2f and <= 1 && Bones is >= 2 and <= 8))
        {
            throw new ArgumentException($"A cloak has a Reach of 0 to 2, 2 to 12 Strips from -3 to 3 radians one after another, a Flare of 0 to 1, Folds of 0 to 0.1 m, a FoldCount of 0 to 40 that begin (FoldsFrom) at 0 to 0.9 and are 0.2 to 1 wide (FoldWidth), and 2 to 8 Bones, not {this}.");
        }
    }

    internal void Write(ref RecipeWriter writer)
    {
        foreach (var number in (ReadOnlySpan<float>)[Colour.X, Colour.Y, Colour.Z, Clasp.X, Clasp.Y, Clasp.Z, Reach, Flare, Folds, FoldsFrom, FoldWidth, .. Strips])
        {
            writer.Write(number);
        }

        writer.Write(FoldCount);
        writer.Write(Strips.Length);
        writer.Write(Bones);
    }
}

/// <summary>The input of the <see cref="CloakGenerator"/>: who wears it, with all they have on beneath, and the cloak.</summary>
/// <param name="Wearer">The person and their other clothes.</param>
/// <param name="Cloak">The cloak.</param>
[VisualOutput]
public readonly record struct CloakRecipe(HumanMeshRecipe Wearer, Cloak Cloak) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        Wearer.Write(ref writer);
        Cloak.Write(ref writer);
    }
}

/// <summary>A cloak's mesh, the bones it swings by and what it bumps against, from a <see cref="CloakGenerator"/>.</summary>
/// <param name="Mesh">The cloth and its brooch, on the bones of <paramref name="Skeleton"/>. Its materials are double-sided; the vertex colour is the cloth's, linear.</param>
/// <param name="Skeleton">The wearer's bones, unchanged and first, and after them the cloak's.</param>
/// <param name="Names">What they are all called.</param>
/// <param name="Strips">The bones that hang one on another, side by side from the right edge round the back to the left one.</param>
/// <param name="Body">The wearer in the clothes beneath, as capsules on their bones.</param>
public sealed record CloakBundle(MeshBundle Mesh, Skeleton Skeleton, BoneNames Names, ImmutableArray<CloakStrip> Strips, ImmutableArray<BodyCapsule> Body);

/// <summary>Bones of a cloak that hang one on another, from the shoulders to the hem.</summary>
/// <param name="Bones">Their names.</param>
/// <param name="Tip">From the last one's joint to the hem.</param>
public readonly record struct CloakStrip(ImmutableArray<string> Bones, Vector3 Tip);

/// <summary>A part of a body as a capsule on one of its bones, measured from what is there.</summary>
/// <param name="Bone">The bone's name.</param>
/// <param name="From">One end of its middle line, from the bone's joint, at rest.</param>
/// <param name="To">The other end.</param>
/// <param name="FromRadius">How thick it is at the one end, in metres.</param>
/// <param name="ToRadius">How thick it is at the other.</param>
public readonly record struct BodyCapsule(string Bone, Vector3 From, Vector3 To, float FromRadius, float ToRadius);
