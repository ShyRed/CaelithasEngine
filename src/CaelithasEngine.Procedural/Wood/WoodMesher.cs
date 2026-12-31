using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Wood;

// Draws a WoodRecipe: grids of points for the bark, the split faces and the two ends, each level coarser by rule. Neighbouring grids
// share their edges' points, so every level is closed. Only looks, so in float maths.
[VisualOutput]
internal static class WoodMesher
{
    private const int MaxRings = 60;
    private const int MaxColumns = 32;

    // How far the brown reaches before the black, and how ragged the black's edge is, in metres.
    private const float Scorched = 0.045f;
    private const float Ragged = 0.03f;

    private static readonly DetailBudgets Budgets = new(3_200, 1_200, 380, 140);

    // Columns of bark all round, columns of a split face, and the rings kept, one of so many.
    private static ReadOnlySpan<int> Around => [20, 12, 8, 5];

    private static ReadOnlySpan<int> Across => [4, 2, 1, 1];

    private static ReadOnlySpan<int> Every => [1, 2, 6, 100];

    // How thick it shows, as a share of the picture's height, where the next level takes over: there its fewer corners lie at most
    // six tenths of a pixel off the round, at 1080 lines.
    private static ReadOnlySpan<float> Switches => [0.033f, 0.0145f, 0.0058f, 0];

    private enum Face
    {
        Bark, Split, From, To,
    }

    public static MeshBundle Build(in WoodRecipe recipe, PhysicsDescription physics, in GenContext context)
    {
        var levels = new DetailLevel[MeshBundle.LevelCount];
        Span<float> rings = stackalloc float[MaxRings];
        var points = context.Scratch.Take<Point>(MaxRings * MaxColumns);
        var made = context.Scratch.Take<int>(MaxRings * MaxColumns);
        for (var level = 0; level < levels.Length; level++)
        {
            context.ThrowIfCancelled();
            var mesh = MeshDraft.Take(context.Scratch, 4 * Budgets.Of(0), 3 * Budgets.Of(0));
            Draw(ref mesh, recipe, level, rings, points, made);
            var error = (float)recipe.Thickness * 0.5f * (1 - MathF.Cos(MathF.PI / Around[level]));

            // The renderer goes by its whole length.
            var slender = (float)Math.Min(recipe.Length / recipe.Thickness, 24);
            levels[level] = mesh.ToDetailLevel(error, Switches[level] * slender);
        }

        return MeshBundle.Create(levels, Budgets, physics);
    }

    // A piece alone, put into a mesh with others: an ember bed's coals. As many of them as it takes, by one set of working memory.
    public static void Draw(ref MeshDraft mesh, in WoodRecipe recipe, int level, Workspace work)
    {
        Span<float> rings = stackalloc float[MaxRings];
        Draw(ref mesh, recipe, level, rings, work.Points, work.Made);
    }

    private static void Draw(ref MeshDraft mesh, in WoodRecipe recipe, int level, scoped Span<float> rings, Span<Point> points, Span<int> made)
    {
        var piece = new Piece(recipe, Around[level], Across[level]);
        var at = rings[..Rings(recipe, level, rings)];
        for (var material = 0; material < WoodMaterials.Count; material++)
        {
            var isStarted = false;
            piece.Add(ref mesh, at, Face.Bark, 0, material, points, made, ref isStarted);
            if (recipe.Split > 1)
            {
                piece.Add(ref mesh, at, Face.Split, 1, material, points, made, ref isStarted);
                piece.Add(ref mesh, at, Face.Split, -1, material, points, made, ref isStarted);
            }

            piece.Add(ref mesh, at, Face.From, 0, material, points, made, ref isStarted);
            piece.Add(ref mesh, at, Face.To, 0, material, points, made, ref isStarted);
        }
    }

