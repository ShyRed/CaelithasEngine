using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>A stone in its place: a box with its axes, and the sides one can see.</summary>
/// <param name="Stone">What it is.</param>
/// <param name="Centre">The box's middle.</param>
/// <param name="X">The unit axis along the face.</param>
/// <param name="Z">The unit axis out of it; the third, up it, is Z x X.</param>
/// <param name="Size">The box's size along X, up the face and along Z.</param>
/// <param name="Second">Another side one can see, as a unit vector, or zero.</param>
/// <param name="Third">A third one, or zero.</param>
/// <param name="IsFree">Whether one can see all of it.</param>
/// <param name="Tilt">How far it may lie out of its axes, in radians.</param>
/// <param name="IsEdge">Whether it lies where the wall breaks off: one also sees what of it is outside the wall that still stands.</param>
[VisualOutput]
internal readonly record struct LaidStone(BuildingStone Stone, Vector3 Centre, Vector3 X, Vector3 Z, Vector3 Size, Vector3 Second = default, Vector3 Third = default, bool IsFree = false, float Tilt = 0.012f, bool IsEdge = false);

/// <summary>An opening as it is laid: its edges on courses, its sides in the wall's own distances.</summary>
/// <param name="Wall">Its wall.</param>
/// <param name="Outside">Its two sides on the face it opens from the outside, or at a niche's back.</param>
/// <param name="Inside">Its two sides on the inner face.</param>
/// <param name="Near">How far inside the outer face it begins: 0, or the back of a niche.</param>
/// <param name="Far">How far inside the outer face it ends: the wall's thickness.</param>
/// <param name="Low">Its lower edge.</param>
/// <param name="High">Its upper edge.</param>
/// <param name="Lintel">The upper edge of its lintel; <paramref name="High"/> for none.</param>
/// <param name="IsHole">Whether it is a beam's hole: nothing dressed about it.</param>
[VisualOutput]
internal readonly record struct LaidOpening(int Wall, (float From, float To) Outside, (float From, float To) Inside, float Near, float Far, float Low, float High, float Lintel, bool IsHole)
{
    public bool IsNiche => Near > 0;

    /// <summary>Its two sides at a depth in the wall.</summary>
    public (float From, float To) At(float inward)
    {
        var t = Math.Clamp((inward - Near) / (Far - Near), 0, 1);
        return (float.Lerp(Outside.From, Inside.From, t), float.Lerp(Outside.To, Inside.To, t));
    }
}

/// <summary>
/// Lays a building's stones: courses shared by all walls and brought level with the openings and floors, corner stones
/// long and short in turn, lintels, sills and ledges, then takes away what has fallen.
/// </summary>
[VisualOutput]
internal sealed class BuildingLayout
{
    // How deep into the wall one stone of a row reaches.
    private const float Row = 0.38f;

    private readonly StoneBuildingRecipe _recipe;
    private readonly BuildingPlan _plan;
    private readonly CourseStyle _style;
    private readonly List<LaidStone> _stones = [];
    private readonly List<LaidOpening> _openings = [];
    private readonly Block[][] _blocks;

    private BuildingLayout(in StoneBuildingRecipe recipe, BuildingPlan plan, in GenContext context)
    {
        (_recipe, _plan) = (recipe, plan);
        var work = recipe.Stonework;
        _style = new CourseStyle(work.Length * 0.5f, work.Length * 1.5f, 0.12f, Math.Max(0.5f, work.LowCourse * work.Length), Splits: 0.13f, Risers: 0.07f, Tallest: 0.45f, KeepsJoints: true);
        LayOpenings();
        _blocks = Break();
        for (var wall = 0; wall < plan.Walls.Length; wall++)
        {
            context.ThrowIfCancelled();
            Outside(wall);
            Inside(wall);
            Corners(wall);
            Ledges(wall);
            Tops(wall);
        }

        for (var i = 0; i < _openings.Count; i++)
        {
            Dress(_openings[i], recipe.Seed.Derive("opening").At((ulong)i));
        }

        Fallen();
    }

    private float[] Courses => _plan.Courses;

    public IReadOnlyList<LaidStone> Stones => _stones;

    public ReadOnlySpan<LaidOpening> Openings => CollectionsMarshal.AsSpan(_openings);

    public static BuildingLayout Lay(in StoneBuildingRecipe recipe, BuildingPlan plan, in GenContext context) => new(recipe, plan, context);

    /// <summary>The pieces of a wall between which its top steps up and down; one for a whole wall.</summary>
    public ReadOnlySpan<Block> Blocks(int wall) => _blocks[wall];

