using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>
/// A building's geometry from its Recipe alone: the walls, their courses, how high each still stands, and the mound of what
/// fell. The colliders and the stones both follow it.
/// </summary>
/// <remarks>Only <c>+ − × ÷</c> and square roots, as colliders are made from it (ADR 0006).</remarks>
[Deterministic]
internal sealed class BuildingPlan
{
    /// <summary>What falls away less steeply than this is a mound one walks over, in metres per metre.</summary>
    public const float MoundSlope = 0.5f;

    // The distance between two places at which the tops' wear is drawn, and between two of the mound's.
    private const float WearStep = 0.8f;
    private const float PileStep = 0.5f;

    /// <summary>How far a lintel lies on the wall at each side of its opening, in metres.</summary>
    public const float Bearing = 0.16f;

    /// <summary>Below this height a wall is rubble one can step over, in metres: it has no collider, and a doorway in it is none any more.</summary>
    public const float LeastStanding = 0.25f;

    // What of a doorway stays clear before and behind its wall, and what an opening needs to be one: a child fits through, and a
    // sill is a step at the most.
    private const float ClearWay = 1;
    private const float DoorWidth = 0.5f;
    private const float DoorHeight = 1;
    private const float DoorSill = 0.3f;

    // A wall that has lost less than this keeps its top as it was built.
    private const float Whole = 0.12f;

    private readonly StoneBuildingRecipe _recipe;
    private readonly float[] _wear;
    private readonly Piece[][] _pieces;
    private readonly StoneOpening[] _doorways;

