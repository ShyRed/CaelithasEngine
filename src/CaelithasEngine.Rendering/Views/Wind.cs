using Brutal.Numerics;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>The air moving through a Zone, which sways every <see cref="VertexKind.Foliage"/> mesh by its Wind Words.</summary>
/// <remarks>
/// Trees bend from their height by their <see cref="Mesh.WindStiffness"/>, limbs sway and leaves flutter, in the Views
/// and in the near shadow cascades alike. An instance calms to still as it nears its Impostor's switch, so the still
/// Impostor takes over without a jump. The default is still air. The Atmosphere will drive it later; for now the game
/// sets <see cref="Renderer.Wind"/>.
/// </remarks>
/// <param name="Frame">The Reference Frame of <paramref name="Direction"/>, such as the Zone's; the default frame means each camera's own.</param>
/// <param name="Direction">Where the wind blows towards; any length but zero. Only its part across a mesh's up axis bends it.</param>
/// <param name="Speed">The mean speed in m/s: 10 is a fresh breeze, and nothing moves further past 30.</param>
/// <param name="Gusts">How much it gusts, 0 (steady) to 1 (between still air and twice the mean).</param>
public readonly record struct Wind(FrameId Frame, double3 Direction, float Speed, float Gusts)
{
    /// <summary>Still air: nothing sways.</summary>
    public static Wind Still => default;

    /// <summary>This wind a moment later, on its way to another one: for a game that hands in its weather's wind each Frame, so that no tree jerks when that changes
    /// at once, as after a jump in time.</summary>
    /// <remarks>Two halves of a moment make the same wind as the whole, so it doesn't matter how many Frames a second has. It turns the short way round, and into a
    /// wind that blows against it through a calm, never round by the side.</remarks>
    /// <param name="goal">Where to. One in another <see cref="Frame"/> is taken at once, unless either is still.</param>
    /// <param name="seconds">How long the moment is.</param>
    /// <param name="settles">Seconds after which two thirds of the way are gone; 0 for the goal at once.</param>
    /// <example>
    /// <code>
    /// var now = weather.At(direction, height: 0, clock.Now);
    /// var goal = new Wind(body.Frame, now.Wind, (float)now.Wind.Length(), (float)now.Gusts);
    /// renderer.Wind = renderer.Wind.Towards(goal, frame.Delta.TotalSeconds);
    /// </code>
    /// </example>
    public Wind Towards(in Wind goal, double seconds, double settles = 4)
    {
        // As velocities, not as an angle and a speed: in a calm an angle means nothing.
        var (from, to) = (Velocity(this), Velocity(goal));
        var way = to - from;
        var isNear = Math.Abs(goal.Gusts - Gusts) + Math.Sqrt(double3.Dot(way, way)) < 1e-4;
        if (isNear || !(settles > 0) || (goal.Frame != Frame && from != default && to != default))
        {
            return goal;
        }

        var share = 1 - Math.Exp(-Math.Max(0, seconds) / settles);
        var now = from + (way * share);
        return new Wind(to == default ? Frame : goal.Frame, now, (float)Math.Sqrt(double3.Dot(now, now)), (float)(Gusts + ((goal.Gusts - Gusts) * share)));

        static double3 Velocity(in Wind wind)
        {
            var length = Math.Sqrt(double3.Dot(wind.Direction, wind.Direction));
            return length > 0 && double.IsFinite(length) ? wind.Direction * (wind.Speed / length) : default;
        }
    }

    // The shader's strength, 0 for still air or a direction of length zero or not finite.
    internal float Strength
    {
        get
        {
            var length = Math.Sqrt((Direction.X * Direction.X) + (Direction.Y * Direction.Y) + (Direction.Z * Direction.Z));
            return length > 0 && double.IsFinite(length) ? FoliageWind.Strength(Speed) : 0;
        }
    }

    internal float GustShare => float.IsFinite(Gusts) ? Math.Clamp(Gusts, 0, 1) : 0;
}
