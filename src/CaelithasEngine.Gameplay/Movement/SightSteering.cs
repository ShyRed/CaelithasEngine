using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Gameplay.Movement;

/// <summary>Which way somebody means who steers by where they look, and who may look elsewhere for a while without steering there: back over the shoulder from whatever they ride or drive.</summary>
/// <remarks>
/// <para>
/// By sight, ahead is where the view looks. While they look freely, ahead is the way they had as they began, and to a side is counted from where the body faces. Once they stop, the view comes back (<see cref="ComesBack"/>), and only when it
/// is there does the way follow it again, or the body would turn sharply at that moment.
/// </para>
/// <para>It turns no view and moves no body, and knows neither. Owned by one thread; it allocates nothing.</para>
/// </remarks>
/// <example>
/// <code>
/// // Each Frame:
/// var way = sight.WayOf(input.Value(Move), eyes.Heading, boat.Heading, eyes.Up, input.Held(LookFreely));
/// boat.Input = paces.Steer(way, boat.Heading);
/// eyes.ComeRound(boat.Heading, seconds, after: sight.ComesAfter(1.5));
/// </code>
/// </example>
public sealed class SightSteering
{
    // How near the view is to where it comes back to, as a cosine, for the way to follow it again: 3 degrees.
    private const double Back = 0.9986;

    private double3 _kept;
    private double3 _looked;
    private bool _isFree;

    /// <summary>Whether they look freely, or the view is still on its way back: it doesn't steer then.</summary>
    public bool IsFree => _isFree || ComesBack;

    /// <summary>Whether they have stopped looking freely, and the view is to come back to where the body faces.</summary>
    public bool ComesBack { get; private set; }

    /// <summary>How long the view is to wait, after they turned it, before it comes round to where the body faces: for ever while they look freely, however still they hold it, and not at all once they stop.</summary>
    /// <param name="otherwise">How long while they neither look freely nor have just stopped, in seconds.</param>
    public double ComesAfter(double otherwise) => _isFree ? double.PositiveInfinity : ComesBack ? 0 : otherwise;

    /// <summary>The way they mean in this Frame.</summary>
    /// <param name="move">What their keys or stick say: x to the right and y ahead.</param>
    /// <param name="view">Which way they look, along the ground or not.</param>
    /// <param name="heading">Which way the body faces that they steer.</param>
    /// <param name="up">The way up there.</param>
    /// <param name="looksFreely">Whether they hold what lets them look without steering.</param>
    /// <returns>A way along the ground, as long as <paramref name="move"/> is; zero for none.</returns>
    [HotPath]
    public double3 WayOf(float2 move, double3 view, double3 heading, double3 up, bool looksFreely)
    {
        var (sight, faces) = (Level(view, up), Level(heading, up));
        if (looksFreely && !IsFree)
        {
            // As they looked before: in this Frame the view has turned already.
            _kept = _looked == default ? sight : _looked;
        }

        _looked = sight;

        ComesBack = !looksFreely && IsFree && double3.Dot(sight, faces) < Back;
        _isFree = looksFreely;
        if (!IsFree)
        {
            return Way(move, sight, up);
        }

        if (move.X != 0)
        {
            // They steer after all, by the body's own sides, and go on from there.
            _kept = faces;
            return Way(move, faces, up);
        }

        return Way(move, Level(_kept, up), up);
    }

    /// <summary>Forgets what it was about: they got off, or were put elsewhere.</summary>
    public void Reset() => (_isFree, ComesBack, _looked) = (false, false, default);

    private static double3 Way(float2 move, double3 ahead, double3 up) => (ahead * move.Y) + (double3.Cross(ahead, up) * move.X);

    private static double3 Level(double3 way, double3 up)
    {
        var along = way - (up * (double3.Dot(way, up) / double3.Dot(up, up)));
        var length = along.Length();
        return length > 1e-9 ? along / length : default;
    }
}
