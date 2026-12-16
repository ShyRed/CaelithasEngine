using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// The crown a Scatter layer's instances spread over the ground at scale 1, such as a tree species': what shades the
/// forest floor from the sky (<see cref="ScatterCanopy"/>).
/// </summary>
/// <param name="Radius">The crown's radius in metres, seen from above; 0 for a layer that casts no canopy, such as rocks.</param>
/// <param name="Height">The crown's top in metres above the instance's ground point.</param>
public readonly record struct CanopyShape(float Radius, float Height);

/// <summary>One crown seen from above: its top point and its radius, both scaled with its instance.</summary>
/// <param name="Top">The crown's top in metres from <see cref="ScatterChunk.Origin"/>, in the body-fixed axes.</param>
/// <param name="Radius">Its radius in metres.</param>
public readonly record struct CanopyCrown(float3 Top, float Radius);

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
    /// order: its ground point raised along <see cref="ScatterChunk.Up"/> by the shape's height, and the shape's radius,
    /// each times the instance's scale.
    /// </summary>
    /// <param name="chunk">A placed Node.</param>
    /// <param name="shapes">One per layer of the chunk's Scatter, in its order; layers past the end cast no canopy.</param>
    /// <param name="crowns">Room for at least the instances of the layers with a shape.</param>
    /// <returns>The crowns written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="chunk"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="crowns"/> is too short, or a shape is negative or not finite.</exception>
    public static int Crowns(ScatterChunk chunk, ReadOnlySpan<CanopyShape> shapes, Span<CanopyCrown> crowns)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        var up = chunk.Up;
        var upX = (float)up.X;
        var upY = (float)up.Y;
        var upZ = (float)up.Z;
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

            var instances = chunk.Layer(layer);
            if (crowns.Length - count < instances.Length)
            {
                throw new ArgumentException($"The crowns need room for {count + instances.Length} or more; there is room for {crowns.Length}.", nameof(crowns));
            }

            foreach (ref readonly var instance in instances)
            {
                var scale = instance.Scale;
                var rise = shape.Height * scale;
                var p = instance.Position;
                crowns[count++] = new CanopyCrown(new float3(p.X + (upX * rise), p.Y + (upY * rise), p.Z + (upZ * rise)), shape.Radius * scale);
            }
        }

        return count;
    }
}
