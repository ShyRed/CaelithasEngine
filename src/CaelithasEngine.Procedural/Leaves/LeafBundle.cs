using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Leaves;

/// <summary>
/// A leaf atlas's float maps, linear, row by row from the top, and each cell's leaf as geometry and measurements.
/// </summary>
/// <remarks>
/// Every map covers the whole atlas; where a texel is outside every leaf its coverage is 0 and its colours are dilated
/// from the nearest leaf, so mips do not bleed. The normal and height are the upper face's: a two-sided card's back face
/// mirrors them.
/// </remarks>
/// <param name="Size">Texels along each side.</param>
/// <param name="Cells">Leaves along each side; cell (i, j) holds <see cref="Leaves"/>[j × Cells + i].</param>
/// <param name="Albedo">The upper face's linear RGB and coverage alpha, 4 floats per texel.</param>
/// <param name="BackAlbedo">The lower face's linear RGB, 3 floats per texel.</param>
/// <param name="Normal">The upper face's tangent-space normal X and Y (OpenGL style, +Y up), 2 floats per texel.</param>
/// <param name="Height">The upper face's relief, 0 to 1, 0.5 flat, 1 float per texel.</param>
/// <param name="Thickness">The blade's thickness, 0 to 1 where 1 is the petiole's, 1 float per texel.</param>
/// <param name="Transmittance">The diffuse transmittance, linear RGB, 3 floats per texel: low where veins and spots are.</param>
/// <param name="Roughness">The upper and lower faces' roughness, 2 floats per texel.</param>
/// <param name="Leaves">Each cell's leaf.</param>
[VisualOutput]
public sealed record LeafBundle(
    int Size, int Cells, float[] Albedo, float[] BackAlbedo, float[] Normal, float[] Height, float[] Thickness, float[] Transmittance, float[] Roughness,
    IReadOnlyList<LeafShape> Leaves);

/// <summary>One cell's leaf: its outline and veins in atlas coordinates, and what it measures.</summary>
/// <remarks>
/// Atlas coordinates run 0 to 1 across the whole atlas, +Y down as the texels' rows do. Measurements come from the
/// geometry drawn, not the Recipe's ranges.
/// </remarks>
/// <param name="Contour">The outline, petiole included, as a closed loop: its last point repeats its first.</param>
/// <param name="Veins">The vein tree and, for closed venation, its loops.</param>
/// <param name="MetresPerUnit">Metres per atlas unit for this leaf.</param>
/// <param name="Length">The blade's length, petiole excluded, in metres.</param>
/// <param name="Width">The blade's widest width, in metres.</param>
/// <param name="PetioleLength">The petiole's length, in metres.</param>
/// <param name="SecondaryPairs">Secondary veins on the side with more of them.</param>
/// <param name="TeethPerSide">Tooth tips on the margin, the mean of the two sides.</param>
[VisualOutput]
public sealed record LeafShape(
    double2[] Contour, LeafVeins Veins, double MetresPerUnit, double Length, double Width, double PetioleLength, int SecondaryPairs, double TeethPerSide)
{
    /// <summary>The blade's length over its widest width.</summary>
    public double Aspect => Length / Width;
}

/// <summary>A leaf's veins as a graph of segments in atlas coordinates.</summary>
/// <param name="Points">The vein points.</param>
/// <param name="Parent">Each point's parent, or −1 for the midrib's root at the petiole's base: a tree.</param>
/// <param name="Order">Each point's vein order: 1 the midrib and petiole, 2 secondaries, 3 tertiaries, 4 veinlets.</param>
/// <param name="Radius">Each point's half-width, in atlas units.</param>
/// <param name="Joins">Extra segments, pairs of point indices, that close loops: brochidodromous arches and closed veinlets.</param>
[VisualOutput]
public sealed record LeafVeins(double2[] Points, int[] Parent, byte[] Order, double[] Radius, int[] Joins);
