using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>How the stones of a face are proportioned.</summary>
/// <param name="Least">A stone's least length as a multiple of its course's height.</param>
/// <param name="Most">Its greatest length as such a multiple.</param>
/// <param name="Shortest">The least length in metres, whatever the course.</param>
/// <param name="Longest">The greatest length in metres.</param>
/// <param name="Splits">The share of places that take two or three small stones instead of one.</param>
/// <param name="Risers">The share of stones that rise into the course above.</param>
/// <param name="Tallest">The greatest height of such a stone in metres.</param>
/// <param name="KeepsJoints">
/// Whether what still stands keeps its joints whatever has fallen: a stone that rises then takes its place in the next course
/// even where that has gone. The field wall lays the next course anew there, until its look changes.
/// </param>
internal readonly record struct CourseStyle(float Least, float Most, float Shortest, float Longest, float Splits, float Risers, float Tallest = float.MaxValue, bool KeepsJoints = false);

/// <summary>
/// Fills a face with stones the way a waller does, course by course: joints keep off those below, some places take small
/// stones and some stones rise into the next course. It knows distances along a face and heights in it, nothing of where
/// the face stands, so every kind of stonework lays its faces with it.
/// </summary>
[VisualOutput]
internal static class Coursing
{
    /// <summary>How far a joint keeps from the joints of the course below, in metres.</summary>
    public const float Bond = 0.05f;

    // How far a riser reaches, in courses, and the narrowest rest that still takes a stone.
    private const float Rise = 1.75f;
    private const float Narrow = 0.06f;

    /// <summary>Takes one stone's place; it may leave it empty.</summary>
    public delegate void Place(ref Dice dice, float from, float to, float bottom, float top);

    /// <summary>Lays a face.</summary>
    /// <param name="courses">The courses' lower edges, and the top as the last.</param>
    /// <param name="spans">For each course the pieces of the face to fill, in order and apart from each other.</param>
    /// <param name="style">The stones' proportions.</param>
    /// <param name="dice">The face's own numbers.</param>
    /// <param name="stands">Whether a stone at a distance along the face with a given upper edge stands.</param>
    /// <param name="place">Takes the stones.</param>
    public static void Lay(ReadOnlySpan<float> courses, IReadOnlyList<(float From, float To)[]> spans, in CourseStyle style, Dice dice, Func<float, float, bool> stands, Place place)
    {
        var below = new List<float>();
        var risers = new List<(float From, float To, float Top)>();
        for (var c = 0; c < courses.Length - 1; c++)
        {
            var (low, high) = (courses[c], courses[c + 1]);
            var height = high - low;
            var joints = new List<float>();
            var rising = new List<(float From, float To, float Top)>();
            foreach (var (from, to) in spans[c])
            {
                var at = from;
                while (at < to - 0.001f)
                {
                    // A stone that rose out of the course below stands here already; a flat one fills what is left over it.
                    var riser = risers.FindIndex(r => at >= r.From - 0.001f && at < r.To - 0.001f);
                    if (riser >= 0)
                    {
                        var end = Math.Min(risers[riser].To, to);
                        if (high - risers[riser].Top > 0.04f)
                        {
                            place(ref dice, at, end, risers[riser].Top, high);
                        }

                        at = end;
                        joints.Add(at);
                        continue;
                    }

                    var next = at + Math.Clamp(height * dice.In(style.Least, style.Most), style.Shortest, style.Longest);
                    for (var i = 0; i < 12 && below.Exists(j => MathF.Abs(j - next) < Bond); i++)
                    {
                        next += 0.02f;
                    }

                    foreach (var r in risers)
                    {
                        next = at < r.From && next > r.From - Narrow ? r.From : next;
                    }

                    next = to - next < 2 * Narrow ? to : next;
                    var length = next - at;
                    var roll = dice.In(0, 1);
                    if (roll < style.Splits && height > 0.12f && length > 0.12f)
                    {
                        var middle = low + (height * dice.In(0.4f, 0.6f));
                        place(ref dice, at, next, low, middle);
                        if (length > 0.3f)
                        {
                            var half = at + (length * dice.In(0.4f, 0.6f));
                            place(ref dice, at, half, middle, high);
                            place(ref dice, half, next, middle, high);
                            joints.Add(half);
                        }
                        else
                        {
                            place(ref dice, at, next, middle, high);
                        }
                    }
                    else if (roll > 1 - style.Risers && length > 0.17f && height * Rise <= style.Tallest && c + 2 < courses.Length && low + (height * Rise) < courses[c + 2] - 0.02f
                        && Array.Exists(spans[c + 1], s => Fits(at - s.From) && Fits(s.To - next)) && (style.KeepsJoints || stands((at + next) * 0.5f, low + (height * Rise)))
                        && !below.Exists(j => MathF.Abs(j - at) < Bond || MathF.Abs(j - next) < Bond))
                    {
                        var top = low + (height * Rise);
                        place(ref dice, at, next, low, stands((at + next) * 0.5f, top) ? top : high);
                        rising.Add((at, next, top));
                    }
                    else
                    {
                        place(ref dice, at, next, low, high);
                    }

                    at = next;
                    joints.Add(at);
                }
            }

            (below, risers) = (joints, rising);
        }

        // What a riser leaves of the course it rises into takes a stone, or nothing at all.
        static bool Fits(float rest) => rest is 0 or > 2 * Narrow;
    }
}

/// <summary>Numbers one after another from a Seed.</summary>
[Deterministic]
internal struct Dice(Seed seed)
{
    private ulong _next;

    public float In(float low, float high) => low + ((high - low) * seed.At(_next++).ToUnitSingle());

    public uint Bits() => (uint)(seed.At(_next++).Value >> 32);
}
