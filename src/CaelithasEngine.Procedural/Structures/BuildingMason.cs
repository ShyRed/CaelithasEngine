using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>One piece of the walls that gets a mesh of its own.</summary>
internal readonly record struct PanelRange(int Wall, float From, float To, float Low, float High, bool IsLast, bool IsHighest)
{
    /// <summary>A panel in which the wall stands no higher than this over the panel's foot has no mesh: the one below ends the wall.</summary>
    public const float Least = 0.02f;

    /// <summary>Whether a place along the wall and at a height belongs to this panel; each belongs to one.</summary>
    public bool Holds(float along, float height) => (along >= From || From <= 0) && (along < To || IsLast) && (height >= Low || Low <= 0) && (height < High || IsHighest);
}

/// <summary>Turns a building's layout into meshes: a rock for each stone, the lime or the dark behind them, and sod on the tops.</summary>
[VisualOutput]
internal sealed class BuildingMason
{
    // The rocks for the faces, and the squared ones after them for corners, the sides of openings and lintels.
    private const int Rough = 30;
    private const int Squared = 10;

    // How deep the dark inside of a dry wall lies.
    private const float DryCore = 0.12f;

    // The tiers past the rocks' own levels: only the stones at a break are rocks still, where one sees their outline; then
    // flat pieces alone, in three steps of thrift.
    private const int MixedTier = MeshBundle.LevelCount;
    private const int FlatTier = MixedTier + 1;

    // Two places on a wall nearer than this are one.
    private const float Same = 0.003f;

    private static readonly float[] Switches = [0.42f, 0.19f, 0.085f, 0];
    private static readonly float[] Errors = [0.002f, 0.006f, 0.015f, 0.04f];

    private readonly StoneBuildingRecipe _recipe;
    private readonly BuildingPlan _plan;
    private readonly BuildingLayout _layout;
    private readonly GrowthPattern _growth;
    private readonly StoneRock[] _rocks = new StoneRock[Rough + Squared];
    private readonly Fbm _rough;
    private readonly Fbm _rain;

    // The most triangles what lies behind the stones may take of a level, and whether it wanted more.
    private int _most;
    private bool _isOver;

    public BuildingMason(in StoneBuildingRecipe recipe, BuildingPlan plan, BuildingLayout layout, in GenContext context)
    {
        (_recipe, _plan, _layout) = (recipe, plan, layout);
        _growth = new GrowthPattern(recipe.Growth ?? default, recipe.Seed.Derive("growth"));
        _rough = new Fbm(recipe.Seed.Derive("lime"), 3, 5, 1);
        _rain = new Fbm(recipe.Seed.Derive("rain"), 3, 0.6, 1);
        var scratch = new GenScratch(StoneRock.ScratchBytes);
        var dice = new Dice(recipe.Seed.Derive("rocks"));
        for (var i = Rough; i < _rocks.Length; i++)
        {
            // A mason picks and dresses these: long ones for lintels, shorter ones for corners.
            _rocks[i] = StoneRock.Make(
                RockRecipe.From(RockShape.Slab, recipe.Seed.Derive("squared").At((ulong)i)) with
                {
                    Size = new Vector3(i % 3 == 0 ? dice.In(0.9f, 1.3f) : dice.In(0.34f, 0.62f), dice.In(0.18f, 0.24f), 0.3f), Roundness = dice.In(0, 0.02f), Roughness = dice.In(0.06f, 0.12f), Fractures = i % 2, Strata = 0,
                },
                scratch, context);
        }

        for (var i = 0; i < Rough; i++)
        {
            // Long and thin with broken edges, as the photographs show them; every fifth a squared block.
            var block = i % 5 == 0;
            _rocks[i] = StoneRock.Make(
                RockRecipe.From(RockShape.Slab, recipe.Seed.Derive("rock").At((ulong)i)) with
                {
                    Size = new Vector3(block ? dice.In(0.24f, 0.36f) : dice.In(0.36f, 0.66f), dice.In(0.13f, 0.21f), 0.26f), Roundness = dice.In(0.01f, 0.05f), Roughness = dice.In(0.1f, 0.22f), Fractures = 4 + (i % 3), Strata = i % 3 == 0 ? 2 : 0,
                },
                scratch, context);
        }
    }

    /// <summary>The mesh of one panel, from <paramref name="origin"/>, or null for one that is nothing but an opening. The draft is working memory with room for the finest level's budget.</summary>
    public MeshBundle? Panel(ref MeshDraft draft, in PanelRange range, Vector3 origin, PhysicsDescription physics)
    {
        var stones = new List<LaidStone>();
        foreach (var laid in _layout.Stones)
        {
            if (laid.Stone.Wall == range.Wall && laid.Stone.Kind != BuildingStoneKind.Fallen && range.Holds((laid.Stone.From + laid.Stone.To) * 0.5f, (laid.Stone.Bottom + laid.Stone.Top) * 0.5f))
            {
                stones.Add(laid);
            }
        }

        var panel = range;
        return Build(ref draft, stones, origin, physics, (ref MeshDraft into, int level, int coarser) => Core(ref into, panel, 0.25f * (1 << (level + coarser)), origin));
    }

