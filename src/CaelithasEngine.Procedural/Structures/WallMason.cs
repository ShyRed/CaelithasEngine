using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>Turns a wall's layout into meshes: picks a rock for each stone, fits it to its place and leaves out what the wall hides.</summary>
[VisualOutput]
internal sealed class WallMason
{
    private const int FlatRocks = 28;
    private const int CopeRocks = 12;

    // One rock at a time: far below a boulder's 7 MiB, as these have few triangles.
    private const int RockScratch = 4 << 20;

    // Triangles this far behind a face are hidden by the stone they belong to and its neighbours.
    private const float Hidden = 0.10f;

    // How much a stone overlaps the edges of its place, so stones touch and joints stay thin.
    private const float Grow = 1.035f;

    // The tier past the rocks' own levels: flat pieces, in three steps of thrift.
    private const int Flat = MeshBundle.LevelCount;

    private readonly WallRecipe _recipe;
    private readonly WallLine _line;
    private readonly ImmutableArray<WallStone> _stones;
    private readonly Rock[] _flat;
    private readonly Rock[] _cope;

    public WallMason(in WallRecipe recipe, WallLine line, ImmutableArray<WallStone> stones, in GenContext context)
    {
        (_recipe, _line, _stones) = (recipe, line, stones);
        var generator = new RockGenerator();
        var scratch = new GenScratch(RockScratch);
        var dice = new Dice(recipe.Seed.Derive("rocks"));
        _flat = new Rock[FlatRocks];
        for (var i = 0; i < FlatRocks; i++)
        {
            _flat[i] = Make(new Vector3(dice.In(0.26f, 0.44f), dice.In(0.12f, 0.2f), 0.26f), dice.In(0.02f, 0.09f), dice.In(0.16f, 0.3f), 5 + (i % 3), i % 3 == 0 ? 2 : 0, i, context);
        }

        _cope = new Rock[CopeRocks];
        for (var i = 0; i < CopeRocks; i++)
        {
            _cope[i] = Make(new Vector3(dice.In(0.08f, 0.15f), dice.In(0.24f, 0.32f), dice.In(0.38f, 0.46f)), dice.In(0.03f, 0.1f), 0.24f, 6, 0, FlatRocks + i, context);
        }

        Rock Make(Vector3 size, float roundness, float roughness, int fractures, int strata, int index, in GenContext context)
        {
            context.ThrowIfCancelled();
            scratch.Reset();
            var rock = RockRecipe.From(RockShape.Slab, _recipe.Seed.Derive("rock").At((ulong)index)) with
            {
                Size = size, Roundness = roundness, Roughness = roughness, Fractures = fractures, Strata = strata, Details = new DetailBudgets(300, 130, 56, 24),
            };
            return new Rock(generator.Generate(rock, new GenContext(scratch, context.Cancellation)));
        }
    }

    /// <summary>The mesh of the stretch between two distances, from <paramref name="origin"/>.
    /// The draft is working memory, with room for the finest level's budget, and serves every stretch.</summary>
    public MeshBundle Build(ref MeshDraft draft, float from, float to, Vector3 origin, bool last, PhysicsDescription physics)
    {
        var stones = new List<WallStone>();
        foreach (var stone in _stones)
        {
            var middle = (stone.From + stone.To) * 0.5f;
            if (middle >= from && (middle < to || last))
            {
                stones.Add(stone);
            }
        }

        var budgets = _recipe.Details;
        var levels = new DetailLevel[MeshBundle.LevelCount];
        ReadOnlySpan<float> switches = [0.42f, 0.19f, 0.085f, 0];
        ReadOnlySpan<float> errors = [0.002f, 0.006f, 0.015f, 0.04f];
        for (var level = 0; level < levels.Length; level++)
        {
            // The rocks' own levels, a coarser one where a stretch with many stones would go over its budget, then flat
            // pieces, which always fit: the more stones, the fewer of them.
            for (var tier = level == levels.Length - 1 ? Flat : level; ; tier++)
            {
                draft.Clear();
                Core(ref draft, from, to, origin);
                var fits = true;
                foreach (var stone in stones)
                {
                    fits = fits && (tier >= Flat ? Plain(ref draft, stone, tier - Flat, origin, budgets.Of(level)) : Lay(ref draft, stone, tier, origin, budgets.Of(level)));
                }

                if (fits)
                {
                    break;
                }
            }

            levels[level] = draft.ToDetailLevel(errors[level], switches[level], floor: -_recipe.Footing * 0.5f);
        }

        return MeshBundle.Create(levels, budgets, physics);
    }