    /// <summary>The piece of a wall at a distance along it.</summary>
    public Block BlockAt(int wall, float along)
    {
        var blocks = _blocks[wall];
        foreach (ref readonly var block in blocks.AsSpan())
        {
            if (along < block.To)
            {
                return block;
            }
        }

        return blocks[^1];
    }

    /// <summary>How high the stones of a wall reach at a distance along it.</summary>
    public float Top(int wall, float along) => Top(wall, along, BlockAt(wall, along));

    /// <summary>The same with the piece known, for a point on the border of two.</summary>
    public float Top(int wall, float along, in Block block) => block.IsBroken ? block.Height : _plan.Built(wall, along);

    private Block[][] Break()
    {
        var all = new Block[_plan.Walls.Length][];
        for (var wall = 0; wall < all.Length; wall++)
        {
            var pieces = _plan.Pieces(wall);
            var blocks = all[wall] = new Block[pieces.Length];
            for (var i = 0; i < pieces.Length; i++)
            {
                // Sod keeps on a broad top, not on a stair.
                var piece = pieces[i];
                var (before, after) = (i > 0 ? piece.Standing - pieces[i - 1].Standing : 0, i + 1 < pieces.Length ? piece.Standing - pieces[i + 1].Standing : 0);
                var level = Math.Clamp(1.3f - (Math.Max(MathF.Abs(before), MathF.Abs(after)) * 1.6f), 0, 1);
                blocks[i] = new Block(piece.From, piece.To, piece.Standing, piece.IsBroken, level, MathF.Abs(before) > 0.03f, MathF.Abs(after) > 0.03f);
            }
        }

        return all;
    }

    private void LayOpenings()
    {
        foreach (var opening in Of(_recipe.Openings))
        {
            if (_plan.Edges(opening) is not var (low, high, lintel))
            {
                continue;
            }

            var far = _plan.Thickness((Courses[low] + Courses[high]) * 0.5f);
            var (from, to) = (opening.Along - (opening.Width * 0.5f), opening.Along + (opening.Width * 0.5f));
            var niche = opening.Depth > 0;
            _openings.Add(new LaidOpening(opening.Wall, (from, to), niche ? (from, to) : (from - opening.Splay, to + opening.Splay), niche ? Math.Max(0.1f, far - opening.Depth) : 0, far, Courses[low], Courses[high], Courses[lintel], false));
        }

        // Beams run the short way, so their ends lie in the walls along the long one.
        var size = Vector2.Zero;
        foreach (var wall in _plan.Walls)
        {
            size += Vector2.Abs(wall.Forward) * wall.Length;
        }

        foreach (var floor in Of(_recipe.Floors))
        {
            var high = Edge(floor.Height);
            for (var wall = 0; floor.Beams > 0 && high > 0 && wall < _plan.Walls.Length; wall++)
            {
                var at = _plan.Walls[wall];
                if (MathF.Abs(at.Forward.X) > 0.5f != size.X >= size.Y)
                {
                    continue;
                }

                var far = _plan.Thickness(Courses[high] - 0.01f);
                var count = (int)((at.Length - (2 * far) - 0.3f) / floor.Beams);
                for (var i = 0; i <= count; i++)
                {
                    var middle = (at.Length * 0.5f) + ((i - (count * 0.5f)) * floor.Beams);
                    var hole = new LaidOpening(wall, (middle - 0.11f, middle + 0.11f), (middle - 0.11f, middle + 0.11f), far - 0.28f, far, Courses[high - 1], Courses[high], Courses[high], true);
                    if (!_openings.Exists(o => o.Wall == wall && o.Low < hole.High && o.Lintel > hole.Low && o.Inside.From - 0.3f < hole.Inside.To && o.Inside.To + 0.3f > hole.Inside.From))
                    {
                        _openings.Add(hole);
                    }
                }
            }
        }

        // Along each wall, as a broken top goes from one to the next.
        _openings.Sort(static (x, y) => (x.Wall, x.Outside.From).CompareTo((y.Wall, y.Outside.From)));
    }

    private int Edge(float height) => _plan.Edge(height);

    // Long and short in turn; the other way round on the other side of a corner, so each stone is long on one side.
    private float Reach(int course, bool other) => _recipe.Stonework.Corner * ((course % 2 == 0) == other ? 0.5f : 1) * (0.92f + (0.16f * _recipe.Seed.Derive("reach").At((ulong)course).ToUnitSingle()));

    private float JambAlong(int course) => _recipe.Stonework.Corner * (course % 2 == 0 ? 0.62f : 0.36f);