    // Where the rings lie, 0 to 1 along the piece: evenly, finer where it burns, and closer at an end that isn't sawn.
    private static int Rings(in WoodRecipe recipe, int level, Span<float> into)
    {
        var length = recipe.Length;
        var isPartBurnt = recipe.Burnt is > 0 and < 1;
        var steps = Math.Clamp((int)Math.Ceiling(length / (isPartBurnt ? 0.018 : 0.06)), isPartBurnt ? 12 : 4, 42) / Every[level];
        steps = Math.Max(steps, 1);
        var count = 0;
        for (var i = 0; i <= steps; i++)
        {
            into[count++] = i / (float)steps;
        }

        ReadOnlySpan<float> more = level < 2 ? [0.12f, 0.3f, 0.6f, 1] : [1];
        foreach (var share in more)
        {
            var from = (float)(share * Reach(recipe) / length);
            if (recipe.From != WoodEnd.Sawn)
            {
                into[count++] = from;
            }

            if (recipe.To != WoodEnd.Sawn)
            {
                into[count++] = 1 - from;
            }
        }

        // Few rings still show where the black ends, or it would come and go with the distance.
        if (isPartBurnt && level > 0)
        {
            var burnt = recipe.Burnt * Math.Max(recipe.BurntFrom, 1 - recipe.BurntFrom);
            foreach (var away in (ReadOnlySpan<double>)[burnt, burnt + (Scorched / length)])
            {
                foreach (var t in (ReadOnlySpan<double>)[recipe.BurntFrom - away, recipe.BurntFrom + away])
                {
                    if (t is > 0 and < 1)
                    {
                        into[count++] = (float)t;
                    }
                }
            }
        }

        // Two in one place would make triangles without an area.
        into[..count].Sort();
        var kept = 1;
        for (var i = 1; i < count; i++)
        {
            if (into[i] - into[kept - 1] > 0.004f || (i == count - 1 && into[kept - 1] < 1))
            {
                into[kept++] = into[i];
            }
        }

        into[kept - 1] = 1;
        return kept;
    }

    // How far from an end its cut or its splinters go.
    private static double Reach(in WoodRecipe recipe) => Math.Min(1.3 * recipe.Thickness, 0.45 * recipe.Length);

    // A point of a grid: where it is, how far across the face and along the piece in metres, how far it is burnt (1: charred), and whether
    // the axe took its bark.
    internal record struct Point(Vector3 At, float U, float V, float Burnt, bool IsCut);

    // What drawing a piece takes of a call's scratch memory, once for all its pieces.
    internal readonly ref struct Workspace(GenScratch scratch)
    {
        public readonly Span<Point> Points = scratch.Take<Point>(MaxRings * MaxColumns);
        public readonly Span<int> Made = scratch.Take<int>(MaxRings * MaxColumns);
    }

    private sealed class Piece
    {
        private readonly WoodShape _shape;
        private readonly WoodRecipe _recipe;
        private readonly NoiseKey _noise;
        private readonly int _around;
        private readonly int _across;
        private readonly float _length;
        private readonly float _thickness;
        private readonly float _reach;
        private readonly float _halfAngle;
        private readonly float _fire;
        private readonly float _burnt;

        // A thin piece has finer bark, grain and char.
        private readonly float _tile;

        public Piece(in WoodRecipe recipe, int around, int across)
        {
            (_shape, _recipe, _noise) = (new WoodShape(recipe), recipe, NoiseKey.From(recipe.Seed.At(20)));
            (_across, _length, _thickness, _reach) = (across, (float)recipe.Length, (float)recipe.Thickness, (float)Reach(recipe));
            _around = recipe.Split == 1 ? around : Math.Max(2, (around + recipe.Split - 1) / recipe.Split);
            _halfAngle = MathF.PI / recipe.Split;
            _fire = (float)recipe.BurntFrom * _length;
            _tile = MathF.Min(WoodMaterials.TileMetres, 4 * _thickness);

            // Nothing at 0, and all of it at 1, however ragged.
            _burnt = recipe.Burnt switch
            {
                0 => float.NegativeInfinity,
                1 => float.PositiveInfinity,
                _ => (float)(recipe.Burnt * Math.Max(recipe.BurntFrom, 1 - recipe.BurntFrom)) * _length,
            };
        }

        // The columns of an end's edge: all round the piece, the first again at the last.
        private int Edge => _around + (_recipe.Split > 1 ? 2 * _across : 0);

