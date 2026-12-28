using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>Ground with rivers in it: heights, and the level of the water beside them.</summary>
internal interface IRiverGround
{
    /// <summary>What rivers make of it; null where noise makes the hills. Then nothing else here may be asked.</summary>
    RiverField? Rivers { get; }

    /// <summary>The height at a unit direction and the river's water (<see cref="RiverField.Height"/>), in metres.</summary>
    double Height(double3 direction, bool isSparse, out RiverWater water);

    /// <summary>What a region's stages changed at a direction, in metres.</summary>
    double Change(double3 direction);

    /// <summary>The small rivers near a direction; null for none.</summary>
    RiverCells? Small(double3 direction);

    /// <summary>Between what levels the rivers in a Node lie.</summary>
    RiverLevels LevelsIn(NodeId node);

    /// <summary>What shades far ground (<see cref="MapGround.Grain"/>).</summary>
    double3 Grain(double3 direction);
}

/// <summary>What Surfaces with rivers in their ground share. <see cref="RockyGround"/> is for those without.</summary>
/// <remarks>
/// Nothing says how such ground slopes at a place but the places around it. So a Surface Chunk takes its normals from its own points,
/// one more ring of them than it keeps, and a single place from four half a metre away.
/// </remarks>
[Deterministic]
internal static class RiverGround
{
    // Two past the edge, for the coarser level's normals too.
    private const int Ring = 2;
    private const int Side = SurfaceChunk.Samples + (2 * Ring);
    private const double Beside = 0.5;

    [ThreadStatic]
    private static Room? _room;

    /// <summary>The ground at a direction.</summary>
    [HotPath]
    public static SurfaceSample Sample(IRiverGround ground, double radius, double3 direction)
    {
        var height = ground.Height(direction, isSparse: true, out _);
        return new SurfaceSample(height, NormalAt(ground, radius, direction, Beside / radius, isSparse: true, 0));
    }

    // From four places so far away, in radians: the same whatever grid asks.
    private static double3 NormalAt(IRiverGround ground, double radius, double3 direction, double away, bool isSparse, double grain)
    {
        var east = Math.Abs(direction.Z) < 0.8 ? double3.Cross(new double3(0, 0, 1), direction) : double3.Cross(new double3(1, 0, 0), direction);
        east *= away / east.Length();
        var north = double3.Cross(direction, east);
        var normal = Unit(double3.Cross(At(east) - At(-east), At(north) - At(-north)));
        return grain == 0 ? normal : Grained(ground.Grain(direction), radius, direction, normal, grain);

        double3 At(double3 way)
        {
            var place = direction + way;
            place *= 1 / place.Length();
            return place * (radius + ground.Height(place, isSparse, out _));
        }
    }

    // Past a cube face's edge its grid goes on another way than the next face's own. So what both share there takes its normal from places
    // that belong to no grid.
    private static void NormalsAtFaceEdges(IRiverGround ground, double radius, NodeId node, Span<uint> normals, int step = 1)
    {
        var last = (1 << node.Level) - 1;
        if (node.X > 0 && node.X < last && node.Y > 0 && node.Y < last)
        {
            return;
        }

        var (isSparse, away) = (ground.Rivers!.IsSparse(node.Level), step * Math.PI / 2 / ((long)SurfaceChunk.Quads << node.Level));
        var grain = ground.Rivers.GrainOf(node.Level - (step >> 1));
        for (var k = step == 1 ? -SurfaceChunk.Border : 0; k < SurfaceChunk.Samples + (step == 1 ? SurfaceChunk.Border : 0); k += step)
        {
            Put(node.X == 0, 0, k, normals);
            Put(node.X == last, SurfaceChunk.Quads, k, normals);
            Put(node.Y == 0, k, 0, normals);
            Put(node.Y == last, k, SurfaceChunk.Quads, normals);
        }

        void Put(bool isEdge, int i, int j, Span<uint> into)
        {
            if (isEdge)
            {
                into[SurfaceChunk.IndexOf(i, j)] = SurfaceChunk.EncodeNormal(NormalAt(ground, radius, RockyGround.Direction(node, i, j), away, isSparse, grain));
            }
        }
    }

    // Tilted as far as hills too small for the grid slope there.
    private static double3 Grained(double3 slope, double radius, double3 direction, double3 normal, double grain) =>
        Unit(normal - ((slope - (direction * double3.Dot(slope, direction))) * (grain / radius)));