    private float JambDeep(int course) => _recipe.Stonework.Corner * (course % 2 == 0 ? 0.4f : 0.7f);

    private bool Stands(int wall, float along, float top) => top <= Top(wall, along) + 0.03f;

    // Whether the wall beside a stone has come down lower than the stone.
    private bool IsEdge(int wall, float from, float to, float top) => _recipe.Ruin is not null && !(Stands(wall, from - 0.06f, top) && Stands(wall, to + 0.06f, top));

    // The pieces of a face each course fills: between the corner stones, without the openings, their jambs and lintels.
    private (float From, float To)[] Spans(int course, float from, float to, int wall, bool inside)
    {
        var middle = (Courses[course] + Courses[course + 1]) * 0.5f;
        var spans = new List<(float From, float To)> { (from, to) };
        foreach (var opening in _openings)
        {
            if (opening.Wall != wall || middle < opening.Low || middle > opening.Lintel || (!inside && opening.IsNiche))
            {
                continue;
            }

            var beside = opening.IsHole ? 0 : middle < opening.High ? JambAlong(course) : BuildingPlan.Bearing;
            var (a, b) = inside ? opening.Inside : opening.Outside;
            (a, b) = (a - beside, b + beside);
            for (var i = spans.Count - 1; i >= 0; i--)
            {
                var span = spans[i];
                if (a < span.To && b > span.From)
                {
                    spans.RemoveAt(i);
                    if (span.To - b > 0.1f)
                    {
                        spans.Insert(i, (b, span.To));
                    }

                    if (a - span.From > 0.1f)
                    {
                        spans.Insert(i, (span.From, a));
                    }
                }
            }
        }

        return [.. spans];
    }

    private void Outside(int wall)
    {
        var at = _plan.Walls[wall];
        var spans = new (float From, float To)[Courses.Length - 1][];
        for (var c = 0; c < spans.Length; c++)
        {
            spans[c] = Spans(c, at.Convex ? Reach(c, true) : 0, at.Length - (_plan.Walls[_plan.Next(wall)].Convex ? Reach(c, false) : 0), wall, false);
        }

        Face(wall, 1, Courses, spans, 0, at.Out, _recipe.Seed.Derive("outside").At((ulong)wall));
    }

    // The inner face, storey by storey, as each lies further out than the one below.
    private void Inside(int wall)
    {
        var at = _plan.Walls[wall];
        var next = _plan.Walls[_plan.Next(wall)].Convex;
        var floor = Edge(0);
        for (var c = Edge(Foot(wall)); c < Courses.Length - 1;)
        {
            // What lies below the floor is a face of its own, so the ground changes no stone above it.
            var thickness = _plan.Thickness((Courses[c] + Courses[c + 1]) * 0.5f);
            var first = c;
            var spans = new List<(float From, float To)[]>();
            for (; c < Courses.Length - 1 && (c != floor || first == floor) && _plan.Thickness((Courses[c] + Courses[c + 1]) * 0.5f) == thickness; c++)
            {
                // Over a lower wall beside it, as over the eaves beside a gable, the inner face goes on to the corner.
                var middle = (Courses[c] + Courses[c + 1]) * 0.5f;
                var from = !at.Convex ? -thickness + Reach(c, true) : WasAbove(wall, false, middle) ? 0 : thickness;
                var to = !next ? at.Length + thickness - Reach(c, false) : WasAbove(wall, true, middle) ? at.Length : at.Length - thickness;
                spans.Add(Spans(c, from, to, wall, true));
            }

            Face(wall, -1, Courses.AsSpan(first, spans.Count + 1), spans, thickness, -at.Out, _recipe.Seed.Derive("inside").At((ulong)((wall * 64) + first)));
        }
    }

    // Where a wall's inner face begins: at the floor, or below the ground where that lies lower inside.
    private float Foot(int wall)
    {
        var lowest = 0f;
        for (var along = 0f; _recipe.Ground is not null && along < _plan.Walls[wall].Length; along += 0.5f)
        {
            lowest = Math.Min(lowest, _plan.Ground(_plan.Point(wall, along, _recipe.Thickness + 0.1f)) - 0.15f);
        }

        return lowest;
    }

    // The same for the building as it was, so ruin moves no stone.
    private bool WasAbove(int wall, bool atEnd, float height)
    {
        var other = atEnd ? _plan.Next(wall) : (wall + _plan.Walls.Length - 1) % _plan.Walls.Length;
        return height > _plan.Built(other, atEnd ? 0 : _plan.Walls[other].Length);
    }

