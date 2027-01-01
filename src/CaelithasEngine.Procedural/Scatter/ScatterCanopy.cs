using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// The crown a Scatter layer's instances spread over the ground at scale 1, such as a tree species': what shades the
/// forest floor from the sky (<see cref="ScatterCanopy"/>).
/// </summary>
/// <remarks>
/// <see cref="Transmittance"/> is a closed stand's measured floor light: the share of the open sky's diffuse light that
/// reaches the ground where crowns of this layer cover it fully, interreflection included, so the renderer applies no
/// bounce on top. Measured under overcast skies in full leaf (docs/research/nature-forest-light.md): closed old beech
/// 0.013, young dense Norway spruce about 0.04, closed silver birch 0.15. A point in a gap or at an edge sees a mix of
/// open and covered sky, so the renderer averages the light, not its log. Down through a crown, from its top to its
/// base <see cref="CrownRatio"/> of the height below, the light falls as Beer and Lambert have it in leaf area.
/// </remarks>
/// <param name="Radius">The crown's radius in metres, seen from above; 0 for a layer that casts no canopy, such as rocks.</param>
/// <param name="Height">The crown's top in metres above the instance's point, which its layer's sink puts below the ground.</param>
/// <param name="Transmittance">The share of the sky's light that full cover lets through to the ground, above 0 and at most 1: 0.05 by default, a closed stand between beech's 0.013 and birch's 0.15.</param>
public readonly record struct CanopyShape(float Radius, float Height, float Transmittance = CanopyShape.ClosedStand)
{
    /// <summary>The default <see cref="Transmittance"/>, 0.05: a closed stand of broadleaves and conifers, between beech and birch.</summary>
    public const float ClosedStand = 0.05f;

    /// <summary>The share of a tree's height its crown spans in a closed stand, 0.5: measured beech stands have crown ratios of 0.47 to 0.50, and the sample's species grow 0.49 to 0.64 inside a stand (docs/plans/nature-results-trees.md).</summary>
    public const float CrownRatio = 0.5f;
}

/// <summary>One crown seen from above: its top point, its radius and its depth, scaled with its instance, and its layer's transmittance.</summary>
/// <param name="Top">The crown's top in metres from <see cref="ScatterChunk.Origin"/>, in the body-fixed axes.</param>
/// <param name="Radius">Its radius in metres.</param>
/// <param name="Transmittance">The share of the sky's light its full cover lets through (<see cref="CanopyShape.Transmittance"/>).</param>
/// <param name="Depth">How far below its top the crown reaches, in metres: the sky's light falls over this depth to <paramref name="Transmittance"/>. 0 for the renderer's least, 1 m.</param>
public readonly record struct CanopyCrown(float3 Top, float Radius, float Transmittance = CanopyShape.ClosedStand, float Depth = 0);

/// <summary>
/// The forest canopy of one Node's Scatter: a crown per instance of every layer that has a shape, so the renderer can
/// shade the ground beneath it from the sky. A pure function of the placed chunk and the shapes.
/// </summary>
/// <example>
/// <code>
/// Span&lt;CanopyCrown&gt; crowns = new CanopyCrown[chunk.Instances.Length];
/// var count = ScatterCanopy.Crowns(chunk, [new CanopyShape(3.5f, 18), default, default], crowns);
/// </code>
/// </example>
[Deterministic]
public static class ScatterCanopy
{
    /// <summary>
    /// Writes a crown for each instance of a layer whose shape has a radius above 0, layer by layer in the chunk's
    /// order: its point raised along its axis (<see cref="ScatterChunk.AxisOf"/>) by the shape's height, and the shape's radius,
    /// each times the instance's scale, with the shape's transmittance and a depth of <see cref="CanopyShape.CrownRatio"/>
    /// of the raised height.
    /// </summary>
    /// <param name="chunk">A placed Node.</param>
    /// <param name="shapes">One per layer of the chunk's Scatter, in its order; layers past the end cast no canopy.</param>
    /// <param name="crowns">Room for at least the instances of the layers with a shape.</param>
    /// <returns>The crowns written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="chunk"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="crowns"/> is too short, or a shape is negative or not finite, or a crowned shape's transmittance is not above 0 and at most 1.</exception>
    public static int Crowns(ScatterChunk chunk, ReadOnlySpan<CanopyShape> shapes, Span<CanopyCrown> crowns)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        var count = 0;
        var layers = Math.Min(shapes.Length, chunk.Scatter.CpuLayers);
        for (var layer = 0; layer < layers; layer++)
        {
            var shape = shapes[layer];
            if (!(shape.Radius >= 0) || !float.IsFinite(shape.Radius) || !float.IsFinite(shape.Height))
            {
                throw new ArgumentException($"Layer {layer}'s canopy shape needs a finite radius of 0 or more and a finite height; it is {shape}.", nameof(shapes));
            }

            if (shape.Radius == 0)
            {
                continue;
            }

            if (!(shape.Transmittance > 0) || !(shape.Transmittance <= 1))
            {
                throw new ArgumentException($"Layer {layer}'s canopy shape needs a transmittance above 0 and at most 1, such as {CanopyShape.ClosedStand}; it is {shape}.", nameof(shapes));
            }

            var up = chunk.Up;
            var (upX, upY, upZ) = ((float)up.X, (float)up.Y, (float)up.Z);
            var instances = chunk.Layer(layer);
            if (crowns.Length - count < instances.Length)
            {
                throw new ArgumentException($"The crowns need room for {count + instances.Length} or more; there is room for {crowns.Length}.", nameof(crowns));
            }

            var leans = chunk.Leans(layer);
            for (var i = 0; i < instances.Length; i++)
            {
                ref readonly var instance = ref instances[i];
                if (leans)
                {
                    var axis = chunk.AxisOf(layer, i);
                    (upX, upY, upZ) = ((float)axis.X, (float)axis.Y, (float)axis.Z);
                }

                var scale = instance.Scale;
                var rise = shape.Height * scale;
                var p = instance.Position;
                crowns[count++] = new CanopyCrown(new float3(p.X + (upX * rise), p.Y + (upY * rise), p.Z + (upZ * rise)), shape.Radius * scale, shape.Transmittance, rise * CanopyShape.CrownRatio);
            }
        }

        return count;
    }
}