    /// <summary>The mesh of what lies on the ground: the mound with its stones.</summary>
    public MeshBundle? Mound(ref MeshDraft draft, Vector2 min, Vector2 max, Vector3 origin, PhysicsDescription physics)
    {
        var stones = new List<LaidStone>();
        foreach (var laid in _layout.Stones)
        {
            if (laid.Stone.Kind == BuildingStoneKind.Fallen)
            {
                stones.Add(laid);
            }
        }

        return Build(ref draft, stones, origin, physics, (ref MeshDraft into, int level, int coarser) => Heap(ref into, min, max, 0.3f * (1 << (Math.Min(level, 2) + coarser)), origin));
    }

    private delegate void Ground(ref MeshDraft draft, int level, int coarser);

    private MeshBundle? Build(ref MeshDraft draft, List<LaidStone> stones, Vector3 origin, PhysicsDescription physics, Ground core)
    {
        var budgets = _recipe.Details;
        var levels = new DetailLevel[MeshBundle.LevelCount];
        for (var level = 0; level < levels.Length; level++)
        {
            // The rocks' own levels, a coarser one where a panel with many stones would go over its budget, then rocks at the
            // breaks alone, then flat pieces, which always fit: the more stones, the fewer of them.
            for (var tier = level == levels.Length - 1 ? FlatTier : level; ; tier++)
            {
                // Six tenths of the budget at the most for what lies behind the stones, in larger pieces if it must, and three
                // before the stones lose their shape.
                (_most, _isOver) = (budgets.Of(level) * (tier is MixedTier - 1 or MixedTier ? 3 : 6) / 10, true);
                for (var coarser = 0; _isOver && coarser < 8; coarser++)
                {
                    _isOver = false;
                    draft.Clear();
                    core(ref draft, level, coarser);
                }

                draft.StartPart(StoneBuildingSlots.Stone);
                var fits = true;
                foreach (var laid in stones)
                {
                    var isRock = tier < MixedTier || (tier == MixedTier && (laid.IsFree || laid.IsEdge));
                    fits = fits && (isRock ? Lay(ref draft, laid, Math.Min(tier, MixedTier - 1), origin, budgets.Of(level)) : Plain(ref draft, laid, Math.Max(tier - FlatTier, 0), origin, budgets.Of(level)));
                }

                if (fits)
                {
                    break;
                }
            }

            if (draft.Triangles == 0)
            {
                return null;
            }

            levels[level] = draft.ToDetailLevel(Errors[level], Switches[level]);
        }

        return MeshBundle.Create(levels, budgets, physics);
    }

    // The stone's axes with the small turn of its own that keeps a face from being a plane.
    private static StoneFrame Place(in LaidStone laid, ref Dice dice)
    {
        var turn = Quaternion.CreateFromYawPitchRoll(dice.In(-laid.Tilt, laid.Tilt), dice.In(-laid.Tilt, laid.Tilt), dice.In(-laid.Tilt, laid.Tilt));
        return new StoneFrame(laid.Centre, laid.X, Vector3.Cross(laid.Z, laid.X), laid.Z, turn);
    }

    private bool Lay(ref MeshDraft draft, in LaidStone laid, int tier, Vector3 origin, int budget)
    {
        var dice = new Dice(new Seed(laid.Stone.Bits));
        var frame = Place(laid, ref dice);
        var rock = _rocks[0];
        var best = float.MaxValue;
        foreach (var candidate in laid.Stone.Kind is BuildingStoneKind.Corner or BuildingStoneKind.Lintel ? _rocks.AsSpan(Rough) : _rocks.AsSpan(0, Rough))
        {
            var misfit = MathF.Abs(MathF.Log(laid.Size.X / candidate.Size.X * candidate.Size.Y / laid.Size.Y)) + dice.In(0, 0.3f);
            (best, rock) = misfit < best ? (misfit, candidate) : (best, rock);
        }

        var flip = (int)(dice.In(0, 0.9999f) * 4) switch { 1 => new Vector3(1, -1, -1), 2 => new Vector3(-1, 1, -1), 3 => new Vector3(-1, -1, 1), _ => Vector3.One };
        var shift = new Vector2(dice.In(0, 8), dice.In(0, 8));
        var stone = laid;
        return rock.Lay(ref draft, tier, frame, laid.Size, flip, shift, origin, budget, Hidden(laid), p => Depth(stone, p), (position, normal, hollow, depth) => Colour(stone, position, normal, Math.Max(hollow, _recipe.Stonework.IsDry && !stone.IsFree ? Math.Clamp((depth - 0.01f) / 0.06f, 0, 1) : 0)));
    }