    // The face's distance from the line at a height: the batter, going on below the ground.
    private float FaceAt(float height) =>
        0.5f * (_recipe.BaseWidth - ((_recipe.BaseWidth - _recipe.TopWidth) * Math.Clamp(height / _recipe.Height, -0.5f, 1.2f)));

    private Frame Place(in WallStone stone, ref Dice dice, out Vector3 size, out Rock rock)
    {
        var along = (stone.From + stone.To) * 0.5f;
        var middle = (stone.Bottom + stone.Top) * 0.5f;
        var place = _line.At(along);
        var length = stone.To - stone.From;
        var height = stone.Top - stone.Bottom;
        var side = stone.Side == 0 ? (stone.Bits & 1) == 0 ? 1 : -1 : stone.Side;
        var outward = place.Left * side;
        var right = place.Forward * -side;
        right = Vector3.Normalize(right + new Vector3(0, -side * place.Grade, 0));
        var batter = (_recipe.BaseWidth - _recipe.TopWidth) * 0.5f / _recipe.Height;
        Vector3 centre;
        Quaternion turn;
        if (stone.Kind == WallStoneKind.Cope)
        {
            rock = _cope[(int)(dice.In(0, 0.9999f) * CopeRocks)];
            size = new Vector3(length * Grow, height, _recipe.TopWidth * dice.In(1.0f, 1.18f));
            centre = place.Ground + new Vector3(0, middle - 0.02f, 0);

            // Copes lean on each other, all the same way.
            turn = Quaternion.CreateFromYawPitchRoll(dice.In(-0.08f, 0.08f), dice.In(-0.05f, 0.05f), (side * 0.12f) + dice.In(-0.07f, 0.07f));
        }
        else if (stone.Kind == WallStoneKind.Fallen)
        {
            rock = _flat[(int)(dice.In(0, 0.9999f) * FlatRocks)];
            size = new Vector3(length, height, length * dice.In(0.6f, 1.0f));
            var away = FaceAt(0) * dice.In(-0.6f, 1) + (MathF.Abs(dice.In(-1, 1) * dice.In(0, 1)) * 0.9f);
            centre = place.Ground + (outward * away) + new Vector3(0, (place.Across * side * away) + (height * 0.3f), 0);
            turn = Quaternion.CreateFromYawPitchRoll(dice.In(0, MathF.Tau), dice.In(-0.4f, 0.4f), dice.In(-0.4f, 0.4f));
        }
        else
        {
            var depth = stone.Side == 0 ? (2 * FaceAt(middle)) + dice.In(-0.02f, 0.03f) : Math.Min(dice.In(0.22f, 0.3f), 1.6f * FaceAt(middle));
            var best = float.MaxValue;
            rock = _flat[0];
            foreach (var candidate in _flat)
            {
                var misfit = MathF.Abs(MathF.Log(length / candidate.Size.X * candidate.Size.Y / height)) + dice.In(0, 0.25f);
                (best, rock) = misfit < best ? (misfit, candidate) : (best, rock);
            }

            size = new Vector3(length * Grow, height * Grow, depth);
            var jut = dice.In(-0.014f, 0.014f) + (stone.Through ? 0.055f : 0);
            centre = place.Ground + new Vector3(0, middle, 0) + (stone.Side == 0 ? Vector3.Zero : outward * (FaceAt(middle) - (depth * 0.5f) + jut));
            turn = Quaternion.CreateFromYawPitchRoll(dice.In(-0.05f, 0.05f), (stone.Side == 0 ? 0 : -batter) + dice.In(-0.04f, 0.04f), dice.In(-0.025f, 0.025f));
        }

        // x runs along the wall, y up, z out of the face; then the stone's own small turn within those axes.
        return new Frame(centre, right, Vector3.Normalize(Vector3.Cross(outward, right)), outward, turn);
    }

