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

namespace CaelithasEngine.Procedural.Staffs;

/// <summary>
/// A long shaft with a head, a shoe and a wrap, each if it has one, in four Detail Levels, with one convex hull and its mass (docs/design/staffs.md).
/// </summary>
/// <remarks>
/// It stands on its foot, its origin, along +Y; a blade's edges look to ±X. The material slots are <see cref="Metal"/> and <see cref="Wood"/>, by box coordinates, with grey maps: the vertices
/// carry the colours. One it has no use for is left out. The collider and the mass are Gameplay Output.
/// </remarks>
[Deterministic]
public sealed class StaffGenerator : Generator<StaffRecipe, MeshBundle>
{
    /// <summary>The material slot of the head, lugs, nails and shoe.</summary>
    public const uint Metal = 0;

    /// <summary>The material slot of the shaft, of a wooden head and of the wrap. The grain runs up, and the map should be faint, such as <see cref="Textures.MaterialTemplate.WornWood"/>: then leather goes with it, and saves a draw.</summary>
    public const uint Wood = 1;

    // The wrap, for its colour and weight.
    private const uint Leather = 2;

    /// <summary>The size of one tile of its materials, in metres.</summary>
    public const float TileMetres = 0.3f;

    // Kilograms per cubic metre: iron, dry ash, leather.
    private static ReadOnlySpan<double> Densities => [7_800, 680, 900];

    // How far a socket and a shoe stand off the wood, and a wrap, in metres.
    private const float Sleeve = 0.0022f;
    private const float WrapThickness = 0.0024f;

    private const int NailsInRow = 4;
    private const float Nail = 0.0048f;

    // The fewest corners of a nail's head.
    private const int LeastNail = 4;

    // Each level's rows along the shaft, corners round it, steps between two points of a blade, most points of a blade, and corners of a nail.
    private static readonly (int Rows, int Columns, int Steps, int Points, int Nail)[] Grids = [(18, 14, 5, int.MaxValue, 7), (12, 9, 2, int.MaxValue, 4), (8, 6, 1, 9, 0), (6, 4, 1, 6, 0)];

    /// <summary>The most triangles of a staff's Detail Levels.</summary>
    public static DetailBudgets Budgets => new(4_000, 1_500, 600, 300);

    /// <inheritdoc/>
    public override string Id => "staff";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public override MeshBundle Generate(in StaffRecipe recipe, in GenContext context)
    {
        recipe.Validate();
        var form = new Form(recipe);
        var paint = new Paint(recipe);
        var physics = PhysicsOf(form, context);
        var levels = new DetailLevel[MeshBundle.LevelCount];
        var mesh = MeshDraft.Take(context.Scratch, 4 * Budgets.Of(0), 6 * Budgets.Of(0));
        var least = float.MaxValue;
        for (var n = 0; n < levels.Length; n++)
        {
            mesh.Clear();

            // Metal last, as the nails go on in its part with what the budget has left. The wrap goes on in the wood's.
            foreach (var slot in (ReadOnlySpan<uint>)[Wood, Leather, Metal])
            {
                if (!form.Has(slot))
                {
                    continue;
                }

                if (slot != Leather)
                {
                    mesh.StartPart(slot);
                }

                var first = mesh.VertexCount;
                form.Lay(slot, ref mesh, n);
                for (var v = first; v < mesh.VertexCount; v++)
                {
                    ref var vertex = ref mesh.Vertices[v];
                    vertex = vertex with { Color = paint.Of(slot, vertex.Position, form), TexCoord1 = default };
                }
            }

            var nail = Grids[n].Nail;
            if (nail >= LeastNail && recipe.Wrap is { Nails: > 0 } wrap)
            {
                // As round as the budget has room for.
                while (nail >= LeastNail && mesh.Triangles + (wrap.Nails * NailsInRow * Stud.TrianglesOf(nail)) > Budgets.Of(n))
                {
                    nail--;
                }

                if (nail >= LeastNail)
                {
                    if (!form.Has(Metal))
                    {
                        mesh.StartPart(Metal);
                    }

                    form.Nails(ref mesh, wrap, nail, paint);
                }
            }

            var error = Math.Max(recipe.Radius, recipe.TopRadius) * (float)(1 - DetMath.Cos(Math.PI / Grids[n].Columns));
            levels[n] = mesh.ToDetailLevel(error);
            if (n > 0)
            {
                // Where the next one is little more than half a pixel off at 1080p.
                least = Math.Min(least, 0.6f / (Math.Max(error / levels[0].Sphere.W / 2, 1e-4f) * 1080));
                levels[n - 1] = levels[n - 1].WithSwitchScreenHeight(least);
            }

            context.ThrowIfCancelled();
        }

        return MeshBundle.Create(levels, Budgets, physics).WithBoxUvs(TileMetres);
    }