    /// <summary>
    /// The piece of a wall whose top is its own: without the corner that the next wall's covers, except where this wall
    /// rises above that one inside the corner, as a gable does from the eaves.
    /// </summary>
    public (float From, float To) TopSpan(int wall, float thickness)
    {
        var (from, to) = _plan.Own(wall, thickness);
        var length = _plan.Walls[wall].Length;
        return (from, to < length && _plan.Built(wall, to) > _plan.Built(_plan.Next(wall), 0) + 0.03f ? length : to);
    }

    /// <summary>Whether a height lies over the top of the wall that meets this one at its first corner or its last.</summary>
    public bool IsAbove(int wall, bool atEnd, float height)
    {
        var other = atEnd ? _plan.Next(wall) : (wall + _plan.Walls.Length - 1) % _plan.Walls.Length;
        return height > Top(other, atEnd ? 0 : _plan.Walls[other].Length);
    }

    private void Face(int wall, int side, ReadOnlySpan<float> courses, IReadOnlyList<(float From, float To)[]> spans, float inward, Vector2 outward, Seed seed)
    {
        var forward = _plan.Walls[wall].Forward;
        Coursing.Lay(courses, spans, _style, new Dice(seed), (along, top) => Stands(wall, along, top), (ref Dice dice, float from, float to, float bottom, float top) =>
        {
            // Drawn for a stone that has fallen as well, so ruin changes none of the others.
            var (depth, jut, bits) = (dice.In(0.2f, 0.3f), dice.In(0.004f, 0.026f), dice.Bits());

            // Under a gable's slope a stone is cut where it would stand out of it, and a lower one fills the rest.
            var (a, b) = (from, to);
            for (var i = 0; i < 12 && a < b && _plan.Built(wall, a) < top - 0.03f; i++)
            {
                a += (to - from) / 12;
            }

            for (var i = 0; i < 12 && a < b && _plan.Built(wall, b) < top - 0.03f; i++)
            {
                b -= (to - from) / 12;
            }

            Piece(from, a, 0.12f, bits * 3);
            Piece(a, b, 0.05f, bits);
            Piece(b, to, 0.12f, bits * 5);

            void Piece(float from, float to, float least, uint bits)
            {
                var along = (from + to) * 0.5f;
                var high = Math.Min(top, _plan.Built(wall, along));
                if (to - from >= least - 0.001f && high - bottom >= Math.Min(top - bottom, 0.07f) && Stands(wall, along, high) && (side < 0 || !IsBuried(wall, along, high)))
                {
                    Add(new BuildingStone(BuildingStoneKind.Face, wall, side, from, to, bottom, high, bits), _plan.Point(wall, along, inward + (side * ((depth * 0.5f) - jut))), new Vector3(to - from, high - bottom, depth), forward, outward);
                }
            }
        });
    }

    // Whether the ground hides a stone of the outer face altogether; only a Recipe that names its ground can tell.
    private bool IsBuried(int wall, float along, float top) => _recipe.Ground is not null && top < _plan.Ground(_plan.Point(wall, along, -0.3f)) - 0.25f;

    // The stones that stand at a wall's first corner, on the outside where it stands out and on the inside in the angle of an L.
    private void Corners(int wall)
    {
        var at = _plan.Walls[wall];
        var before = (wall + _plan.Walls.Length - 1) % _plan.Walls.Length;
        var dice = new Dice(_recipe.Seed.Derive("corner").At((ulong)wall));
        for (var c = at.Convex ? 0 : Edge(0); c < Courses.Length - 1; c++)
        {
            var (bottom, top) = (Courses[c], Courses[c + 1]);
            var bits = dice.Bits();
            if (!Stands(wall, 0.1f, top) || !Stands(before, _plan.Walls[before].Length - 0.1f, top) || (at.Convex && IsBuried(wall, 0, top)))
            {
                continue;
            }

            // From the corner back along the wall before by one length, and along this wall by the other.
            var (back, on) = (Reach(c, false), Reach(c, true));
            var corner = at.Start;
            var (alongBack, alongOn) = (-_plan.Walls[before].Forward, at.Forward);
            if (!at.Convex)
            {
                corner -= (alongBack + alongOn) * _plan.Thickness((bottom + top) * 0.5f);
            }

            var middle = corner + (alongBack * ((back * 0.5f) - 0.02f)) + (alongOn * ((on * 0.5f) - 0.02f));
            _stones.Add(new LaidStone(
                new BuildingStone(BuildingStoneKind.Corner, wall, at.Convex ? 1 : -1, 0, on, bottom, top, bits), Flat(middle, (bottom + top) * 0.5f), Axis(-alongOn), Flat(-alongOn, 0),
                Jointed(new Vector3(back, top - bottom, on)), Flat(-alongBack, 0)));
        }
    }

