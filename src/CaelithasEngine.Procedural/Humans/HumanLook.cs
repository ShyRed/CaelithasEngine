using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Helms;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>What a person looks like beyond their build: what they wear, and the colours of skin and eyes. All colours are linear, from 0 to 1.</summary>
[VisualOutput]
public sealed record HumanLook
{
    /// <summary>What they wear, in the order they put it on. What nothing covers at hips and chest is covered by plain underwear.</summary>
    public required ImmutableArray<Garment> Wears { get; init; }

    /// <summary>
    /// The helm on their head, if any. The game draws it: the mesh of its own Generator, carried by the head's bone (<see cref="HelmRecipe.On"/>). What lies inside it isn't built,
    /// neither head nor cap nor the cloth of a hood, so nothing comes through the metal.
    /// </summary>
    public HelmRecipe? Helm { get; init; }

    /// <summary>The colour of the skin.</summary>
    public Vector3 Skin { get; init; } = new(0.42f, 0.24f, 0.16f);

    /// <summary>The colour of the eyes.</summary>
    public Vector3 Eyes { get; init; } = new(0.09f, 0.05f, 0.025f);

    /// <summary>The colour of the brows.</summary>
    public Vector3 Brows { get; init; } = new(0.09f, 0.055f, 0.032f);

    /// <summary>A shirt tucked into hose, boots, gloves, a cap, and a scarf over the face: all that a traveller has on under a tunic.</summary>
    public static HumanLook Traveller { get; } = new() { Wears = [Garment.Shirt, Garment.Hose, Garment.Boots, Garment.Gloves, Garment.Cap, Garment.Scarf] };

    /// <summary>The same with a tunic over it.</summary>
    public static HumanLook InTunic { get; } = Traveller with { Wears = [.. Traveller.Wears, Garment.Tunic] };

    /// <summary>The same with a cape over the tunic.</summary>
    public static HumanLook InCape { get; } = Traveller with { Wears = [.. InTunic.Wears, Garment.Cape] };

    /// <summary>The same with a hood and its cape over the tunic.</summary>
    public static HumanLook InHood { get; } = Traveller with { Wears = [.. InTunic.Wears, Garment.Hood] };

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Wears.Length);
        foreach (var garment in Wears)
        {
            garment.Write(ref writer);
        }

        foreach (var colour in (ReadOnlySpan<Vector3>)[Skin, Eyes, Brows])
        {
            writer.Write(colour.X);
            writer.Write(colour.Y);
            writer.Write(colour.Z);
        }

        // Nothing for a bare head, so that such a look is known as it was.
        if (Helm is { } helm)
        {
            helm.Validate();
            writer.Write("helm");
            helm.Write(ref writer);
        }
    }
}

/// <summary>The input of the <see cref="HumanMeshGenerator"/>: a person and what they look like.</summary>
/// <param name="Human">The person, as the <see cref="HumanGenerator"/> takes them.</param>
/// <param name="Look">What they wear, and their colours.</param>
[VisualOutput]
public readonly record struct HumanMeshRecipe(HumanRecipe Human, HumanLook Look) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        Human.Write(ref writer);
        Look.Write(ref writer);
    }
}