    // Wood inside a socket and a shoe counts with them, which makes up for the nails.
    private static PhysicsDescription PhysicsOf(Form form, in GenContext context)
    {
        var whole = MeshDraft.Take(context.Scratch, 2 * Budgets.Of(0), 3 * Budgets.Of(0));
        var part = MeshDraft.Take(context.Scratch, 2 * Budgets.Of(0), 3 * Budgets.Of(0));
        var (mass, moment) = (0.0, Vector3.Zero);
        foreach (var slot in (ReadOnlySpan<uint>)[Metal, Wood, Leather])
        {
            if (form.Has(slot))
            {
                part.Clear();
                part.StartPart(slot);
                form.Lay(slot, ref part, 1);
                var (volume, centre) = SurfaceMesher.Volume(part);

                // A sleeve is hollow, and the wood in it is laid as well.
                var weighs = Math.Max((volume - form.Filled(slot)) * Densities[(int)slot], 0);
                (mass, moment) = (mass + weighs, moment + (centre * (float)weighs));
                whole.Append(part, MeshTransform.Identity);
            }
        }

        var hull = SolidMesh.Physics(whole, 1, context.Scratch).Hulls[0];
        return new PhysicsDescription((float)mass, moment / (float)mass, hulls: [hull]);
    }

    // Where everything of a staff lies.
    private sealed class Form
    {
        private readonly StaffRecipe _staff;
        private readonly float _headAt;
        private readonly float _top;
        private readonly (float X, float Z) _bow;
        private readonly (float X, float Z) _wave;

        public Form(StaffRecipe staff)
        {
            (_staff, _headAt, _top) = (staff, staff.Length - (staff.Head?.Length ?? 0), staff.ShaftTop);
            var random = staff.Seed.Derive("crook");
            _bow = Way(random.Derive("bow"), 0.8f * staff.Crook);
            _wave = Way(random.Derive("wave"), 0.35f * staff.Crook);

            static (float X, float Z) Way(Seed seed, float length)
            {
                var angle = 2 * Math.PI * seed.ToUnitDouble();
                return ((float)(length * DetMath.Cos(angle)), (float)(length * DetMath.Sin(angle)));
            }
        }

        private bool HasIron => _staff.Head is { IsWood: false };

        public bool Has(uint slot) => slot switch
        {
            Metal => HasIron || _staff.Shoe > 0,
            Wood => true,
            _ => _staff.Wrap is not null,
        };

        // Of a slot's volume what is wood already.
        public double Filled(uint slot)
        {
            var (shaft, top) = (Math.PI * _staff.Radius * _staff.Radius, Math.PI * _staff.TopRadius * _staff.TopRadius);
            return slot switch
            {
                Metal => (_staff.Shoe > 0 ? 0.6 * _staff.Shoe * shaft : 0) + (HasIron ? Math.Max(_top - _headAt, 0) * top : 0),
                Leather when _staff.Wrap is { } wrap => (wrap.To - wrap.From) * Math.PI * RadiusAt((wrap.From + wrap.To) / 2) * RadiusAt((wrap.From + wrap.To) / 2),
                _ => 0,
            };
        }

