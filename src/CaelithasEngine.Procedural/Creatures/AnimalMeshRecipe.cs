using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>The input of the <see cref="AnimalMeshGenerator"/>: an animal and its coat.</summary>
/// <param name="Animal">The animal, as the <see cref="AnimalGenerator"/> takes it.</param>
/// <param name="Coat">The colours of its coat, or null for white vertices and a material that colours all of it.</param>
[VisualOutput]
public readonly record struct AnimalMeshRecipe(AnimalRecipe Animal, AnimalCoat? Coat = null) : IRecipe
{
    /// <summary>How much finer the mesh is than usual, from 1, the default, to 2.5. At 1 it has cells of a 105th of the height and 8,000 triangles near by. A large animal one stands beside, such as a horse, wants more.
    /// Triangles grow with its square (<see cref="AnimalMeshGenerator.BudgetsAt"/>), and so do the seconds it takes.</summary>
    public float Fineness { get; init; } = 1;

    /// <summary>The hair it wears as a mesh of its own (<see cref="HairGenerator"/>): what the plan shapes as hair, such as a tail, is drawn thinner beneath it (<see cref="HairTuft.Core"/>). Null, the default, for none.</summary>
    public HairPlan? Hair { get; init; }

    /// <summary>The eyes it has as a mesh of their own (<see cref="AnimalEyeGenerator"/>): the dark bumps that stand for them are sunk into the head. Null, the default, for none.</summary>
    public AnimalEyes? Eyes { get; init; }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        Animal.Write(ref writer);
        writer.Write(Coat is not null);
        Coat?.Write(ref writer);
        writer.Write(Fineness);
        writer.Write(Hair is not null);
        Hair?.Write(ref writer);
        writer.Write(Eyes is not null);
        Eyes?.Write(ref writer);
    }
}
