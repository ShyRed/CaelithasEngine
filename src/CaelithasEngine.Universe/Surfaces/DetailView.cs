using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>
/// What Detail Level selection sees: the camera in the body-fixed frame and how much screen-space error it accepts.
/// </summary>
/// <remarks>
/// <para>
/// A level's geometric error is <see cref="ISurface.LevelError"/>: how far its drawn grid can lie from the ground. Seen from
/// distance <c>d</c> it covers <c>error · ProjectionScale / d</c> pixels (Ulrich, Cesium). A Node splits while the
/// camera is nearer its bounds than its level's <see cref="Reach"/>: where that error shows more than
/// <see cref="PixelError"/>, but no longer than its points lie <see cref="LeastSpacing"/> apart, and never less than
/// <see cref="MinReach"/> of the Node's own side. That floor keeps every
/// level's range wider than its Nodes, CDLOD's condition, so balancing lets selection refine under the camera however
/// flat the ground. The ground under the camera then decides how deep selection goes: <see cref="FinestLevel"/>.
/// </para>
/// <para>
/// Where a Node's ground is rougher than its level's error (<see cref="ISurface.NodeError"/>), it reaches as
/// far as that shows, and the Nodes around it far enough for balancing to let it: <see cref="NodeReach"/>.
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
/// <param name="ContactLevel">The least <see cref="FinestLevel"/>, so objects placed on that level's ground stand on
/// what is drawn. A level still splits only within its <see cref="Reach"/>, so the contact level is drawn only near the
/// camera; at most <paramref name="MaxLevel"/> is used. 0 for none.</param>
/// <param name="MinReach">The shortest a level's <see cref="Reach"/> gets, in sides of its Nodes. Balancing splits a
/// Node only beside four same-level Nodes, so their parents must split too: below about 0.8 Node sides, refinement
/// stops short of the camera. The default, <see cref="DefaultMinReach"/>, leaves a margin. A renderer short of memory
/// should shed depth through <paramref name="MaxLevel"/> instead of going below the 0.8.</param>
[Deterministic]
public readonly record struct DetailView(
    double3 Camera, double ProjectionScale, double PixelError, int MaxLevel, int ContactLevel = 0, double MinReach = DetailView.DefaultMinReach)
{
    /// <summary>The share of each level's range over which vertices morph to the coarser grid.</summary>
    public const double MorphFraction = 0.25;

    /// <summary>From how many times its level's error on a Node's own (<see cref="ISurface.NodeError"/>) makes it split farther
    /// away.</summary>
    /// <remarks>The Nodes around such a one reach a side farther, so something shallow that lies in most Nodes would refine them all: a
    /// net of rivers cost up to 41 % more Nodes, and 5 with this. What stays below it may lie off by up to twice what is
    /// accepted.</remarks>
    public const double Rougher = 2;

    /// <summary>Whether any Node of a Surface may split farther away for ground rougher than its level's. Where none may, a selection
    /// asks for no Node's error.</summary>
    /// <remarks>No Node is rougher than the one above it (<see cref="ISurface.NodeError"/>), so the six roots tell.</remarks>
    /// <param name="surface">The Surface.</param>
    /// <param name="before">The Surface it follows, for the one after a step (<see cref="IGroundStep"/>): until the step is over, that
    /// one's level errors count.</param>
    public static bool IsRoughAnywhere(ISurface surface, ISurface? before = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        var ordinary = before ?? surface;
        for (var face = 0; face < 6; face++)
        {
            for (var level = 0; level <= NodeId.MaxLevel; level++)
            {
                if (surface.NodeError(new NodeId(face, 0, 0, 0), level) > Rougher * ordinary.LevelError(level))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The default <see cref="MinReach"/>: one Node side.</summary>
    public const double DefaultMinReach = 1;

    /// <summary>Whether Nodes are judged by their ground alone, as for a renderer that doesn't draw the liquid. False by
    /// default: by the higher of ground and liquid, unless the camera is under the liquid.</summary>
    public bool IgnoresLiquid { get; init; }

    /// <summary>How far apart, in pixels, a level's vertices may be at most for its Nodes to stay whole whatever the level's error:
    /// 0 by default, for none.</summary>
    /// <remarks>A level has one error for the whole body, from its steepest place. On a small rugged body that asks for
    /// triangles of a pixel, which show no more than larger ones and which a GPU shades several times over.
    /// <see cref="MinReach"/> goes before it.</remarks>
    public double LeastSpacing { get; init; }

    /// <summary>A perspective camera's view.</summary>
    /// <param name="camera">The camera in the body-fixed frame, in metres from the body's centre.</param>
    /// <param name="viewportHeight">The viewport's height in pixels.</param>
    /// <param name="verticalFov">The vertical field of view in radians.</param>
    /// <param name="pixelError">The largest screen-space error to accept, in pixels.</param>
    /// <param name="maxLevel">The finest Detail Level to select.</param>
    /// <param name="contactLevel">The level selection refines to at least under a camera near the ground.</param>
    public static DetailView Perspective(double3 camera, int viewportHeight, double verticalFov, double pixelError = 2, int maxLevel = 20, int contactLevel = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportHeight);
        if (!(verticalFov > 0 && verticalFov < Math.PI))
        {
            throw new ArgumentOutOfRangeException(nameof(verticalFov), verticalFov, "Expected an angle between 0 and pi.");
        }

        var half = verticalFov * 0.5;
        return new DetailView(camera, viewportHeight * DetMath.Cos(half) / (2 * DetMath.Sin(half)), pixelError, maxLevel, contactLevel);
    }

    /// <summary>The nominal vertex spacing of a level's Nodes on a body, in metres.</summary>
    /// <remarks>A face's quarter great circle, split into <c>2^level</c> Nodes of <see cref="SurfaceChunk.Quads"/>
    /// quads. It sizes Skirts and the <see cref="MinReach"/> floor, and is the error of a Surface that measures
    /// none.</remarks>
    public static double Spacing(double radius, int level) =>
        Math.PI * 0.5 * radius / ((double)SurfaceChunk.Quads * (1L << level));

    /// <summary>The distance from a Node's bounds within which a Node of this level splits: where the level's error
    /// shows more than <see cref="PixelError"/> and its points lie over <see cref="LeastSpacing"/> apart, and at least
    /// <see cref="MinReach"/> of its Node side.</summary>
    public double Reach(ISurface surface, int level)
    {
        ArgumentNullException.ThrowIfNull(surface);
        var spacing = Spacing(surface.Radius, level);
        var reach = surface.LevelError(level) * ProjectionScale / PixelError;
        if (LeastSpacing > 0)
        {
            reach = Math.Min(reach, spacing * ProjectionScale / LeastSpacing);
        }

        return Math.Max(MinReach * SurfaceChunk.Quads * spacing, reach);
    }

    /// <summary>The distance from a Node's bounds within which it splits: its level's, or farther where its own ground
    /// or that of a Node beside it is rougher; 0 if it never does.</summary>
    /// <remarks>
    /// <para>
    /// A Node splits only beside four Nodes of its level, so one that must split far from the camera needs those around it
    /// split a level before. So a Node also reaches as far as the ground in it and in the eight Nodes around it asks for a
    /// level deeper, and a Node's side more. Below <see cref="FinestLevel"/> only what is rougher counts.
    /// </para>
    /// <para>
    /// It works out all of it anew, with two samples of the ground: a selection (<see cref="DetailSelector.Select"/>) keeps
    /// it for each Node.
    /// </para>
    /// </remarks>
    public double NodeReach(ISurface surface, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if (node.Level >= MaxLevel)
        {
            return 0;
        }

        var clearance = Clearance(surface, null, 0);
        var reach = node.Level < FinestLevelAt(surface, clearance) ? Reach(surface, node.Level) : 0;
        var rough = RoughGround.Of(surface, null, node);
        return rough.IsAny ? Math.Max(reach, RoughReach(surface.Radius, node.Level, rough, clearance).Reach) : reach;
    }

    // How far a Node reaches for ground rougher than its level's, 0 where that doesn't show at the camera's clearance, and from where
    // its children morph. All levels too coarse for a channel are off by the same, so the reach of one is only a Node's side more
    // than the next one's, less than the usual share of it: they would split half morphed. So they start once they can split no more.
    internal (double Reach, double MorphStart) RoughReach(double radius, int level, in RoughGround rough, double clearance)
    {
        var own = Shown(rough.Own, Spacing(radius, level));
        var (reach, split) = (own > clearance ? own : 0, 0.0);
        if (level + 1 < MaxLevel)
        {
            var deeper = Shown(rough.Deeper, Spacing(radius, level + 1));
            if (deeper > clearance)
            {
                // A child splits for its own ground within deeper, and for the Nodes around it half of this Node's side farther.
                var side = MinReach * SurfaceChunk.Quads * Spacing(radius, level);
                (reach, split) = (Math.Max(reach, deeper + side), deeper + (side / 2));
            }
        }

        return (reach, Math.Max(MorphStartOf(reach), split));
    }

    // From how far an error still shows, where points lie this far apart.
    private double Shown(double error, double spacing)
    {
        var reach = error * ProjectionScale / PixelError;
        return LeastSpacing > 0 ? Math.Min(reach, spacing * ProjectionScale / LeastSpacing) : reach;
    }

    /// <summary>On ordinary ground, the distance at which a level hands over to the next coarser one, fully morphed; infinite for level 0.</summary>
    public double MorphEnd(ISurface surface, int level) =>
        level == 0 ? double.PositiveInfinity : Reach(surface, level - 1);

    /// <summary>The distance at which vertices that end their morph at <paramref name="end"/> start it.</summary>
    public static double MorphStartOf(double end) => end * (1 - MorphFraction);

    /// <summary>On ordinary ground, the distance at which a level's vertices start to morph towards the next coarser grid.</summary>
    public double MorphStart(ISurface surface, int level) => MorphStartOf(MorphEnd(surface, level));

    /// <summary>
    /// The finest level selection splits Nodes into: the coarsest whose error shows no more than
    /// <see cref="PixelError"/>, or whose points lie under <see cref="LeastSpacing"/> apart, at the camera's height over the
    /// ground below it, but at least <see cref="ContactLevel"/>
    /// and at most <see cref="MaxLevel"/>. Nodes with rougher ground than their level's go deeper
    /// (<see cref="NodeReach"/>).
    /// </summary>
    /// <remarks>The height is measured along the ground's normal there, so a slope under the camera counts as nearer;
    /// over liquid it is measured to the liquid's surface, unless the view <see cref="IgnoresLiquid"/>. One
    /// <see cref="ISurface.Sample"/> and one <see cref="ISurface.SampleLiquid"/>.</remarks>
    public int FinestLevel(ISurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return FinestLevelAt(surface, Clearance(surface, null, 0));
    }

    // The camera's height over what it sees below it, along the ground's normal; over ground on its way to another by a weight
    // (DetailSelector.Weight). Below anything at the body's centre.
    internal double Clearance(ISurface surface, ISurface? after, double weight)
    {
        var length = Math.Sqrt((Camera.X * Camera.X) + (Camera.Y * Camera.Y) + (Camera.Z * Camera.Z));
        if (!(length > 0))
        {
            return double.NegativeInfinity;
        }

        var up = Camera * (1 / length);
        var ground = surface.Sample(up);
        if (after is not null)
        {
            var there = after.Sample(up);
            var normal = ground.Normal + ((there.Normal - ground.Normal) * weight);
            ground = new SurfaceSample(double.Lerp(ground.Height, there.Height, weight), normal * (1 / Math.Sqrt(double3.Dot(normal, normal))));
        }

        var lean = (ground.Normal.X * up.X) + (ground.Normal.Y * up.Y) + (ground.Normal.Z * up.Z);
        var height = length - surface.Radius;
        var clearance = (height - ground.Height) * lean;

        // Over liquid the camera stands above its surface, which is level.
        var liquid = IgnoresLiquid ? double.NegativeInfinity : surface.SampleLiquid(up).Level;
        if (liquid > ground.Height && height > liquid)
        {
            clearance = height - liquid;
        }

        return clearance;
    }

    internal int FinestLevelAt(ISurface surface, double clearance)
    {
        var level = Math.Clamp(ContactLevel, 0, MaxLevel);
        while (level < MaxLevel && !(surface.LevelError(level) * ProjectionScale <= PixelError * clearance)
            && !(LeastSpacing > 0 && Spacing(surface.Radius, level) * Math.Max(ProjectionScale / LeastSpacing, MinReach * SurfaceChunk.Quads) <= clearance))
        {
            level++;
        }

        return level;
    }
}