        // The shaft's middle at a height: a bow and a wave in it, both ends in line.
        public Vector3 Middle(float height)
        {
            var part = Math.Clamp(height / _headAt, 0, 1);
            var (bow, wave) = ((float)DetMath.Sin(Math.PI * part), (float)DetMath.Sin(2 * Math.PI * part));
            return new Vector3((_bow.X * bow) + (_wave.X * wave), 0, (_bow.Z * bow) + (_wave.Z * wave));
        }

        public float RadiusAt(float height) => _staff.Radius + ((_staff.TopRadius - _staff.Radius) * Math.Clamp(height / _top, 0, 1));

        public bool IsShoe(float height) => height <= _staff.Shoe;

        // How bright iron is at a place: a blade's edges are ground, its middle and what is under it is as it was forged.
        public float Ground(Vector3 at) => _staff.Head is { IsWood: false } head && at.Y > _headAt + head.Socket
            ? 1.35f - (0.8f * Math.Clamp(Math.Abs(at.Z) / (0.5f * head.Thickness), 0, 1))
            : 0.75f;

        public void Lay(uint slot, ref MeshDraft mesh, int level)
        {
            var (rows, columns, _, _, _) = Grids[level];
            switch (slot)
            {
                case Metal:
                    if (_staff.Shoe > 0)
                    {
                        // A blunt point under the wood, which begins in it.
                        var (shoe, r) = (_staff.Shoe, RadiusAt(_staff.Shoe) + Sleeve);
                        Turn(ref mesh, [(0, 0), (0.45f * r, 0.002f), (0.45f * r, 0.002f), (0.9f * r, 0.4f * shoe), (r, shoe), (r, shoe), (0, shoe)], rows / 3, columns);
                    }

                    if (HasIron)
                    {
                        HeadOf(_staff.Head!.Value, ref mesh, level);
                    }

                    break;

                case Wood:
                    // From inside the shoe, if there is one, up into the head. Straight between: a line that flows from a short stretch into so long a one swings out.
                    var (foot, end, last) = (0.4f * _staff.Shoe, _top, 0.6f * _staff.TopRadius);
                    var under = _staff.Shoe > 0 ? 0.8f * _staff.Radius : _staff.Radius;
                    var (sole, neck) = ((RadiusAt(_staff.Shoe + 0.01f), _staff.Shoe + 0.01f), (_staff.TopRadius, end - last));
                    Turn(ref mesh, [(0, foot), (under, foot), (under, foot), sole, sole, neck, neck, (0.75f * _staff.TopRadius, end - (0.3f * last)), (0, end)], rows, columns);
                    if (_staff.Head is { IsWood: true } blade)
                    {
                        HeadOf(blade, ref mesh, level);
                    }

                    break;

                default:
                    var wrap = _staff.Wrap!.Value;
                    var (low, high) = (RadiusAt(wrap.From) + WrapThickness, RadiusAt(wrap.To) + WrapThickness);
                    Turn(ref mesh, [(0, wrap.From), (low, wrap.From), (low, wrap.From), (high, wrap.To), (high, wrap.To), (0, wrap.To)], rows / 2, columns);
                    break;
            }
        }

        public void Nails(ref MeshDraft mesh, in StaffWrap wrap, int columns, Paint paint)
        {
            for (var row = 0; row < wrap.Nails; row++)
            {
                var height = wrap.From + ((wrap.To - wrap.From) * (row + 0.5f) / wrap.Nails);
                for (var i = 0; i < NailsInRow; i++)
                {
                    // Every second row between those of the last.
                    var angle = 2 * Math.PI * (i + (0.5 * (row & 1))) / NailsInRow;
                    var away = new Vector3((float)DetMath.Cos(angle), 0, (float)DetMath.Sin(angle));
                    var at = Middle(height) + new Vector3(0, height, 0) + (away * (RadiusAt(height) + WrapThickness));
                    var first = Stud.Lay(ref mesh, at, away, Vector3.UnitY, Nail, columns);
                    for (var v = first; v < mesh.VertexCount; v++)
                    {
                        ref var vertex = ref mesh.Vertices[v];
                        vertex = vertex with { Color = paint.Iron(_staff.ShoeMetal, vertex.Position, Vector3.Dot(vertex.Position - at, away) > 0.25f * Nail ? 1.1f : 0.5f), TexCoord1 = default };
                    }
                }
            }
        }

