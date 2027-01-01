using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>
/// Builds stone buildings from a <see cref="StoneBuildingRecipe"/>: walls stone by stone with corner stones, openings,
/// ledges and gables, and if the Recipe says so what time has done to them.
/// </summary>
/// <remarks>
/// <para>
/// One layout for the whole building: the courses run round it and come level with sills, lintels and floors. Ruin takes
/// stones away whole, so a broken edge steps along the joints, and shows the wall's rough inside.
/// </para>
/// <para>
/// The colour word holds masks: R moss, G hollows and joints, B the stone's own tint and A lichen; R and A are 0 on sod and
/// without <see cref="StoneBuildingRecipe.Growth"/>. Texture coordinates are in metres.
/// </para>
/// <para>
/// Colliders follow the ground plan, the openings and the line up to which the walls stand, never the stones: they are
/// Gameplay Output. Doors, windows and breaches are open.
/// </para>
/// </remarks>
[Deterministic]
public sealed class StoneBuildingGenerator : Generator<StoneBuildingRecipe, StoneBuildingBundle>
{
    /// <inheritdoc/>
    public override string Id => "stone-building";

    /// <inheritdoc/>
    public override int Version => 2;

    /// <inheritdoc/>
    public override int LookRevision => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The corners are no ground plan with right angles, or an opening, a floor, a top, a breach or the ground doesn't fit the walls.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A size is outside its range.</exception>
    public override StoneBuildingBundle Generate(in StoneBuildingRecipe recipe, in GenContext context)
    {
        StoneBuildingRules.Check(recipe);
        var plan = new BuildingPlan(recipe);
        var layout = BuildingLayout.Lay(recipe, plan, context);
        context.ThrowIfCancelled();
        var mason = new BuildingMason(recipe, plan, layout, context);
        var most = recipe.Details.Of(0);
        var draft = MeshDraft.Take(context.Scratch, most, most * 3);
        var rows = Rows(recipe, plan);
        var panels = ImmutableArray.CreateBuilder<BuildingPanel>();
        for (var wall = 0; wall < plan.Walls.Length; wall++)
        {
            var length = plan.Walls[wall].Length;
            var columns = (int)MathF.Ceiling(length / recipe.Panel);
            for (var row = 0; row + 1 < rows.Count; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    context.ThrowIfCancelled();
                    var range = new PanelRange(wall, length * column / columns, length * (column + 1) / columns, rows[row], rows[row + 1], column == columns - 1, row == rows.Count - 2);
                    if (Highest(plan, range) > Math.Max(range.Low, 0) + PanelRange.Least)
                    {
                        var middle = plan.Point(wall, (range.From + range.To) * 0.5f, recipe.Thickness * 0.5f);
                        var origin = new Vector3(middle.X, Math.Max(range.Low, 0), middle.Y);
                        if (mason.Panel(ref draft, range, origin, Colliders(recipe, plan, range, origin)) is { } mesh)
                        {
                            panels.Add(new BuildingPanel(origin, mesh));
                        }
                    }
                }
            }
        }

        if (Mound(recipe, plan) is var (min, max, physics))
        {
            var middle = (min + max) * 0.5f;
            var origin = new Vector3(middle.X, plan.Ground(middle), middle.Y);
            if (mason.Mound(ref draft, min, max, origin, physics(origin)) is { } mesh)
            {
                panels.Add(new BuildingPanel(origin, mesh));
            }
        }