    /// <summary>Writes a Node's Surface Chunk (<see cref="ISurface.Build"/>), and keeps its water's levels for
    /// <see cref="FillLiquid"/>.</summary>
    [HotPath]
    public static void Build(IRiverGround ground, double radius, NodeId node, SurfaceChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        var room = Open(ground, node);
        var isSparse = ground.Rivers!.IsSparse(node.Level);
        for (var j = -Ring; j < SurfaceChunk.Samples + Ring; j++)
        {
            for (var i = -Ring; i < SurfaceChunk.Samples + Ring; i++)
            {
                if (IsCorner(i, j))
                {
                    continue;
                }

                var direction = RockyGround.Direction(node, i, j);
                var height = ground.Height(direction, isSparse, out var water);
                room.Put(chunk, i, j, direction, radius, height, water);
            }
        }

        chunk.Node = node;
        Shade(ground, node, room);
        Normals(ground, radius, node, room, room.Points, chunk.Normals);
        NormalsAtFaceEdges(ground, radius, node, chunk.Normals);
        CoarserNormals(ground, radius, node, chunk, room);
    }

    /// <summary>The same for a Node of a step between two states with one look at rivers that are in both (<see cref="IGroundStep.Build"/>).</summary>
    [HotPath]
    public static void Build(
        IRiverGround now, IRiverGround before, MapGround coarse, double radius, NodeId node, SurfaceChunk chunk, Span<float> higher, Span<uint> normalsBefore)
    {
        var room = Open(now, node);
        var isSparse = coarse.Rivers!.IsSparse(node.Level);
        for (var j = -Ring; j < SurfaceChunk.Samples + Ring; j++)
        {
            for (var i = -Ring; i < SurfaceChunk.Samples + Ring; i++)
            {
                if (IsCorner(i, j))
                {
                    continue;
                }

                var direction = RockyGround.Direction(node, i, j);
                var (height, was) = coarse.Heights(direction, now.Change(direction), before.Change(direction), now.Small(direction), before.Small(direction), isSparse, out var water);
                room.Before[Index(i, j)] = direction * (radius + was);
                if (room.Put(chunk, i, j, direction, radius, height, water) is >= 0 and var index)
                {
                    higher[index] = (float)(height - was);
                }
            }
        }

        chunk.Node = node;
        Shade(now, node, room);
        Normals(now, radius, node, room, room.Points, chunk.Normals);
        Normals(before, radius, node, room, room.Before, normalsBefore);
        NormalsAtFaceEdges(now, radius, node, chunk.Normals);
        NormalsAtFaceEdges(before, radius, node, normalsBefore);
        CoarserNormals(now, radius, node, chunk, room);
    }

    /// <summary>The liquid at a direction: a river's where one is near, else the sea's.</summary>
    [HotPath]
    public static LiquidSample SampleLiquid(IRiverGround ground, in LiquidSample sea, double3 direction)
    {
        ground.Height(direction, isSparse: true, out var water);
        return Higher(sea, water);
    }

    /// <summary>Between what levels a Node's liquid stands (<see cref="ISurface.LiquidBounds"/>): a river's no higher over the ground than it is
    /// deep.</summary>
    [HotPath]
    public static HeightRange LiquidBounds(IRiverGround rivers, in LiquidSample sea, NodeId node, HeightRange ground)
    {
        var (_, water, deepest) = rivers.LevelsIn(node);
        var highest = Math.Min(water, ground.Max + deepest);
        return new HeightRange(sea.Level, Math.Max(sea.Level, highest));
    }

