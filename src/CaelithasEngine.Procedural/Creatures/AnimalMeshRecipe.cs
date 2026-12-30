using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>The input of the <see cref="AnimalMeshGenerator"/>: an animal and its coat.</summary>
/// <param name="Animal">The animal, as the <see cref="AnimalGenerator"/> takes it.</param>
/// <param name="Coat">The colours of its coat, or null for white vertices and a material that colours all of it.</param>
[VisualOutput]
public readonly record struct AnimalMeshRecipe(AnimalRecipe Animal, AnimalCoat? Coat = null) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        Animal.Write(ref writer);
        writer.Write(Coat is not null);
        Coat?.Write(ref writer);
    }
}