    // One stone from its rock at a tier, without what lies behind the face. False once the level is full.
    private bool Lay(ref MeshDraft draft, in WallStone stone, int tier, Vector3 origin, int budget)
    {
        var dice = new Dice(new Seed(stone.Bits));
        var frame = Place(stone, ref dice, out var size, out var rock);
        var turned = (int)(dice.In(0, 0.9999f) * 4);
        var flip = stone.Kind == WallStoneKind.Cope ? Vector3.One : turned switch { 1 => new Vector3(1, -1, -1), 2 => new Vector3(-1, 1, -1), 3 => new Vector3(-1, -1, 1), _ => Vector3.One };
        var scale = size / rock.Size;
        var shift = new Vector2(dice.In(0, 8), dice.In(0, 8));
        var tint = stone.Bits >> 24;
        var kind = stone.Kind;
        var level = rock.Levels[tier];
        var culls = stone.Kind == WallStoneKind.Face && _line.At((stone.From + stone.To) * 0.5f).Standing > 0.985f;
        var face = FaceAt((stone.Bottom + stone.Top) * 0.5f);
        var along = _line.At((stone.From + stone.To) * 0.5f).Ground.Y;
        var ground = Vector3.Dot(frame.Centre - _line.At((stone.From + stone.To) * 0.5f).Ground, frame.Z);
        Span<float> depths = stackalloc float[level.Vertices.Length];
        Span<int> made = stackalloc int[level.Vertices.Length];
        for (var v = 0; v < level.Vertices.Length; v++)
        {
            var position = frame.Point((level.Vertices[v].Position - rock.Centre) * flip * scale);
            depths[v] = stone.Side == 0 ? 0 : face - Vector3.Dot(position - frame.Centre, frame.Z) - ground;
        }

        made.Fill(-1);
        for (var t = 0; t < level.Indices.Length; t += 3)
        {
            var (a, b, c) = (level.Indices[t], level.Indices[t + 1], level.Indices[t + 2]);
            if (culls && depths[a] > Hidden && depths[b] > Hidden && depths[c] > Hidden)
            {
                continue;
            }

            if (draft.Triangles == budget || draft.VertexCount + 3 > draft.MaxVertices)
            {
                return false;
            }

            draft.AddTriangle(Vertex(ref draft, a, made, depths), Vertex(ref draft, b, made, depths), Vertex(ref draft, c, made, depths));
        }

        return true;

        // A vertex of the rock in the wall, made when the first triangle that stays needs it.
        int Vertex(ref MeshDraft draft, int v, scoped Span<int> made, scoped ReadOnlySpan<float> depths)
        {
            if (made[v] >= 0)
            {
                return made[v];
            }

            ref readonly var from = ref level.Vertices[v];
            var local = (from.Position - rock.Centre) * flip * scale;
            var position = frame.Point(local);
            var normal = frame.Direction(Vector3.Normalize(from.Normal * flip / scale));
            var (u, w, axis, up) = from.Axis switch
            {
                0 => (local.Z, local.Y, Vector3.UnitZ, Vector3.UnitY),
                1 => (local.X, local.Z, Vector3.UnitX, Vector3.UnitZ),
                _ => (local.X, local.Y, Vector3.UnitX, Vector3.UnitY),
            };
            var tangent = frame.Direction(axis);
            tangent = Vector3.Normalize(tangent - (normal * Vector3.Dot(normal, tangent)));

            // The bitangent runs against v, as MeshDraft.ProjectUvs lays images: a side seen in the mirror turns it round.
            var hand = Vector3.Dot(Vector3.Cross(normal, tangent), frame.Direction(up)) > 0 ? 1 : -1;

            // Dark in the joints. A coarser rock has no vertex deep in one, so its rim is dark already, and so are the sides
            // on which cope stones stand against each other.
            var joint = kind switch
            {
                WallStoneKind.Face => tier == 0 ? (depths[v] - 0.015f) / 0.07f : (depths[v] - 0.004f) / 0.04f,
                WallStoneKind.Cope when tier > 0 => (MathF.Abs(Vector3.Dot(normal, frame.X)) - 0.45f) * 1.2f,
                _ => 0,
            };
            var cavity = Math.Max(from.Cavity, Math.Clamp(joint, 0, 1));
            return made[v] = draft.AddVertex(new MeshFileVertex
            {
                Position = position - origin,
                Normal = normal,
                Tangent = new Vector4(tangent, hand),
                TexCoord0 = new Vector2(u, -w) + shift,
                Color = Byte(normal.Y) | (Byte(cavity) << 8) | (tint << 16) | (Height(position, along) << 24),
            });
        }
    }