    // The floors' ledges: slabs on the wall below, before the thinner one above.
    private void Ledges(int wall)
    {
        foreach (var floor in Of(_recipe.Floors))
        {
            var height = Courses[Edge(floor.Height)];
            var (below, above) = (_plan.Thickness(height - 0.01f), _plan.Thickness(height + 0.01f));
            if (below - above > 0.05f)
            {
                var (from, to) = _plan.Own(wall, below);
                Slabs(wall, from + (_plan.Walls[wall].Convex ? below : -below), to, above, below, height, _recipe.Seed.Derive("ledge").At((ulong)((wall * 16) + (int)(floor.Height * 4))));
            }
        }
    }

    private void Slabs(int wall, float from, float to, float near, float far, float height, Seed seed)
    {
        var dice = new Dice(seed);
        for (var at = from; at < to - 0.05f;)
        {
            var next = to - at < 0.9f ? to : at + dice.In(0.35f, 0.7f);
            var along = (at + next) * 0.5f;
            var bits = dice.Bits();
            if (Stands(wall, along, height) && !_openings.Exists(o => o.Wall == wall && o.Low < height - 0.02f && o.High > height + 0.02f && next > o.Inside.From && at < o.Inside.To))
            {
                Slab(wall, at, next, near, far, height, height, 0.1f, bits, -_plan.Walls[wall].Out);
            }

            at = next;
        }
    }

    // A flat stone whose upper side goes from one height to another, from one depth in the wall to another.
    private void Slab(int wall, float from, float to, float near, float far, float begin, float end, float thick, uint bits, Vector2 front)
    {
        var at = _plan.Walls[wall];
        var height = (begin + end) * 0.5f;
        var along = Vector3.Normalize(Flat(at.Forward * (to - from), end - begin));
        var across = Vector3.Cross(along, Flat(at.Out, 0));
        across *= across.Y < 0 ? -1 : 1;
        _stones.Add(new LaidStone(
            new BuildingStone(BuildingStoneKind.Slab, wall, 0, from, to, height - thick, height, bits),
            Flat(_plan.Point(wall, (from + to) * 0.5f, (near + far) * 0.5f), height - (thick * 0.5f) + 0.018f), along, across,
            Jointed(new Vector3((to - from) / Math.Max(Vector3.Dot(along, Flat(at.Forward, 0)), 0.3f), far - near, thick)), Flat(front, 0)));
    }

