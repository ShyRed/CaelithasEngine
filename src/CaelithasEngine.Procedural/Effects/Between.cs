namespace CaelithasEngine.Procedural.Effects;

/// <summary>A value each particle draws for itself, evenly between two ends.</summary>
/// <param name="From">The one end.</param>
/// <param name="To">The other end.</param>
/// <example>
/// <code>
/// Between life = (0.6, 1.1);   // seconds, each particle its own
/// Between speed = 0.3;         // all alike
/// </code>
/// </example>
public readonly record struct Between(float From, float To)
{
    /// <summary>The same for every particle.</summary>
    public static implicit operator Between(double value) => new((float)value, (float)value);

    /// <summary>Somewhere between the two.</summary>
    public static implicit operator Between((double From, double To) ends) => new((float)ends.From, (float)ends.To);
}