    // One stone as a few flat pieces: its outer side, and for one that stands free its top and other sides. With thrift 1
    // the top alone, and with thrift 2 as many stones as there is room for. Never false then: the core stands behind.
    private bool Plain(ref MeshDraft draft, in WallStone stone, int thrift, Vector3 origin, int budget)
    {
        if (stone.Top < 0)
        {
            return true;
        }

        var dice = new Dice(new Seed(stone.Bits));
        var frame = Place(stone, ref dice, out var size, out _);
        var half = size * 0.5f;
        var along = _line.At((stone.From + stone.To) * 0.5f).Ground.Y;
        var tint = stone.Bits >> 24;
        var free = stone.Side == 0 || stone.Kind == WallStoneKind.Fallen || _line.At((stone.From + stone.To) * 0.5f).Standing < 0.985f;
        var quads = !free ? 1 : thrift == 0 ? 5 : 2;
        if (draft.Triangles + (quads * 2) > budget || draft.VertexCount + (quads * 4) > draft.MaxVertices)
        {
            return thrift == 2;
        }

        Quad(ref draft, Vector3.UnitZ);
        if (quads > 1)
        {
            Quad(ref draft, Vector3.UnitY);
        }

        if (quads > 2)
        {
            Quad(ref draft, -Vector3.UnitZ);
            Quad(ref draft, Vector3.UnitX);
            Quad(ref draft, -Vector3.UnitX);
        }

        return true;

        void Quad(ref MeshDraft draft, Vector3 out_)
        {
            var up = out_.Y == 0 ? Vector3.UnitY : -Vector3.UnitZ;
            var side = Vector3.Cross(up, out_);
            var normal = frame.Direction(out_);
            var first = draft.VertexCount;
            for (var k = 0; k < 4; k++)
            {
                // No corner quite square, or a wall far off is one of bricks.
                var corner = (out_ + (side * (k is 1 or 2 ? 1 : -1) * dice.In(0.84f, 1)) + (up * (k > 1 ? 1 : -1) * dice.In(0.78f, 1))) * half;
                draft.AddVertex(new MeshFileVertex
                {
                    Position = frame.Point(corner) - origin,
                    Normal = normal,
                    Tangent = new Vector4(frame.Direction(side), 1),
                    TexCoord0 = new Vector2(Vector3.Dot(corner, side), -Vector3.Dot(corner, up)),
                    Color = Byte(normal.Y) | (0x20u << 8) | (tint << 16) | (Height(frame.Point(corner), along) << 24),
                });
            }

            draft.AddTriangle(first, first + 1, first + 2);
            draft.AddTriangle(first, first + 2, first + 3);
        }
    }

    // The dark inside behind the joints, in steps of a quarter of a metre, as high as the wall stands.
    private void Core(ref MeshDraft draft, float from, float to, Vector3 origin)
    {
        const float Step = 0.25f;
        var (begin, end) = (Math.Max(from, 0.12f), Math.Min(to, _line.Length - 0.12f));
        var steps = Math.Max(1, (int)MathF.Ceiling((end - begin) / Step));
        Span<int> before = stackalloc int[4];
        Span<int> ring = stackalloc int[4];
        for (var i = 0; i <= steps; i++)
        {
            var place = _line.At(begin + ((end - begin) * i / steps));

            // Up into the cope, whose stones leave gaps at their feet; lower where the wall is broken, as the rubble's top
            // is uneven by up to a stone.
            var broken = Math.Clamp((1 - place.Standing) * 10, 0, 1);
            var top = Math.Max(-_recipe.Footing, (_recipe.Height * place.Standing) + (_recipe.Cope * 0.4f * (1 - broken)) - (0.19f * broken));
            for (var k = 0; k < 4; k++)
            {
                var (side, height) = (k < 2 ? 1 : -1, k is 1 or 2 ? top : -_recipe.Footing);
                var normal = Vector3.Normalize((place.Left * side) + new Vector3(0, k is 1 or 2 ? 1 : 0, 0));
                ring[k] = draft.AddVertex(new MeshFileVertex
                {
                    Position = place.Ground + (place.Left * (side * Math.Max(0.02f, FaceAt(height) - 0.12f))) + new Vector3(0, height, 0) - origin,
                    Normal = normal,
                    Tangent = new Vector4(place.Forward, 1),
                    TexCoord0 = new Vector2(i * Step, height),
                    Color = 0x8000_FF00u,
                });
            }

            for (var k = 0; i > 0 && k < 3; k++)
            {
                draft.AddTriangle(before[k], ring[k + 1], ring[k]);
                draft.AddTriangle(before[k], before[k + 1], ring[k + 1]);
            }

            ring.CopyTo(before);
        }
    }

