using Brutal.Numerics;

namespace CaelithasEngine.Animation;

/// <summary>Where a creature is and how it moves now: what a <see cref="GaitDriver"/> makes a walk of.</summary>
/// <param name="Direction">Where it is: a unit direction from the body's centre, in the body-fixed frame.</param>
/// <param name="Heading">Which way it faces, about at right angles to <paramref name="Direction"/>.</param>
/// <param name="Speed">How fast it walks along its heading, in m/s.</param>
/// <param name="TurnRate">How fast it turns, in radians a second, to the left above 0.</param>
/// <param name="LookAt">What it looks at, from the body's centre in metres; null for straight ahead.</param>
public readonly record struct CreatureMotion(double3 Direction, double3 Heading, double Speed, double TurnRate = 0, double3? LookAt = null)
{
    /// <summary>How fast it slides besides, in m/s in the body-fixed frame, without a step: its feet go along with it. Zero for one that walks.</summary>
    /// <remarks>For who stops on ice (<c>Character.IsSlipping</c> in Physics): its <see cref="Speed"/> is then 0, and it stands and glides. With the speed alone it would walk on to where it stops.</remarks>
    public double3 Slides { get; init; }
}