        // One face's triangles of one material.
        public void Add(ref MeshDraft mesh, scoped ReadOnlySpan<float> rings, Face face, int side, int material, Span<Point> points, Span<int> made, ref bool isStarted)
        {
            var isEnd = face is Face.From or Face.To;
            var rows = isEnd ? (_around >= 20 && End(face) == WoodEnd.Broken ? 3 : 1) : rings.Length - 1;
            var columns = isEnd ? Edge : face == Face.Bark ? _around : _across;
            var stride = columns + 1;
            for (var row = 0; row <= rows; row++)
            {
                for (var column = 0; column <= columns; column++)
                {
                    points[(row * stride) + column] = isEnd
                        ? EndPoint(face, 1 - (row / (float)rows), column)
                        : SidePoint(rings[row], face, side, column / (float)columns);
                }
            }

            made[..((rows + 1) * stride)].Fill(-1);
            var isRound = isEnd || (face == Face.Bark && _recipe.Split == 1);
            var width = isRound && !isEnd ? MathF.Max(1, MathF.Round(MathF.PI * _thickness / _tile)) : 0;
            for (var row = 0; row < rows; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    var (a, b, c, d) = ((row * stride) + column, (row * stride) + column + 1, ((row + 1) * stride) + column, ((row + 1) * stride) + column + 1);
                    if (MaterialOf(face, points[a], points[b], points[c], points[d]) != material)
                    {
                        continue;
                    }

                    if (!isStarted)
                    {
                        mesh.StartPart((uint)material);
                        isStarted = true;
                    }

                    var (va, vb, vc) = (Vertex(ref mesh, points, made, a), Vertex(ref mesh, points, made, b), Vertex(ref mesh, points, made, c));
                    Triangle(ref mesh, va, vb, vc);

                    // An end's last row is one point.
                    if (!isEnd || row < rows - 1)
                    {
                        Triangle(ref mesh, vb, Vertex(ref mesh, points, made, d), vc);
                    }
                }
            }

            void Triangle(ref MeshDraft mesh, int a, int b, int c)
            {
                if (face == Face.From)
                {
                    mesh.AddTriangle(a, c, b);
                }
                else
                {
                    mesh.AddTriangle(a, b, c);
                }
            }

            int Vertex(ref MeshDraft mesh, ReadOnlySpan<Point> points, Span<int> made, int at)
            {
                if (made[at] >= 0)
                {
                    return made[at];
                }

                // The normal from the points beside it, round where the grid closes.
                var (row, column) = (at / stride, at % stride);
                var (before, after) = isRound
                    ? ((row * stride) + ((column + columns - 1) % columns), (row * stride) + ((column + 1) % columns))
                    : (at - (column > 0 ? 1 : 0), at + (column < columns ? 1 : 0));
                var across = points[after].At - points[before].At;
                var along = points[at + (row < rows ? stride : 0)].At - points[at - (row > 0 ? stride : 0)].At;
                var out_ = face switch { Face.From => -Vector3.UnitX, Face.To => Vector3.UnitX, _ => Vector3.UnitY };
                if (!isEnd || End(face) == WoodEnd.Broken)
                {
                    out_ = Unit(Vector3.Cross(across, along) * (face == Face.From ? -1 : 1), out_);
                }

                var way = isEnd ? Vector3.UnitZ : across;
                way = Unit(way - (out_ * Vector3.Dot(way, out_)), Unit(Vector3.Cross(out_, Vector3.UnitX), Vector3.UnitZ));
                ref readonly var point = ref points[at];
                return made[at] = mesh.AddVertex(new MeshFileVertex
                {
                    Position = point.At,
                    Normal = out_,
                    Tangent = new Vector4(way, 1),
                    TexCoord0 = material == WoodMaterials.Sawn ? OnEnd(face, point.U, point.V) : new Vector2(width > 0 ? width * column / columns : point.U / _tile, point.V / _tile),
                    Color = material == WoodMaterials.Charcoal ? uint.MaxValue : Scorch(point.Burnt, ToneOf(material, face)),
                });
            }
        }

        private static Vector3 Unit(Vector3 v, Vector3 otherwise) => v.LengthSquared() > 1e-16f ? Vector3.Normalize(v) : otherwise;

