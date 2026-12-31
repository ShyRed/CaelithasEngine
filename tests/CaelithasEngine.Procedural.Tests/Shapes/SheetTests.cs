using System.Numerics;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Shapes;
using CaelithasEngine.Procedural.Tests.Meshes;

namespace CaelithasEngine.Procedural.Tests.Shapes;

/// <summary>Rows and columns laid on a surface, for what is too thin for a grid.</summary>
public sealed class SheetTests
{
    public enum Kind
    {
        Tunic, Banner, Bucket, Helm,
    }

    // Unlike thin things: cloth round a body, open in front and with a hem that isn't level; a banner with two tails; a bucket, one line with
    // corners turned round; a helm with a slit for the eyes and one for the mouth. In every Detail Level each is closed, faces outwards, lies on
    // its surface and has the texture's size in metres, and its edges have their corners where the finest has them. Laid twice it is the same. What is made without a sine of the
    // game's own can be Gameplay Output: its collider and mass are the same bits on every OS (ADR 0029).
    [Theory]
    [InlineData(Kind.Tunic, 24, 32)]
    [InlineData(Kind.Banner, 12, 16)]
    [InlineData(Kind.Bucket, 9, 40, "66596d42ec6a6961c321ddad0c45854f")]
    [InlineData(Kind.Helm, 16, 32, "4445f67dfebfa7bdf18b4bda68c0a2c2")]
    public void Unlike_sheets_are_closed_and_keep_their_edges_in_every_level(Kind kind, int rows, int columns, string? collider = null)
    {
        var (sheet, surface) = Make(kind);
        var corners = new HashSet<Vector3>();
        for (var level = 0; level < 3; level++)
        {
            var coarser = sheet with { Rows = Math.Max(rows >> level, sheet.Keep.Length + 1), Columns = columns >> level };
            var what = $"{kind}, {coarser.Rows} by {coarser.Columns}";
            var (mesh, spots) = Lay(coarser, surface, out var detail);
            ClosedMesh.Check(detail, what);
            var (again, _) = Lay(coarser, surface, out _);
            Assert.True(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(again.Vertices.AsSpan())) && mesh.Indices.AsSpan().SequenceEqual(again.Indices), $"{what}: laid twice it differs");

            // By its quads its outer side lies in the same places, and all of it is lit from the same side. The inner one is set off along the normals.
            var (byQuads, _) = Lay(coarser with { HasQuadNormals = true }, surface, out _);
            for (var v = 0; v < mesh.Vertices.Length; v++)
            {
                Assert.True((spots[v].Side != SheetSide.Outer || byQuads.Vertices[v].Position == mesh.Vertices[v].Position) && Vector3.Dot(byQuads.Vertices[v].Normal, mesh.Vertices[v].Normal) > 0.5f, $"{what}: by its quads {byQuads.Vertices[v]} for {mesh.Vertices[v]}");
            }

            var here = new HashSet<Vector3>();
            for (var v = 0; v < spots.Length; v++)
            {
                var (vertex, spot) = (mesh.Vertices[v], spots[v]);
                Assert.Equal(1, vertex.Normal.Length(), 1e-4f);
                if (spot.Side == SheetSide.Outer)
                {
                    Assert.InRange(Vector3.Distance(vertex.Position, surface(spot.Along, spot.Around)), 0, 1e-5f);
                }
                else if (spot.Side == SheetSide.Inner)
                {
                    Assert.Equal(sheet.Thickness, Vector3.Distance(vertex.Position, surface(spot.Along, spot.Around)), 1e-5f);
                }

                var (from, to) = sheet.Part?.Invoke(spot.Along) ?? Sheet.AllRound;
                var isOuter = spot.Side == SheetSide.Outer;
                var isEdge = isOuter && (spot.Around == from || spot.Around == to);
                if (isEdge && (sheet.Keep.Contains(spot.Along) || spot.Along == (sheet.Start?.Invoke(spot.Around) ?? 0) || spot.Along == (sheet.End?.Invoke(spot.Around) ?? 1)))
                {
                    here.Add(vertex.Position);
                }

                foreach (var opening in sheet.Openings)
                {
                    if (isOuter && (spot.Around == opening.AroundFrom || spot.Around == opening.AroundTo) && (spot.Along == opening.AlongTo || spot.Along == Math.Max(opening.AlongFrom, 0)))
                    {
                        here.Add(vertex.Position);
                    }
                }
            }

            corners = level == 0 ? here : corners;
            Assert.NotEmpty(corners);
            Assert.True(corners.SetEquals(here), $"{what}: an edge moved between two levels");

            for (var i = 0; i < mesh.Indices.Length; i++)
            {
                var (a, b) = (mesh.Vertices[(int)mesh.Indices[i]], mesh.Vertices[(int)mesh.Indices[i % 3 == 2 ? i - 2 : i + 1]]);
                var facing = Vector3.Dot(a.Normal, b.Normal);
                Assert.True(facing > 0, $"{what}: the normals {a.Normal} and {b.Normal} of one triangle look apart");
                if (kind == Kind.Banner && facing > 0.999f)
                {
                    Assert.Equal(Vector3.Distance(a.Position, b.Position), Vector2.Distance(a.TexCoord0, b.TexCoord0), 0.01f);
                }
            }
        }

