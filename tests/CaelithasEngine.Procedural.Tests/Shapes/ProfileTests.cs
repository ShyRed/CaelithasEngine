using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Shapes;
using CaelithasEngine.Procedural.Tests.Meshes;

namespace CaelithasEngine.Procedural.Tests.Shapes;

/// <summary>Flat outlines with holes that are given depth: exact edges, and colliders with real holes.</summary>
public sealed class ProfileTests
{
    public enum Kind
    {
        Wall, Plate, Star, Board,
    }

    // Unlike flat things: a wall with a doorway's form and a round hole in it, a round plate with nine holes, a star, a board. At every error the
    // mesh is closed, faces outwards and has its texture in metres. Its volume is the exact one, less what a curve's pieces may cut off, and
    // its hulls hold just that. The colliders and the mass are Gameplay Output, the same bits on every OS (ADR 0029).
    [Theory]
    [InlineData(Kind.Wall, "a61620f560eecea56386316ea47daf8d")]
    [InlineData(Kind.Plate, "6e9eb53ae46fe09d83a5e017cd905199")]
    [InlineData(Kind.Star, "aa0648e0eec4c3c8fcaa2e1088e22578")]
    [InlineData(Kind.Board, "c94a487f3661491165d6845999375da8")]
    public void Unlike_outlines_get_depth_with_exact_edges_and_colliders(Kind kind, string collider)
    {
        var (profile, depth, area, round, straight, size) = Make(kind);

        // Corners lie on 65,536 steps over the longer side, so a line may lie half of one off.
        var snapped = (round + straight) * size / 65_536 / 2;
        foreach (var (error, bevel) in ((float, float)[])[(0.001f, 0), (0.001f, 0.005f), (0.01f, 0.005f), (0.04f, 0)])
        {
            var what = $"{kind} at {error} m, bevel {bevel} m";
            var mesh = Extrude(profile, depth, bevel, error);
            Assert.InRange(mesh.Triangles, 12, profile.MaxTriangles(error));
            ClosedMesh.Check(mesh.ToDetailLevel(), what);
            for (var i = 0; i < mesh.IndexCount; i += 3)
            {
                var (a, b, c) = (mesh.Vertices[(int)mesh.Indices[i]], mesh.Vertices[(int)mesh.Indices[i + 1]], mesh.Vertices[(int)mesh.Indices[i + 2]]);
                var face = Vector3.Normalize(Vector3.Cross(b.Position - a.Position, c.Position - a.Position));
                Assert.True(Vector3.Dot(face, a.Normal) > 0.5f && Vector3.Dot(face, b.Normal) > 0.5f && Vector3.Dot(face, c.Normal) > 0.5f, $"{what}: a triangle at {a.Position} faces {face}, its corners {a.Normal}");
                Assert.True(bevel > error || Math.Abs(Vector3.Distance(a.Position, b.Position) - Vector2.Distance(a.TexCoord0, b.TexCoord0)) < 1e-3f, $"{what}: the texture is stretched at {a.Position}");
            }

            var volume = SolidMesh.Volume(mesh);
            var solid = profile.Physics(depth, 1_000, error);
            Assert.InRange(solid.Mass / 1_000, depth * (area - (error * round) - snapped), depth * (area + (error * round) + snapped));
            Assert.True(bevel > error ? volume < solid.Mass / 1_000 : Math.Abs((solid.Mass / 1_000) - volume) < 1e-4 * volume, $"{what}: the mesh holds {volume}, its mass says {solid.Mass / 1_000}");
            Assert.Equal(solid.Mass / 1_000, Held(solid), 1e-4 * volume);
        }

        var physics = profile.Physics(depth, 1_000);
        if (kind == Kind.Wall)
        {
            Assert.Equal(0, Hulls(physics, new(1.2f, 1.7f, 0)));
            Assert.Equal(0, Hulls(physics, new(-1, 2.2f, 0.1f)));
            Assert.Equal(1, Hulls(physics, new(-1.3f, 0.7f, -0.1f)));
            Assert.Equal(1, Hulls(physics, new(1.75f, 1.71f, 0)));
        }

        using var hash = new GoldenHash();
        hash.Add(physics.Mass).Add<Vector3>([physics.CentreOfMass]);
        foreach (var hull in physics.Hulls)
        {
            hash.Add(hull.Points);
        }

        Assert.Equal(collider, hash.ToString());
    }