        // From the wood's own colour through brown to nearly the char's black, linear.
        private static uint Scorch(float burnt, Vector3 tone)
        {
            var brown = Vector3.Lerp(tone, new Vector3(0.5f, 0.33f, 0.2f), Math.Clamp(burnt / 0.55f, 0, 1));
            var colour = Vector3.Lerp(brown, new Vector3(0.09f, 0.08f, 0.075f), Math.Clamp((burnt - 0.55f) / 0.4f, 0, 1)) * 255;
            return (uint)MathF.Round(colour.X) | ((uint)MathF.Round(colour.Y) << 8) | ((uint)MathF.Round(colour.Z) << 16) | 0xFF00_0000u;
        }

        // An end shows its trunk's rings about their middle, turned by chance.
        private Vector2 OnEnd(Face face, float u, float v)
        {
            var (s, c) = MathF.SinCos(2 * MathF.PI * _recipe.Seed.At(face == Face.From ? 50ul : 51ul).ToUnitSingle());
            var size = 2.3f * (float)_shape.RadiusAt(face == Face.From ? 0 : 1);
            return new Vector2(0.5f + (((u * c) - (v * s)) / size), 0.5f + (((u * s) + (v * c)) / size));
        }

        // Fresh wood is pale yellow, and grey once it lay out; how long differs from piece to piece, and an end greys before the rest.
        private Vector3 ToneOf(int material, Face face)
        {
            var (old, light) = (_recipe.Seed.At(52).ToUnitSingle(), _recipe.Seed.At(53).ToUnitSingle());
            return material switch
            {
                WoodMaterials.Bark => new Vector3(1, 0.97f - (0.06f * old), 0.94f - (0.12f * old)) * (0.6f + (0.4f * light)),
                WoodMaterials.Split => Vector3.Lerp(Vector3.One, new Vector3(0.52f, 0.54f, 0.57f), old * old) * (0.8f + (0.2f * light)),
                _ => Vector3.Lerp(new Vector3(1, 0.98f, 0.92f), new Vector3(0.4f, 0.43f, 0.47f), Math.Clamp(old + (0.3f * _recipe.Seed.At(face == Face.From ? 54ul : 55ul).ToUnitSingle()) - 0.15f, 0, 1)) * (0.72f + (0.28f * light)),
            };
        }

        private int MaterialOf(Face face, in Point a, in Point b, in Point c, in Point d)
        {
            if (a.Burnt >= 1 && b.Burnt >= 1 && c.Burnt >= 1 && d.Burnt >= 1)
            {
                return WoodMaterials.Charcoal;
            }

            return face switch
            {
                Face.Bark => a.IsCut && b.IsCut && c.IsCut && d.IsCut ? WoodMaterials.Split : WoodMaterials.Bark,
                Face.Split => WoodMaterials.Split,
                _ => End(face) == WoodEnd.Sawn ? WoodMaterials.Sawn : WoodMaterials.Split,
            };
        }

        private WoodEnd End(Face face) => face == Face.From ? _recipe.From : _recipe.To;

        // A point of the bark, or of the split face at one side, from the bark (0) to the trunk's middle (1).
        private Point SidePoint(float t, Face face, int side, float share)
        {
            var (out_, across) = Local(t, face, side, share);
            return Placed(t, out_, across) with { U = (face == Face.Bark ? _halfAngle * share : 0.5f * share) * _thickness, V = -t * _length };
        }

        // A point of an end, from its edge (1) to its middle (0).
        private Point EndPoint(Face face, float share, int column)
        {
            var t = face == Face.From ? 0f : 1f;
            var (out_, across) = column <= _around ? Local(t, Face.Bark, 0, column / (float)_around)
                : column <= _around + _across ? Local(t, Face.Split, 1, (column - _around) / (float)_across)
                : Local(t, Face.Split, -1, (column - _around - _across) / (float)_across);
            var middle = (float)_shape.MiddleAt(t);
            if (share < 1)
            {
                (out_, across) = (middle + ((out_ - middle) * share), across * share);
            }

            // Seen along the piece, with u, v and the way out as normal maps have them.
            return Placed(t, out_, across) with { U = across, V = face == Face.From ? -out_ : out_ };
        }

