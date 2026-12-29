using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasEngine.Animation.Tests;

// How far a stone walker's stones are from the ones they hang on, in any pose, from the real rocks' coarser meshes, which keep within 2% of their size.
internal sealed class StoneJoints
{
    private readonly StoneWalker _walker;
    private readonly (Vector3[] Points, int[] Corners)[] _rocks;
    private readonly int[][] _holders;
    private readonly Vector3[][] _placed;
    private readonly (Vector3 Middle, float Radius)[] _balls;

    public StoneJoints(StoneWalker walker)
    {
        _walker = walker;
        var context = new GenContext(new GenScratch(64 << 20));
        _rocks = [.. walker.Rocks.Select(recipe =>
        {
            var level = new RockGenerator().Generate(recipe, context).Levels[MeshBundle.LevelCount - 2];
            return (level.Vertices.ToArray().Select(v => v.Position).ToArray(), level.Indices.ToArray().Select(i => (int)i).ToArray());
        })];
        _holders = [.. Enumerable.Range(0, walker.Stones.Length).Select(Holders)];
        _balls = new (Vector3, float)[walker.Stones.Length];
        _placed = [.. walker.Stones.Select(stone => new Vector3[_rocks[stone.Rock].Points.Length])];
    }

    // The widest of all joints: how wide in metres, below 0 where the stones touch, and which stone hangs there.
    public (float Gap, int Stone) Widest(Pose pose)
    {
        Place(pose);
        var widest = (Gap: float.NegativeInfinity, Stone: -1);
        for (var s = 0; s < _placed.Length; s++)
        {
            var gap = Joint(s);
            widest = gap > widest.Gap && _holders[s].Length > 0 ? (gap, s) : widest;
        }

        return widest;
    }

    // Puts the stones where a pose has them.
    public void Place(Pose pose)
    {
        for (var s = 0; s < _placed.Length; s++)
        {
            var stone = _walker.Stones[s];
            var bone = pose.Bones[stone.Bone];
            var points = _rocks[stone.Rock].Points;
            for (var i = 0; i < points.Length; i++)
            {
                _placed[s][i] = bone.Position + Vector3.Transform(stone.Offset + Vector3.Transform(points[i] * stone.Scale, stone.Turn), bone.Rotation);
            }

            var middle = bone.Position + Vector3.Transform(stone.Offset, bone.Rotation);
            _balls[s] = (middle, _placed[s].Max(point => Vector3.Distance(point, middle)));
        }
    }

    // How far a placed stone is from the nearest of those it hangs on.
    public float Joint(int stone)
    {
        var gap = float.PositiveInfinity;
        foreach (var holder in _holders[stone])
        {
            gap = Math.Min(gap, Math.Min(Gap(stone, holder), Gap(holder, stone)));
        }

        return gap;
    }

    // What a stone hangs on: the first stones on the way from its bone to the root, or what else hangs on a bare root.
    private int[] Holders(int stone)
    {
        var bones = _walker.Skeleton.Bones;
        var earlier = On(_walker.Stones[stone].Bone).Where(other => other < stone).ToArray();
        if (earlier.Length > 0)
        {
            return earlier;
        }

        for (var bone = bones[_walker.Stones[stone].Bone].Parent; bone >= 0; bone = bones[bone].Parent)
        {
            if (On(bone).Length > 0)
            {
                return On(bone);
            }
        }

        var parent = bones[_walker.Stones[stone].Bone].Parent;
        return parent < 0 ? [] : [.. Enumerable.Range(0, _walker.Stones.Length).Where(other => other != stone && _walker.Stones[other].Bone != _walker.Stones[stone].Bone && bones[_walker.Stones[other].Bone].Parent == parent)];
    }

    private int[] On(int bone) => [.. Enumerable.Range(0, _walker.Stones.Length).Where(stone => _walker.Stones[stone].Bone == bone)];

    // The least distance from one stone's corners to the other's surface; below 0, by any amount, where they touch.
    private float Gap(int from, int to)
    {
        var least = float.PositiveInfinity;
        var (corners, placed) = (_rocks[_walker.Stones[to].Rock].Corners, _placed[to]);
        foreach (var point in _placed[from])
        {
            if (Vector3.Distance(point, _balls[to].Middle) - _balls[to].Radius >= least)
            {
                continue;
            }

            var (nearest, side) = (float.PositiveInfinity, 1f);
            for (var i = 0; i < corners.Length; i += 3)
            {
                var (a, b, c) = (placed[corners[i]], placed[corners[i + 1]], placed[corners[i + 2]]);
                var way = point - Nearest(point, a, b, c);
                if (way.LengthSquared() < nearest)
                {
                    (nearest, side) = (way.LengthSquared(), Vector3.Dot(way, Vector3.Cross(b - a, c - a)) < 0 ? -1 : 1);
                }
            }

            least = Math.Min(least, side * MathF.Sqrt(nearest));
            if (least < 0)
            {
                break;
            }
        }

        return least;
    }

    // The point of a triangle nearest to p (Ericson, Real-Time Collision Detection, 5.1.5).
    private static Vector3 Nearest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var (ab, ac, ap) = (b - a, c - a, p - a);
        var (d1, d2) = (Vector3.Dot(ab, ap), Vector3.Dot(ac, ap));
        if (d1 <= 0 && d2 <= 0)
        {
            return a;
        }

        var (d3, d4) = (Vector3.Dot(ab, p - b), Vector3.Dot(ac, p - b));
        if (d3 >= 0 && d4 <= d3)
        {
            return b;
        }

        var vc = (d1 * d4) - (d3 * d2);
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
        {
            return a + (ab * (d1 / (d1 - d3)));
        }

        var (d5, d6) = (Vector3.Dot(ab, p - c), Vector3.Dot(ac, p - c));
        if (d6 >= 0 && d5 <= d6)
        {
            return c;
        }

        var vb = (d5 * d2) - (d1 * d6);
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
        {
            return a + (ac * (d2 / (d2 - d6)));
        }

        var va = (d3 * d6) - (d5 * d4);
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
        {
            return b + ((c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6))));
        }

        var share = 1 / (va + vb + vc);
        return a + (ab * (vb * share)) + (ac * (vc * share));
    }
}