        // A line turned round the shaft's middle; both ends of it lie on the middle, so it is closed. A point given twice is a corner.
        private void Turn(ref MeshDraft mesh, scoped ReadOnlySpan<(float Radius, float Height)> points, int rows, int columns)
        {
            var line = Turned.Line(points);
            var keep = ImmutableArray.CreateBuilder<float>();
            for (var i = 1; i < points.Length - 1; i++)
            {
                keep.Add(i);
            }

            var last = points.Length - 1;
            mesh.Lay(new Sheet { Rows = Math.Max(rows, last), Columns = columns, End = _ => last, Keep = keep.ToImmutable() }, (along, around) =>
            {
                var at = line(along, around);
                return at + Middle(at.Y);
            });
        }

        private void HeadOf(in StaffHead head, ref MeshDraft mesh, int level)
        {
            var (rows, columns, steps, most, _) = Grids[level];
            if (head.Socket > 0)
            {
                // It narrows from the shaft's width into the blade, where it ends as a rib.
                var (mouth, neck, rib) = (_staff.TopRadius + Sleeve, Math.Max(0.62f * _staff.TopRadius, 0.6f * head.Thickness), 0.58f * head.Thickness);
                var end = Math.Min(head.Socket + (5 * head.Thickness), 0.95f * head.Length);
                Turn(ref mesh, [(0, _headAt), (mouth, _headAt), (mouth, _headAt), (0.95f * mouth, _headAt + (0.4f * head.Socket)), (neck, _headAt + (0.85f * head.Socket)), (rib, _headAt + head.Socket), (0, _headAt + end)], rows / 2, columns);
            }

            Blade(head, Coarser(head.Blade, most), steps, ref mesh);
            if (head.Lugs is { } lugs)
            {
                foreach (var side in (ReadOnlySpan<int>)[1, -1])
                {
                    Lug(lugs, side, 0.7f * head.Thickness, ref mesh);
                }
            }
        }

        // Its outline with no more points than that: those go first without which it changes least.
        private static ImmutableArray<StaffPoint> Coarser(ImmutableArray<StaffPoint> blade, int most)
        {
            while (blade.Length > most)
            {
                var (least, at) = (float.MaxValue, 1);
                for (var i = 1; i < blade.Length - 1; i++)
                {
                    var (a, b, c) = (blade[i - 1], blade[i], blade[i + 1]);
                    var part = (b.At - a.At) / (c.At - a.At);
                    var off = (Math.Abs(a.Left + ((c.Left - a.Left) * part) - b.Left) + Math.Abs(a.Right + ((c.Right - a.Right) * part) - b.Right)) * (c.At - a.At);
                    (least, at) = off < least ? (off, i) : (least, at);
                }

                blade = blade.RemoveAt(at);
            }

            return blade;
        }