        // Before an axe or a saw: towards the middle of the bark, and across that, from the trunk's middle. The faces run on from the
        // bark's end through the trunk's middle to its start.
        private (float Out, float Across) Local(float t, Face face, int side, float share)
        {
            if (face == Face.Bark)
            {
                var (sin, cos) = MathF.SinCos(_recipe.Split == 1 && share == 1 ? -_halfAngle : _halfAngle * ((2 * share) - 1));
                return Bark(t, cos, sin);
            }

            var inwards = side > 0 ? share : 1 - share;
            var (s, c) = MathF.SinCos(side * _halfAngle);
            var (edgeOut, edgeAcross) = Bark(t, c, s);
            var rough = side * inwards * (1 - inwards) * 0.35f * _thickness * Noise(inwards * 7, side * 3.7f, t * _length / 0.5f);
            return ((edgeOut * (1 - inwards)) - (rough * s), (edgeAcross * (1 - inwards)) + (rough * c));
        }

        // The bark's bumps: long along the piece, and the same all the way round to where it began.
        private (float Out, float Across) Bark(float t, float cos, float sin)
        {
            var along = t * _length / _thickness;
            var radius = (float)_shape.RadiusAt(t) * (1 + (0.1f * Noise(cos * 1.3f, sin * 1.3f, along * 0.45f)) + (0.035f * Noise((cos * 4) + 9, sin * 4, along * 1.4f)));
            return (cos * radius, sin * radius);
        }

        // Where a point of the cross-section comes to lie once both ends are made, and how far it is burnt.
        private Point Placed(float t, float out_, float across)
        {
            var kept = MathF.Min(Chopped(_recipe.From, t * _length, t, 0, out_, across), Chopped(_recipe.To, (1 - t) * _length, t, 1, out_, across));
            var middle = (float)_shape.MiddleAt(t);
            (out_, across) = (middle + ((out_ - middle) * kept), across * kept);
            var shift = Shifted(_recipe.To, (1 - t) * _length, 1, out_, across) - Shifted(_recipe.From, t * _length, 0, out_, across);
            var at = _shape.At(t, out_, across) + new Vector3(shift, 0, 0);
            var ragged = Ragged * Noise((out_ / 0.02f) + 31, across / 0.02f, at.X / 0.25f);
            var burnt = float.IsInfinity(_burnt) ? (_burnt > 0 ? 1 : 0) : Math.Clamp(1 + ((_burnt - MathF.Abs((t * _length) - _fire) + ragged) / Scorched), 0, 1);
            return new Point(at, 0, 0, burnt, kept < 0.97f);
        }

        // What an axe leaves of the way from the middle: a few flat cuts, closer towards the end.
        private float Chopped(WoodEnd end, float from, float t, int which, float out_, float across)
        {
            if (end != WoodEnd.Chopped || from >= _reach)
            {
                return 1;
            }

            var limit = (float)_shape.RadiusAt(t) * (0.2f + (0.8f * from / _reach));
            var (kept, first) = (1f, 2 * MathF.PI * _recipe.Seed.At(30 + (ulong)which).ToUnitSingle());
            for (var cut = 0; cut < 5; cut++)
            {
                var (s, c) = MathF.SinCos(first + (cut * 2 * MathF.PI / 5));
                var away = ((out_ - (float)_shape.MiddleAt(t)) * c) + (across * s);
                kept = away > limit ? MathF.Min(kept, limit / away) : kept;
            }

            return kept;
        }

        // How far a point is moved out of an end: a saw is seldom held square, and splinters are of all lengths.
        private float Shifted(WoodEnd end, float from, int which, float out_, float across)
        {
            var near = Math.Clamp(1 - (from / _reach), 0, 1);
            if (near == 0 || end == WoodEnd.Chopped)
            {
                return 0;
            }

            if (end == WoodEnd.Broken)
            {
                var fine = 0.13f * _thickness;
                return near * near * 0.6f * _thickness * Noise((out_ / fine) + (17 * which), across / fine, 5.3f);
            }

            var (s, c) = MathF.SinCos(2 * MathF.PI * _recipe.Seed.At(40 + (ulong)which).ToUnitSingle());
            return near * 0.12f * _recipe.Seed.At(42 + (ulong)which).ToUnitSingle() * ((out_ * c) + (across * s));
        }

        private float Noise(float x, float y, float z) => FloatNoise.Gradient(_noise, new float3(x, y, z), out _);
    }
}