    /// <summary>A Node's liquid (<see cref="ISurface.BuildLiquid"/>). Free right after the same thread has built the Node.</summary>
    [HotPath]
    public static void FillLiquid(IRiverGround ground, in LiquidSample sea, NodeId node, Span<LiquidSample> samples)
    {
        if (samples.Length < SurfaceChunk.TileLength)
        {
            throw new ArgumentException($"A Node has {SurfaceChunk.TileLength} samples, but the buffer holds {samples.Length}. Make it SurfaceChunk.TileLength long.", nameof(samples));
        }

        var isKept = _room is { } last && last.IsOf(ground, node);
        var isSparse = ground.Rivers!.IsSparse(node.Level);
        for (var j = -SurfaceChunk.Border; j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
        {
            for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
            {
                var index = SurfaceChunk.IndexOf(i, j);
                RiverWater water;
                if (isKept)
                {
                    water = _room!.Levels[index];
                }
                else
                {
                    ground.Height(RockyGround.Direction(node, i, j), isSparse, out water);
                }

                samples[index] = Higher(sea, water);
            }
        }
    }

    // A river's level goes on under its banks; where the sea stands higher, it is the sea's.
    private static LiquidSample Higher(in LiquidSample sea, in RiverWater water) =>
        (water.Level > sea.Level ? new LiquidSample(LiquidKind.Water, water.Level) : sea) with { Across = water.Across, RiverWidth = water.Width, IsRiver = water.Level > sea.Level };

    private static Room Open(IRiverGround ground, NodeId node)
    {
        var room = _room ?? Take();
        room.TurnTo(ground, node);
        return room;
    }

    // Once for each thread: 490 KB.
    private static Room Take() => _room = new Room();

    // No normal reads the outer ring's four corners. Beside a cube edge those of a Node as large as a region lie past what the region holds.
    private static bool IsCorner(int i, int j) => i is -Ring or (SurfaceChunk.Samples + Ring - 1) && j is -Ring or (SurfaceChunk.Samples + Ring - 1);

    private static int Index(int i, int j) => ((j + Ring) * Side) + i + Ring;

    // What shades far ground, once for all normals of a Node: of its own grid, of the coarser one, and of what it was before.
    private static void Shade(IRiverGround ground, NodeId node, Room room)
    {
        var (own, coarser) = (ground.Rivers!.GrainOf(node.Level) != 0, node.Level > 0 && ground.Rivers.GrainOf(node.Level - 1) != 0);
        var step = own ? 1 : 2;
        for (var j = own ? -SurfaceChunk.Border : 0; (own || coarser) && j < SurfaceChunk.Samples + SurfaceChunk.Border; j += step)
        {
            for (var i = own ? -SurfaceChunk.Border : 0; i < SurfaceChunk.Samples + SurfaceChunk.Border; i += step)
            {
                room.Slopes[Index(i, j)] = ground.Grain(RockyGround.Direction(node, i, j));
            }
        }
    }

    private static void Normals(IRiverGround ground, double radius, NodeId node, Room room, double3[] points, Span<uint> normals)
    {
        var grain = ground.Rivers!.GrainOf(node.Level);
        for (var j = -SurfaceChunk.Border; j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
        {
            for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
            {
                var k = Index(i, j);
                var normal = Unit(double3.Cross(points[k + 1] - points[k - 1], points[k + Side] - points[k - Side]));
                normals[SurfaceChunk.IndexOf(i, j)] = SurfaceChunk.EncodeNormal(grain == 0 ? normal : Grained(room.Slopes[k], radius, RockyGround.Direction(node, i, j), normal, grain));
            }
        }
    }

    // As the next coarser level works them out: from the points two steps away, which are the ones beside in its own grid.
    private static void CoarserNormals(IRiverGround ground, double radius, NodeId node, SurfaceChunk chunk, Room room)
    {
        if (node.Level == 0)
        {
            return;
        }

        var points = room.Points;
        var normals = chunk.FillCoarserNormals();
        var grain = ground.Rivers!.GrainOf(node.Level - 1);
        for (var j = 0; j < SurfaceChunk.Samples; j += 2)
        {
            for (var i = 0; i < SurfaceChunk.Samples; i += 2)
            {
                var k = Index(i, j);
                var normal = Unit(double3.Cross(points[k + 2] - points[k - 2], points[k + (2 * Side)] - points[k - (2 * Side)]));
                normals[SurfaceChunk.IndexOf(i, j)] = SurfaceChunk.EncodeNormal(grain == 0 ? normal : Grained(room.Slopes[k], radius, RockyGround.Direction(node, i, j), normal, grain));
            }
        }

        NormalsAtFaceEdges(ground, radius, node, normals, step: 2);
    }

    private static double3 Unit(double3 way) => way * (1 / Math.Sqrt(double3.Dot(way, way)));

    private sealed class Room
    {
        // Weakly, or an idle thread would keep a body that is long gone.
        private readonly WeakReference<object> _of = new(null!);
        private NodeId _node;

        public void TurnTo(object ground, NodeId node)
        {
            _of.SetTarget(ground);
            _node = node;
        }

        public bool IsOf(object ground, NodeId node) => _node == node && _of.TryGetTarget(out var of) && ReferenceEquals(of, ground);

        public double3[] Points { get; } = new double3[Side * Side];

        public double3[] Before { get; } = new double3[Side * Side];

        // What shades far ground (IRiverGround.Grain), where it is needed.
        public double3[] Slopes { get; } = new double3[Side * Side];

        public RiverWater[] Levels { get; } = new RiverWater[SurfaceChunk.TileLength];

        // Its index in the chunk; −1 for one of the outer ring.
        public int Put(SurfaceChunk chunk, int i, int j, double3 direction, double radius, double height, in RiverWater water)
        {
            var point = direction * (radius + height);
            Points[Index(i, j)] = point;
            if (i < -SurfaceChunk.Border || j < -SurfaceChunk.Border || i >= SurfaceChunk.Samples + SurfaceChunk.Border || j >= SurfaceChunk.Samples + SurfaceChunk.Border)
            {
                return -1;
            }

            var index = SurfaceChunk.IndexOf(i, j);
            (chunk.Heights[index], chunk.Points[index], Levels[index]) = ((float)height, point, water);
            return index;
        }
    }
}
