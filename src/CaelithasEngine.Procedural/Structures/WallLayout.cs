using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>
/// Lays a wall's stones the way a waller does: course by course, large stones low, one stone over two and two over one,
/// a through stone about every metre at half height, a cope on top.
/// </summary>
[VisualOutput]
internal static class WallLayout
{
    /// <summary>How far a joint keeps from the joints of the course below, in metres.</summary>
    public const float Bond = 0.05f;

    // The shares of places that take two or three small stones, or one that rises into the next course.
    private const float SplitShare = 0.16f;
    private const float RiserShare = 0.10f;
    private const float Rise = 1.75f;
    private const float Shortest = 0.06f;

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
        var dice = new Dice(recipe.Seed.Derive(side > 0 ? "left" : "right"));
        var throughs = new Dice(recipe.Seed.Derive("through")).In(0, 1);
        var below = new List<float>();
        var risers = new List<(float From, float To, float Top)>();
        for (var c = 0; c < courses.Length - 1; c++)
        {
            var (low, high) = (courses[c], courses[c + 1]);
            var height = high - low;
            var joints = new List<float>();
            var rising = new List<(float From, float To, float Top)>();
            var at = from[c];
            while (at < to[c] - 0.001f)
            {
                // A stone that rose out of the course below stands here already; a flat one fills what is left over it.
                var riser = risers.FindIndex(r => at >= r.From - 0.001f && at < r.To - 0.001f);
                if (riser >= 0)
                {
                    var end = Math.Min(risers[riser].To, to[c]);
                    if (high - risers[riser].Top > 0.04f)
                    {
                        Add(at, end, risers[riser].Top, high);
                    }

                    at = end;
                    joints.Add(at);
                    continue;
                }

                var next = at + Math.Clamp(height * dice.In(1.15f, 3.1f), 0.13f, 0.56f);
                for (var i = 0; i < 12 && below.Exists(j => MathF.Abs(j - next) < Bond); i++)
                {
                    next += 0.02f;
                }

                foreach (var r in risers)
                {
                    next = at < r.From && next > r.From - Shortest ? r.From : next;
                }

                next = to[c] - next < 2 * Shortest ? to[c] : next;
                var length = next - at;
                var roll = dice.In(0, 1);
                if (roll < SplitShare && height > 0.12f && length > 0.12f)
                {
                    var middle = low + (height * dice.In(0.4f, 0.6f));
                    Add(at, next, low, middle);
                    if (length > 0.3f)
                    {
                        var half = at + (length * dice.In(0.4f, 0.6f));
                        Add(at, half, middle, high);
                        Add(half, next, middle, high);
                        joints.Add(half);
                    }
                    else
                    {
                        Add(at, next, middle, high);
                    }
                }
                else if (roll > 1 - RiserShare && length > 0.17f && c + 2 < courses.Length && low + (height * Rise) < courses[c + 2] - 0.02f
                    && Fits(at - from[c + 1]) && Fits(to[c + 1] - next) && Stands(wall, line, (at + next) * 0.5f, low + (height * Rise))
                    && !below.Exists(j => MathF.Abs(j - at) < Bond || MathF.Abs(j - next) < Bond))
                {
                    var top = low + (height * Rise);
                    Add(at, next, low, top);
                    rising.Add((at, next, top));
                }
                else
                {
                    Add(at, next, low, high);
                }

                at = next;
                joints.Add(at);
            }

            (below, risers) = (joints, rising);
        }

        // What a riser leaves of the course it rises into takes a stone, or nothing at all.
        static bool Fits(float rest) => rest is 0 or > 2 * Shortest;

        void Add(float a, float b, float bottom, float top)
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

/// <summary>Numbers one after another from a Seed.</summary>
[VisualOutput]
internal struct Dice(Seed seed)
{
    private ulong _next;

    public float In(float low, float high) => low + ((high - low) * seed.At(_next++).ToUnitSingle());

    public uint Bits() => (uint)(seed.At(_next++).Value >> 32);
}