        return new StoneBuildingBundle(panels.ToImmutable(), StonesOf(layout));
    }

    [VisualOutput]
    private static ImmutableArray<BuildingStone> StonesOf(BuildingLayout layout)
    {
        var stones = ImmutableArray.CreateBuilder<BuildingStone>(layout.Stones.Count);
        foreach (var laid in layout.Stones)
        {
            stones.Add(laid.Stone);
        }

        return stones.MoveToImmutable();
    }

    // The heights at which panels part: at every floor, as the walls are thinner above it, and between floors far apart.
    private static List<float> Rows(in StoneBuildingRecipe recipe, BuildingPlan plan)
    {
        var panel = recipe.Panel;
        var rows = new List<float> { -recipe.Footing };
        foreach (var floor in recipe.Floors.IsDefault ? [] : recipe.Floors)
        {
            if (floor.Height < plan.Top - 0.3f)
            {
                Up(floor.Height);
            }
        }

        Up(plan.Top);
        return rows;

        void Up(float to)
        {
            var from = Math.Max(rows[^1], 0);
            var count = Math.Max(1, (int)MathF.Ceiling((to - from) / panel));
            for (var i = 1; i <= count; i++)
            {
                rows.Add(from + ((to - from) * i / count));
            }
        }
    }

    private static float Highest(BuildingPlan plan, in PanelRange range)
    {
        var highest = 0f;
        foreach (var piece in plan.Pieces(range.Wall))
        {
            var (from, to) = (Math.Max(piece.From, range.From), Math.Min(piece.To, range.To));
            for (var i = 0; i <= 8 && to - from > 0.005f; i++)
            {
                highest = Math.Max(highest, piece.IsBroken ? piece.Standing : plan.Built(range.Wall, from + ((to - from) * i / 8)));
            }
        }

        return highest;
    }

    // Boxes as thick as the wall, between the edges of openings and of the pieces it has broken into, and half a metre long
    // under a slope.
    private static PhysicsDescription Colliders(in StoneBuildingRecipe recipe, BuildingPlan plan, in PanelRange panel, Vector3 origin)
    {
        var range = panel;
        var openings = recipe.Openings.IsDefault ? [] : recipe.Openings;
        var wall = plan.Walls[range.Wall];
        var thickness = plan.Thickness((range.Low + range.High) * 0.5f);

        // Walls overlap where they meet, so the colliders reach as far as the stones of either.
        var (from, to) = (range.From, range.IsLast ? Math.Max(wall.Length, plan.Own(range.Wall, thickness).To) : range.To);
        var boxes = new List<BoxCollider>();
        var edges = new List<float> { from, to };
        var pieces = plan.Pieces(range.Wall);
        for (var i = 1; i < pieces.Length; i++)
        {
            if (pieces[i - 1].IsBroken || pieces[i].IsBroken)
            {
                Edge(pieces[i].From);
            }
        }

        foreach (var opening in openings)
        {
            if (opening.Wall == range.Wall)
            {
                Edge(opening.Along - (opening.Width * 0.5f));
                Edge(opening.Along + (opening.Width * 0.5f));
            }
        }

        edges.Sort();
        var yaw = WallGenerator.Half(wall.Forward.X, -wall.Forward.Y);
        var turn = new Quaternion(0, yaw.Sin, 0, yaw.Cos);
        for (var i = 0; i + 1 < edges.Count; i++)
        {
            var (a, b) = (edges[i], edges[i + 1]);
            var count = PieceAt((a + b) * 0.5f).IsBroken || IsLevel(a, b) ? 1 : Math.Max(1, (int)((b - a) * 2));
            for (var k = 0; k < count; k++)
            {
                Column(a + ((b - a) * k / count), a + ((b - a) * (k + 1) / count));
            }
        }

        return new PhysicsDescription(0, Vector3.Zero, boxes: [.. boxes]);

        void Edge(float along)
        {
            if (along > from + 0.01f && along < to - 0.01f)
            {
                edges.Add(along);
            }
        }

        BuildingPlan.Piece PieceAt(float along)
        {
            var pieces = plan.Pieces(range.Wall);
            var i = 0;
            while (i < pieces.Length - 1 && along >= pieces[i].To)
            {
                i++;
            }

            return pieces[i];
        }

        bool IsLevel(float a, float b)
        {
            var level = true;
            for (var k = 0; k <= 8; k++)
            {
                level &= plan.Built(range.Wall, a + ((b - a) * k / 8)) >= range.High - 0.001f;
            }

            return level;
        }

        // From the panel's foot up to what stands, without the openings.
        void Column(float a, float b)
        {
            var piece = PieceAt((a + b) * 0.5f);
            var standing = piece.IsBroken ? piece.Standing : plan.Built(range.Wall, Math.Min((a + b) * 0.5f, wall.Length));
            if (b - a < 0.01f || standing < BuildingPlan.LeastStanding)
            {
                return;
            }

            var high = range.IsHighest ? standing : Math.Min(range.High, standing);
            var low = range.Low;
            var holes = new List<(float Low, float High, float Depth)>();
            foreach (var opening in openings)
            {
                if (opening.Wall == range.Wall && opening.Along - (opening.Width * 0.5f) < (a + b) * 0.5f && opening.Along + (opening.Width * 0.5f) > (a + b) * 0.5f && plan.Edges(opening) is var (sill, head, _))
                {
                    holes.Add((plan.Courses[sill], plan.Courses[head], opening.Depth));
                }
            }

            holes.Sort(static (x, y) => x.Low.CompareTo(y.Low));
            foreach (var hole in holes)
            {
                Box(a, b, low, Math.Min(high, hole.Low), 0, thickness);
                if (hole.Depth > 0)
                {
                    Box(a, b, Math.Max(low, hole.Low), Math.Min(high, hole.High), 0, thickness - hole.Depth);
                }

                low = Math.Max(low, hole.High);
            }

            Box(a, b, low, high, 0, thickness);
        }

        void Box(float a, float b, float low, float high, float near, float far)
        {
            if (high - low > 0.05f && far - near > 0.05f)
            {
                var middle = plan.Point(range.Wall, (a + b) * 0.5f, (near + far) * 0.5f);
                boxes.Add(new BoxCollider(new Vector3(middle.X, (low + high) * 0.5f, middle.Y) - origin, turn, new Vector3((b - a) * 0.5f, (high - low) * 0.5f, (far - near) * 0.5f)));
            }
        }
    }

    // The mound's bounds and its colliders: a tent for each metre of its ridge, and one round each corner.
    private static (Vector2 Min, Vector2 Max, Func<Vector3, PhysicsDescription> Physics)? Mound(in StoneBuildingRecipe recipe, BuildingPlan plan)
    {
        var (min, max) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        foreach (var pile in plan.Piles)
        {
            if (pile.Peak > 0)
            {
                var reach = (pile.Peak / BuildingPlan.MoundSlope) + 0.3f;
                (min, max) = (new Vector2(Math.Min(min.X, pile.At.X - reach), Math.Min(min.Y, pile.At.Y - reach)), new Vector2(Math.Max(max.X, pile.At.X + reach), Math.Max(max.Y, pile.At.Y + reach)));
            }
        }

        return min.X > max.X ? null : (min, max, Physics);

        PhysicsDescription Physics(Vector3 origin)
        {
            var hulls = new List<HullCollider>();
            for (var i = 0; i < plan.Piles.Length;)
            {
                // To the pile after the next, to the wall's last one, or from that round the corner to the next wall's first. Never over
                // a place where nothing lies, such as a doorway.
                var next = i + 1;
                if (next < plan.Piles.Length && plan.Piles[next].Wall == plan.Piles[i].Wall && plan.Piles[next].Peak > 0)
                {
                    next += next + 1 < plan.Piles.Length && plan.Piles[next + 1].Wall == plan.Piles[i].Wall ? 1 : 0;
                }

                var (a, b) = (plan.Piles[i], plan.Piles[next % plan.Piles.Length]);
                Tent(Reached(a, b), Reached(b, a));
                i = next;
            }

            return new PhysicsDescription(0, Vector3.Zero, hulls: [.. hulls]);

            // Where nothing lies at one end the tent ends where the other pile does.
            static BuildingPlan.Pile Reached(in BuildingPlan.Pile pile, in BuildingPlan.Pile other)
            {
                var way = pile.At - other.At;
                var length = MathF.Sqrt((way.X * way.X) + (way.Y * way.Y));
                return pile.Peak > 0 ? pile : pile with { At = other.At + (way * Math.Min(1, other.Peak / (BuildingPlan.MoundSlope * length))) };
            }

            void Tent(in BuildingPlan.Pile a, in BuildingPlan.Pile b)
            {
                if (a.Peak <= 0 && b.Peak <= 0)
                {
                    return;
                }

                var points = new List<Vector3> { Ridge(a), Ridge(b) };
                var (out_, then) = (plan.Walls[a.Wall].Out, plan.Walls[b.Wall].Out);
                foreach (var pile in (BuildingPlan.Pile[])[a, b])
                {
                    points.Add(Foot(pile, out_));
                    points.Add(Foot(pile, -out_));
                    if (a.Wall != b.Wall)
                    {
                        points.Add(Foot(pile, then));
                        points.Add(Foot(pile, -then));
                        points.Add(Foot(pile, (out_ + then) * 0.7071f));
                    }
                }

                hulls.Add(new HullCollider([.. points]));
            }

            Vector3 Foot(BuildingPlan.Pile pile, Vector2 way)
            {
                var at = pile.At + (way * (pile.Peak / BuildingPlan.MoundSlope));
                return new Vector3(at.X, plan.Ground(at) - 0.1f, at.Y) - origin;
            }

            Vector3 Ridge(BuildingPlan.Pile pile) => new Vector3(pile.At.X, plan.Ground(pile.At) + pile.Peak, pile.At.Y) - origin;
        }
    }
}