    // The wall's top: slabs in rows where it is as built, and where it has broken off its rough inside.
    private void Tops(int wall)
    {
        var dice = new Dice(_recipe.Seed.Derive("top").At((ulong)wall));
        var growth = new GrowthPattern(_recipe.Growth ?? default, _recipe.Seed.Derive("growth"));
        var thickness = _plan.Thickness(_plan.Top);
        var rows = Math.Max(1, (int)MathF.Round(thickness / 0.42f));
        var (begin, end) = TopSpan(wall, thickness);
        var own = _plan.Own(wall, thickness).To;
        for (var row = 0; row < rows; row++)
        {
            for (var at = begin; at < end - 0.05f;)
            {
                var next = Math.Min(end, at + dice.In(0.28f, 0.62f));
                next = end - next < 0.15f ? end : next;
                var along = (at + next) * 0.5f;
                var block = BlockAt(wall, along);
                var standing = Top(wall, along, block);
                var bits = dice.Bits();
                var here = _plan.Thickness(standing);
                var (near, far) = (here * row / rows, here * (row + 1) / rows);
                if (!block.IsBroken)
                {
                    Slab(wall, at, next, near, far, _plan.Built(wall, at), _plan.Built(wall, next), 0.11f, bits, row == 0 ? _plan.Walls[wall].Out : row == rows - 1 ? -_plan.Walls[wall].Out : default);
                }
                else if (standing > 0.2f && along < own && !_openings.Exists(o => o.Wall == wall && standing > o.Low && standing < o.Lintel && next > o.Inside.From && at < o.Inside.To))
                {
                    // The rough inside: small stones pressed into the lime, higher in the middle, as the faces go first.
                    // Few come through where sod lies.
                    for (var half = 0; half < 2; half++)
                    {
                        var size = new Vector3(dice.In(0.18f, 0.4f), dice.In(0.11f, 0.22f), dice.In(0.15f, 0.3f));
                        var (out_, share) = (float.Lerp(at, next, (half + dice.In(0.2f, 0.8f)) * 0.5f), (row + dice.In(0.15f, 0.85f)) / rows);
                        var (turned, roll, stone) = (dice.In(0, MathF.Tau), dice.In(0, 1), dice.Bits());
                        var height = standing + (0.3f * share * (1 - share)) + (size.Y * dice.In(0.1f, 0.5f));
                        var point = _plan.Point(wall, out_, Math.Clamp(here * share, 0.12f, here - 0.12f));
                        if (roll < 0.95f - (0.85f * growth.Sod(Flat(point, standing)) * block.Level))
                        {
                            _stones.Add(new LaidStone(
                                new BuildingStone(BuildingStoneKind.Core, wall, 0, out_ - 0.1f, out_ + 0.1f, height - size.Y, height, stone), Flat(point, height - (size.Y * 0.5f)),
                                new Vector3(MathF.Cos(turned), 0, MathF.Sin(turned)), new Vector3(-MathF.Sin(turned), 0, MathF.Cos(turned)), size, IsFree: true, Tilt: 0.3f));
                        }
                    }
                }

                at = next;
            }
        }

        // The rough inside where the top steps up.
        var blocks = _blocks[wall];
        for (var i = 1; i < blocks.Length; i++)
        {
            var border = blocks[i].From;
            var (before, after) = (Top(wall, border, blocks[i - 1]), Top(wall, border, blocks[i]));
            var (low, high) = (Math.Min(before, after), Math.Max(before, after));
            for (var height = low + 0.08f; height < high - 0.04f; height += dice.In(0.12f, 0.18f))
            {
                // Close together, or the lime behind them shows as a bare strip. The first and the last are the ends of the
                // faces' own stones.
                var here = _plan.Thickness(height);
                var isLast = false;
                for (var inward = 0f; !isLast; inward += dice.In(0.2f, 0.32f))
                {
                    var size = new Vector3(dice.In(0.2f, 0.36f), dice.In(0.11f, 0.19f), dice.In(0.2f, 0.32f));
                    isLast = inward > here - 0.3f;
                    var isEnd = inward == 0 || isLast;
                    var turned = isEnd ? MathF.Atan2(_plan.Walls[wall].Forward.Y, _plan.Walls[wall].Forward.X) + dice.In(-0.08f, 0.08f) : dice.In(0, MathF.Tau);
                    inward = inward == 0 ? (size.Z * 0.5f) + 0.012f : isLast ? here - (size.Z * 0.5f) - 0.012f : inward;
                    var along = border + (after > before ? 0.04f : -0.04f) + dice.In(-0.05f, 0.05f);
                    _stones.Add(new LaidStone(
                        new BuildingStone(BuildingStoneKind.Core, wall, 0, along - 0.1f, along + 0.1f, height - (size.Y * 0.5f), height + (size.Y * 0.5f), dice.Bits()),
                        Flat(_plan.Point(wall, along, inward), height), new Vector3(MathF.Cos(turned), 0, MathF.Sin(turned)), new Vector3(-MathF.Sin(turned), 0, MathF.Cos(turned)), size, IsFree: true, Tilt: 0.25f));
                }
            }
        }
    }

