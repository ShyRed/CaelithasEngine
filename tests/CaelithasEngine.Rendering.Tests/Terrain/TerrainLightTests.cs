using Brutal.Numerics;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// Light Tiles on the CPU: real ground and real Generation threads, with a fake only where they would go to the GPU.
public sealed class TerrainLightTests
{
    private const double Radius = 6_371_000;
    private const int Level = 10;

    private static readonly double3 Place = CubeSphere.Direction(2, 0.3, 0.6);
    private static readonly NodeId Rough = CubeSphere.NodeAt(Place, Level);

    // Four of its points from rib to rib, so its own light has lost a third of them.
    private static readonly double Width = 4 * DetailView.Spacing(Radius, Level);

    // No seam where levels meet comes from one thing: a Node's tile holds the very normals its children draw with. And only what gains by one has one:
    // on smooth ground none is even tried, and the children, whose own points show the ribs well, keep theirs.
    [Fact]
    public void Rough_Node_IsLitByTheNormalsItsChildrenDrawWith_AndNoneIsMadeThatShowsNothingNew()
    {
        var ground = new RibbedSurface(Radius, Place, 100_000, Width, 0.5);
        using var pool = TerrainStreamingTests.Pool();
        var uploads = new Uploads();
        using var light = new TerrainLight(ground, 8, 4, uploads, pool);
        var smooth = CubeSphere.NodeAt(Place * -1, Level);

        Assert.Equal(0, Frame(light, ground, 0, Rough, smooth)[0].Own);
        Settle(light, ground, clock: 1, Rough, smooth);

        var lit = Frame(light, ground, 2, Rough, smooth);
        Assert.Equal((1, 0, 1), (lit[0].Own, lit[1].Own, light.Shown));
        var tile = uploads.Tiles[lit[0].Slot];
        var chunk = new SurfaceChunk();
        for (var c = 0; c < 4; c++)
        {
            var child = Rough.Child(c);
            ground.Build(child, chunk);
            for (var j = 0; j < SurfaceChunk.Samples; j += 7)
            {
                for (var i = 0; i < SurfaceChunk.Samples; i += 7)
                {
                    var texel = tile[(((((int)child.Y & 1) * SurfaceChunk.Quads) + j) * TerrainLight.Samples) + (((int)child.X & 1) * SurfaceChunk.Quads) + i];
                    var off = Unpacked(texel) - SurfaceChunk.DecodeNormal(chunk.Normals[SurfaceChunk.IndexOf(i, j)]);
                    Assert.True(off.Length() < 0.003, $"({i}, {j}) of {child} is lit {off.Length():F4} beside the normal it is drawn with.");
                }
            }
        }

        // Where the children take over, what they end their morph in is what their parent's tile shows.
        var node = Rough.Child(0);
        var below = Node(node) with { Coarser = new CoarserTile(1, false, false, 0) };
        Eventually.Until(
            () =>
            {
                light.BeginFrame(ground, null, 0, clock: 3);
                light.Of(below, 1_000);
                light.EndFrame(integrate: true, 1);
                light.BeginFrame(ground, null, 0, clock: 3.9);
                light.Of(below, 1_000);
                return light.Making == 0;
            },
            "the child's light to be tried");
        light.BeginFrame(ground, null, 0, clock: 4);
        Assert.Equal((0, 1), (light.Of(below, 1_000).Own, light.Of(below, 1_000).Coarser));
        light.EndFrame(integrate: true, 1);

        // Beside a Node of its level without a tile, here one that nobody has made yet, it ends, and so does what its children end in, or a line would show
        // between them. As the other's comes in both show as much at every moment, so nothing jumps.
        var beside = Rough.Neighbour(NodeEdges.MaxX);
        var edgeChild = Node(Rough.Child(1)) with { Coarser = new CoarserTile(1, false, false, 0) };
        light.BeginFrame(ground, null, 0, clock: 4);
        light.Of(Node(Rough), 1_000);
        light.Of(Node(beside), 1_000);
        Assert.Equal((0, new float4(0, 1, 0, 0), default, new float4(0, 1, 0, 0)), (light.Of(Node(beside), 1_000).Own, light.Of(Node(Rough), 1_000).OwnLost, light.Of(below, 1_000).CoarserLost, light.Of(edgeChild, 1_000).CoarserLost));
        Settle(light, ground, clock: 4.1, Rough, beside);
        foreach (var clock in (double[])[4.15, 4.3, 4.6])
        {
            light.BeginFrame(ground, null, 0, clock);
            var (own, other, child) = (light.Of(Node(Rough), 1_000), light.Of(Node(beside), 1_000), light.Of(edgeChild, 1_000));
            Assert.True(other.Own > 0);
            Assert.Equal(other.Own, own.Own * (1 - own.OwnLost.Y), 1e-6);
            Assert.Equal(other.Own, child.Coarser * (1 - child.CoarserLost.Y), 1e-6);
        }

        // Nothing more is built for what is known, whether it has a tile or not.
        var built = ground.Built;
        for (var frame = 0; frame < 20; frame++)
        {
            Frame(light, ground, 5, Rough, node, smooth);
        }

        Assert.Equal(built, ground.Built);

        // Ground that says it is rough but gains by no tile of a level is asked no longer: after 32, and what was under way by then. Here the children's, one after another.
        var next = node;
        var row = new List<NodeId>();
        for (var i = 0; i < 80; i++)
        {
            next = next.Neighbour(i % 20 == 19 ? NodeEdges.MinY : (i / 20 % 2) == 0 ? NodeEdges.MinX : NodeEdges.MaxX);
            row.Add(next);
        }

        Settle(light, ground, clock: 6, [.. row]);
        Assert.InRange((ground.Built - built) / 4, 1, 32 + 16);
        Assert.All(Frame(light, ground, 7, [.. row]), one => Assert.Equal(0, one.Own));
    }

