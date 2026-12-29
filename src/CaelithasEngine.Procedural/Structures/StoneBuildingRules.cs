using System.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>What a <see cref="StoneBuildingRecipe"/> may ask for; it says what is wrong and what would be right.</summary>
[Deterministic]
internal static class StoneBuildingRules
{
    public static void Check(in StoneBuildingRecipe recipe)
    {
        Size(recipe.Height, 0.5f, 20, "Height");
        Size(recipe.Thickness, 0.4f, 3, "Thickness");
        Size(recipe.Footing, 0, 3, "Footing");
        Size(recipe.Panel, 2, 8, "Panel");
        var work = recipe.Stonework;
        Size(work.LowCourse, 0.12f, 0.5f, "Stonework.LowCourse");
        Size(work.HighCourse, 0.08f, work.LowCourse, "Stonework.HighCourse");
        Size(work.Length, 1, 6, "Stonework.Length");
        Size(work.Corner, 0.3f, 1, "Stonework.Corner");
        Size(work.Joint, 0, 0.06f, "Stonework.Joint");
        Size(work.JointDepth, 0, 0.1f, "Stonework.JointDepth");
        if (recipe.Growth is { } growth)
        {
            Size(growth.Lichen, 0, 1, "Growth.Lichen");
            Size(growth.Moss, 0, 1, "Growth.Moss");
            Size(growth.Turf, 0, 1, "Growth.Turf");
        }

        var lengths = Lengths(recipe);
        Tops(recipe, lengths);
        Floors(recipe);
        Openings(recipe, lengths);
        Ruin(recipe, lengths);
        if (recipe.Ground is { } ground)
        {
            Require(!ground.Heights.IsDefault && BuildingPlan.Side(ground.Heights.Length) >= 2, "The ground's heights are a square grid of at least 2 x 2 samples.");
            Size(ground.Step, 0.05f, 10, "Ground.Step");
            foreach (var height in ground.Heights)
            {
                Require(float.IsFinite(height), "The ground's heights are finite.");
            }
        }
    }

    private static float[] Lengths(in StoneBuildingRecipe recipe)
    {
        var corners = recipe.Corners;
        Require(!corners.IsDefault && corners.Length is >= 4 and <= 64, "A ground plan has 4 to 64 corners.");
        var lengths = new float[corners.Length];
        for (var i = 0; i < corners.Length; i++)
        {
            var (a, b, c) = (corners[i].Position, corners[(i + 1) % corners.Length].Position, corners[(i + 2) % corners.Length].Position);
            var (on, then) = (b - a, c - b);
            lengths[i] = MathF.Sqrt((on.X * on.X) + (on.Y * on.Y));
            var after = MathF.Sqrt((then.X * then.X) + (then.Y * then.Y));
            Require(lengths[i] >= (2 * recipe.Thickness) + 0.2f && lengths[i] <= 100, $"Wall {i} is {lengths[i]} m long; keep it longer than two walls are thick, and at most 100 m.");

            // Other angles may join later; today a corner stone is square.
            Require(Math.Abs((on.X * then.X) + (on.Y * then.Y)) < 0.01f * lengths[i] * after, $"Corner {(i + 1) % corners.Length} is no right angle, and walls meet at right angles only.");
        }

        // Two walls that aren't neighbours may not touch. All run one of two ways, so where the boxes round them meet, they do.
        for (var i = 0; i < corners.Length; i++)
        {
            for (var j = i + 2; j < corners.Length - (i == 0 ? 1 : 0); j++)
            {
                Require(!Touch(i, j), $"Wall {i} and wall {j} cross or touch; the walls go once round the building.");
            }
        }

        return lengths;

        bool Touch(int i, int j)
        {
            var (from, along) = (corners[i].Position, corners[(i + 1) % corners.Length].Position - corners[i].Position);
            var across = new Vector2(-along.Y, along.X);
            var (a, b) = (corners[j].Position - from, corners[(j + 1) % corners.Length].Position - from);
            var square = (along.X * along.X) + (along.Y * along.Y);
            return Meets(Vector2.Dot(a, along), Vector2.Dot(b, along), square, square) && Meets(Vector2.Dot(a, across), Vector2.Dot(b, across), 0, square);
        }

        // Whether a stretch reaches into 0 to end, give or take a thousandth of a wall.
        static bool Meets(float a, float b, float end, float square) => Math.Min(a, b) < end + (0.001f * square) && Math.Max(a, b) > -0.001f * square;
    }

    private static void Tops(in StoneBuildingRecipe recipe, float[] lengths)
    {
        foreach (var top in recipe.Tops.IsDefault ? [] : recipe.Tops)
        {
            Wall(top.Wall, lengths, "A top");
            Require(!top.Points.IsDefaultOrEmpty, $"The top of wall {top.Wall} has at least one point.");
            for (var i = 0; i < top.Points.Length; i++)
            {
                Size(top.Points[i].Y, 0.5f, 20, "A top's height");
                Require(float.IsFinite(top.Points[i].X) && (i == 0 || top.Points[i].X > top.Points[i - 1].X), $"The points of wall {top.Wall}'s top lie in order along it.");
            }
        }

        for (var wall = 0; wall < lengths.Length; wall++)
        {
            var next = (wall + 1) % lengths.Length;
            var (here, there) = (BuildingPlan.Built(recipe, wall, lengths[wall]), BuildingPlan.Built(recipe, next, 0));
            Require(Math.Abs(here - there) < 0.02f, $"Wall {wall} ends {here} m high and wall {next} begins {there} m high; two walls are as high as each other where they meet.");
        }
    }