        // Rows of corners up the outline: two edges, and between them a ridge or a flat on either face. Every face has vertices of its own, so ridge and edges are sharp.
        private void Blade(in StaffHead head, ImmutableArray<StaffPoint> points, int steps, ref MeshDraft mesh)
        {
            var flat = 1 - head.Ridge;
            var profile = flat < 0.05f ? (ReadOnlySpan<(float X, float Z)>)[(1, 0), (0, -1), (-1, 0), (0, 1)] : [(1, 0), (flat, -1), (-flat, -1), (-1, 0), (-flat, 1), (flat, 1)];
            var (corners, segments) = (profile.Length, points.Length - 1);
            var count = (segments * steps) + 1;
            var (from, to) = (points[0].At, points[^1].At);
            var places = new Vector3[count * corners];
            for (var j = 0; j < count; j++)
            {
                var segment = Math.Min(j / steps, segments - 1);
                var s = (j - (segment * steps)) / (float)steps;
                var at = points[segment].At + ((points[segment + 1].At - points[segment].At) * s);
                var part = (at - from) / (to - from);
                var left = Math.Max(Flow(points, segment, s, static point => point.Left), 0.0005f);
                var right = Math.Max(Flow(points, segment, s, static point => point.Right), 0.0005f);

                // Thinner towards the tip, and pointed there.
                var half = 0.5f * head.Thickness * (1 - (0.5f * part * part)) * Math.Min(1, 0.1f + (12 * (1 - part)));
                for (var k = 0; k < corners; k++)
                {
                    var (x, z) = profile[k];
                    places[(j * corners) + k] = new Vector3(x * (x > 0 ? left : right), _headAt + at, z * half);
                }
            }

            for (var k = 0; k < corners; k++)
            {
                var first = mesh.VertexCount;
                var next = (k + 1) % corners;
                for (var j = 0; j < count; j++)
                {
                    var (below, above) = (Math.Max(j - 1, 0), Math.Min(j + 1, count - 1));
                    var (a, b) = (places[(j * corners) + k], places[(j * corners) + next]);
                    var up = places[(above * corners) + k] + places[(above * corners) + next] - places[(below * corners) + k] - places[(below * corners) + next];
                    var normal = Unit(Vector3.Cross(b - a, up));
                    mesh.AddVertex(new MeshFileVertex { Position = a, Normal = normal });
                    mesh.AddVertex(new MeshFileVertex { Position = b, Normal = normal });
                    if (j > 0)
                    {
                        var v = first + (2 * j);
                        mesh.AddTriangle(v - 2, v - 1, v + 1);
                        mesh.AddTriangle(v - 2, v + 1, v);
                    }
                }
            }

            Cap(places.AsSpan(0, corners), -Vector3.UnitY, ref mesh);
            Cap(places.AsSpan((count - 1) * corners), Vector3.UnitY, ref mesh);
        }

        // Flat ends, however narrow.
        private static void Cap(scoped ReadOnlySpan<Vector3> corners, Vector3 way, ref MeshDraft mesh)
        {
            var first = mesh.VertexCount;
            foreach (var corner in corners)
            {
                mesh.AddVertex(new MeshFileVertex { Position = corner, Normal = way });
            }

            for (var k = 1; k + 1 < corners.Length; k++)
            {
                if (way.Y > 0)
                {
                    mesh.AddTriangle(first, first + k, first + k + 1);
                }
                else
                {
                    mesh.AddTriangle(first, first + k + 1, first + k);
                }
            }
        }

        // The width between two points of the outline: evenly curved, and never wider or narrower than both.
        private static float Flow(ImmutableArray<StaffPoint> points, int segment, float s, Func<StaffPoint, float> width)
        {
            var (a, b) = (points[segment], points[segment + 1]);
            var length = b.At - a.At;
            var (from, to) = (width(a), width(b));
            var (m, n) = (Slope(segment), Slope(segment + 1));
            var (s2, s3) = (s * s, s * s * s);
            return (((2 * s3) - (3 * s2) + 1) * from) + ((s3 - (2 * s2) + s) * length * m) + (((3 * s2) - (2 * s3)) * to) + ((s3 - s2) * length * n);

            float Slope(int i)
            {
                if (i == 0 || i == points.Length - 1)
                {
                    return i == 0 ? Rise(0) : Rise(i - 1);
                }

                var (before, after) = (Rise(i - 1), Rise(i));
                return before * after <= 0 ? 0 : 2 * before * after / (before + after);
            }

            float Rise(int i) => (width(points[i + 1]) - width(points[i])) / (points[i + 1].At - points[i].At);
        }