    // A tile fades out with the ground it was made of and comes again for the new one, only where the ground changes; and one Node's place goes to another
    // only once it is out of use.
    [Fact]
    public void Tile_GoesWithTheGroundItIsOf_AndWithItsPlace()
    {
        var ground = new RibbedSurface(Radius, Place, 300_000, Width, 0.5);
        using var pool = TerrainStreamingTests.Pool();
        using var light = new TerrainLight(ground, 2, 4, new Uploads(), pool);
        var far = CubeSphere.NodeAt(Unit(Place + new double3(0.02, 0, 0)), Level);
        Settle(light, ground, clock: 0, Rough, far);
        Assert.Equal(2, light.Shown);

        using var step = new RaisedStep(ground, Place, 0.005, 50, rougher: 100);
        Assert.Equal((true, false), (step.Differs(Rough), step.Differs(far)));
        var stepped = new TerrainNode(new SelectedNode(Rough, default, default), 0, default) { IsStep = true };
        light.BeginFrame(ground, step, toCome: 0.25, clock: 1);
        Assert.Equal((0.25, 1), (light.Of(stepped, 1_000).Own, light.Of(Node(far), 1_000).Own));
        light.EndFrame(true, 1);

        Assert.Equal((0, 1), (Frame(light, step.After, 2, Rough, far)[0].Own, light.Shown));
        Settle(light, step.After, clock: 2, Rough, far);
        Assert.Equal(1, Frame(light, step.After, 3, Rough, far)[0].Own);

        // Both places are taken, and both Nodes in use; then one isn't any more.
        var next = CubeSphere.NodeAt(Unit(Place + new double3(0, 0.003, 0)), Level); // where the new ground says it is rough
        Settle(light, step.After, clock: 4, Rough, far, next);
        Assert.Equal((1, 1, 0), (Frame(light, step.After, 5, Rough, far, next) is var all ? (all[0].Own, all[1].Own, all[2].Own) : default));
        for (var frame = 0; frame < 100; frame++)
        {
            Frame(light, step.After, 6, Rough, next);
        }

        Settle(light, step.After, clock: 6, Rough, next);
        Assert.Equal((1, 1), (Frame(light, step.After, 7, Rough, next) is var two ? (two[0].Own, two[1].Own) : default));
    }

    private static NodeLight[] Frame(TerrainLight light, ISurface ground, double clock, params NodeId[] nodes)
    {
        light.BeginFrame(ground, null, 0, clock);
        var lit = nodes.Select(node => light.Of(Node(node), 1_000)).ToArray();
        light.EndFrame(integrate: true, 1);
        return lit;
    }

    private static void Settle(TerrainLight light, ISurface ground, double clock, params NodeId[] nodes) => Eventually.Until(
        () =>
        {
            // All of it comes at the clock given, and is looked at once it has come in.
            Frame(light, ground, clock, nodes);
            light.BeginFrame(ground, null, 0, clock + 0.9);
            foreach (var node in nodes)
            {
                light.Of(Node(node), 1_000);
            }

            return light.Making == 0;
        },
        "the light to be there");

    private static TerrainNode Node(NodeId node) => new(new SelectedNode(node, default, default), 0, default);

    private static double3 Unit(double3 v) => v * (1 / v.Length());

    private static double3 Unpacked(uint texel)
    {
        var normal = new double3((int)(texel << 22) >> 22, (int)(texel << 12) >> 22, (int)(texel << 2) >> 22);
        return Unit(normal);
    }

    private sealed class Uploads : ILightUploads
    {
        public Dictionary<int, uint[]> Tiles { get; } = [];

        public void Write(int slot, ReadOnlySpan<uint> normals) => Tiles[slot] = normals.ToArray();
    }
}
