namespace CaelithasEngine.Core.Maths;

/// <summary>A value that each one draws for itself, evenly between two ends: how long a particle lives, how long an animal rests.</summary>
/// <param name="From">The one end.</param>
/// <param name="To">The other end.</param>
/// <example>
/// <code>
/// Between life = (0.6, 1.1);   // seconds, each its own
/// Between speed = 0.3;         // all alike
/// double seconds = life.At(seed.ToUnitDouble());
/// </code>
/// </example>
public readonly record struct Between(float From, float To)
{
    /// <summary>The same for each.</summary>
    public static implicit operator Between(double value) => new((float)value, (float)value);

    /// <summary>Somewhere between the two.</summary>
    public static implicit operator Between((double From, double To) ends) => new((float)ends.From, (float)ends.To);

    /// <summary>The value at a share of the way from the one end to the other: with a draw from 0 to 1, one of them.</summary>
    public double At(double share) => From + (((double)To - From) * share);
}