    // The depth from which nothing of a stone shows: behind the lime, wherever it lies deepest along the stone.
    private float Hidden(in LaidStone laid)
    {
        if (laid.IsFree)
        {
            return 0.02f;
        }

        if (_recipe.Stonework.IsDry)
        {
            return DryCore - 0.03f;
        }

        var (x, y) = (laid.X * (laid.Size.X * 0.45f), Vector3.Cross(laid.Z, laid.X) * (laid.Size.Y * 0.45f));
        return Math.Max(Recess(laid.Centre), Math.Max(Math.Max(Recess(laid.Centre + x + y), Recess(laid.Centre + x - y)), Math.Max(Recess(laid.Centre - x + y), Recess(laid.Centre - x - y)))) + 0.008f;
    }

    // How deep a loose stone's point lies in the wall it stands on or in the mound; below 0 in the air.
    private float Sunk(in LaidStone laid, Vector3 position)
    {
        var at = new Vector2(position.X, position.Z);
        if (laid.Stone.Kind == BuildingStoneKind.Fallen)
        {
            return Math.Max(_plan.Ground(at), Heaped(at)) - position.Y;
        }

        var wall = _plan.Walls[laid.Stone.Wall];
        var from = at - wall.Start;
        var (along, inward) = (Vector2.Dot(from, wall.Forward), -Vector2.Dot(from, wall.Out));
        const float Washed = 0.07f;
        return Math.Min(_layout.Top(laid.Stone.Wall, along) - position.Y, Math.Min(inward, _plan.Thickness(position.Y) - inward) - Washed);
    }

    // How deep a point lies behind the nearest side one can see.
    private float Depth(in LaidStone laid, Vector3 position)
    {
        if (laid.IsFree)
        {
            return Sunk(laid, position);
        }

        // Of a lintel inside the wall one sees the underside alone.
        var from = position - laid.Centre;
        var depth = laid.Stone is { Kind: BuildingStoneKind.Lintel, Side: 0 } ? float.MaxValue : (laid.Size.Z * 0.5f) - Vector3.Dot(from, laid.Z);
        depth = laid.IsEdge ? Math.Min(depth, Sunk(laid, position)) : depth;
        depth = laid.Second == default ? depth : Math.Min(depth, Behind(laid, laid.Second, from));
        return laid.Third == default ? depth : Math.Min(depth, Behind(laid, laid.Third, from));

        static float Behind(in LaidStone laid, Vector3 side, Vector3 from) =>
            (MathF.Abs(Vector3.Dot(side, laid.X)) > 0.5f ? laid.Size.X : MathF.Abs(Vector3.Dot(side, laid.Z)) > 0.5f ? laid.Size.Z : laid.Size.Y) * 0.5f - Vector3.Dot(from, side);
    }

    // The colour word: R moss, G hollows and joints, B the stone's tint, A lichen.
    private uint Colour(in LaidStone laid, Vector3 position, Vector3 normal, float hollow) =>
        Byte(_growth.Moss(position, normal, hollow)) | (Byte(hollow) << 8) | (laid.Stone.Bits >> 24 << 16) | (Byte(_growth.Lichen(position, normal)) << 24);

    // One stone as a few flat pieces: the sides one can see. With thrift 1 the first alone, and with thrift 2 as many stones
    // as there is room for. Never false then: the core stands behind.
    private bool Plain(ref MeshDraft draft, in LaidStone laid, int thrift, Vector3 origin, int budget)
    {
        var dice = new Dice(new Seed(laid.Stone.Bits));
        var frame = Place(laid, ref dice);
        var stone = laid;

        // All round where the sky can stand behind it; what lies on the ground needs no underside.
        Span<Vector3> sides = laid.IsFree || laid.IsEdge
            ? [laid.IsFree ? Vector3.UnitY : Vector3.UnitZ, laid.IsFree ? Vector3.UnitZ : Vector3.UnitY, -Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitX, laid.Stone.Kind == BuildingStoneKind.Fallen ? default : -Vector3.UnitY]
            : [Vector3.UnitZ, Local(laid, frame, laid.Second), Local(laid, frame, laid.Third)];
        var count = 0;
        foreach (var side in sides)
        {
            if (side != default && (thrift == 0 || count == 0))
            {
                sides[count++] = side;
            }
        }

        if (draft.Triangles + (count * 2) > budget || draft.VertexCount + (count * 4) > draft.MaxVertices)
        {
            return thrift == 2;
        }

        // No corner quite square, or a wall far off is one of bricks; but two sides share theirs, so nothing shows between them.
        Span<Vector2> corners = stackalloc Vector2[8];
        foreach (ref var corner in corners)
        {
            corner = new Vector2(dice.In(0.84f, 1), dice.In(0.78f, 1));
        }

        for (var i = 0; i < count; i++)
        {
            StoneRock.Flat(ref draft, frame, laid.Size * 0.5f, sides[i], ref dice, origin, (position, normal, hollow, _) => Colour(stone, position, normal, hollow), corners);
        }

        return true;

        // A side one can see in the stone's own axes.
        static Vector3 Local(in LaidStone laid, in StoneFrame frame, Vector3 side) => side == default
            ? default
            : new Vector3(MathF.Round(Vector3.Dot(side, laid.X)), MathF.Round(Vector3.Dot(side, frame.Y)), MathF.Round(Vector3.Dot(side, laid.Z)));
    }