        // A plate from inside the socket out to its tip, thinner there.
        private void Lug(in StaffLugs lugs, int side, float thickness, ref MeshDraft mesh)
        {
            var (root, tip) = (0.3f * _staff.TopRadius, lugs.Reach);
            var (y, z) = (_headAt + lugs.At, thickness / 2);
            Span<Vector3> inner = [new(root, y - (lugs.Width / 2), z), new(root, y + (lugs.Width / 2), z), new(root, y + (lugs.Width / 2), -z), new(root, y - (lugs.Width / 2), -z)];
            Span<Vector3> outer = [new(tip, y + lugs.Rise - (lugs.TipWidth / 2), 0.7f * z), new(tip, y + lugs.Rise + (lugs.TipWidth / 2), 0.7f * z), new(tip, y + lugs.Rise + (lugs.TipWidth / 2), -0.7f * z), new(tip, y + lugs.Rise - (lugs.TipWidth / 2), -0.7f * z)];
            if (side < 0)
            {
                for (var i = 0; i < 4; i++)
                {
                    (inner[i].X, outer[i].X) = (-inner[i].X, -outer[i].X);
                }
            }

            for (var i = 0; i < 4; i++)
            {
                var next = (i + 1) % 4;
                Quad(inner[i], outer[i], outer[next], inner[next], side > 0, ref mesh);
            }

            Quad(outer[0], outer[3], outer[2], outer[1], side > 0, ref mesh);
            Quad(inner[0], inner[1], inner[2], inner[3], side > 0, ref mesh);
        }

        private static void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool isRight, ref MeshDraft mesh)
        {
            (b, d) = isRight ? (b, d) : (d, b);
            var normal = Unit(Vector3.Cross(b - a, c - a));
            var first = mesh.VertexCount;
            foreach (var corner in (ReadOnlySpan<Vector3>)[a, b, c, d])
            {
                mesh.AddVertex(new MeshFileVertex { Position = corner, Normal = normal });
            }

            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }

        private static Vector3 Unit(Vector3 v)
        {
            var length = MathF.Sqrt(Vector3.Dot(v, v));
            return length > 1e-12f ? v / length : Vector3.UnitY;
        }
    }

    // Its colours: wood in long streaks, darker where the ground wets it; iron darker where it is stained.
    [VisualOutput]
    private sealed class Paint(StaffRecipe staff)
    {
        private readonly Fbm _streaks = new(staff.Seed.Derive("streaks"), octaves: 3, frequency: 1, amplitude: 1);
        private readonly Fbm _stains = new(staff.Seed.Derive("stains"), octaves: 4, frequency: 16, amplitude: 1);

        public uint Of(uint slot, Vector3 at, Form form) => slot switch
        {
            Metal => Iron(form.IsShoe(at.Y) ? staff.ShoeMetal : staff.Head?.Metal ?? staff.ShoeMetal, at, form.Ground(at)),
            Wood => Pack(staff.Wood * (1 + (0.35f * (float)_streaks.Sample(new double3(at.X * 60, at.Y * 2.5, at.Z * 60)))) * (0.6f + (0.4f * Math.Clamp(at.Y / 0.35f, 0, 1)))),
            _ => Pack(staff.Wrap!.Value.Colour * (1 + (0.3f * (float)_stains.Sample(new double3(at.X, at.Y, at.Z))))),
        };

        public uint Iron(Vector3 metal, Vector3 at, float light)
        {
            var stain = 0.5f * Math.Clamp(0.5f + (1.6f * (float)_stains.Sample(new double3(at.X, at.Y, at.Z))), 0, 1);
            return Pack(metal * new Vector3(1 - (0.45f * stain), 1 - (0.5f * stain), 1 - (0.58f * stain)) * light);
        }

        private static uint Pack(Vector3 colour)
        {
            var c = Vector3.Clamp(colour, Vector3.Zero, Vector3.One) * 255;
            return (uint)(c.X + 0.5f) | ((uint)(c.Y + 0.5f) << 8) | ((uint)(c.Z + 0.5f) << 16) | 0xFF000000;
        }
    }
}
