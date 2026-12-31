using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Shapes;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Helms;

/// <summary>
/// A helm of beaten metal, thin and hollow, with rolled edges, rivets, a slit for the eyes or a brim, in four Detail Levels, with one convex hull and its mass
/// (docs/design/helms.md).
/// </summary>
/// <remarks>
/// It stands upright, +Z ahead, its origin on its axis level with the wearer's eyes. It has one material, <see cref="Steel"/>, by box coordinates. The vertices carry the metal's
/// colour. A person whose look has it (<c>HumanLook.Helm</c>) has nothing under it; the game draws it where <see cref="HelmRecipe.On"/> says. The collider and the mass are Gameplay Output.
/// </remarks>
[Deterministic]
public sealed class HelmGenerator : Generator<HelmRecipe, MeshBundle>
{
    /// <summary>The size of one tile of <see cref="Steel"/>, in metres.</summary>
    public const float TileMetres = 0.3f;

    // Kilograms per cubic metre of iron.
    private const double Density = 7_800;

    /// <summary>The most triangles of a helm's Detail Levels.</summary>
    public static DetailBudgets Budgets => new(9_000, 3_400, 1_700, 480);

    // What a brim adds to them.
    private const int BrimRows = 2;

    // The fewest corners of a rivet's head.
    private const int LeastRivet = 4;

    // How many rows of holes to breathe through there are.
    private const int BreathRows = 3;

    /// <inheritdoc/>
    public override string Id => "helm";

    /// <inheritdoc/>
    public override int Version => 1;

    // Each level's rows from the rim to the crown, columns all round, and corners of a rolled edge; without edges, rivets and slots where those have none.
    private static readonly (int Rows, int Columns, int Sides, int Rivet)[] Grids = [(24, 60, 6, 7), (15, 38, 4, 6), (10, 26, 3, 4), (6, 14, 0, 0)];

    /// <summary>The map of beaten metal: fine scratches, duller patches and pits. Grey, so the metal's own colour comes from the vertices.</summary>
    /// <param name="seed">Picks its pattern.</param>
    /// <param name="size">Texels along a side, a power of two.</param>
    public static MaterialRecipe Steel(Seed seed, int size) => MaterialRecipe.From(MaterialTemplate.Metal, seed, size);

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public override MeshBundle Generate(in HelmRecipe recipe, in GenContext context)
    {
        recipe.Validate();
        var (helm, form) = (recipe, new HelmForm(recipe));
        var paint = new Paint(recipe);
        var levels = new DetailLevel[MeshBundle.LevelCount];
        var physics = PhysicsOf(helm, form, context);
        var mesh = MeshDraft.Take(context.Scratch, 4 * Budgets.Of(0), 6 * Budgets.Of(0));
        var least = float.MaxValue;
        for (var n = 0; n < levels.Length; n++)
        {
            mesh.Clear();
            var (rows, columns, sides, rivet) = Grids[n];
            Shell(helm, form, paint, ref mesh, n);
            if (sides > 0 && helm.Edge > 0)
            {
                Edges(helm, form, paint, ref mesh, columns, sides);
            }

            // As round as the budget has room for, and none where many would be too coarse.
            while (rivet >= LeastRivet && mesh.Triangles + (helm.Rivets * TrianglesOf(rivet)) > Budgets.Of(n))
            {
                rivet--;
            }

            if (rivet >= LeastRivet)
            {
                Rivets(helm, form, paint, ref mesh, rivet);
            }

            // As far as the straight pieces of its columns lie off the round, those that openings hold in front left out.
            var held = helm.Slit is null ? 0 : n < 2 && form.Gap <= 0.002 ? 4 + (4 * helm.Breaths) : 6;
            var free = Math.Max(columns - held, 6);
            var error = 0.5f * helm.Depth * (float)(1 - DetMath.Cos(Math.PI / free));
            levels[n] = mesh.ToDetailLevel(error);
            if (n > 0)
            {
                // Where the next one is little more than half a pixel off at 1080p: a smooth thing against the sky shows its corners.
                least = Math.Min(least, 0.6f / (Math.Max(error / levels[0].Sphere.W / 2, 1e-4f) * 1080));
                levels[n - 1] = levels[n - 1].WithSwitchScreenHeight(least);
            }

            context.ThrowIfCancelled();
        }

        return MeshBundle.Create(levels, Budgets, physics).WithBoxUvs(TileMetres);
    }

    // Of the metal alone, without edges and rivets, which weigh little.
    private static PhysicsDescription PhysicsOf(in HelmRecipe helm, HelmForm form, in GenContext context)
    {
        var sheet = SheetOf(helm, form, 1);
        var mesh = MeshDraft.Take(context.Scratch, sheet.MaxVertices, 3 * sheet.MaxTriangles);
        mesh.Lay(sheet, form.At);
        return SolidMesh.Physics(mesh, Density, context.Scratch);
    }

