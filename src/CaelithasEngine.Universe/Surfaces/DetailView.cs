using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>
/// What Detail Level selection sees: the camera in the body-fixed frame and how much screen-space error it accepts.
/// </summary>
/// <remarks>
/// <para>
/// A Node's geometric error is its nominal vertex spacing, <see cref="NodeError"/>. Seen from distance <c>d</c> it
/// covers <c>error · ProjectionScale / d</c> pixels (Ulrich, Cesium); a Node splits while that exceeds
/// <see cref="PixelError"/>. Error halves per level, so each level's range is twice the next finer one's, as in CDLOD.
/// </para>
/// <para>
/// The renderer morphs each vertex towards the next coarser grid over the last <see cref="MorphFraction"/> of its
/// level's range, between <see cref="MorphStart"/> and <see cref="MorphEnd"/>, by its 3D distance to the camera
/// (Strugar's CDLOD).
/// </para>
/// </remarks>
/// <param name="Camera">The camera in the body-fixed frame, in metres from the body's centre.</param>
/// <param name="ProjectionScale">Pixels per unit of <c>size / distance</c>: viewport height over
/// <c>2 tan(fov / 2)</c>.</param>
/// <param name="PixelError">The largest screen-space error to accept, in pixels.</param>
/// <param name="MaxLevel">The finest Detail Level to select.</param>
[Deterministic]
public readonly record struct DetailView(double3 Camera, double ProjectionScale, double PixelError, int MaxLevel)
{
    /// <summary>The share of each level's range over which vertices morph to the coarser grid.</summary>
    public const double MorphFraction = 0.25;

    /// <summary>A perspective camera's view.</summary>
    /// <param name="camera">The camera in the body-fixed frame, in metres from the body's centre.</param>
    /// <param name="viewportHeight">The viewport's height in pixels.</param>
    /// <param name="verticalFov">The vertical field of view in radians.</param>
    /// <param name="pixelError">The largest screen-space error to accept, in pixels.</param>
    /// <param name="maxLevel">The finest Detail Level to select.</param>
    public static DetailView Perspective(double3 camera, int viewportHeight, double verticalFov, double pixelError = 2, int maxLevel = 20)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportHeight);
        if (!(verticalFov > 0 && verticalFov < Math.PI))
        {
            throw new ArgumentOutOfRangeException(nameof(verticalFov), verticalFov, "Expected an angle between 0 and pi.");
        }

        var half = verticalFov * 0.5;
        return new DetailView(camera, viewportHeight * DetMath.Cos(half) / (2 * DetMath.Sin(half)), pixelError, maxLevel);
    }

    /// <summary>The geometric error of a level's Nodes on a body: their nominal vertex spacing in metres.</summary>
    /// <remarks>A face's quarter great circle, split into <c>2^level</c> Nodes of <see cref="SurfaceChunk.Quads"/>
    /// quads.</remarks>
    public static double NodeError(double radius, int level) =>
        Math.PI * 0.5 * radius / ((double)SurfaceChunk.Quads * (1L << level));

    /// <summary>The distance at which a level hands over to the next coarser one, fully morphed; infinite for level 0.</summary>
    public double MorphEnd(double radius, int level) =>
        level == 0 ? double.PositiveInfinity : NodeError(radius, level - 1) * ProjectionScale / PixelError;

    /// <summary>The distance at which a level's vertices start to morph towards the next coarser grid.</summary>
    public double MorphStart(double radius, int level) => MorphEnd(radius, level) * (1 - MorphFraction);
}
