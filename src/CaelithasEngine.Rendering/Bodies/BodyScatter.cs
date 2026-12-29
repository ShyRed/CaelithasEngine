using System.Collections.Immutable;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Bodies;

/// <summary>
/// Something that lies or grows on a generated body around the first View, such as stones or shrubs: <see cref="BodyLook.Scatter"/>.
/// </summary>
/// <remarks>
/// It is placed on the body's exact ground alone, so nothing ever hangs or sinks when ground gets finer, and a Node waits until all
/// the ground it reads is there. Which instances there are depends on the Seed and the layers only: how far they are shown may
/// differ from Quality to Quality. Stones come from <see cref="StoneScatter"/>.
/// </remarks>
/// <example>
/// <code>
/// var shrubs = new BodyScatter(seed.Derive("shrubs"), [new ScatterLayer("shrubs", 4) { MaxSlope = 25 }], [new BodyScatterShape(MakeShrub, leaves)]) { Reach = 300 };
/// game.BodyDrawing.Look = body => BodyLook.Of(body) with { Scatter = [shrubs] };
/// </code>
/// </example>
/// <param name="Seed">Picks where the instances are.</param>
/// <param name="Layers">CPU layers, as in a <see cref="ScatterRecipe"/>.</param>
/// <param name="Shapes">What the instances look like: one for each of a layer's <see cref="ScatterLayer.Weights"/>, the same for
/// every layer. Shapes that several Scatters of a body share are made once.</param>
public sealed record BodyScatter(Seed Seed, ImmutableArray<ScatterLayer> Layers, ImmutableArray<BodyScatterShape> Shapes)
{
    /// <summary>How far from the View Nodes are placed, in metres, from 1.</summary>
    public double Reach { get; init; } = 300;

    internal void Validate()
    {
        if (Layers.IsDefaultOrEmpty || Shapes.IsDefaultOrEmpty)
        {
            throw new InvalidOperationException("A BodyScatter needs at least one layer and one shape.");
        }

        if (!(Reach >= 1 && double.IsFinite(Reach)))
        {
            throw new InvalidOperationException($"A BodyScatter reaches a finite distance from 1 m, not {Reach}.");
        }

        foreach (var layer in Layers)
        {
            if (layer.Gpu || layer.Weights.Length != Shapes.Length)
            {
                throw new InvalidOperationException($"Layer '{layer.Name}' of a BodyScatter has to be a CPU layer with one weight for each of the {Shapes.Length} shapes.");
            }
        }
    }
}

/// <summary>One look of a <see cref="BodyScatter"/>'s instances.</summary>
/// <param name="Make">Makes its mesh, on a thread of the Generation pool.</param>
/// <param name="Materials">The mesh's materials, slot by slot. They stay yours: once no body shows them, give them back with
/// <see cref="Renderer.RemoveMaterial"/>.</param>
/// <param name="Species">As <see cref="ScatterVariant.Species"/>.</param>
/// <param name="Kind">As <see cref="ScatterVariant.Kind"/>.</param>
public sealed record BodyScatterShape(Func<GenContext, MeshBundle> Make, ImmutableArray<Material> Materials, int Species = 0, VertexKind Kind = VertexKind.Static);
