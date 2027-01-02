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

    /// <summary>What lies beneath all regions' changes.</summary>
    MapGround Coarse { get; }

    /// <summary>The height at a unit direction and the river's water (<see cref="RiverField.Height"/>), in metres.</summary>
    /// <param name="direction">A unit direction.</param>
    /// <param name="isSparse">As for <see cref="RiverField.Look"/>.</param>
    /// <param name="hasSmall">Whether small rivers are in it (<see cref="RiverField.HoldsSmall"/>).</param>
    /// <param name="grid">As for <see cref="IHeightField"/>.</param>
    /// <param name="water">The river's water.</param>
    double Height(double3 direction, bool isSparse, bool hasSmall, double grid, out RiverWater water);

    /// <summary>What a region's stages changed at a direction, in metres.</summary>
    double Change(double3 direction);

    /// <summary>The small rivers near a direction; null for none.</summary>
    RiverCells? Small(double3 direction);

    /// <summary>Between what levels the rivers in a Node lie.</summary>
    RiverLevels LevelsIn(NodeId node);

    /// <summary>Between what levels the lakes with a say in a Node stand (<see cref="MapGround.LakesIn"/>).</summary>
    (double Lowest, double Highest) LakesIn(NodeId node);

    /// <summary>By how much liquid may count as lower than it stands, under ice, in metres; 0 without any.</summary>
    double SinksBy { get; }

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
    // Two past the edge: the border's normals take theirs from one further.
    private const int Ring = 2;
    private const int Side = SurfaceChunk.Samples + (2 * Ring);
    private const double Beside = 0.5;

    [ThreadStatic]
    private static Room? _room;

    /// <summary>The ground at a direction.</summary>
    [HotPath]
    public static SurfaceSample Sample(IRiverGround ground, double radius, double3 direction)
    {
        var height = ground.Height(direction, isSparse: true, hasSmall: true, grid: 0, out _);
        return new SurfaceSample(height, NormalAt(ground, radius, direction, Beside / radius, isSparse: true, hasSmall: true, grid: 0, 0));
    }

    // From four places so far away, in radians: the same whatever grid asks.
    private static double3 NormalAt(IRiverGround ground, double radius, double3 direction, double away, bool isSparse, bool hasSmall, double grid, double grain)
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
            return place * (radius + ground.Height(place, isSparse, hasSmall, grid, out _));
        }
    }

    // Past a cube face's edge its grid goes on another way than the next face's own. So what both share there takes its normal from places
    // that belong to no grid.
    private static void NormalsAtFaceEdges(IRiverGround ground, double radius, NodeId node, double grid, Span<uint> normals)
    {
        var last = (1 << node.Level) - 1;
        if (node.X > 0 && node.X < last && node.Y > 0 && node.Y < last)
        {
            return;
        }

        var (isSparse, hasSmall, away) = (ground.Rivers!.IsSparse(node.Level), ground.Rivers.HoldsSmall(node.Level), Math.PI / 2 / ((long)SurfaceChunk.Quads << node.Level));
        var grain = ground.Rivers.GrainOf(node.Level);
        for (var k = -SurfaceChunk.Border; k < SurfaceChunk.Samples + SurfaceChunk.Border; k++)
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
                into[SurfaceChunk.IndexOf(i, j)] = SurfaceChunk.EncodeNormal(NormalAt(ground, radius, RockyGround.Direction(node, i, j), away, isSparse, hasSmall, grid, grain));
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
        var (isSparse, hasSmall, grid) = (ground.Rivers!.IsSparse(node.Level), ground.Rivers.HoldsSmall(node.Level), RockyGround.GridOf(node.Level, chunk.GridStep));
        var lines = LinesOf(ground, node, chunk.GridStep);
        for (var j = -Ring; j < SurfaceChunk.Samples + Ring; j++)
        {
            for (var i = -Ring; i < SurfaceChunk.Samples + Ring; i++)
            {
                if (IsCorner(i, j))
                {
                    continue;
                }

                var direction = RockyGround.Direction(node, i, j);
                var height = ground.Height(direction, isSparse, hasSmall, grid, out var water);
                Tell(lines, ground.Coarse.Ice, i, j, direction, height, ref water);
                room.Put(chunk, i, j, direction, radius, height, water);
            }
        }

        chunk.Node = node;
        Shade(ground, node, room);
        Normals(ground, radius, node, room, room.Points, chunk.Normals);
        NormalsAtFaceEdges(ground, radius, node, grid, chunk.Normals);
    }

    /// <summary>The same for a Node of a step between two states with one look at rivers that are in both (<see cref="IGroundStep.Build"/>).</summary>
    [HotPath]
    public static void Build(
        IRiverGround now, IRiverGround before, MapGround coarse, double radius, NodeId node, SurfaceChunk chunk, Span<float> higher, Span<uint> normalsBefore)
    {
        var room = Open(now, node);
        var (isSparse, hasSmall, grid) = (coarse.Rivers!.IsSparse(node.Level), coarse.Rivers.HoldsSmall(node.Level), RockyGround.GridOf(node.Level, chunk.GridStep));
        var lines = LinesOf(now, node, chunk.GridStep);
        for (var j = -Ring; j < SurfaceChunk.Samples + Ring; j++)
        {
            for (var i = -Ring; i < SurfaceChunk.Samples + Ring; i++)
            {
                if (IsCorner(i, j))
                {
                    continue;
                }

                var direction = RockyGround.Direction(node, i, j);
                var (height, was) = coarse.Heights(direction, now.Change(direction), before.Change(direction), hasSmall ? now.Small(direction) : null, hasSmall ? before.Small(direction) : null, now.Small(direction)?.Lakes, before.Small(direction)?.Lakes, isSparse, grid, out var water);
                Tell(lines, coarse.Ice, i, j, direction, height, ref water);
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
        NormalsAtFaceEdges(now, radius, node, grid, chunk.Normals);
        NormalsAtFaceEdges(before, radius, node, grid, normalsBefore);
    }

    /// <summary>The liquid at a direction: a river's where one is near, else the sea's.</summary>
    [HotPath]
    public static LiquidSample SampleLiquid(IRiverGround ground, in LiquidSample sea, double3 direction)
    {
        ground.Height(direction, isSparse: true, hasSmall: true, grid: 0, out var water);
        return Higher(sea, water);
    }

    /// <summary>Between what levels a Node's liquid stands (<see cref="ISurface.LiquidBounds"/>): a river's no higher over the ground than it is
    /// deep.</summary>
    [HotPath]
    public static HeightRange LiquidBounds(IRiverGround rivers, in LiquidSample sea, NodeId node, HeightRange ground)
    {
        var (_, water, deepest) = rivers.LevelsIn(node);
        var highest = Math.Min(water, ground.Max + deepest);
        var lakes = rivers.LakesIn(node);
        var lowest = Math.Min(sea.Level, rivers.Rivers?.Lakes?.SeaIn(node) ?? double.PositiveInfinity) - rivers.SinksBy;
        if (lakes.Lowest <= lakes.Highest)
        {
            return new HeightRange(Math.Min(lowest, lakes.Lowest - rivers.SinksBy), Math.Max(Math.Max(sea.Level, highest), lakes.Highest));
        }

        return new HeightRange(lowest, Math.Max(sea.Level, highest));
    }

    /// <summary>A Node's liquid (<see cref="ISurface.BuildLiquid"/>). Free right after the same thread has built the Node.</summary>
    /// <remarks>A river's level never stands over its bank, so it goes with the ground, and that with <see cref="SurfaceChunk.GridStep"/>. It is what this
    /// thread kept from the Node it built last, for whichever grid; a chunk that asks for its liquid (<see cref="SurfaceChunk.BuildLiquid"/>,
    /// <see cref="SurfaceChunk.BuildStep"/>) does so right after that, on the same thread. Asked for by itself it is the full grid's.</remarks>
    [HotPath]
    public static void FillLiquid(IRiverGround ground, in LiquidSample sea, NodeId node, Span<LiquidSample> samples)
    {
        if (samples.Length < SurfaceChunk.TileLength)
        {
            throw new ArgumentException($"A Node has {SurfaceChunk.TileLength} samples, but the buffer holds {samples.Length}. Make it SurfaceChunk.TileLength long.", nameof(samples));
        }

        var isKept = _room is { } last && last.IsOf(ground, node);
        var isSparse = ground.Rivers!.IsSparse(node.Level);
        var lines = isKept ? null : LinesOf(ground, node, 1);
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
                    var direction = RockyGround.Direction(node, i, j);
                    var height = ground.Height(direction, isSparse, ground.Rivers.HoldsSmall(node.Level), RockyGround.GridOf(node.Level, 1), out water);
                    Tell(lines, ground.Coarse.Ice, i, j, direction, height, ref water);
                }

                samples[index] = Higher(sea, water);
            }
        }
    }

    // A river's level goes on under its banks; where the sea stands higher, it is the sea's. A lake's goes on under its shore, and rivers have it there.
    private static LiquidSample Higher(in LiquidSample sea, in RiverWater water) =>
        (water.Lake is not null || water.Sea is not null || water.Ice > 0 || water.Level > sea.Level ? new LiquidSample(LiquidKind.Water, water.Highest(sea.Level)) : sea) with
        {
            Across = water.Across,
            RiverWidth = water.Width,
            IsRiver = water.Level > (water.Sea ?? sea.Level) && !water.IsInLake,
            FrozenShare = water.Lake is not null ? water.LakeFrozen : 0,
            Ice = water.Ice,
            IsLake = water.Lake is not null && (water.IsInLake || !(water.Level > (water.Sea ?? sea.Level))),
            LakeBed = water.LakeBed,
            IsJoining = water.IsJoining,
            OtherAcross = water.OtherAcross,
            OtherWidth = water.OtherWidth,
            Inside = water.Inside,
            OtherInside = water.OtherInside,
            Narrowest = water.IsJoining ? (water.OtherNarrow, water.Narrow) : (water.Narrow, water.OtherNarrow),
            IsCrowded = water.IsJoining ? (water.IsOtherCrowded, water.IsCrowded) : (water.IsCrowded, water.IsOtherCrowded),
        };

    // What a Node is told of its rivers where its samples lie too far apart to find them (RiverLines); null where they find them.
    private static RiverLines.Desk? LinesOf(IRiverGround ground, NodeId node, int step) =>
        ground.Coarse.Lines is { } lines && lines.AreFor(RockyGround.GridOf(node.Level, step))
            ? lines.Lay(node, step, ground.Rivers!.HoldsSmall(node.Level + 1) ? ground.Small(CubeSphere.LatticeDirection(node, 1, 1, 2)) : null, ground.Rivers.HoldsSmall(node.Level))
            : null;

    private static void Tell(RiverLines.Desk? lines, IceField? ice, int i, int j, double3 direction, double height, ref RiverWater water)
    {
        const int Least = -SurfaceChunk.Border, End = SurfaceChunk.Samples + SurfaceChunk.Border;
        if (lines is not null && i >= Least && j >= Least && i < End && j < End)
        {
            lines.Tell(SurfaceChunk.IndexOf(i, j), height, ref water);

            // It knows of no ice, and told the river again that is under it.
            ice?.Hide(direction, height, ref water);
        }
    }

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

    // What shades far ground, once for all normals of a Node: of how it is and of how it was.
    private static void Shade(IRiverGround ground, NodeId node, Room room)
    {
        for (var j = -SurfaceChunk.Border; ground.Rivers!.GrainOf(node.Level) != 0 && j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
        {
            for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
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
