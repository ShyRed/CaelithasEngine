using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Shapes;
using CaelithasEngine.Procedural.Tests.Meshes;

namespace CaelithasEngine.Procedural.Tests.Shapes;

public sealed partial class ShapeDraftTests
{
    private const int Scratch = 16 << 20; // the Generation Scheduler's default

    public enum Kind
    {
        Animal, Jug, Bottle, Chain,
    }

    // Unlike solids: a body with thin legs that bends, a hollow thing with a handle, a bottle whose sizes change steeply from one Station to
    // the next, and a form of a game's own, twice, moved by noise. Along the skin the field never changes faster than twice the way, as the
    // mesher counts on: a jump would show as a crack.
    // Each level is closed and within its budget, Level 0 lies on the solid's skin and fills its volume, and the same comes out twice.
    [Theory]
    [InlineData(Kind.Animal, 0.016f)]
    [InlineData(Kind.Jug, 0.0045f)]
    [InlineData(Kind.Bottle, 0.003f)]
    [InlineData(Kind.Chain, 0.012f)]
    public void Unlike_shapes_become_closed_levels_that_fill_them(Kind kind, float cell)
    {
        var budgets = new DetailBudgets(6_000, 2_400, 900, 360);
        var shape = Make(kind);

        var bundle = Bundle(out var volume);

        var context = new GenContext(new GenScratch(Scratch));
        Assert.Equal(shape.Volume(cell, 0, context), volume, 0.02 * volume);
        Assert.True(shape.Volume(cell, cell, context) < 0.9 * volume);
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            Assert.InRange(bundle.Levels[n].Triangles, budgets.Of(n) / 2, budgets.Of(n));
            ClosedMesh.Check(bundle.Levels[n], $"{kind} level {n}", mayTouch: true);
        }

        foreach (ref readonly var vertex in bundle.Levels[0].Vertices)
        {
            var (p, out_) = (vertex.Position, vertex.Position + (vertex.Normal * 0.3f * cell));
            Assert.InRange(shape.Distance(p.X, p.Y, p.Z), -0.1 * cell, 0.1 * cell);
            Assert.True(shape.Distance(out_.X, out_.Y, out_.Z) > 0.1 * cell, $"{kind}: the normal {vertex.Normal} at {p} doesn't point outwards");
        }

        var level = bundle.Levels[0];
        for (var i = 0; i < level.Indices.Length; i++)
        {
            var (a, b) = (level.Vertices[(int)level.Indices[i]].Position, level.Vertices[(int)level.Indices[i % 3 == 2 ? i - 2 : i + 1]].Position);
            var before = shape.Distance(a.X, a.Y, a.Z);
            for (var step = 1; a.X < b.X && step <= 8; step++)
            {
                var p = Vector3.Lerp(a, b, step / 8f);
                var here = shape.Distance(p.X, p.Y, p.Z);
                Assert.True(Math.Abs(here - before) <= (2 * Vector3.Distance(a, b) / 8) + 1e-6, $"{kind}: the field jumps from {before} to {here} at {p}");
                before = here;
            }
        }