    // What the stones stand in, as far as this panel goes: both faces, the insides of openings, and the top.
    private void Core(ref MeshDraft draft, in PanelRange range, float step, Vector3 origin)
    {
        var wall = range.Wall;
        var at = _plan.Walls[wall];
        var next = _plan.Walls[_plan.Next(wall)].Convex;
        draft.StartPart(StoneBuildingSlots.Core);

        // The faces, with the openings' edges among the grid's lines.
        for (var side = 1; side >= -1; side -= 2)
        {
            var thickness = _plan.Thickness((range.Low + range.High) * 0.5f);
            var (begin, end) = side > 0 ? (0, at.Length) : (at.Convex ? 0 : -thickness, next ? at.Length : at.Length + thickness);
            var (from, to) = (range.From <= 0 ? begin : Math.Max(begin, range.From), range.IsLast ? end : Math.Min(end, range.To));
            if (to - from > 0.01f)
            {
                FaceCore(ref draft, wall, side, from, to, range.Low, range.High, side > 0 ? 0 : thickness, step, origin);
            }
        }

        foreach (var opening in _layout.Openings)
        {
            if (opening.Wall == wall && range.Holds((opening.Inside.From + opening.Inside.To) * 0.5f, (opening.Low + opening.High) * 0.5f))
            {
                OpeningCore(ref draft, opening, origin);
            }
        }

        TopCore(ref draft, range, step, origin, sod: false);
        if (_recipe.Growth is { Turf: > 0 })
        {
            draft.StartPart(StoneBuildingSlots.Turf);
            TopCore(ref draft, range, step, origin, sod: true);
        }
    }