    // What makes an opening of a hole: stones at its sides, its reveals, lintels through the wall and a sill.
    private void Dress(in LaidOpening opening, Seed seed)
    {
        if (opening.IsHole)
        {
            return;
        }

        var dice = new Dice(seed);
        var wall = opening.Wall;
        var at = _plan.Walls[wall];
        var (first, last) = (Edge(opening.Low), Edge(opening.High));
        for (var hand = -1; hand <= 1; hand += 2)
        {
            // A hand of -1 is the side nearer to the wall's first corner.
            var (near, far) = hand < 0 ? (opening.Outside.From, opening.Inside.From) : (opening.Outside.To, opening.Inside.To);
            var length = MathF.Sqrt(((far - near) * (far - near)) + ((opening.Far - opening.Near) * (opening.Far - opening.Near)));
            var spans = new (float From, float To)[last - first][];
            for (var c = first; c < last; c++)
            {
                var (along, deep) = (JambAlong(c), Math.Min(JambDeep(c), length * 0.5f));
                spans[c - first] = [(opening.IsNiche ? 0 : deep, length - deep)];
                if (!opening.IsNiche)
                {
                    Jamb(near, 0, along, deep, c, at.Out, 1);
                }

                Jamb(far, opening.Far - deep, along, deep, c, -at.Out, -1);
            }

            // The reveal between them, a small face that looks across the opening.
            var inward = Vector2.Normalize((at.Forward * (far - near)) - (at.Out * (opening.Far - opening.Near)));
            var across = new Vector2(inward.Y, -inward.X);
            across *= Vector2.Dot(across, at.Forward) * hand > 0 ? -1 : 1;
            var begin = _plan.Point(wall, near, opening.Near);
            Coursing.Lay(Courses.AsSpan(first, last - first + 1), spans, _style, new Dice(seed.At((ulong)(hand + 2))), (_, _) => true, (ref Dice own, float from, float to, float bottom, float top) =>
            {
                if (Stands(wall, near, top))
                {
                    var middle = begin + (inward * ((from + to) * 0.5f)) - (across * 0.1f);
                    Add(new BuildingStone(BuildingStoneKind.Face, wall, 0, near, near, bottom, top, own.Bits()), middle, new Vector3(to - from, top - bottom, 0.2f), inward, across);
                }
            });

            void Jamb(float edge, float inside, float along, float deep, int c, Vector2 outward, int side)
            {
                var middle = edge + (hand * along * 0.5f);
                if (Stands(wall, middle, Courses[c + 1]))
                {
                    _stones.Add(new LaidStone(
                        new BuildingStone(BuildingStoneKind.Corner, wall, side, Math.Min(edge, edge + (hand * along)), Math.Max(edge, edge + (hand * along)), Courses[c], Courses[c + 1], dice.Bits()),
                        Flat(_plan.Point(wall, middle, inside + (deep * 0.5f)) + (outward * 0.02f), (Courses[c] + Courses[c + 1]) * 0.5f), Axis(outward), Flat(outward, 0),
                        Jointed(new Vector3(along, Courses[c + 1] - Courses[c], deep)), Flat(at.Forward * -hand, 0), IsEdge: IsEdge(wall, Math.Min(edge, edge + (hand * along)), Math.Max(edge, edge + (hand * along)), Courses[c + 1])));
                }
            }
        }

        if (opening.IsNiche)
        {
            // Its back, a small face as well.
            var spans = new (float From, float To)[last - first][];
            Array.Fill(spans, [(opening.Outside.From, opening.Outside.To)]);
            Face(wall, -1, Courses.AsSpan(first, last - first + 1), spans, opening.Near, -at.Out, seed.At(9));
        }

        // Lintels and sill in rows from face to face, as wide as the opening is there.
        var rows = Math.Max(1, (int)MathF.Round((opening.Far - opening.Near) / Row));
        for (var row = 0; row < rows; row++)
        {
            var (near, far) = (float.Lerp(opening.Near, opening.Far, row / (float)rows), float.Lerp(opening.Near, opening.Far, (row + 1f) / rows));
            var (a, b) = opening.At(far);
            var (from, to) = (a - BuildingPlan.Bearing, b + BuildingPlan.Bearing);
            var front = row == 0 && !opening.IsNiche ? at.Out : row == rows - 1 ? -at.Out : Vector2.Zero;
            var sill = front;
            if (opening.Lintel > opening.High && Stands(wall, from, opening.Lintel) && Stands(wall, to, opening.Lintel))
            {
                var outward = front == Vector2.Zero ? at.Out : front;

                // One stone through a thin wall shows on both sides of it.
                var isThrough = rows == 1 && !opening.IsNiche;
                front = isThrough ? Vector2.Zero : front;
                _stones.Add(new LaidStone(
                    new BuildingStone(BuildingStoneKind.Lintel, wall, row == 0 && !opening.IsNiche ? 1 : row == rows - 1 ? -1 : 0, from, to, opening.High, opening.Lintel, dice.Bits()),
                    Flat(_plan.Point(wall, (from + to) * 0.5f, (near + far) * 0.5f) + (front * 0.022f), (opening.High + opening.Lintel) * 0.5f), Axis(outward), Flat(outward, 0),
                    Jointed(new Vector3(to - from, opening.Lintel - opening.High, far - near + (isThrough ? 0.044f : 0))), -Vector3.UnitY, isThrough ? Flat(-outward, 0) : default));
            }

            if (Stands(wall, (from + to) * 0.5f, opening.Low))
            {
                var out_ = opening.Low > 0.05f && row == 0 && !opening.IsNiche ? 0.03f : 0;
                Slab(wall, opening.At(near).From + 0.01f, opening.At(near).To - 0.01f, near - out_, far, opening.Low, opening.Low, 0.09f, dice.Bits(), sill);
            }
        }
    }

