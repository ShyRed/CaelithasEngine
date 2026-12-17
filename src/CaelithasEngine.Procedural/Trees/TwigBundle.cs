using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// A baked Leaf Cluster atlas: 2 × 2 cells, each a twig seen from the card's front, its float maps linear, row by row
/// from the top, and what each cell's twig measures.
/// </summary>
/// <remarks>
/// Cells 0 to 2 hold one twig each and cell 3 a fan of <see cref="TwigRecipe.Fan"/> twigs, the dense cell merged cards
/// show. Each twig stays inside its cell's gutter of 1/64, so box mips never mix cells while the gutter is a texel or
/// more: mips 0 to 3 at 1,024². Where a texel is outside
/// every leaf its coverage is 0 and its other maps are dilated from the nearest covered texel of its cell, so mips do not
/// bleed. A two-sided card's back face mirrors the front's maps.
/// </remarks>
/// <param name="Size">Texels along each side.</param>
/// <param name="Albedo">The front's linear RGB and coverage alpha, 4 floats per texel: the upper or lower face of whichever leaf, petiole or shoot shows.</param>
/// <param name="Normal">The tangent-space normal X and Y (OpenGL style, +Y up), 2 floats per texel: unified towards an outward dome, with each leaf's own a little.</param>
/// <param name="Height">Relief, 0 to 1, 0.5 at the card's plane and 1 a quarter of the card's side in front of it, 1 float per texel.</param>
/// <param name="Occlusion">Ambient occlusion, 1 open, 0 hidden, 1 float per texel: where leaves overlap, and deeper in the twig.</param>
/// <param name="Roughness">Roughness, 1 float per texel.</param>
/// <param name="Thickness">Thickness, 0 to 1 where 1 is a shoot's, 1 float per texel: more where leaves overlap.</param>
/// <param name="Transmittance">The diffuse transmittance through every layer, linear RGB, 3 floats per texel: lower where leaves overlap.</param>
/// <param name="Twigs">Each cell's twig or fan.</param>
[VisualOutput]
public sealed record TwigBundle(
    int Size, float[] Albedo, float[] Normal, float[] Height, float[] Occlusion, float[] Roughness, float[] Thickness, float[] Transmittance,
    IReadOnlyList<TwigShape> Twigs);

/// <summary>One cell's twig or fan of twigs, as grown and baked.</summary>
/// <param name="Leaves">Leaves or needles grown, before the occluded ones are dropped.</param>
/// <param name="Dropped">Leaves dropped because less than <see cref="TwigRecipe.DropBelow"/> of each showed.</param>
/// <param name="Shoots">Shoots, short shoots included.</param>
/// <param name="ShootLength">The shoots' total length, in metres.</param>
/// <param name="Coverage">The share of the cell the twig covers, after the bake.</param>
/// <param name="Layers">The mean count of leaves over a covered texel: 1 where nothing overlaps.</param>
/// <param name="Scale">How far the twig was shrunk to fit its cell, 1 for not at all.</param>
[VisualOutput]
public sealed record TwigShape(int Leaves, int Dropped, int Shoots, double ShootLength, double Coverage, double Layers, double Scale);