    private static void Floors(in StoneBuildingRecipe recipe)
    {
        var (below, thickness) = (0.5f, recipe.Thickness);
        foreach (var floor in recipe.Floors.IsDefault ? [] : recipe.Floors)
        {
            Require(floor.Height >= below && floor.Height <= 20, $"A floor at {floor.Height} m lies too near to the one below; go up from floor to floor, at least 0.5 m each.");
            Size(floor.Ledge, 0, 0.5f, "A floor's Ledge");
            Require(floor.Beams == 0 || floor.Beams is >= 0.4f and <= 5, $"Beams {floor.Beams} m apart; keep them 0.4 to 5 m apart, or 0 for none.");
            thickness -= floor.Ledge;
            below = floor.Height + 0.5f;
        }

        Require(thickness >= 0.35f, $"The ledges leave {thickness} m of the walls' thickness at the top; leave at least 0.35 m.");
    }

    private static void Openings(in StoneBuildingRecipe recipe, float[] lengths)
    {
        foreach (var opening in recipe.Openings.IsDefault ? [] : recipe.Openings)
        {
            Wall(opening.Wall, lengths, "An opening");
            Size(opening.Width, 0.08f, 5, "An opening's Width");
            Size(opening.Height, 0.15f, 5, "An opening's Height");
            Size(opening.Sill, 0, 20, "An opening's Sill");
            Size(opening.Splay, 0, 1, "An opening's Splay");
            var half = (opening.Width * 0.5f) + opening.Splay;
            Require(opening.Along - half >= recipe.Thickness && opening.Along + half <= lengths[opening.Wall] - recipe.Thickness, $"An opening at {opening.Along} m doesn't fit into wall {opening.Wall}, which is {lengths[opening.Wall]} m long; with its splay it keeps a wall's thickness from both corners.");
            var thickness = recipe.Thickness;
            foreach (var floor in recipe.Floors.IsDefault ? [] : recipe.Floors)
            {
                thickness -= opening.Sill + (opening.Height * 0.5f) > floor.Height ? floor.Ledge : 0;
            }

            Require(opening.Depth == 0 || (opening.Depth >= 0.1f && opening.Depth <= thickness - 0.1f), $"A niche {opening.Depth} m deep doesn't fit into a wall of {thickness} m; leave 0.1 m behind it, or write 0 for right through.");
        }

        var openings = recipe.Openings.IsDefault ? [] : recipe.Openings;
        for (var i = 0; i < openings.Length; i++)
        {
            for (var j = i + 1; j < openings.Length; j++)
            {
                var (a, b) = (openings[i], openings[j]);
                var beside = Math.Abs(a.Along - b.Along) >= ((a.Width + b.Width) * 0.5f) + a.Splay + b.Splay;
                var over = a.Sill >= b.Sill + b.Height + BuildingPlan.LintelHeight(b) || b.Sill >= a.Sill + a.Height + BuildingPlan.LintelHeight(a);
                Require(a.Wall != b.Wall || beside || over, $"Openings {i} and {j} overlap in wall {a.Wall}; keep them apart by their splays, or one over the other with room for its lintel.");
            }
        }
    }

    private static void Ruin(in StoneBuildingRecipe recipe, float[] lengths)
    {
        if (recipe.Ruin is not { } ruin)
        {
            return;
        }

        Size(ruin.Wear, 0, 3, "Ruin.Wear");
        Size(ruin.Rubble, 0, 1, "Ruin.Rubble");
        Size(ruin.Washed, 0, 1, "Ruin.Washed");
        foreach (var breach in ruin.Breaches.IsDefault ? [] : ruin.Breaches)
        {
            Wall(breach.Wall, lengths, "A breach");
            Require(breach.Along >= 0 && breach.Along <= lengths[breach.Wall], $"A breach at {breach.Along} m lies beyond wall {breach.Wall}, which is {lengths[breach.Wall]} m long.");
            Size(breach.Width, 0.5f, 400, "A breach's Width");
            Size(breach.Left, 0, 20, "A breach's Left");
        }
    }

    private static void Wall(int wall, float[] lengths, string what) =>
        Require(wall >= 0 && wall < lengths.Length, $"{what} names wall {wall}, and there are {lengths.Length}, counted from 0.");

    private static void Size(float value, float low, float high, string name)
    {
        if (!(value >= low && value <= high))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"{name} is {value}; keep it {low} to {high}.");
        }
    }

    private static void Require(bool holds, string problem)
    {
        if (!holds)
        {
            throw new ArgumentException(problem);
        }
    }
}