    private void FaceCore(ref MeshDraft draft, int wall, int side, float from, float to, float low, float high, float inward, float step, Vector3 origin)
    {
        var (columns, rows) = (Lines(from, to, step), Lines(low, high, step));
        foreach (var opening in _layout.Openings)
        {
            if (opening.Wall == wall && (side < 0 || !opening.IsNiche))
            {
                var (a, b) = side > 0 ? opening.Outside : opening.Inside;
                Line(columns, a);
                Line(columns, b);
                Line(rows, opening.Low);
                Line(rows, opening.High);
            }
        }

        foreach (var block in _layout.Blocks(wall))
        {
            Line(columns, block.From);
        }

        var at = _plan.Walls[wall];
        var next = _plan.Walls[_plan.Next(wall)].Convex;
        if (side < 0)
        {
            Line(columns, inward);
            Line(columns, at.Length - inward);
            Line(rows, _layout.Top(_plan.Next(wall), 0));
            Line(rows, _layout.Top((wall + _plan.Walls.Length - 1) % _plan.Walls.Length, float.MaxValue));
        }

        var outward = at.Out * side;
        for (var i = 0; i + 1 < columns.Count; i++)
        {
            var (a, b) = (columns[i], columns[i + 1]);
            var block = _layout.BlockAt(wall, (a + b) * 0.5f);
            var (topA, topB) = (_layout.Top(wall, a, block), _layout.Top(wall, b, block));
            for (var j = 0; j + 1 < rows.Count && rows[j] < Math.Max(topA, topB); j++)
            {
                var (along, height) = ((a + b) * 0.5f, (rows[j] + rows[j + 1]) * 0.5f);
                if (Open(along, height) || !HasRoom(ref draft))
                {
                    continue;
                }

                var first = draft.VertexCount;
                Point(ref draft, a, Math.Min(rows[j], topA));
                Point(ref draft, b, Math.Min(rows[j], topB));
                Point(ref draft, b, Math.Min(rows[j + 1], topB));
                Point(ref draft, a, Math.Min(rows[j + 1], topA));
                Quad(ref draft, first, new Vector3(outward.X, 0, outward.Y));
            }
        }

        bool Open(float along, float height)
        {
            // Inside, the walls that meet this one cover its ends as high as they stand.
            if (side < 0 && ((at.Convex && along < inward && !_layout.IsAbove(wall, false, height)) || (next && along > at.Length - inward && !_layout.IsAbove(wall, true, height))))
            {
                return true;
            }

            foreach (var opening in _layout.Openings)
            {
                var (a, b) = side > 0 ? opening.Outside : opening.Inside;
                if (opening.Wall == wall && (side < 0 || !opening.IsNiche) && along > a && along < b && height > opening.Low && height < opening.High)
                {
                    return true;
                }
            }

            return false;
        }

        void Point(ref MeshDraft draft, float along, float height)
        {
            // At an edge the lime lies as deep on both of its sides, so its two sheets meet there and neither stands out.
            var edge = Edge(along, height);
            var flat = _plan.Point(wall, along, inward);
            var depth = edge == default ? Recess(new Vector3(flat.X, height, flat.Y)) : EdgeRecess;
            flat = _plan.Point(wall, along + (edge.X * EdgeRecess), inward + (side * depth));
            Vertex(ref draft, new Vector3(flat.X, height + (edge.Y * EdgeRecess), flat.Y), new Vector3(outward.X, 0, outward.Y), new Vector2(along, height), depth, origin);
        }

        // Which way the lime draws back from an edge at a point, along the wall and up it.
        Vector2 Edge(float along, float height)
        {
            var back = Vector2.Zero;
            if (side > 0)
            {
                back.X = Is(along, 0) ? (at.Convex ? 1 : -1) : Is(along, at.Length) ? (next ? -1 : 1) : 0;
            }
            else
            {
                back.X = Is(along, 0) || Is(along, -inward) || (next && Is(along, at.Length - inward)) ? 1 : Is(along, at.Length) || Is(along, at.Length + inward) || (at.Convex && Is(along, inward)) ? -1 : 0;
            }

            foreach (var opening in _layout.Openings)
            {
                var (a, b) = side > 0 ? opening.Outside : opening.Inside;
                if (opening.Wall == wall && (side < 0 || !opening.IsNiche) && along > a - Same && along < b + Same && height > opening.Low - Same && height < opening.High + Same)
                {
                    back.X = Is(along, a) ? -1 : Is(along, b) ? 1 : back.X;
                    back.Y = Is(height, opening.Low) ? -1 : Is(height, opening.High) ? 1 : 0;
                }
            }

            return back;
        }

        static bool Is(float a, float b) => MathF.Abs(a - b) < Same;

        static List<float> Lines(float from, float to, float step)
        {
            var count = Math.Max(1, (int)MathF.Ceiling((to - from) / step));
            var lines = new List<float>(count + 1);
            for (var i = 0; i <= count; i++)
            {
                lines.Add(from + ((to - from) * i / count));
            }

            return lines;
        }

        // A line of its own for an edge inside; the nearest one moves there if it is near.
        static void Line(List<float> lines, float at)
        {
            if (at <= lines[0] + 0.005f || at >= lines[^1] - 0.005f)
            {
                return;
            }

            var i = lines.FindIndex(l => l > at);
            if (at - lines[i - 1] > 0.002f)
            {
                lines.Insert(i, at);
            }
        }
    }

    // How deep it lies at every edge.
    private float EdgeRecess => _recipe.Stonework.IsDry ? 0.05f : _recipe.Stonework.JointDepth;

    // How deep the lime lies: nearly flush, uneven, and washed out in places.
    private float Recess(Vector3 at)
    {
        if (_recipe.Stonework.IsDry)
        {
            return DryCore;
        }

        var washed = _recipe.Ruin is { } ruin ? Math.Clamp((ruin.Washed - 0.5f - (0.8f * Sample(_rain, at))) * 3, 0, 1) : 0;
        return _recipe.Stonework.JointDepth + (0.006f * Sample(_rough, at)) + (0.045f * washed);
    }