    // Loose stones: many where the mound is bare, few where sod has grown over it, none in the way through a doorway.
    private void Fallen()
    {
        if (_recipe.Ruin is null || _plan.Piles.IsEmpty)
        {
            return;
        }

        var growth = new GrowthPattern(_recipe.Growth ?? default, _recipe.Seed.Derive("growth"));
        var dice = new Dice(_recipe.Seed.Derive("fallen"));
        const float Cell = 0.36f;
        var (min, max) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        foreach (var pile in _plan.Piles)
        {
            var reach = new Vector2((pile.Peak / BuildingPlan.MoundSlope) + 1);
            (min, max) = pile.Peak > 0 ? (Vector2.Min(min, pile.At - reach), Vector2.Max(max, pile.At + reach)) : (min, max);
        }

        for (var z = min.Y; z < max.Y; z += Cell)
        {
            for (var x = min.X; x < max.X; x += Cell)
            {
                var at = new Vector2(x + dice.In(0, Cell), z + dice.In(0, Cell));
                var mound = _plan.Mound(at);
                var sod = growth.Sod(Flat(at, 0));
                var chance = mound < -0.4f ? 0 : mound < 0.02f ? 0.09f : float.Lerp(0.95f, 0.1f, sod);
                var (roll, size) = (dice.In(0, 1), new Vector3(dice.In(0.2f, 0.52f), dice.In(0.11f, 0.24f), dice.In(0.16f, 0.32f)));
                var (turned, bits) = (dice.In(0, MathF.Tau), dice.Bits());
                if (roll < chance && _plan.FromDoorway(at) > size.X * 0.5f)
                {
                    var bottom = _plan.Ground(at) + Math.Max(mound, 0);
                    _stones.Add(new LaidStone(
                        new BuildingStone(BuildingStoneKind.Fallen, 0, 0, 0, size.X, bottom, bottom + size.Y, bits), Flat(at, bottom + (size.Y * (mound < 0 ? 0.28f : 0.15f))),
                        new Vector3(MathF.Cos(turned), 0, MathF.Sin(turned)), new Vector3(-MathF.Sin(turned), 0, MathF.Cos(turned)), size, IsFree: true, Tilt: 0.38f));
                }
            }
        }
    }

    private void Add(in BuildingStone stone, Vector2 middle, Vector3 size, Vector2 forward, Vector2 outward)
    {
        // A stone at the edge of what still stands is seen from above as well.
        var second = stone.Side != 0 && !Stands(stone.Wall, (stone.From + stone.To) * 0.5f, stone.Top + 0.3f) ? Vector3.UnitY : default;
        _stones.Add(new LaidStone(stone, Flat(middle, (stone.Bottom + stone.Top) * 0.5f), Axis(outward), Flat(outward, 0), Jointed(size), second, IsEdge: stone.Side != 0 && IsEdge(stone.Wall, stone.From, stone.To, stone.Top)));
    }

    // A stone leaves half a joint on each side; stones of a dry wall overlap a little, so they touch.
    private Vector3 Jointed(Vector3 size)
    {
        // A rock doesn't fill its box to the corners: about a centimetre and a half is air.
        var joint = _recipe.Stonework.IsDry ? -0.012f : _recipe.Stonework.Joint - 0.016f;
        return new Vector3(Math.Max(size.X - joint, size.X * 0.6f), Math.Max(size.Y - joint, size.Y * 0.6f), size.Z);
    }

    /// <summary>A piece of a wall with one height.</summary>
    /// <param name="From">Where it begins along the wall.</param>
    /// <param name="To">Where it ends.</param>
    /// <param name="Height">Its top, if it is broken.</param>
    /// <param name="IsBroken">Whether it has lost its top; an unbroken one is as high as it was built.</param>
    /// <param name="Level">1 for a top as high as those beside it, 0 for one step of a stair.</param>
    /// <param name="StepsAtFrom">Whether the piece before it has another height.</param>
    /// <param name="StepsAtTo">Whether the piece after it has.</param>
    public readonly record struct Block(float From, float To, float Height, bool IsBroken, float Level, bool StepsAtFrom, bool StepsAtTo);

    private static Vector3 Flat(Vector2 at, float height) => new(at.X, height, at.Y);

    // The axis along a face that looks this way, to the right for who stands before it.
    private static Vector3 Axis(Vector2 outward) => Vector3.Cross(Vector3.UnitY, Flat(outward, 0));

    private static ImmutableArray<T> Of<T>(ImmutableArray<T> list) => list.IsDefault ? [] : list;
}