    private static Sheet SheetOf(in HelmRecipe helm, HelmForm form, int level)
    {
        var (rows, columns, _, _) = Grids[level];
        var start = helm.Brim > 0 ? -1f : 0f;
        return new Sheet
        {
            Rows = rows + (helm.Brim > 0 ? BrimRows : 0), Columns = columns, Thickness = helm.Thickness, Part = static _ => (-MathF.PI, MathF.PI), Start = _ => start, End = static _ => 2,
            Keep = helm.Brim > 0 ? [-0.25f, 0] : [], Openings = OpeningsOf(helm, form, level),
        };
    }

    private static ImmutableArray<SheetOpening> OpeningsOf(in HelmRecipe helm, HelmForm form, int level)
    {
        if (helm.Slit is not { } slit)
        {
            return [];
        }

        var openings = ImmutableArray.CreateBuilder<SheetOpening>();
        // An open face has no bridge either.
        var gap = form.Gap;
        foreach (var (from, to) in Halves(gap > 0.002 ? slit with { Bridge = 0 } : slit))
        {
            openings.Add(new SheetOpening(form.Around(from, 1), form.Around(to, 1), form.Along(-slit.Height / 2), form.Along(slit.Height / 2)));
        }

        if (gap > 0.002)
        {
            // From the slit down through the rim.
            openings.Add(new SheetOpening(form.Around(-gap, 1), form.Around(gap, 1), AlongTo: form.Along(-slit.Height / 2)));
        }
        else if (level < 2)
        {
            // Beside the mouth, in rows of their own; from two steps off a square hole of 4 mm is a round one.
            const float Hole = 0.0042f;
            for (var row = 0; row < BreathRows; row++)
            {
                var at = -((0.44f + (0.105f * row)) * helm.Below);
                for (var i = 0; i < helm.Breaths; i++)
                {
                    foreach (var side in (ReadOnlySpan<int>)[-1, 1])
                    {
                        var middle = side * (0.018f + (0.0115f * i));
                        openings.Add(new SheetOpening(form.Around(middle - (Hole / 2), 0.5), form.Around(middle + (Hole / 2), 0.5), form.Along(at - (Hole / 2)), form.Along(at + (Hole / 2))));
                    }
                }
            }
        }

        return openings.ToImmutable();
    }

    // The slit from side to side, in two where a bridge parts it.
    private static ReadOnlySpan<(float From, float To)> Halves(in HelmSlit slit) => slit.Bridge > 0
        ? new[] { (-slit.Width / 2, -slit.Bridge / 2), (slit.Bridge / 2, slit.Width / 2) }
        : new[] { (-slit.Width / 2, slit.Width / 2) };

    private static void Shell(in HelmRecipe helm, HelmForm form, Paint paint, ref MeshDraft mesh, int level)
    {
        var sheet = SheetOf(helm, form, level);
        var spots = new SheetSpot[sheet.MaxVertices];
        var first = mesh.Lay(sheet, form.At, spots);
        for (var v = first; v < mesh.VertexCount; v++)
        {
            ref var vertex = ref mesh.Vertices[v];
            vertex = vertex with { Color = paint.Of(vertex.Position, spots[v - first].Side == SheetSide.Inner ? Paint.Inside : 1), TexCoord1 = default };
        }
    }

    // A roll along the outer edge and one round each opening for the eyes.
    private static void Edges(in HelmRecipe helm, HelmForm form, Paint paint, ref MeshDraft mesh, int columns, int sides)
    {
        var start = helm.Brim > 0 ? -1f : 0f;
        var gap = form.Gap;
        if (gap <= 0.002)
        {
            var rim = new Vector3[columns];
            for (var i = 0; i < columns; i++)
            {
                rim[i] = form.At(start, (float)(((double)i / columns * 2 * Math.PI) - Math.PI));
            }

            Roll(ref mesh, rim, helm.Edge, sides, paint);
        }

        if (helm.Slit is not { } slit)
        {
            return;
        }

        var (high, low, along) = (form.Along(slit.Height / 2), form.Along(-slit.Height / 2), Math.Max(columns / 8, 2));
        var path = new List<Vector3>();
        if (gap > 0.002)
        {
            // One roll all round: along the rim, up the gap, round the slit and down again.
            var (inner, outer) = (form.Around(gap, 1), form.Around(slit.Width / 2, 1));
            Row(0, inner, (float)(2 * Math.PI) - inner, columns);
            Column(-inner, 0, low, along);
            Row(low, -inner, -outer, 2);
            Column(-outer, low, high, 1);
            Row(high, -outer, outer, along * 2);
            Column(outer, high, low, 1);
            Row(low, outer, inner, 2);
            Column(inner, low, 0, along);
            Roll(ref mesh, [.. path], helm.Edge, sides, paint);
            return;
        }

        foreach (var (from, to) in Halves(slit))
        {
            path.Clear();
            var (a, b) = (form.Around(from, 1), form.Around(to, 1));
            Row(low, a, b, along);
            Column(b, low, high, 1);
            Row(high, b, a, along);
            Column(a, high, low, 1);
            Roll(ref mesh, [.. path], 0.5f * helm.Edge, sides, paint);
        }

        // Each without its last point, which is the next one's first.
        void Row(float at, float start, float end, int steps)
        {
            for (var i = 0; i < steps; i++)
            {
                path.Add(form.At(at, start + ((end - start) * i / steps)));
            }
        }

        void Column(float around, float start, float end, int steps)
        {
            for (var i = 0; i < steps; i++)
            {
                path.Add(form.At(start + ((end - start) * i / steps), around));
            }
        }
    }