    public BuildingPlan(in StoneBuildingRecipe recipe)
    {
        _recipe = recipe;
        var corners = recipe.Corners;
        Walls = new Wall[corners.Length];
        var area = 0f;
        for (var i = 0; i < corners.Length; i++)
        {
            var (a, b) = (corners[i].Position, corners[(i + 1) % corners.Length].Position);
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        var turn = area > 0 ? 1f : -1f;
        for (var i = 0; i < corners.Length; i++)
        {
            var step = corners[(i + 1) % corners.Length].Position - corners[i].Position;
            var length = MathF.Sqrt((step.X * step.X) + (step.Y * step.Y));
            var forward = step / length;
            Walls[i] = new Wall(corners[i].Position, forward, new Vector2(forward.Y, -forward.X) * turn, length, Perimeter, true);
            Perimeter += length;
        }

        for (var i = 0; i < Walls.Length; i++)
        {
            var before = Walls[(i + Walls.Length - 1) % Walls.Length];
            var bend = (before.Forward.X * Walls[i].Out.X) + (before.Forward.Y * Walls[i].Out.Y);
            Walls[i] = Walls[i] with { Convex = bend > 0 };
        }

        Top = recipe.Height;
        foreach (var top in recipe.Tops.IsDefault ? [] : recipe.Tops)
        {
            foreach (var point in top.Points)
            {
                Top = Math.Max(Top, point.Y);
            }
        }

        Courses = LayCourses();
        _wear = [];
        if (recipe.Ruin is { } ruin)
        {
            var seed = recipe.Seed.Derive("wear");
            _wear = new float[Math.Max(4, (int)(Perimeter / WearStep))];
            for (var i = 0; i < _wear.Length; i++)
            {
                _wear[i] = ruin.Wear * seed.At((ulong)i).ToUnitSingle();
            }
        }

        _pieces = new Piece[Walls.Length][];
        for (var i = 0; i < Walls.Length; i++)
        {
            _pieces[i] = PiecesOf(i);
        }

        _doorways = DoorwaysOf();
        Piles = PilesOf();
    }

    /// <summary>The walls, one for each corner.</summary>
    public Wall[] Walls { get; }

    /// <summary>The length of all walls together, along the outside.</summary>
    public float Perimeter { get; }

    /// <summary>The height of the highest wall as built.</summary>
    public float Top { get; }

    /// <summary>The courses' lower edges, and the top as the last: all walls share them.</summary>
    public float[] Courses { get; }

    /// <summary>The peaks of the mound along the walls, in order; <see cref="Pile.Peak"/> is 0 where nothing lies.</summary>
    public ImmutableArray<Pile> Piles { get; }

    /// <summary>The pieces a wall has broken into, in order: masonry breaks off along its joints, so each has one height. A whole wall is one piece.</summary>
    public ReadOnlySpan<Piece> Pieces(int wall) => _pieces[wall];

    /// <summary>The wall after another.</summary>
    public int Next(int wall) => (wall + 1) % Walls.Length;

    /// <summary>How thick the walls are at a height: less above each floor's ledge.</summary>
    public float Thickness(float height)
    {
        var thickness = _recipe.Thickness;
        foreach (var floor in _recipe.Floors.IsDefault ? [] : _recipe.Floors)
        {
            thickness -= height > floor.Height ? floor.Ledge : 0;
        }

        return thickness;
    }

    /// <summary>The piece of a wall that is its own where walls meet, so that they fill the building without lying in each other.</summary>
    public (float From, float To) Own(int wall, float thickness) => (0, Walls[wall].Length + (Walls[Next(wall)].Convex ? -thickness : thickness));

    /// <summary>A point of a wall: along its outside from its first corner, and into it.</summary>
    public Vector2 Point(int wall, float along, float inward)
    {
        ref readonly var at = ref Walls[wall];
        return at.Start + (at.Forward * along) - (at.Out * inward);
    }

    /// <summary>How high a wall was built at a distance along it.</summary>
    public float Built(int wall, float along) => Built(_recipe, wall, along);

    /// <summary>The same from a Recipe alone.</summary>
    public static float Built(in StoneBuildingRecipe recipe, int wall, float along)
    {
        foreach (var top in recipe.Tops.IsDefault ? [] : recipe.Tops)
        {
            if (top.Wall != wall)
            {
                continue;
            }

            var points = top.Points;
            for (var i = 0; i < points.Length; i++)
            {
                if (along < points[i].X)
                {
                    return i == 0 ? points[0].Y : points[i - 1].Y + ((points[i].Y - points[i - 1].Y) * (along - points[i - 1].X) / (points[i].X - points[i - 1].X));
                }
            }

            return points[^1].Y;
        }

        return recipe.Height;
    }

    /// <summary>The course nearest to a height, by its lower edge.</summary>
    public int Edge(float height)
    {
        var best = 0;
        for (var i = 1; i < Courses.Length; i++)
        {
            best = Math.Abs(Courses[i] - height) < Math.Abs(Courses[best] - height) ? i : best;
        }

        return best;
    }

    /// <summary>The courses at which an opening begins and ends and its lintel ends, or null where no wall is left over it.</summary>
    public (int Low, int High, int Lintel)? Edges(in StoneOpening opening)
    {
        var low = Edge(opening.Sill);
        var high = Math.Max(low + 1, Edge(opening.Sill + opening.Height));
        return high >= Courses.Length ? null : (low, high, Math.Min(Courses.Length - 1, Math.Max(high + 1, Edge(opening.Sill + opening.Height + LintelHeight(opening)))));
    }

    // How high the line of the ruin lets a wall stand at a distance along it.
    private float Standing(int wall, float along)
    {
        var length = Walls[wall].Length;
        along = Math.Clamp(along, 0, length);
        var built = Built(wall, along);
        if (_recipe.Ruin is not { } ruin)
        {
            return built;
        }

        // Where two walls meet they stand and fall together, so both have one height there.
        var around = Walls[wall].Around + (along < _recipe.Thickness ? 0 : along > length - _recipe.Thickness ? length : along);
        around = around >= Perimeter ? 0 : around;
        var at = around / Perimeter * _wear.Length;
        var knot = Math.Min((int)at, _wear.Length - 1);
        var standing = built - (_wear[knot] + ((_wear[(knot + 1) % _wear.Length] - _wear[knot]) * (at - knot)));
        foreach (var breach in ruin.Breaches.IsDefault ? [] : ruin.Breaches)
        {
            var apart = Math.Abs(around - (Walls[breach.Wall].Around + breach.Along));
            apart = Math.Min(apart, Perimeter - apart) / (breach.Width * 0.5f);

            // Down to what is left over the middle, then steeply up to the whole wall.
            var up = Math.Clamp((apart - 0.4f) / 0.42f, 0, 1);
            up *= up * (3 - (2 * up));
            standing = Math.Min(standing, breach.Left + ((standing - breach.Left) * up));
        }

        return Math.Max(standing, 0);
    }

    /// <summary>The ground's height from the building's origin.</summary>
    public float Ground(Vector2 at)
    {
        if (_recipe.Ground is not { } ground)
        {
            return 0;
        }

        var side = Side(ground.Heights.Length);
        var x = Math.Clamp((at.X / ground.Step) + ((side - 1) * 0.5f), 0, side - 1.001f);
        var z = Math.Clamp((at.Y / ground.Step) + ((side - 1) * 0.5f), 0, side - 1.001f);
        var (column, row) = ((int)x, (int)z);
        var (u, v) = (x - column, z - row);
        var i = (row * side) + column;
        var near = ground.Heights[i] + ((ground.Heights[i + 1] - ground.Heights[i]) * u);
        var far = ground.Heights[i + side] + ((ground.Heights[i + side + 1] - ground.Heights[i + side]) * u);
        return near + ((far - near) * v);
    }

    /// <summary>How high the mound lies over the ground at a point; below 0 outside it.</summary>
    public float Mound(Vector2 at)
    {
        var height = -1f;
        foreach (var pile in Piles)
        {
            if (pile.Peak > 0)
            {
                var away = at - pile.At;
                height = Math.Max(height, pile.Peak - (MoundSlope * MathF.Sqrt((away.X * away.X) + (away.Y * away.Y))));
            }
        }

        return height;
    }

    /// <summary>How far a point lies from the nearest way through a doorway that what fell leaves clear, in metres; 0 in it.</summary>
    /// <remarks>As wide as the doorway with its splay, through the wall and <see cref="ClearWay"/> on both sides. The mound begins at its edge.</remarks>
    public float FromDoorway(Vector2 at)
    {
        var nearest = float.MaxValue;
        foreach (var door in _doorways)
        {
            ref readonly var wall = ref Walls[door.Wall];
            var from = at - wall.Start;
            var along = (from.X * wall.Forward.X) + (from.Y * wall.Forward.Y);
            var inward = -((from.X * wall.Out.X) + (from.Y * wall.Out.Y));
            var beside = Math.Max(Math.Abs(along - door.Along) - (door.Width * 0.5f) - door.Splay, 0);
            var before = Math.Max(Math.Max(-ClearWay - inward, inward - _recipe.Thickness - ClearWay), 0);
            nearest = Math.Min(nearest, MathF.Sqrt((beside * beside) + (before * before)));
        }

        return nearest;
    }

    /// <summary>The rows of a square grid of so many samples, or 0 if it isn't square.</summary>
    public static int Side(int samples)
    {
        var side = 0;
        while (side * side < samples)
        {
            side++;
        }

        return side * side == samples ? side : 0;
    }

    // The corners are pieces of their own, as high on both walls.
    private Piece[] PiecesOf(int wall)
    {
        var length = Walls[wall].Length;
        if (_recipe.Ruin is null)
        {
            return [new Piece(0, length, 0, false)];
        }

        // Both walls draw a corner's height from the same number.
        var (seed, joints, corners) = (_recipe.Seed.Derive("break").At((ulong)wall), _recipe.Seed.Derive("break off").At((ulong)wall), _recipe.Seed.Derive("broken corner"));
        var pieces = new List<Piece> { Broken(0, _recipe.Thickness, 0, corners.At((ulong)wall)) };
        var last = length - _recipe.Thickness;
        for (var at = _recipe.Thickness; at < last - 0.01f;)
        {
            var next = at + 0.3f + (0.65f * seed.At((ulong)pieces.Count).ToUnitSingle());
            next = last - next < 0.25f ? last : next;
            pieces.Add(Broken(at, next, (at + next) * 0.5f, joints.At((ulong)pieces.Count)));
            at = next;
        }

        pieces.Add(Broken(last, length, length, corners.At((ulong)Next(wall))));
        Unpropped(wall, pieces);
        return [.. pieces];

        // Down to the joint of a course: what the plan lets stand is what stands.
        Piece Broken(float from, float to, float middle, Seed own)
        {
            var standing = Standing(wall, middle);
            if (Built(wall, middle) - standing <= Whole)
            {
                return new Piece(from, to, Built(wall, middle), false);
            }

            var most = standing - (0.3f * own.ToUnitSingle());
            var height = 0f;
            foreach (var course in Courses)
            {
                height = course <= most ? Math.Max(height, course) : height;
            }

            return new Piece(from, to, height, true);
        }
    }

    // Where a lintel has lost what it lay on, what stood over the opening has come down with it. The corners stay, as another
    // wall shares them.
    private void Unpropped(int wall, List<Piece> pieces)
    {
        foreach (var opening in _recipe.Openings.IsDefault ? [] : _recipe.Openings)
        {
            if (opening.Wall != wall || Edges(opening) is not var (_, high, lintel))
            {
                continue;
            }

            var half = (opening.Width * 0.5f) + opening.Splay;
            var least = float.MaxValue;
            foreach (var piece in pieces)
            {
                var carries = piece.From < opening.Along + half + Bearing && piece.To > opening.Along - half - Bearing;
                least = carries && piece.IsBroken ? Math.Min(least, piece.Standing) : least;
            }

            for (var i = 1; i < pieces.Count - 1 && least < Courses[lintel] - 0.001f; i++)
            {
                if (pieces[i].From < opening.Along + half && pieces[i].To > opening.Along - half)
                {
                    pieces[i] = pieces[i] with { Standing = Math.Min(least, Courses[high]), IsBroken = true };
                }
            }
        }
    }

    // A mason brings his courses level with a sill, a lintel and a floor. Where two of these lie nearer than a thin course,
    // the first one named wins and the other goes to the nearest edge.
    private float[] LayCourses()
    {
        const float Thinnest = 0.14f;
        var edges = new List<float> { -_recipe.Footing, Top };
        Level(0);
        foreach (var floor in _recipe.Floors.IsDefault ? [] : _recipe.Floors)
        {
            Level(floor.Height);
        }

        var openings = _recipe.Openings.IsDefault ? [] : _recipe.Openings;
        foreach (var opening in openings)
        {
            Level(opening.Sill + opening.Height);
            Level(opening.Sill);
        }

        foreach (var opening in openings)
        {
            Level(opening.Sill + opening.Height + LintelHeight(opening));
        }

        edges.Sort();
        var dice = new Dice(_recipe.Seed.Derive("courses"));
        var courses = new List<float>();
        var (lowest, highest) = (_recipe.Stonework.LowCourse, _recipe.Stonework.HighCourse);
        for (var i = 0; i + 1 < edges.Count; i++)
        {
            var (low, high) = (edges[i], edges[i + 1]);
            var middle = Math.Clamp((low + high) * 0.5f / Top, 0, 1);
            var count = Math.Max(1, (int)(((high - low) / (lowest + ((highest - lowest) * middle))) + 0.7f));
            var parts = new float[count + 1];
            for (var k = 0; k < count; k++)
            {
                parts[k + 1] = parts[k] + dice.In(0.78f, 1.22f);
            }

            for (var k = 0; k < count; k++)
            {
                courses.Add(low + ((high - low) * parts[k] / parts[count]));
            }
        }

        courses.Add(Top);
        return [.. courses];

        void Level(float height)
        {
            if (height < Top && !edges.Exists(e => Math.Abs(e - height) < Thinnest))
            {
                edges.Add(height);
            }
        }
    }

    /// <summary>How high the lintel over an opening is.</summary>
    public static float LintelHeight(in StoneOpening opening) => Math.Clamp(0.12f + (opening.Width * 0.11f), 0.15f, 0.3f);

    // The openings of a ruin one walks through: right through the wall, from the floor on, where the wall still stands at
    // one side. Whether a lintel is left over one makes no difference.
    private StoneOpening[] DoorwaysOf()
    {
        var doorways = new List<StoneOpening>();
        foreach (var opening in _recipe.Ruin is null || _recipe.Openings.IsDefault ? [] : _recipe.Openings)
        {
            if (opening is not { Depth: 0, Sill: <= DoorSill, Width: >= DoorWidth, Height: >= DoorHeight } || Edges(opening) is null)
            {
                continue;
            }

            // The piece at its side may have come down with its lintel, so the next one counts as well.
            var half = (opening.Width * 0.5f) + 1;
            var stands = false;
            foreach (var piece in _pieces[opening.Wall])
            {
                stands |= piece.From < opening.Along + half && piece.To > opening.Along - half && piece.Standing >= LeastStanding;
            }

            if (stands)
            {
                doorways.Add(opening);
            }
        }

        return [.. doorways];
    }

    // What fell lies along the wall it fell from: the share that is still there as a ridge as steep as the mound's slope. It gets lower
    // towards a doorway by the same slope, as if whoever goes in and out had pushed it aside, so no side of it reaches into the way.
    private ImmutableArray<Pile> PilesOf()
    {
        if (_recipe.Ruin is not { Rubble: > 0 } ruin)
        {
            return [];
        }

        var piles = ImmutableArray.CreateBuilder<Pile>();
        for (var wall = 0; wall < Walls.Length; wall++)
        {
            var count = Math.Max(1, (int)(Walls[wall].Length / PileStep));
            for (var i = 0; i < count; i++)
            {
                var along = Walls[wall].Length * (i + 0.5f) / count;
                var gone = Built(wall, along) - Standing(wall, along);
                var peak = gone < 1 ? 0 : MathF.Sqrt(ruin.Rubble * (gone - 1) * _recipe.Thickness * MoundSlope);
                var at = Point(wall, along, _recipe.Thickness * 0.4f);
                peak = Math.Min(peak, MoundSlope * FromDoorway(at));
                piles.Add(new Pile(wall, at, peak < 0.15f ? 0 : peak));
            }
        }

        return piles.ToImmutable();
    }

    /// <summary>One wall.</summary>
    /// <param name="Start">Its first corner, outside.</param>
    /// <param name="Forward">The unit direction to the next corner.</param>
    /// <param name="Out">The unit direction out of the building.</param>
    /// <param name="Length">Its length outside.</param>
    /// <param name="Around">The length of the walls before it.</param>
    /// <param name="Convex">Whether its first corner stands out; false for one in the angle of an L.</param>
    public readonly record struct Wall(Vector2 Start, Vector2 Forward, Vector2 Out, float Length, float Around, bool Convex);

    /// <summary>A piece of a wall with one height.</summary>
    /// <param name="From">Where it begins along the wall.</param>
    /// <param name="To">Where it ends.</param>
    /// <param name="Standing">How high it stands: the joint of a course, if it is broken.</param>
    /// <param name="IsBroken">Whether it has lost its top; an unbroken one is as high as it was built.</param>
    public readonly record struct Piece(float From, float To, float Standing, bool IsBroken);

    /// <summary>One peak of the mound.</summary>
    /// <param name="Wall">The wall it lies along.</param>
    /// <param name="At">Its place on the ground.</param>
    /// <param name="Peak">Its height over the ground.</param>
    public readonly record struct Pile(int Wall, Vector2 At, float Peak);
}
