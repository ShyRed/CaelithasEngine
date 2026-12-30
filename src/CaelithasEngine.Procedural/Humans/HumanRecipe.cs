using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>The input of the <see cref="HumanGenerator"/>, and with a <see cref="HumanLook"/> of the <see cref="HumanMeshGenerator"/>: one grown-up person.</summary>
/// <remarks>
/// How long the body's parts are follows from its joints, how much flesh is on them from shapes of real people. Everybody is about 25 years
/// old: there is no age to set yet (docs/design/humans.md, "Stages").
/// </remarks>
/// <example>
/// <code>
/// var recipe = HumanRecipe.From(height: 1.85f, Seed.From(3)) with { Male = 1, Muscle = 0.8f, Shoulders = 1.06f };
/// Human guard = new HumanGenerator().Generate(recipe, context);
/// MeshBundle mesh = new HumanMeshGenerator().Generate(new HumanMeshRecipe(recipe, HumanLook.Traveller), context);
/// </code>
/// </example>
/// <param name="Seed">Picks how this one differs from others with the same numbers, within <see cref="Variety"/>.</param>
[GameplayOutput]
public readonly record struct HumanRecipe(Seed Seed) : IRecipe
{
    /// <summary>How tall they stand without shoes, in metres, from 1.4 to 2.2.</summary>
    public float Height { get; init; }

    /// <summary>From a woman's body, 0, to a man's, 1.</summary>
    public float Male { get; init; }

    /// <summary>How strong they are, from 0 to 1; 0.5 is usual.</summary>
    public float Muscle { get; init; }

    /// <summary>How much fat they carry, from 0 to 1; 0.5 is usual.</summary>
    public float Weight { get; init; }

    /// <summary>How long the legs are for that height, as a factor from 0.85 to 1.15.</summary>
    public float Legs { get; init; }

    /// <summary>How long the arms are, as a factor from 0.85 to 1.15.</summary>
    public float Arms { get; init; }

    /// <summary>How wide the shoulders are, as a factor from 0.85 to 1.15.</summary>
    public float Shoulders { get; init; }

    /// <summary>How wide the hips are, as a factor from 0.85 to 1.15.</summary>
    public float Hips { get; init; }

    /// <summary>How large the head is, as a factor from 0.9 to 1.1.</summary>
    public float Head { get; init; }

    /// <summary>How far a single one may be from these numbers, height aside, as a share, from 0 to 0.1.</summary>
    public float Variety { get; init; }

    /// <summary>Gravity where they walk, in m/s²: under less of it people walk slower.</summary>
    public float Gravity { get; init; }

    /// <summary>A person of a height with everything else in the middle.</summary>
    public static HumanRecipe From(float height, Seed seed) => new(seed)
    {
        Height = height, Male = 0.5f, Muscle = 0.5f, Weight = 0.5f, Legs = 1, Arms = 1, Shoulders = 1, Hips = 1, Head = 1, Variety = 0.02f, Gravity = 9.81f,
    };

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        foreach (var number in (ReadOnlySpan<float>)[Height, Male, Muscle, Weight, Legs, Arms, Shoulders, Hips, Head, Variety, Gravity])
        {
            writer.Write(number);
        }
    }

    // Throws for a body nobody has. A Height of 0 is a Recipe that wasn't begun with From.
    internal void Check()
    {
        Within(Height, 1.4f, 2.2f, nameof(Height));
        Within(Male, 0, 1, nameof(Male));
        Within(Muscle, 0, 1, nameof(Muscle));
        Within(Weight, 0, 1, nameof(Weight));
        Within(Legs, 0.85f, 1.15f, nameof(Legs));
        Within(Arms, 0.85f, 1.15f, nameof(Arms));
        Within(Shoulders, 0.85f, 1.15f, nameof(Shoulders));
        Within(Hips, 0.85f, 1.15f, nameof(Hips));
        Within(Head, 0.9f, 1.1f, nameof(Head));
        Within(Variety, 0, 0.1f, nameof(Variety));
        Within(Gravity, 0.1f, 100, nameof(Gravity));

        static void Within(float value, float least, float most, string name)
        {
            if (!(value >= least && value <= most))
            {
                throw new ArgumentOutOfRangeException(name, value, $"A person's {name} is from {least} to {most}. Start from HumanRecipe.From.");
            }
        }
    }
}