        if (collider is not null)
        {
            var scratch = new GenScratch(8 << 20);
            var mesh = MeshDraft.Take(scratch, sheet.MaxVertices, 3 * sheet.MaxTriangles);
            mesh.Lay(sheet, surface);
            var physics = SolidMesh.Physics(mesh, 700, scratch);
            using var hash = new GoldenHash();
            Assert.Equal(collider, hash.Add(physics.Mass).Add<Vector3>([physics.CentreOfMass]).Add(physics.Hulls[0].Points).ToString());
        }

        if (kind == Kind.Bucket)
        {
            // Two cones cut off, one out of the other, and a bottom.
            static double Cone(double low, double high, double height) => Math.PI * height * ((low * low) + (low * high) + (high * high)) / 3;
            var mesh = MeshDraft.Take(new GenScratch(8 << 20), 4_000, 12_000);
            mesh.Lay(sheet with { Rows = 9, Columns = 120 }, surface);
            var exact = Cone(0.12, 0.15, 0.3) - Cone(0.11, 0.138, 0.288);
            Assert.Equal(exact, SolidMesh.Volume(mesh), 0.005 * exact);
        }
    }

    // A tunic is only seen into at its hem, its neck and its slit. The strip there lies behind whatever is near an edge, and is less than all.
    [Fact]
    public void A_lining_covers_what_is_near_an_edge()
    {
        const float Lining = 0.05f;
        var (sheet, surface) = Make(Kind.Tunic);
        var (whole, _) = Lay(sheet, surface, out _);
        var (mesh, spots) = Lay(sheet with { Lining = Lining }, surface, out _);
        Assert.True(mesh.Indices.Length < 0.8 * whole.Indices.Length, $"{mesh.Indices.Length / 3} of {whole.Indices.Length / 3} triangles are left");

        var lined = new HashSet<(float, float)>();
        var hems = new List<Vector3>();
        for (var v = 0; v < spots.Length; v++)
        {
            _ = spots[v].Side == SheetSide.Inner && lined.Add((spots[v].Along, spots[v].Around));
            if (spots[v].Side == SheetSide.Hem)
            {
                hems.Add(mesh.Vertices[v].Position);
            }
        }

        for (var v = 0; v < spots.Length; v++)
        {
            var at = mesh.Vertices[v].Position;
            Assert.True(spots[v].Side != SheetSide.Outer || hems.Min(hem => Vector3.Distance(hem, at)) > 0.5f * Lining || lined.Contains((spots[v].Along, spots[v].Around)), $"nothing lies behind {at}, near an edge");
        }
    }

    // What a garment is laid on: the place on a Loft's skin that Along and Around name, as At and the field see it.
    [Fact]
    public void A_place_on_a_lofts_skin_is_where_it_says()
    {
        var body = new ShapeDraft();
        body.Add(Body());
        Span<PartShare> at = stackalloc PartShare[1];
        for (var i = 0; i < 40; i++)
        {
            var (along, around) = (0.3f + (i * 0.1f), (i * 0.61f % 6) - 3);
            Assert.InRange(Off(body, Body().Skin(along, around)), -1e-4, 1e-4);
            Assert.InRange(Off(body, Body().Skin(along, around, 0.01f)), 0.005, 0.0101);
            Assert.Equal(1, body.At(Body().Skin(along, around), at));
            Assert.Equal(around, at[0].Around, 0.02f);
            Assert.Equal(along, at[0].Along, 0.1f);
        }

        static double Off(ShapeDraft shape, Vector3 at) => shape.Distance(at.X, at.Y, at.Z);
    }

    [Theory]
    [InlineData("end", "run from 0 back to -1")]
    [InlineData("part", "nothing is left of it")]
    [InlineData("thick", "its inner side would fold over")]
    [InlineData("opening", "past the edge of the Sheet's Part")]
    [InlineData("nan", "The surface gives")]
    [InlineData("flat", "doesn't spread out")]
    [InlineData("rows", "needs 3 Rows at least")]
    [InlineData("columns", "needs 3 Columns at least")]
    [InlineData("spots", "room for 1 spots")]
    public void What_leaves_no_sheet_is_refused(string what, string message)
    {
        var post = Turned.Line([(0.02f, 0), (0.02f, 1)]);
        var sheet = new Sheet { Rows = 2, Columns = 8 };
        sheet = what switch
        {
            "end" => sheet with { End = static _ => -1 },
            "part" => sheet with { Part = static along => (0, 0.5f - along) },
            "thick" => sheet with { Thickness = 0.03f },
            "opening" => sheet with { Openings = [new(6, 7)] },
            "rows" => sheet with { Keep = [0.3f, 0.6f] },
            "columns" => sheet with { Columns = 2 },
            _ => sheet,
        };
        SheetSurface surface = what switch
        {
            "nan" => static (_, _) => new Vector3(float.NaN),
            "flat" => static (along, _) => new Vector3(along, 0, 0),
            _ => post,
        };
        var refusal = Assert.ThrowsAny<ArgumentException>(() =>
        {
            var mesh = MeshDraft.Take(new GenScratch(4 << 20), 1_000, 3_000);
            mesh.Lay(sheet, surface, what == "spots" ? new SheetSpot[1] : []);
        });
        Assert.Contains(message, refusal.Message, StringComparison.Ordinal);
    }

    // As it is laid: a Detail Level has its vertices in another order.
    private static ((MeshFileVertex[] Vertices, uint[] Indices) Mesh, SheetSpot[] Spots) Lay(Sheet sheet, SheetSurface surface, out DetailLevel level)
    {
        var mesh = MeshDraft.Take(new GenScratch(16 << 20), sheet.MaxVertices, 3 * sheet.MaxTriangles);
        var spots = new SheetSpot[sheet.MaxVertices];
        Assert.Equal(0, mesh.Lay(sheet, surface, spots));
        level = mesh.ToDetailLevel();
        return ((mesh.Vertices.ToArray(), mesh.Indices.ToArray()), spots[..mesh.VertexCount]);
    }

    private static Loft Body()
    {
        return new([At(1.5f, 0.065f, 0.07f), At(1.43f, 0.09f, 0.17f), At(1.28f, 0.125f, 0.175f), At(1.08f, 0.11f, 0.15f), At(0.92f, 0.13f, 0.18f), At(0.5f, 0.19f, 0.25f)], LoftEnds.Flat);

        static Station At(float height, float deep, float wide) => new(new(0, height, 0), Vector3.UnitZ, deep, deep, wide, 0.15f);
    }

    private static (Sheet Sheet, SheetSurface Surface) Make(Kind kind)
    {
        switch (kind)
        {
            case Kind.Tunic:
                // The example of docs/design/shapes.md, word for word: change both.
                var body = Body();
                var tunic = new Sheet
                {
                    Rows = 24, Columns = 32, Thickness = 0.004f,
                    Part = along => (Slit(along), MathF.Tau - Slit(along)),
                    Start = _ => 0.15f, End = around => 4.8f - (0.2f * MathF.Cos(around)),
                    Keep = [3.2f, 3.6f],
                };
                SheetSurface cloth = (along, around) => body.Skin(along, around, 0.01f + (0.01f * Math.Clamp(along - 3, 0, 1) * (1 + MathF.Sin(8 * around))));

                static float Slit(float along) => 0.2f * Math.Clamp((along - 3.2f) / 0.4f, 0, 1);
                return (tunic, cloth);
            case Kind.Banner:
                var banner = new Sheet { Rows = 12, Columns = 16, Thickness = 0.002f, Part = static _ => (0, 1), End = static across => 0.8f + (0.2f * Math.Abs((2 * across) - 1)) };
                return (banner, static (down, across) => new Vector3(0.6f * (across - 0.5f), -1.4f * down, -0.01f * down * MathF.Sin(9 * across)));
            case Kind.Bucket:
                var line = Turned.Line([(0, 0), (0.12f, 0), (0.12f, 0), (0.15f, 0.3f), (0.15f, 0.3f), (0.138f, 0.3f), (0.138f, 0.3f), (0.11f, 0.012f), (0.11f, 0.012f), (0, 0.012f)]);
                return (new Sheet { Rows = 9, Columns = 40, End = static _ => 9, Keep = [1, 2, 3, 4, 5, 6, 7, 8] }, line);
            default:
                var bowl = Turned.Line([(0.112f, 0), (0.098f, 0.07f), (0.104f, 0.15f), (0.1f, 0.21f), (0.07f, 0.262f), (0.034f, 0.281f), (0, 0.286f)]);
                var helm = new Sheet
                {
                    Rows = 16, Columns = 32, Thickness = 0.003f, End = static _ => 6, Part = static _ => (-MathF.PI, MathF.PI),
                    Openings = [new(-0.75f, 0.75f, 1.6f, 2.15f), new(-0.12f, 0.12f, AlongTo: 1.6f)],
                };
                return (helm, (along, around) => bowl(along, around) * new Vector3(1.28f, 1, 1));
        }
    }
}