    // Whatever outline isn't refused is right: closed, and its convex pieces hold what it holds. Every third one lies on a coarse grid, where many
    // corners lie on one line.
    [Fact]
    public void Outlines_at_random_are_closed_or_refused()
    {
        var random = new Random(5);
        var made = 0;
        for (var n = 0; n < 400; n++)
        {
            var points = new Vector2[random.Next(3, 24)];
            for (var i = 0; i < points.Length; i++)
            {
                var (y, x) = MathF.SinCos((i + (0.9f * random.NextSingle())) * MathF.Tau / points.Length);
                points[i] = new Vector2(x, y) * (0.15f + random.NextSingle());
                points[i] = n % 3 == 0 ? new(MathF.Round(points[i].X * 6) / 6, MathF.Round(points[i].Y * 6) / 6) : points[i];
            }

            try
            {
                var profile = Profile.Polygon(points);
                for (var holes = random.Next(0, 4); holes > 0; holes--)
                {
                    profile = profile.Hole(holes == 1 ? Profile.Circle(0.02f + (0.1f * random.NextSingle())) : Profile.Rectangle(0.05f, 0.1f), new(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
                }

                var mesh = Extrude(profile, 0.2f, 0, 0.01f);
                ClosedMesh.Check(mesh.ToDetailLevel(), $"outline {n}");
                var volume = SolidMesh.Volume(mesh);
                Assert.Equal(volume, Held(profile.Physics(0.2f, 1, 0.01f)), (1e-4 * volume) + 1e-7);
                made++;
            }
            catch (ArgumentException)
            {
                // Its lines cross, or a hole lies outside.
            }
        }

        Assert.InRange(made, 100, 300);
    }

    [Theory]
    [InlineData("crossing", "cross or touch")]
    [InlineData("outside", "lies outside")]
    [InlineData("nested", "inside another hole")]
    [InlineData("touching", "cross or touch")]
    [InlineData("bevel", "wider than the Profile allows")]
    [InlineData("deep", "less than half the depth")]
    [InlineData("arch", "make it higher")]
    [InlineData("points", "three points at least")]
    [InlineData("line", "enclose nothing")]
    public void What_has_no_inside_is_refused(string what, string message)
    {
        var refusal = Assert.ThrowsAny<ArgumentException>(() =>
        {
            var square = Profile.Rectangle(1, 1);
            var profile = what switch
            {
                "crossing" => Profile.Polygon(new(0, 0), new(1, 1), new(1, 0), new(0, 1.5f)),
                "outside" => square.Hole(Profile.Circle(0.1f), new(2, 0.5f)),
                "nested" => square.Hole(Profile.Circle(0.3f), new(0, 0.5f)).Hole(Profile.Circle(0.1f), new(0, 0.5f)),
                "touching" => square.Hole(Profile.Rectangle(0.2f, 0.2f), new(0, 0)),
                "bevel" => square.Hole(Profile.Rectangle(0.9f, 0.9f), new(0, 0.05f)),
                "arch" => Profile.Arch(1, 0.4f),
                "points" => Profile.Polygon(new(0, 0), new(1, 1)),
                "line" => Profile.Polygon(new(0, 0), new(1, 1), new(2, 2)),
                _ => square,
            };
            _ = Extrude(profile, 0.2f, what == "deep" ? 0.1f : what == "bevel" ? 0.03f : 0, 0.002f);
        });
        Assert.Contains(message, refusal.Message, StringComparison.Ordinal);
    }

    private static MeshDraft Extrude(Profile profile, float depth, float bevel, float error)
    {
        var mesh = MeshDraft.Take(new GenScratch(8 << 20), profile.MaxVertices(error), 3 * profile.MaxTriangles(error));
        Assert.Equal(0, mesh.Extrude(profile, depth, bevel, error));
        return mesh;
    }

    // An outline, its depth, its exact area, how long its curves and its straight lines are, and its longer side. A piece of a curve cuts off no
    // more than its length times the error.
    private static (Profile Profile, float Depth, double Area, double Round, double Straight, double Size) Make(Kind kind)
    {
        switch (kind)
        {
            case Kind.Wall:
                // The example of docs/design/shapes.md, word for word: change both.
                var wall = Profile.Rectangle(4, 3).Hole(Profile.Arch(0.9f, 1.4f), new(1.2f, 1)).Hole(Profile.Circle(0.2f), new(-1, 2.2f));
                return (wall, 0.4f, 12 - ((0.9 * 0.95) + (Math.PI * 0.45 * 0.45 / 2)) - (Math.PI * 0.2 * 0.2), Math.PI * (0.45 + 0.4), 14 + 0.9 + (2 * 0.95), 4);
            case Kind.Plate:
                var plate = Profile.Circle(0.5f).Hole(Profile.Circle(0.12f), default);
                for (var i = 0; i < 8; i++)
                {
                    var (y, x) = MathF.SinCos(i * MathF.Tau / 8);
                    plate = plate.Hole(i % 2 == 0 ? Profile.Circle(0.06f) : Profile.Rectangle(0.1f, 0.1f), new(0.33f * x, (0.33f * y) - (i % 2 == 0 ? 0 : 0.05f)));
                }

                return (plate, 0.06f, (Math.PI * ((0.5 * 0.5) - (0.12 * 0.12) - (4 * 0.06 * 0.06))) - (4 * 0.1 * 0.1), Math.PI * 2 * (0.5 + 0.12 + (4 * 0.06)), 4 * 0.4, 1);
            case Kind.Star:
                Span<Vector2> points = stackalloc Vector2[8];
                for (var i = 0; i < 8; i++)
                {
                    points[i] = (i < 4 ? 1f : -1f) * ((i % 4) switch { 0 => new Vector2(0.5f, 0), 1 => new Vector2(0.1f, 0.1f), 2 => new Vector2(0, 0.5f), _ => new Vector2(-0.1f, 0.1f) });
                }

                return (Profile.Polygon(points), 0.1f, 8 * 0.5 * 0.5 * 0.1, 0, 8 * Math.Sqrt(0.17), 1);
            default:
                return (Profile.Rectangle(1.2f, 0.045f), 0.32f, 1.2 * 0.045, 0, 2 * (1.2 + 0.045), 1.2);
        }
    }

    // What the hulls hold: each is a flat piece with depth, its points in pairs, front and back.
    private static double Held(PhysicsDescription solid)
    {
        var sum = 0.0;
        foreach (var hull in solid.Hulls)
        {
            var points = hull.Points;
            var area = 0.0;
            for (var i = 0; i < points.Length; i += 2)
            {
                var (a, b) = (points[i], points[(i + 2) % points.Length]);
                area += (((double)a.X * b.Y) - ((double)b.X * a.Y)) / 2;
            }

            sum += area * (points[0].Z - points[1].Z);
        }

        return sum;
    }

    // How many hulls a place lies in.
    private static int Hulls(PhysicsDescription solid, Vector3 at)
    {
        var count = 0;
        foreach (var hull in solid.Hulls)
        {
            var points = hull.Points;
            var isIn = Math.Abs(at.Z) < points[0].Z;
            for (var i = 0; i < points.Length; i += 2)
            {
                var (a, b) = (points[i], points[(i + 2) % points.Length]);
                isIn &= ((b.X - a.X) * (at.Y - a.Y)) - ((b.Y - a.Y) * (at.X - a.X)) > 0;
            }

            count += isIn ? 1 : 0;
        }

        return count;
    }
}