        var again = Bundle(out _);
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            Assert.Equal(bundle.Levels[n].Vertices, again.Levels[n].Vertices);
            Assert.Equal(bundle.Levels[n].Indices, again.Levels[n].Indices);
        }

        MeshBundle Bundle(out double filled)
        {
            var context = new GenContext(new GenScratch(Scratch));
            var level0 = shape.ToMesh(new ShapeMeshing { Cell = cell, MaxTriangles = budgets.Of(0) }, context);
            filled = SolidMesh.Volume(level0);
            var physics = SolidMesh.Physics(level0, density: 1_000, context.Scratch);
            Assert.Equal(1_000 * filled, physics.Mass, 1e-3 * physics.Mass);
            if (kind != Kind.Animal)
            {
                return SolidMesh.Levels(ref level0, budgets, physics, context);
            }

            // Bones by the part that made each vertex: they come along to every level.
            Span<PartShare> shares = stackalloc PartShare[4];
            Span<(int, float)> bones = stackalloc (int, float)[4];
            for (var v = 0; v < level0.VertexCount; v++)
            {
                var count = shape.At(level0.Vertices[v].Position, shares);
                for (var i = 0; i < count; i++)
                {
                    bones[i] = (shares[i].Part, shares[i].Share);
                }

                level0.Weigh(v, BoneWeights.Of(bones[..count]));
            }

            return SolidMesh.Levels(ref level0, budgets, physics, context, joints: [.. Enumerable.Repeat(Vector3.Zero, shape.Parts)]);
        }
    }

    // A string of beads with necks no thicker than a finger's breadth: at the coarse levels the simplifier draws a neck together to one point,
    // where two beads' skins touch. Each keeps vertices of its own there, so every level stays closed.
    [Fact]
    public void Skins_that_touch_keep_vertices_of_their_own()
    {
        var touching = 0;
        foreach (var apart in (float[])[0.085f, 0.09f, 0.094f, 0.097f])
        {
            var beads = new ShapeDraft();
            for (var i = 0; i < 6; i++)
            {
                beads.Loft([Station.Round(new(i * apart, 0.02f * (i % 2), 0), 0.05f)]);
            }

            var context = new GenContext(new GenScratch(Scratch));
            var level0 = beads.ToMesh(new ShapeMeshing { Cell = 0.01f, MaxTriangles = 1_500 }, context);
            var bundle = SolidMesh.Levels(ref level0, new DetailBudgets(1_500, 400, 160, 80), PhysicsDescription.None, context);
            for (var n = 0; n < MeshBundle.LevelCount; n++)
            {
                ClosedMesh.Check(bundle.Levels[n], $"{apart} m apart, level {n}", mayTouch: true);
                touching += bundle.Levels[n].Vertices.Length - bundle.Levels[n].Vertices.ToArray().Select(static v => v.Position).Distinct().Count();
            }
        }

        Assert.True(touching > 0, "no two skins touched, so this tested nothing");
    }

    // On every edge of the skin the shares change by no more than the edge's length over the joint's reach allows. A leg has no say on the
    // other one, and all of its own foot; along counts Stations.
    [Fact]
    public void Shares_follow_the_parts_without_a_jump()
    {
        const float Reach = 0.1f;
        var animal = Make(Kind.Animal);
        var context = new GenContext(new GenScratch(64 << 20));
        var mesh = animal.ToMesh(new ShapeMeshing { Cell = 0.016f, MaxTriangles = 4_000 }, context);
        var shares = new float[mesh.VertexCount, animal.Parts];
        Span<PartShare> at = stackalloc PartShare[ShapeDraft.MaxParts];
        for (var v = 0; v < mesh.VertexCount; v++)
        {
            var position = mesh.Vertices[v].Position;
            var count = animal.At(position, at);
            var sum = 0f;
            foreach (var share in at[..count])
            {
                shares[v, share.Part] = share.Share;
                sum += share.Share;
            }

            Assert.Equal(1, sum, 1e-5f);
            if (position.Y < 0.3f)
            {
                Assert.Equal((1, (position.X > 0 ? 2 : 4) + (position.Z > 0 ? 0 : 1)), (count, at[0].Part));
            }
        }

        for (var i = 0; i < mesh.IndexCount; i++)
        {
            var (a, b) = ((int)mesh.Indices[i], (int)mesh.Indices[i % 3 == 2 ? i - 2 : i + 1]);
            var most = 4 * Vector3.Distance(mesh.Vertices[a].Position, mesh.Vertices[b].Position) / Reach;
            for (var part = 0; part < animal.Parts; part++)
            {
                Assert.True(Math.Abs(shares[a, part] - shares[b, part]) <= most, $"part {part}: {shares[a, part]} at {mesh.Vertices[a].Position}, {shares[b, part]} at {mesh.Vertices[b].Position}");
            }
        }

        // The left foreleg's third Station, at its front and at its side; and outside the skin, where an eye or a hoof is put.
        foreach (var (offset, around) in ((Vector3, float)[])[(new(0.03f, 0, 0), 0), (new(0, 0, 0.022f), MathF.PI / 2), (new(0, 0, -0.05f), -MathF.PI / 2)])
        {
            Assert.Equal(1, animal.At(new Vector3(0.3f, 0.35f, 0.1f) + offset, at));
            Assert.Equal((2, 1), (at[0].Part, at[0].Share));
            Assert.Equal(2, at[0].Along, 0.1f);
            Assert.Equal(around, at[0].Around, 0.05f);
        }
    }

    // What the grid would miss is refused, never left out: the message names the place and a Cell, and with that Cell it works.
    [Theory]
    [InlineData(0.03f, "Part 6 is 3")]
    [InlineData(0.012f, null)]
    public void A_part_too_thin_for_the_cell_is_refused(float cell, string? message) => Refused(Make(Kind.Animal), cell, message);

    [Theory]
    [InlineData(0.006f, "The wall left at")]
    [InlineData(0.004f, null)]
    [InlineData(0.004f, "The wall left at", 0.002)]
    public void A_wall_too_thin_for_the_cell_is_refused(float cell, string? message, double noise = 0)
    {
        var jug = Make(Kind.Jug);
        if (noise > 0)
        {
            jug.Displace(new Fbm(Seed.From(4), octaves: 1, frequency: 22, amplitude: noise));
        }

        Refused(jug, cell, message);
    }

    private static void Refused(ShapeDraft shape, float cell, string? message)
    {
        void Mesh(float cell) => shape.ToMesh(new ShapeMeshing { Cell = cell, MaxTriangles = 6_000 }, new GenContext(new GenScratch(Scratch)));
        if (message is null)
        {
            Mesh(cell);
            return;
        }

        var refusal = Assert.Throws<ArgumentOutOfRangeException>(() => Mesh(cell)).Message;
        Assert.Contains(message, refusal, StringComparison.Ordinal);
        Mesh(float.Parse(Advice().Match(refusal).Groups[1].Value, CultureInfo.InvariantCulture) / 1000 * 0.98f);
    }

    [GeneratedRegex(@"Take a Cell of ([\d.]+) mm")]
    private static partial Regex Advice();

    private static ShapeDraft Make(Kind kind)
    {
        var shape = new ShapeDraft();
        switch (kind)
        {
            case Kind.Animal:
                var up = Vector3.UnitY;
                var trunk = shape.Loft([new(new(-0.45f, 0.8f, 0), up, 0.1f, 0.1f, 0.08f), new(new(-0.2f, 0.8f, 0), up, 0.17f, 0.2f, 0.13f, 0.2f), new(new(0.2f, 0.78f, 0), up, 0.18f, 0.22f, 0.13f, 0.2f), new(new(0.45f, 0.82f, 0), up, 0.12f, 0.15f, 0.09f), new(new(0.5f, 0.79f, 0), new(-0.05f, 1, 0), 0.06f, 0.06f, 0.045f)]);
                shape.Loft([new(new(0.4f, 0.85f, 0), up, 0.1f, 0.12f, 0.07f), new(new(0.6f, 1.05f, 0), up, 0.07f, 0.08f, 0.05f), new(new(0.75f, 1.25f, 0), up, 0.05f, 0.05f, 0.045f)], onto: trunk, blend: 0.05f);
                foreach (var (ahead, side) in ((float, float)[])[(0.3f, 0.1f), (0.3f, -0.1f), (-0.33f, 0.1f), (-0.33f, -0.1f)])
                {
                    shape.Loft([Leg(0.8f, 0.09f, 0.05f), Leg(0.6f, 0.06f, 0.04f), Leg(0.35f, 0.03f, 0.022f), Leg(0.03f, 0.025f, 0.02f)], onto: trunk, blend: 0.034f, reach: 0.1f);
                    Station Leg(float y, float front, float across) => new(new(ahead, y, side), Vector3.UnitX, front, front, across);
                }

                shape.Loft([new(new(-0.5f, 0.88f, 0), Vector3.UnitX, 0.02f, 0.02f, 0.025f), new(new(-0.57f, 0.83f, 0), Vector3.UnitX, 0.02f, 0.02f, 0.025f), new(new(-0.58f, 0.68f, 0), Vector3.UnitX, 0.015f, 0.015f, 0.018f)], onto: trunk, blend: 0.015f);
                break;
            case Kind.Jug:
                return Jug();
            case Kind.Bottle:
                Span<(float Height, float Radius)> line =
                    [(0, 0.022f), (0.007f, 0.021f), (0.0135f, 0.022f), (0.0185f, 0.032f), (0.026f, 0.04f), (0.05f, 0.051f), (0.08f, 0.044f), (0.107f, 0.032f), (0.121f, 0.02f), (0.13f, 0.01f), (0.142f, 0.009f), (0.151f, 0.012f)];
                Span<Station> stations = stackalloc Station[line.Length];
                for (var i = 0; i < line.Length; i++)
                {
                    stations[i] = Station.Round(new(0, line[i].Height, 0), line[i].Radius);
                }

                shape.Add(new Loft(stations, LoftEnds.Flat, LoftLine.Flowing));
                break;
            default:
                shape.Add(new Ring(Vector3.Zero, 0.2f, 0.04f));
                shape.Add(new Ring(new(0.35f, 0, 0), 0.2f, 0.04f), onto: 0, blend: 0.03f);
                shape.Displace(new Fbm(Seed.From(5), octaves: 2, frequency: 12, amplitude: 0.006));
                break;
        }

        return shape;
    }

    // The example of docs/design/shapes.md, word for word: change both.
    private static ShapeDraft Jug()
    {
        var jug = new ShapeDraft();
        var body = jug.Add(new Loft([Round(0, 0.05f), Round(0.1f, 0.085f), Round(0.2f, 0.045f), Round(0.24f, 0.055f)], LoftEnds.Flat, LoftLine.Flowing));
        jug.Loft([Grip(0.042f, 0.205f), Grip(0.1f, 0.205f), Grip(0.125f, 0.15f), Grip(0.077f, 0.09f)], onto: body, blend: 0.012f);
        jug.Cut(new Loft([Round(0.012f, 0.045f), Round(0.1f, 0.074f), Round(0.15f, 0.051f), Round(0.2f, 0.035f), Round(0.26f, 0.051f)], LoftEnds.Flat, LoftLine.Flowing, edge: 0.015f), blend: 0.004f);
        return jug;

        static Station Round(float height, float radius) => Station.Round(new(0, height, 0), radius);
        static Station Grip(float x, float y) => new(new(x, y, 0), Vector3.UnitZ, 0.012f, 0.012f, 0.007f);
    }

    private sealed class Ring(Vector3 centre, float radius, float thickness) : IShapeField
    {
        public (Vector3 Min, Vector3 Max) Bounds => (centre - new Vector3(radius + thickness), centre + new Vector3(radius + thickness));

        public double Distance(double x, double y, double z)
        {
            var (dx, dy, dz) = (x - centre.X, y - centre.Y, z - centre.Z);
            var out_ = Math.Sqrt((dx * dx) + (dz * dz)) - radius;
            return Math.Sqrt((out_ * out_) + (dy * dy)) - thickness;
        }
    }
}