    // The sides, the sill, the head and for a niche the back, a little behind the stones that line them.
    private void OpeningCore(ref MeshDraft draft, in LaidOpening opening, Vector3 origin)
    {
        var o = opening;
        var wall = opening.Wall;
        var at = _plan.Walls[wall];
        var middle = (opening.Inside.From + opening.Inside.To) * 0.5f;
        var standing = _layout.Top(wall, middle);
        var top = Math.Min(opening.High, standing);
        if (top <= opening.Low + 0.02f)
        {
            return;
        }

        var forward = new Vector3(at.Forward.X, 0, at.Forward.Y);
        Side(ref draft, forward, false, opening.Low, top);
        Side(ref draft, -forward, true, opening.Low, top);
        Flat(ref draft, Vector3.UnitY, opening.Low);
        if (standing > opening.High + Same || (opening.IsHole && top == opening.High))
        {
            Flat(ref draft, -Vector3.UnitY, opening.High);
        }

        if (opening.IsNiche && HasRoom(ref draft))
        {
            var first = draft.VertexCount;
            var inside = new Vector3(-at.Out.X, 0, -at.Out.Y);
            Corner(ref draft, false, false, opening.Low, inside);
            Corner(ref draft, true, false, opening.Low, inside);
            Corner(ref draft, true, false, top, inside);
            Corner(ref draft, false, false, top, inside);
            Quad(ref draft, first, inside);
        }

        void Side(ref MeshDraft draft, Vector3 outward, bool atTo, float low, float high)
        {
            if (!HasRoom(ref draft))
            {
                return;
            }

            var first = draft.VertexCount;
            Corner(ref draft, atTo, false, low, outward);
            Corner(ref draft, atTo, true, low, outward);
            Corner(ref draft, atTo, true, high, outward);
            Corner(ref draft, atTo, false, high, outward);
            Quad(ref draft, first, outward);
        }

        void Flat(ref MeshDraft draft, Vector3 outward, float height)
        {
            if (!HasRoom(ref draft))
            {
                return;
            }

            var first = draft.VertexCount;
            Corner(ref draft, false, false, height, outward);
            Corner(ref draft, true, false, height, outward);
            Corner(ref draft, true, true, height, outward);
            Corner(ref draft, false, true, height, outward);
            Quad(ref draft, first, outward);
        }

        // One of the opening's eight corners, drawn back into the wall on every side of it.
        void Corner(ref MeshDraft draft, bool atTo, bool isFar, float height, Vector3 outward)
        {
            var (from, to) = isFar ? o.Inside : o.Outside;
            var back = EdgeRecess;
            var (along, inward) = (atTo ? to + back : from - back, isFar ? o.Far - back : o.IsNiche ? o.Near - back : back);
            var flat = _plan.Point(wall, along, inward);
            var up = height + (height == o.Low ? -back : height == o.High ? back : 0);
            Vertex(ref draft, new Vector3(flat.X, up, flat.Y), outward, new Vector2(along + inward, up + inward), o.IsHole ? DryCore : back, origin);
        }
    }