    // How high a point lies over the line's ground, as a share of the wall's whole height.
    private uint Height(Vector3 position, float ground) => Byte((position.Y - ground) / (_recipe.Height + _recipe.Cope));

    private static uint Byte(float value) => (uint)((Math.Clamp(value, 0, 1) * 255) + 0.5f);

    /// <summary>A stone's axes in the wall, and its own turn within them.</summary>
    private readonly record struct Frame(Vector3 Centre, Vector3 X, Vector3 Y, Vector3 Z, Quaternion Turn)
    {
        public Vector3 Direction(Vector3 local)
        {
            var turned = Vector3.Transform(local, Turn);
            return (X * turned.X) + (Y * turned.Y) + (Z * turned.Z);
        }

        public Vector3 Point(Vector3 local) => Centre + Direction(local);
    }

    /// <summary>A vertex of a rock with the axis its texture coordinates are projected along.</summary>
    private readonly record struct RockVertex(Vector3 Position, Vector3 Normal, float Cavity, int Axis);

    /// <summary>A rock's levels with a vertex for every axis its triangles are projected along, so no triangle smears.</summary>
    private sealed class Rock
    {
        public Rock(MeshBundle mesh)
        {
            Size = mesh.BoundsMax - mesh.BoundsMin;
            Centre = (mesh.BoundsMax + mesh.BoundsMin) * 0.5f;
            for (var n = 0; n < MeshBundle.LevelCount; n++)
            {
                Levels[n] = Split(mesh.Levels[n]);
            }
        }

        public Vector3 Size { get; }

        public Vector3 Centre { get; }

        public (RockVertex[] Vertices, int[] Indices)[] Levels { get; } = new (RockVertex[], int[])[MeshBundle.LevelCount];

        private static (RockVertex[] Vertices, int[] Indices) Split(DetailLevel level)
        {
            var vertices = new List<RockVertex>();
            var indices = new int[level.Indices.Length];
            var made = new int[level.Vertices.Length * 3];
            var sides = new List<Vector3>();
            Array.Fill(made, -1);
            for (var t = 0; t < indices.Length; t += 3)
            {
                var a = level.Vertices[(int)level.Indices[t]].Position;
                var across = Vector3.Cross(level.Vertices[(int)level.Indices[t + 1]].Position - a, level.Vertices[(int)level.Indices[t + 2]].Position - a);
                var normal = Vector3.Abs(across);
                var axis = normal.X > normal.Y ? (normal.X > normal.Z ? 0 : 2) : (normal.Y > normal.Z ? 1 : 2);
                for (var k = 0; k < 3; k++)
                {
                    var from = (int)level.Indices[t + k];
                    ref var at = ref made[(from * 3) + axis];
                    if (at < 0)
                    {
                        at = vertices.Count;
                        var vertex = level.Vertices[from];
                        vertices.Add(new RockVertex(vertex.Position, vertex.Normal, ((vertex.Color >> 8) & 0xFF) / 255f, axis));
                        sides.Add(default);
                    }

                    sides[at] += across;
                    indices[t + k] = at;
                }
            }

            // Each side shades by its own triangles for the most part, so its edges are a broken stone's, not a loaf's.
            for (var v = 0; v < vertices.Count; v++)
            {
                vertices[v] = vertices[v] with { Normal = Vector3.Normalize(Vector3.Lerp(vertices[v].Normal, Vector3.Normalize(sides[v]), 0.75f)) };
            }

            return ([.. vertices], indices);
        }
    }
}
