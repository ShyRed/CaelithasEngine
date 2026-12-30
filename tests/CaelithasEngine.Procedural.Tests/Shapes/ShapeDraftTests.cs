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
        Animal, Jug, Bottle, Chain, Block,
    }

    // Unlike solids: a body with thin legs that bends, a hollow thing with a handle, a bottle whose sizes change steeply from one Station to
    // the next, a form of a game's own, twice, moved by noise, and a turned box cut to a squarish egg, low-poly. Along the skin the field never changes faster than twice the way, as the
    // mesher counts on: a jump would show as a crack.
    // Each level is closed and within its budget, Level 0 lies on the solid's skin and fills its volume, and the same comes out on one thread
    // and on four. Its collider and mass are Gameplay Output, the same bits on every OS (ADR 0029).
    [Theory]
    [InlineData(Kind.Animal, 0.0165f, "61ded7cc584d66f0a923af52cd67004a")]
    [InlineData(Kind.Jug, 0.0045f, "2975229a0f70db6a8115b1bc8befb943")]
    [InlineData(Kind.Bottle, 0.003f, "51b4a10509dc7e5188b67bfd3f165b37")]
    [InlineData(Kind.Chain, 0.012f, "e43b9b5abc63642d35ba3c53e19322ab")]
    [InlineData(Kind.Block, 0.012f, "9a550f7d2cc8dc81cf69dfc529f0573d")]
    public void Unlike_shapes_become_closed_levels_that_fill_them(Kind kind, float cell, string collider)
    {
        var budgets = new DetailBudgets(6_000, 2_400, 900, 360) { LowPoly = kind == Kind.Block };
        var shape = Make(kind);

        var bundle = Build(kind, cell, budgets, new GenContext(new GenScratch(Scratch)), out var volume);
        AssertInsideItsBounds(shape);

        var context = new GenContext(new GenScratch(Scratch));
        Assert.Equal(shape.Volume(cell, 0, context), volume, 0.02 * volume);
        Assert.True(shape.Volume(cell, cell, context) < 0.9 * volume);
        for (var n = 0; n < MeshBundle.LevelCount; n++)
        {
            Assert.InRange(bundle.Levels[n].Triangles, budgets.Of(n) / 2, budgets.Of(n));
            ClosedMesh.Check(bundle.Levels[n], $"{kind} level {n}", mayTouch: !budgets.LowPoly);
        }

        foreach (ref readonly var vertex in bundle.Levels[0].Vertices)
        {
            var (p, out_) = (vertex.Position, vertex.Position + (vertex.Normal * 0.3f * cell));
            Assert.InRange(shape.Distance(p.X, p.Y, p.Z), -0.1 * cell, 0.1 * cell);
            Assert.True(budgets.LowPoly || shape.Distance(out_.X, out_.Y, out_.Z) > 0.1 * cell, $"{kind}: the normal {vertex.Normal} at {p} doesn't point outwards");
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

        using (var pool = new GenerationPool(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal }))
        using (var scheduler = new GenerationScheduler(new GenerationOptions { Team = true, ScratchBytes = Scratch }, pool: pool))
        {
            var sink = new Sink();
            var requests = scheduler.Add(new ShapeGenerator(), sink);
            requests.Request(new ShapeRecipe(kind, cell, budgets), 1, out var request);
            Eventually.Until(
                () =>
                {
                    scheduler.Integrate();
                    return sink.Bundle is not null || requests.HasFailed(request.Key);
                },
                "the Shape arrives");
            for (var n = 0; n < MeshBundle.LevelCount; n++)
            {
                Assert.Equal(bundle.Levels[n].Vertices, sink.Bundle!.Levels[n].Vertices);
                Assert.Equal(bundle.Levels[n].Indices, sink.Bundle.Levels[n].Indices);
            }
        }

        using var hash = new GoldenHash();
        Assert.Equal(collider, hash.Add(bundle.Physics.Mass).Add<Vector3>([bundle.Physics.CentreOfMass]).Add(bundle.Physics.Hulls[0].Points).ToString());
    }

    private static MeshBundle Build(Kind kind, float cell, in DetailBudgets budgets, in GenContext context, out double filled)
    {
        var shape = Make(kind);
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

    // What can't become the solid it was meant to be is refused where it is given, or where it is meshed, in words that say what is wrong.
    [Fact]
    public void Senseless_input_is_refused()
    {
        var (a, b) = (new Station(Vector3.Zero, Vector3.UnitY, 0.1f, 0.1f, 0.1f), new Station(Vector3.UnitX, Vector3.UnitY, 0.1f, 0.1f, 0.1f));
        Refuses("finite", () => new Loft([a with { Up = new(0, float.NaN, 0) }, b]));
        Refuses("turns over", () => new Loft([a, b with { Up = -Vector3.UnitY }]));
        Refuses("runs along", () => new Loft([a, b with { Up = Vector3.UnitX }]));
        Refuses("at most as round", () => new Loft([a, b], LoftEnds.Flat, edge: 0.2f));
        Refuses("unit length", () => new RoundedBox(Vector3.Zero, Vector3.One, turn: new Quaternion(0, 0, 0, 2)));
        Refuses("finite", () => new RoundedBox(new(float.NaN, 0, 0), Vector3.One));
        Refuses("with onto", () => new ShapeDraft().Add(new RoundedBox(Vector3.Zero, Vector3.One), blend: 0.1f));

        // A coin is thin along its Loft, not across. A thin part deep in another does no harm.
        var coin = new ShapeDraft();
        coin.Add(new Loft([Station.Round(Vector3.Zero, 0.1f), Station.Round(new(0, 0.002f, 0), 0.1f)], LoftEnds.Flat));
        Refuses("2 mm thick", () => Mesh(coin));
        coin.Add(new RoundedBox(Vector3.Zero, new(0.15f)));
        Mesh(coin);
        coin.Cut(new RoundedBox(Vector3.Zero, new(0.2f)));
        Refuses("Nothing is left", () => Mesh(coin));
        var rod = new ShapeDraft();
        rod.Loft([Station.Round(Vector3.Zero, 0.02f), Station.Round(new(0.3f, 0, 0), 0.02f), Station.Round(new(0.6f, 0, 0), 0.02f), Station.Round(new(1, 0, 0), 0.02f)]);
        rod.Displace(new Fbm(Seed.From(1), octaves: 1, frequency: 20, amplitude: 0.2));
        Refuses("comes to nothing", () => Mesh(rod));

        static int Mesh(ShapeDraft shape) => shape.ToMesh(new ShapeMeshing { Cell = 0.01f, MaxTriangles = 1_000 }, new GenContext(new GenScratch(Scratch))).Triangles;
        static void Refuses(string words, Func<object> make) => Assert.Contains(words, Assert.ThrowsAny<Exception>(make).Message, StringComparison.Ordinal);
    }

    public enum Known
    {
        Nail, Bend, NoiseThenCut, BlendedBoxes, DraftInDraft,
    }

    // Solids whose answer is known, each once wrong: a thin stem under a wide head, however it lies on the grid; a tube round a bend without
    // an up of its own; a wide edge cut into a rough block; a Blend that rises above both its boxes; a draft that grows after it was added.
    [Theory]
    [InlineData(Known.Nail)]
    [InlineData(Known.Bend)]
    [InlineData(Known.NoiseThenCut)]
    [InlineData(Known.BlendedBoxes)]
    [InlineData(Known.DraftInDraft)]
    public void Solids_with_a_known_answer_get_it(Known kind)
    {
        var context = new GenContext(new GenScratch(Scratch));
        switch (kind)
        {
            case Known.Nail:
                // Stem, a flare that eases in and out, head.
                var volume = Math.PI * ((0.1 * 0.005 * 0.005) + (0.004 * ((0.005 * 0.005) + (0.005 * 0.045) + (0.045 * 0.045 * 13 / 35))) + (0.016 * 0.05 * 0.05));
                foreach (var way in (Vector3[])[Vector3.UnitX, Vector3.UnitY, -Vector3.UnitX])
                {
                    var nail = new ShapeDraft();
                    nail.Add(new Loft([Station.Round(Vector3.Zero, 0.005f), Station.Round(way * 0.1f, 0.005f), Station.Round(way * 0.104f, 0.05f), Station.Round(way * 0.12f, 0.05f)], LoftEnds.Flat));
                    context.Scratch.Reset();
                    Assert.Equal(volume, SolidMesh.Volume(nail.ToMesh(new ShapeMeshing { Cell = 0.0025f, MaxTriangles = 4_000 }, context)), 0.01 * volume);
                    Assert.Equal(volume, nail.Volume(0.00125f, 0, context), 0.01 * volume);
                }

                break;
            case Known.Bend:
                foreach (var count in (int[])[5, 9])
                {
                    var stations = new Station[count];
                    for (var i = 0; i < count; i++)
                    {
                        var (sin, cos) = MathF.SinCos(MathF.PI / 2 * i / (count - 1));
                        stations[i] = Station.Round(new(0.5f * sin, 0.5f * (1 - cos), 0), 0.05f);
                    }

                    var tube = new Loft(stations);
                    for (var degrees = 2; degrees < 90; degrees += 2)
                    {
                        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
                        foreach (var (out_, side) in ((double, double)[])[(1, 0), (-1, 0), (0, 1), (0, -1)])
                        {
                            var from = 0.5 + (0.05 * out_);
                            Assert.InRange(tube.Distance(from * sin, 0.5 - (from * cos), 0.05 * side), -0.003, 0.003);
                        }
                    }
                }

                break;
            case Known.NoiseThenCut:
                var block = new ShapeDraft();
                block.Add(new RoundedBox(Vector3.Zero, new(0.3f), 0.02f));
                block.Displace(new Fbm(Seed.From(5), octaves: 2, frequency: 5, amplitude: 0.006));
                block.Cut(new RoundedBox(new(0.3f, 0.3f, 0), new(0.15f, 0.15f, 0.5f)), blend: 0.05f);
                for (var y = 0.08; y < 0.32; y += 0.01)
                {
                    var before = block.Distance(0, y, 0.01);
                    for (var x = 0.0001; x < 0.4; x += 0.0001)
                    {
                        var here = block.Distance(x, y, 0.01);
                        Assert.True(Math.Abs(here - before) < 0.0003, $"the field jumps from {before} to {here} at ({x}, {y})");
                        before = here;
                    }
                }

                break;
            case Known.BlendedBoxes:
                var boxes = new ShapeDraft();
                boxes.Add(new RoundedBox(Vector3.Zero, new(0.5f)));
                boxes.Add(new RoundedBox(new(0.7f, -0.1f, 0), new(0.5f)), onto: 0, blend: 0.4f);
                AssertInsideItsBounds(boxes);
                break;
            default:
                var inner = new ShapeDraft();
                inner.Loft([Station.Round(Vector3.Zero, 0.1f)]);
                var outer = new ShapeDraft();
                outer.Add(inner);
                var (bounds, far) = (outer.Bounds, outer.Distance(0.5, 0, 0));
                inner.Loft([Station.Round(new(0.5f, 0, 0), 0.1f)]);
                Assert.Equal((bounds, far), (outer.Bounds, outer.Distance(0.5, 0, 0)));

                // To itself: what it was until then.
                outer.Add(outer);
                Assert.Equal((2, far), (outer.Parts, outer.Distance(0.5, 0, 0)));
                break;
        }
    }

    // No part of the solid lies outside the box it gives.
    private static void AssertInsideItsBounds(ShapeDraft shape)
    {
        var (min, max) = shape.Bounds;
        for (var i = 0; i <= 40; i++)
        {
            for (var j = 0; j <= 40; j++)
            {
                var (u, v) = (i / 40f, j / 40f);
                foreach (var at in (Vector3[])[new(u, v, 0), new(u, v, 1), new(u, 0, v), new(u, 1, v), new(0, u, v), new(1, u, v)])
                {
                    var p = min + ((max - min) * at);
                    Assert.True(shape.Distance(p.X, p.Y, p.Z) >= 0, $"the solid goes on past its Bounds at {p}");
                }
            }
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

    // An eye is its own up to its rim, though the neck behind the head reaches far. A shank has nothing of a trunk that tapers steeply above
    // it, nor of the other leg through it. At the root of an ear that touches the neck, the one takes over from the other without a jump.
    [Fact]
    public void A_part_has_no_say_where_the_one_between_has_none()
    {
        var face = new ShapeDraft();
        var neck = face.Loft([At(0, 0.49f, 0.21f, 0, 1, 0.154f, 0.091f), At(0, 0.497f, 0.343f, 0, 1, 0.161f, 0.1015f), At(0, 0.4655f, 0.441f, 0.145f, 0.989f, 0.145f, 0.0875f), At(0, 0.4445f, 0.511f, 0.179f, 0.984f, 0.117f, 0.0735f)]);
        var head = face.Add(new Loft([At(0, 0.448f, 0.483f, 0.21f, 0.978f, 0.1f, 0.063f), At(0, 0.399f, 0.567f, 0.225f, 0.974f, 0.093f, 0.056f), At(0, 0.3255f, 0.6825f, 0.254f, 0.967f, 0.069f, 0.0385f)], LoftEnds.Flat), neck, 0.035f, 0.15f);
        var ear = face.Loft([At(0.035f, 0.5005f, 0.518f, 0.97f, 0.243f, 0.0144f, 0.021f), At(0.056f, 0.5495f, 0.511f, 0.97f, 0.243f, 0.0144f, 0.0315f), At(0.084f, 0.6265f, 0.5075f, 0.949f, 0.316f, 0.011f, 0.014f)], head, 0.0105f);
        var eye = face.Loft([Station.Round(new(0.05f, 0.38f, 0.6f), 0.012f)], head, 0.002f, 0.003f);
        Span<PartShare> at = stackalloc PartShare[ShapeDraft.MaxParts];
        Assert.Equal((1, eye), (face.At(new(0.062f, 0.38f, 0.6f), at), at[0].Part));

        var before = float.NaN;
        for (var step = 0; step <= 10; step++)
        {
            var ears = Share(face, Vector3.Lerp(new(0.0325f, 0.5788f, 0.4958f), new(0.0331f, 0.5771f, 0.5048f), step / 10f), ear);
            Assert.False(Math.Abs(ears - before) > 4 * 0.00092f / 0.021f, $"the ear's share goes from {before} to {ears} within a millimetre");
            before = ears;
        }

        Assert.InRange(before, 0.4f, 0.8f);

        var hind = new ShapeDraft();
        var trunk = hind.Loft([At(0, 0.874f, -0.488f, 0.052f, 1, 0.06f, 0.048f), At(0, 0.856f, -0.462f, 0.038f, 1, 0.137f, 0.102f), At(0, 0.845f, -0.396f, 0.014f, 1, 0.194f, 0.134f), At(0, 0.852f, -0.257f, -0.024f, 1, 0.222f, 0.143f), At(0, 0.821f, -0.1f, -0.021f, 1, 0.245f, 0.147f)]);
        foreach (var side in (float[])[1, -1])
        {
            hind.Add(new Loft([At(0.082f * side, 0.903f, -0.373f, 1, 0, 0.105f, 0.042f), At(0.0945f * side, 0.756f, -0.373f, 1, 0.022f, 0.145f, 0.063f), At(0.098f * side, 0.63f, -0.3675f, 0.964f, -0.268f, 0.118f, 0.06f), At(0.092f * side, 0.53f, -0.436f, 0.775f, -0.632f, 0.073f, 0.04f), At(0.086f * side, 0.457f, -0.509f, 0.707f, -0.707f, 0.049f, 0.03f), At(0.082f * side, 0.404f, -0.562f, 0.928f, -0.371f, 0.04f, 0.027f), At(0.08f * side, 0.341f, -0.5565f, 0.992f, 0.128f, 0.033f, 0.023f)], LoftEnds.Flat), trunk, 0.0315f, 0.189f);
        }

        Assert.Equal((1, 1), (hind.At(new(0.063f, 0.4177f, -0.5069f), at), at[0].Part));

        static Station At(float x, float y, float z, float upZ, float upY, float reach, float side) => new(new(x, y, z), new(0, upY, upZ), reach, reach, side, 0.25f);
        static float Share(ShapeDraft shape, Vector3 place, int part)
        {
            Span<PartShare> at = stackalloc PartShare[ShapeDraft.MaxParts];
            foreach (var share in at[..shape.At(place, at)])
            {
                if (share.Part == part)
                {
                    return share.Share;
                }
            }

            return 0;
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
    [InlineData(0.004f, "The wall left at", 0.0015)]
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
            case Kind.Block:
                var (sin, cos) = MathF.SinCos(0.3f);
                shape.Add(new RoundedBox(Vector3.Zero, new(0.3f, 0.2f, 0.25f), 0.03f, new Quaternion(0, sin, 0, cos)));
                shape.Keep(new Loft([new(new(0, -0.02f, 0), Vector3.UnitY, 0.18f, 0.24f, 0.3f, 0.8f)]), blend: 0.03f);
                break;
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

    private readonly record struct ShapeRecipe(Kind Kind, float Cell, DetailBudgets Budgets) : IRecipe
    {
        public void Write(ref RecipeWriter writer)
        {
            writer.Write((int)Kind);
            writer.Write(Cell);
            Budgets.Write(ref writer);
        }
    }

    private sealed class ShapeGenerator : Generator<ShapeRecipe, MeshBundle>
    {
        public override string Id => "test-shape";

        public override int Version => 1;

        public override MeshBundle Generate(in ShapeRecipe recipe, in GenContext context) => Build(recipe.Kind, recipe.Cell, recipe.Budgets, context, out _);
    }

    private sealed class Sink : IGenerationSink<ShapeRecipe, MeshBundle>
    {
        public MeshBundle? Bundle { get; private set; }

        public void Integrate(UInt128 key, in ShapeRecipe recipe, MeshBundle output) => Bundle = output;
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