    // The top from face to face, uneven where the wall has broken off, or the sod on it.
    private void TopCore(ref MeshDraft draft, in PanelRange range, float step, Vector3 origin, bool sod)
    {
        var wall = range.Wall;
        var thickness = _plan.Thickness(_plan.Top);
        var (begin, end) = _layout.TopSpan(wall, thickness);
        var own = _plan.Own(wall, thickness).To;
        var (from, to) = (range.From <= 0 ? begin : range.From, range.IsLast ? end : Math.Min(end, range.To));
        if (to - from < 0.01f)
        {
            return;
        }

        var rows = Math.Max(2, (int)MathF.Ceiling(thickness / step));
        var blocks = _layout.Blocks(wall);
        for (var n = 0; n < blocks.Length; n++)
        {
            var block = blocks[n];
            var (begins, ends) = (Math.Max(from, block.From), n == blocks.Length - 1 ? to : Math.Min(to, block.To));
            ends = block.IsBroken ? Math.Min(ends, own) : ends;
            if (ends - begins > 0.005f && range.Holds((range.From + range.To) * 0.5f, _layout.Top(wall, (begins + ends) * 0.5f, block) - PanelRange.Least))
            {
                // Between the openings that have lost their upper edge: nothing lies over those, and over a niche only the wall behind it.
                var start = new Border(begins, null, false, block.StepsAtFrom);
                foreach (var opening in _layout.Openings)
                {
                    if (block.IsBroken && opening.Wall == wall && !opening.IsHole && block.Height > opening.Low + Same && block.Height < opening.High + Same
                        && Math.Max(opening.Inside.To, opening.Outside.To) > begins && Math.Min(opening.Inside.From, opening.Outside.From) < ends)
                    {
                        var (left, right) = (new Border(ends, opening, false, true), new Border(begins, opening, true, true));
                        Piece(ref draft, block, start, left, begins, ends, 0, 1);
                        if (opening.IsNiche)
                        {
                            Piece(ref draft, block, left, right, begins, ends, 0, opening.Near / opening.Far);
                        }

                        start = right;
                    }
                }

                Piece(ref draft, block, start, new Border(ends, null, false, block.StepsAtTo), begins, ends, 0, 1);
            }

            // Where the top steps up, the wall's inside as a small face across it.
            if (!sod && n > 0 && block.From >= from && (block.From < to || (range.IsLast && block.From <= to + 0.001f)))
            {
                Step(ref draft, block.From, _layout.Top(wall, block.From, blocks[n - 1]), _layout.Top(wall, block.From, block), range);
            }
        }

        // The top between two borders, from one share of the wall's thickness to another.
        void Piece(ref MeshDraft draft, in BuildingLayout.Block block, in Border left, in Border right, float begins, float ends, float outer, float inner)
        {
            var deep = Deep(block);
            var most = Math.Max(right.At(0, begins, ends) - left.At(0, begins, ends), right.At(deep, begins, ends) - left.At(deep, begins, ends));
            if (most < 0.005f)
            {
                return;
            }

            var columns = Math.Max(block.IsBroken ? 2 : 1, (int)MathF.Ceiling(most / step));
            for (var i = 0; i < columns; i++)
            {
                for (var j = 0; j < rows; j++)
                {
                    var (near, far) = (outer + ((inner - outer) * j / rows), j == rows - 1 ? inner : outer + ((inner - outer) * (j + 1) / rows));
                    var middle = Lifted((i + 0.5f) / columns, (near + far) * 0.5f, block, left, right, begins, ends, out _, out _);
                    if ((Sod(middle, block) > 0.1f) == sod && HasRoom(ref draft))
                    {
                        var first = draft.VertexCount;
                        Point(ref draft, i / (float)columns, near, block, left, right, begins, ends);
                        Point(ref draft, i / (float)columns, far, block, left, right, begins, ends);
                        Point(ref draft, (i + 1f) / columns, far, block, left, right, begins, ends);
                        Point(ref draft, (i + 1f) / columns, near, block, left, right, begins, ends);
                        Quad(ref draft, first, Vector3.UnitY);
                    }
                }
            }
        }

        void Step(ref MeshDraft draft, float along, float before, float after, in PanelRange range)
        {
            var (low, high) = (Math.Max(range.Low, Math.Min(before, after)), range.IsHighest ? float.MaxValue : range.High);
            high = Math.Min(high, Math.Max(before, after));
            if (high - low < 0.03f || !HasRoom(ref draft))
            {
                return;
            }

            var forward = _plan.Walls[wall].Forward * (after > before ? -1 : 1);
            var outward = new Vector3(forward.X, 0, forward.Y);
            var here = _plan.Thickness((low + high) * 0.5f);
            var first = draft.VertexCount;
            foreach (var (inward, height) in ((float, float)[])[(EdgeRecess, low), (here - EdgeRecess, low), (here - EdgeRecess, high), (EdgeRecess, high)])
            {
                var flat = _plan.Point(wall, along, inward);
                Vertex(ref draft, new Vector3(flat.X, height, flat.Y), outward, new Vector2(inward, height), 0.04f, origin);
            }

            Quad(ref draft, first, outward);
        }

        float Sod(Vector3 at, in BuildingLayout.Block block) => _growth.Sod(at) * (block.IsBroken ? block.Level : 0);

        float Deep(in BuildingLayout.Block block) => block.IsBroken ? _plan.Thickness(block.Height) : thickness;

        // across: 0 at the left border, 1 at the right one.
        Vector3 Lifted(float across, float share, in BuildingLayout.Block block, in Border left, in Border right, float begins, float ends, out float along, out float lift)
        {
            var inward = Deep(block) * share;
            var (a, b) = (left.At(inward, begins, ends), right.At(inward, begins, ends));
            along = a + ((b - a) * across);
            var top = _layout.Top(wall, along, block);
            var flat = _plan.Point(wall, along, _plan.Thickness(top) * share);
            var at = new Vector3(flat.X, top, flat.Y);

            // Highest in the middle: the rough inside stands longer than the faces. Down to nothing where the top steps.
            var crown = 4 * share * (1 - share);
            var end = Math.Clamp(Math.Min(left.IsFree ? along - a : 1, right.IsFree ? b - along : 1) / 0.2f, 0, 1);
            lift = block.IsBroken ? crown * end * (0.05f + (0.04f * Sample(_rough, at)) + (0.1f * Sod(at, block))) : 0;
            return at;
        }

        void Point(ref MeshDraft draft, float across, float share, in BuildingLayout.Block block, in Border left, in Border right, float begins, float ends)
        {
            // Sod hangs over the edge a little; lime ends where the faces' lime does.
            var at = Lifted(across, share, block, left, right, begins, ends, out var along, out var lift);
            var over = Sod(at, block);
            var back = (share is 0 ? 1 : share is 1 ? -1 : 0) * float.Lerp(EdgeRecess, -0.035f, over);
            along += Math.Abs(along) < Same && _plan.Walls[wall].Convex ? EdgeRecess : 0;
            var flat = _plan.Point(wall, along, (_plan.Thickness(at.Y) * share) + back);
            Vertex(ref draft, new Vector3(flat.X, at.Y + (share is 0 or 1 ? over * -0.05f : lift), flat.Y), Vector3.UnitY, new Vector2(at.X, at.Z), 0, origin, sod);
        }
    }

    // One end of a piece of a wall's top: a place along the wall, or a side of an opening, which may run askew through it.
    private readonly record struct Border(float Along, LaidOpening? Opening, bool AtTo, bool IsFree)
    {
        public float At(float inward, float from, float to)
        {
            if (Opening is not { } opening)
            {
                return Along;
            }

            var (a, b) = opening.At(inward);
            return Math.Clamp(AtTo ? b : a, from, to);
        }
    }

    // The mound's own surface at a point, under the ground outside it.
    private float Heaped(Vector2 at)
    {
        var mound = _plan.Mound(at);
        return _plan.Ground(at) + Math.Max(mound, -0.3f) + (Math.Clamp(mound * 3, 0, 1) * 0.1f * Sample(_rough, new Vector3(at.X * 0.4f, 0, at.Y * 0.4f)));
    }