    // A closed tube along a closed path.
    private static void Roll(ref MeshDraft mesh, scoped ReadOnlySpan<Vector3> path, float radius, int sides, Paint paint)
    {
        var first = mesh.VertexCount;
        for (var i = 0; i < path.Length; i++)
        {
            var (before, at, after) = (path[(i + path.Length - 1) % path.Length], path[i], path[(i + 1) % path.Length]);
            var (came, goes) = (Unit(at - before), Unit(after - at));
            var way = Unit(came + goes);

            // Off the helm's axis, square to the path; at a corner as much wider as keeps the tube as thick.
            var away = new Vector3(at.X, 0, at.Z);
            away = Unit(away - (way * Vector3.Dot(away, way)));
            var side = Vector3.Cross(way, away);
            var wide = 1 / Math.Max(MathF.Sqrt((1 + Vector3.Dot(came, goes)) / 2), 0.6f);
            for (var k = 0; k < sides; k++)
            {
                var angle = 2 * Math.PI * k / sides;
                var (c, s) = ((float)DetMath.Cos(angle), (float)DetMath.Sin(angle));
                var normal = (away * c) + (side * s);
                var place = at + (radius * ((away * c) + (side * (s * wide))));
                mesh.AddVertex(new MeshFileVertex { Position = place, Normal = normal, Color = paint.Of(place, k == 0 ? 1.05f : 0.85f) });
            }
        }

        for (var i = 0; i < path.Length; i++)
        {
            for (var k = 0; k < sides; k++)
            {
                var (a, b) = (first + (i * sides) + k, first + (i * sides) + ((k + 1) % sides));
                var next = ((i + 1) % path.Length * sides) - (i * sides);
                mesh.AddTriangle(a, b, a + next);
                mesh.AddTriangle(b, b + next, a + next);
            }
        }
    }

    private const int RivetRows = 4;

    // Both ends of its line are points.
    private static int TrianglesOf(int rivet) => rivet * ((2 * RivetRows) - 2);

    // Flat heads in a row round the brow, lower behind than in front.
    private static void Rivets(in HelmRecipe helm, HelmForm form, Paint paint, ref MeshDraft mesh, int columns)
    {
        const float Radius = 0.0052f;
        var head = Turned.Line([(0, -0.0006f), (Radius, -0.0006f), (Radius, -0.0006f), (0.8f * Radius, 0.0018f), (0, 0.0026f)]);
        var sheet = new Sheet { Rows = RivetRows, Columns = columns, End = static _ => 4, Keep = [1] };
        for (var i = 0; i < helm.Rivets; i++)
        {
            var around = (float)(2 * Math.PI * (i + 0.5) / helm.Rivets);
            var along = helm.Slit is null ? 0.6f : 1.04f - (0.12f * (float)(1 - DetMath.Cos(around)));
            var at = form.At(along, around);
            var up = Unit(form.At(along + 0.02f, around) - form.At(along - 0.02f, around));
            var round = form.At(along, around + 0.02f) - form.At(along, around - 0.02f);
            var out_ = Unit(Vector3.Cross(round, up));
            var side = Vector3.Cross(up, out_);
            var first = mesh.Lay(sheet, (a, r) =>
            {
                var p = head(a, r);
                return at + (side * p.Z) + (out_ * p.Y) + (up * p.X);
            });
            for (var v = first; v < mesh.VertexCount; v++)
            {
                ref var vertex = ref mesh.Vertices[v];
                vertex = vertex with { Color = paint.Of(vertex.Position, Vector3.Dot(vertex.Position - at, out_) > 0.0012f ? 1.1f : 0.55f), TexCoord1 = default };
            }
        }
    }

    private static Vector3 Unit(Vector3 v)
    {
        var length = MathF.Sqrt(Vector3.Dot(v, v));
        return length > 1e-12f ? v / length : Vector3.UnitY;
    }

    // Its colours: the metal's own, darker where it is stained.
    [VisualOutput]
    private sealed class Paint(HelmRecipe helm)
    {
        // How much of the light is left inside, where hardly any comes in.
        public const float Inside = 0.1f;

        private readonly Fbm _stains = new(helm.Seed.Derive("stains"), octaves: 4, frequency: 14, amplitude: 1);

        public uint Of(Vector3 at, float light)
        {
            var stain = Math.Clamp(0.5f + (1.6f * (float)_stains.Sample(new double3(at.X, at.Y, at.Z))), 0, 1) * helm.Stained;
            var c = Vector3.Clamp(helm.Metal * new Vector3(1 - (0.45f * stain), 1 - (0.5f * stain), 1 - (0.58f * stain)) * light, Vector3.Zero, Vector3.One) * 255;
            return (uint)(c.X + 0.5f) | ((uint)(c.Y + 0.5f) << 8) | ((uint)(c.Z + 0.5f) << 16) | 0xFF000000;
        }
    }
}
