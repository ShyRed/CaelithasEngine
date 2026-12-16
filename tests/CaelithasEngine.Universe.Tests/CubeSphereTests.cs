using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;
using CsCheck;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// The cube-sphere: Nodes on one edge of a face see the Nodes across it as neighbours and back, shared edge and corner
/// vertices have the same bits from every Node and face that touches them, and directions round-trip through face
/// coordinates, which stretch and bend them within <see cref="CubeSphere.FaceStretch"/> and
/// <see cref="CubeSphere.FaceBend"/>.
/// </summary>
public sealed class CubeSphereTests
{
    internal static readonly NodeEdges[] Edges = [NodeEdges.MinX, NodeEdges.MaxX, NodeEdges.MinY, NodeEdges.MaxY];

    [Fact]
    public void SharedEdgeVertices_HaveTheSameBits_FromBothNodes_AcrossFaces()
    {
        Gen.Select(Gen.Int[0, 5], Gen.Int[0, 20], Gen.ULong, Gen.Int[0, 3], Gen.Int[1, 6]).Sample((face, level, bits, edgeIndex, quadsLog) =>
        {
            // Bias half the samples onto the face's own edges, where faces meet.
            var size = 1 << level;
            var x = (int)(bits % (ulong)size);
            var y = (int)((bits >> 32) % (ulong)size);
            if ((bits & 1) == 0)
            {
                x = (bits & 2) == 0 ? 0 : size - 1;
            }

            var node = new NodeId(face, level, x, y);
            var edge = Edges[edgeIndex];
            var quads = 1 << quadsLog;

            var across = node.Neighbour(edge);
            Assert.Equal(level, across.Level);
            var back = Edges.Single(e => across.Neighbour(e) == node);

            var mine = EdgeVertices(node, edge, quads);
            var theirs = EdgeVertices(across, back, quads);
            Assert.True(mine.SetEquals(theirs), $"{node} {edge} and {across} {back} disagree on their shared edge.");

            if (level > 0)
            {
                // A child on the parent's edge has the child of the parent's neighbour across it.
                var child = node.Child(edge switch
                {
                    NodeEdges.MinX => 0,
                    NodeEdges.MaxX => 1,
                    NodeEdges.MinY => 0,
                    _ => 2,
                });
                Assert.Equal(across, child.Neighbour(edge).Parent);
            }
        }, iter: 20_000);
    }

    [Fact]
    public void CubeCorners_HaveTheSameBits_FromAllThreeFaces()
    {
        var corners = new Dictionary<(int, int, int), HashSet<(long, long, long)>>();
        for (var face = 0; face < 6; face++)
        {
            for (var corner = 0; corner < 4; corner++)
            {
                var direction = CubeSphere.LatticeDirection(new NodeId(face, 0, 0, 0), (corner & 1) * 8, (corner >> 1) * 8, 8);
                var key = (Math.Sign(direction.X), Math.Sign(direction.Y), Math.Sign(direction.Z));
                if (!corners.TryGetValue(key, out var seen))
                {
                    corners[key] = seen = [];
                }

                seen.Add(Bits(direction));
            }
        }

        Assert.Equal(8, corners.Count);
        Assert.All(corners.Values, bits => Assert.Single(bits));
    }

    [Fact]
    public void Directions_RoundTripThroughFaceCoordinates_LandInTheirNode_AndBendWithinBounds()
    {
        var component = Gen.Double[-1, 1];
        Gen.Select(component, component, component, Gen.Int[0, NodeId.MaxLevel]).Sample((a, b, c, level) =>
        {
            var length = Math.Sqrt((a * a) + (b * b) + (c * c));
            if (length < 1e-3)
            {
                return;
            }

            var direction = new double3(a / length, b / length, c / length);
            var face = CubeSphere.FaceOf(direction, out var s, out var t);
            var again = CubeSphere.Direction(face, s, t);
            Assert.True(double3.Distance(direction, again) < 1e-14, $"{direction} came back as {again}.");

            var node = CubeSphere.NodeAt(direction, level);
            Assert.Equal(face, node.Face);
            var scale = (double)(1L << level);
            Assert.InRange(s * scale, node.X, node.X + 1);
            Assert.InRange(t * scale, node.Y, node.Y + 1);

            // Finite differences along a line in face coordinates, kept on one side of the face's centre lines.
            const double Step = 1e-4;
            var (ds, dt) = (Math.Cos(level * 0.7), Math.Sin(level * 0.7));
            ds = (s < 0.5) == (s + (2 * Step * ds) < 0.5) && s + (2 * Step * ds) is >= 0 and <= 1 ? ds : -ds;
            dt = (t < 0.5) == (t + (2 * Step * dt) < 0.5) && t + (2 * Step * dt) is >= 0 and <= 1 ? dt : -dt;
            var d1 = CubeSphere.Direction(face, s + (Step * ds), t + (Step * dt));
            var d2 = CubeSphere.Direction(face, s + (2 * Step * ds), t + (2 * Step * dt));
            Assert.True(double3.Distance(again, d1) / Step <= CubeSphere.FaceStretch, "stretch");
            Assert.True(((again - (2 * d1)) + d2).Length() / (Step * Step) <= CubeSphere.FaceBend, "bend");
        }, iter: 20_000);
    }

    /// <summary>The bits of a direction, so <c>-0.0</c> and <c>0.0</c> count as different.</summary>
    internal static (long, long, long) Bits(double3 v) =>
        (BitConverter.DoubleToInt64Bits(v.X), BitConverter.DoubleToInt64Bits(v.Y), BitConverter.DoubleToInt64Bits(v.Z));

    /// <summary>The lattice vertices of a Node's edge, every <paramref name="step"/>th one, by their bits.</summary>
    internal static HashSet<(long, long, long)> EdgeVertices(NodeId node, NodeEdges edge, int quads, int step = 1)
    {
        var set = new HashSet<(long, long, long)>();
        for (var k = 0; k <= quads; k += step)
        {
            var (i, j) = edge switch
            {
                NodeEdges.MinX => (0, k),
                NodeEdges.MaxX => (quads, k),
                NodeEdges.MinY => (k, 0),
                _ => (k, quads),
            };
            set.Add(Bits(CubeSphere.LatticeDirection(node, i, j, quads)));
        }

        return set;
    }
}
