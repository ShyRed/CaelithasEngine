using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>
/// Lays a wall's stones the way a waller does: course by course, large stones low, one stone over two and two over one,
/// a through stone about every metre at half height, a cope on top.
/// </summary>
[VisualOutput]
internal static class WallLayout
{
    private static readonly CourseStyle Stones = new(1.15f, 3.1f, 0.13f, 0.56f, Splits: 0.16f, Risers: 0.10f);

    public static ImmutableArray<WallStone> Lay(in WallRecipe recipe, WallLine line)
    {
        var stones = ImmutableArray.CreateBuilder<WallStone>();
        var courses = Courses(recipe);
        var ends = (Begin: line.At(0).Standing > 0.5f, End: line.At(line.Length).Standing > 0.5f);
        Heads(recipe, line, courses, ends, stones, out var from, out var to);
        Face(recipe, line, courses, 1, from, to, stones);
        Face(recipe, line, courses, -1, from, to, stones);
        Cope(recipe, line, stones);
        Fallen(recipe, line, stones);
        return stones.ToImmutable();
    }

    // The courses' lower edges, and the top as the last: both faces share them.
    private static float[] Courses(in WallRecipe recipe)
    {
        var dice = new Dice(recipe.Seed.Derive("courses"));
        var edges = new List<float> { -recipe.Footing };
        while (edges[^1] < recipe.Height)
        {
            var at = edges[^1];
            var height = CourseHeight(recipe, at) * dice.In(0.85f, 1.15f);
            edges.Add(recipe.Height - at - height < 0.6f * height ? recipe.Height : at + height);
        }

        return [.. edges];
    }

    private static float CourseHeight(in WallRecipe recipe, float at) => recipe.StoneHeight * (1 - (0.52f * Math.Clamp(at / recipe.Height, 0, 1)));

    private static bool Stands(in WallRecipe recipe, WallLine line, float along, float top) =>
        line.At(along).Standing is var standing && standing > 0 && top <= (recipe.Height * standing) + 0.03f;

    // A finished end: one stone across the whole width in each course, long and short in turn.
    private static void Heads(in WallRecipe recipe, WallLine line, float[] courses, (bool Begin, bool End) ends, ImmutableArray<WallStone>.Builder stones, out float[] from, out float[] to)
    {
        var dice = new Dice(recipe.Seed.Derive("ends"));
        from = new float[courses.Length - 1];
        to = new float[courses.Length - 1];
        for (var c = 0; c < courses.Length - 1; c++)
        {
            to[c] = line.Length;
            var (low, high) = (courses[c], courses[c + 1]);
            if (ends.Begin && Stands(recipe, line, 0, high))
            {
                from[c] = (c % 2 == 0 ? 0.2f : 0.36f) * dice.In(0.9f, 1.15f);
                stones.Add(new WallStone(WallStoneKind.End, 0, 0, from[c], low, high, false, dice.Bits()));
            }

            if (ends.End && Stands(recipe, line, line.Length, high))
            {
                to[c] = line.Length - ((c % 2 == 0 ? 0.36f : 0.2f) * dice.In(0.9f, 1.15f));
                stones.Add(new WallStone(WallStoneKind.End, 0, to[c], line.Length, low, high, false, dice.Bits()));
            }
        }
    }

    private static void Face(in WallRecipe recipe, WallLine line, float[] courses, int side, float[] from, float[] to, ImmutableArray<WallStone>.Builder stones)
    {
        var wall = recipe;
        var throughs = new Dice(recipe.Seed.Derive("through")).In(0, 1);
        var spans = new (float From, float To)[courses.Length - 1][];
        for (var c = 0; c < spans.Length; c++)
        {
            spans[c] = [(from[c], to[c])];
        }

        Coursing.Lay(courses, spans, Stones, new Dice(recipe.Seed.Derive(side > 0 ? "left" : "right")), (along, top) => Stands(wall, line, along, top), Add);

        void Add(ref Dice dice, float a, float b, float bottom, float top)
        {
            if (!Stands(wall, line, (a + b) * 0.5f, top))
            {
                return;
            }

            // One stone through the wall about every metre at half height, the same places on both faces.
            var middle = wall.Height * 0.5f;
            var nearest = MathF.Round(((a + b) * 0.5f) - throughs) + throughs;
            stones.Add(new WallStone(WallStoneKind.Face, side, a, b, bottom, top, bottom <= middle && top > middle && nearest >= a && nearest < b, dice.Bits()));
        }
    }

    private static void Cope(in WallRecipe recipe, WallLine line, ImmutableArray<WallStone>.Builder stones)
    {
        var dice = new Dice(recipe.Seed.Derive("cope"));
        for (var at = 0f; at < line.Length - 0.04f;)
        {
            var next = Math.Min(at + dice.In(0.07f, 0.15f), line.Length);
            if (line.At((at + next) * 0.5f).Standing > 0.985f)
            {
                stones.Add(new WallStone(WallStoneKind.Cope, 0, at, next, recipe.Height, recipe.Height + (recipe.Cope * dice.In(0.8f, 1.1f)), false, dice.Bits()));
            }

            at = next;
        }
    }

    // What fell lies beside the places where the wall is broken, most where half of it is gone, and never in a gap.
    private static void Fallen(in WallRecipe recipe, WallLine line, ImmutableArray<WallStone>.Builder stones)
    {
        var dice = new Dice(recipe.Seed.Derive("fallen"));
        const float Step = 0.05f;
        for (var at = 0f; at < line.Length; at += Step)
        {
            var standing = line.At(at).Standing;
            if (dice.In(0, 1) < 14 * Step * 2 * MathF.Sqrt(standing * (1 - standing)) * recipe.Height)
            {
                var size = dice.In(0.22f, 0.46f);
                stones.Add(new WallStone(WallStoneKind.Fallen, dice.In(0, 1) < 0.5f ? 1 : -1, at - (size * 0.5f), at + (size * 0.5f), 0, size * dice.In(0.35f, 0.6f), false, dice.Bits()));
            }
        }
    }
}