    // The mound over the ground, sunk into it at its edge, first where it is bare and then where sod covers it.
    private void Heap(ref MeshDraft draft, Vector2 min, Vector2 max, float step, Vector3 origin)
    {
        var (columns, rows) = ((int)MathF.Ceiling((max.X - min.X) / step), (int)MathF.Ceiling((max.Y - min.Y) / step));
        for (var part = StoneBuildingSlots.Core; part <= StoneBuildingSlots.Turf; part++)
        {
            draft.StartPart(part);
            var sod = part == StoneBuildingSlots.Turf;
            for (var j = 0; j < rows; j++)
            {
                for (var i = 0; i < columns; i++)
                {
                    var low = min + (new Vector2(i, j) * step);
                    var (a, b, c, d) = (low, low + new Vector2(0, step), low + new Vector2(step, step), low + new Vector2(step, 0));
                    var middle = low + new Vector2(step * 0.5f);
                    if (Math.Max(Math.Max(_plan.Mound(a), _plan.Mound(b)), Math.Max(_plan.Mound(c), _plan.Mound(d))) > 0
                        && (_growth.Sod(new Vector3(middle.X, 0, middle.Y)) > 0.1f) == sod && HasRoom(ref draft))
                    {
                        var first = draft.VertexCount;
                        Point(ref draft, a, sod);
                        Point(ref draft, b, sod);
                        Point(ref draft, c, sod);
                        Point(ref draft, d, sod);
                        Quad(ref draft, first, Vector3.UnitY);
                    }
                }
            }
        }

        void Point(ref MeshDraft draft, Vector2 at, bool sod)
        {
            var normal = Vector3.Normalize(new Vector3(Heaped(at - new Vector2(0.15f, 0)) - Heaped(at + new Vector2(0.15f, 0)), 0.3f, Heaped(at - new Vector2(0, 0.15f)) - Heaped(at + new Vector2(0, 0.15f))));

            // Where no sod lies the mound is dirt between stones, as dark as a deep joint.
            Vertex(ref draft, new Vector3(at.X, Heaped(at), at.Y), normal, at, DryCore, origin, sod);
        }
    }

    private void Vertex(ref MeshDraft draft, Vector3 at, Vector3 normal, Vector2 uv, float depth, Vector3 origin, bool isSod = false)
    {
        var tangent = MathF.Abs(normal.Y) > 0.5f ? Vector3.UnitX : Vector3.Cross(Vector3.UnitY, normal);
        tangent = Vector3.Normalize(tangent - (normal * Vector3.Dot(tangent, normal)));
        var hollow = Math.Clamp(depth / DryCore, 0, 1);
        draft.AddVertex(new MeshFileVertex
        {
            Position = at - origin,
            Normal = normal,
            Tangent = new Vector4(tangent, 1),
            TexCoord0 = new Vector2(uv.X, -uv.Y),

            // No moss or lichen on sod: it has its own colour.
            Color = isSod ? 0x80u << 16 : Byte(_growth.Moss(at, normal, hollow)) | (Byte(hollow) << 8) | (0x80u << 16) | (Byte(_growth.Lichen(at, normal) * 0.5f) << 24),
        });
    }

    // Whether two more triangles fit behind the stones.
    private bool HasRoom(ref MeshDraft draft)
    {
        var fits = draft.Triangles + 2 <= _most && draft.VertexCount + 4 <= draft.MaxVertices;
        _isOver |= !fits;
        return fits;
    }

    // The last four vertices as two triangles that face a way, whichever way round they were added.
    private static void Quad(ref MeshDraft draft, int first, Vector3 outward)
    {
        var (a, b, c, d) = (draft.Vertices[first].Position, draft.Vertices[first + 1].Position, draft.Vertices[first + 2].Position, draft.Vertices[first + 3].Position);
        var front = Vector3.Dot(Vector3.Cross(c - a, d - b), outward) > 0;
        Triangle(ref draft, first, first + (front ? 1 : 2), first + (front ? 2 : 1));
        Triangle(ref draft, first, first + (front ? 2 : 3), first + (front ? 3 : 2));

        static void Triangle(ref MeshDraft draft, int a, int b, int c)
        {
            var (p, q, r) = (draft.Vertices[a].Position, draft.Vertices[b].Position, draft.Vertices[c].Position);
            if (Vector3.Cross(q - p, r - p).LengthSquared() > 1e-10f)
            {
                draft.AddTriangle(a, b, c);
            }
        }
    }

    private static float Sample(Fbm noise, Vector3 at) => (float)noise.Sample(new Brutal.Numerics.double3(at.X, at.Y, at.Z));

    private static uint Byte(float value) => (uint)((Math.Clamp(value, 0, 1) * 255) + 0.5f);
}
