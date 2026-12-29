using System.Numerics;
using System.Runtime.CompilerServices;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Effects;

/// <summary>A value over a particle's life: one to four points, straight lines between them, flat outside.</summary>
/// <remarks>A point's place is the share of the life that has passed, 0 (born) to 1 (gone). A plain number is the same all along.
/// The default is 0 all along.</remarks>
/// <example>
/// <code>
/// EffectCurve width = [(0, 0.08), (1, 0.42)];   // grows
/// EffectCurve height = 0.2;                     // stays
/// </code>
/// </example>
[CollectionBuilder(typeof(EffectCurve), nameof(Of))]
public readonly record struct EffectCurve
{
    /// <summary>The most points a curve has.</summary>
    public const int MaxPoints = 4;

    private EffectCurve(Vector4 places, Vector4 values) => (Places, Values) = (places, values);

    /// <summary>The points' places, rising; the unused ones follow a whole life apart, past the end.</summary>
    public Vector4 Places { get; }

    /// <summary>The points' values; the unused ones repeat the last.</summary>
    public Vector4 Values { get; }

    /// <summary>The same value all along.</summary>
    public static implicit operator EffectCurve(double value) => Of([(0, value)]);

    /// <summary>The curve through these points.</summary>
    /// <exception cref="ArgumentException">There are none or more than four, their places don't rise from 0 to 1, or a value is not finite.</exception>
    public static EffectCurve Of(ReadOnlySpan<(double Place, double Value)> points)
    {
        if (points.Length is 0 or > MaxPoints)
        {
            throw new ArgumentException($"An effect's curve has 1 to {MaxPoints} points, not {points.Length}.", nameof(points));
        }

        Vector4 places = default, values = default;
        for (var i = 0; i < MaxPoints; i++)
        {
            if (i < points.Length)
            {
                var (place, value) = points[i];
                if (!(place >= 0 && place <= 1) || (i > 0 && !((float)place > places[i - 1])) || !float.IsFinite((float)value))
                {
                    throw new ArgumentException($"An effect's curve needs places that rise from 0 to 1 and finite values, not ({place}, {value}) as point {i + 1}.", nameof(points));
                }

                (places[i], values[i]) = ((float)place, (float)value);
            }
            else
            {
                (places[i], values[i]) = (places[i - 1] + 1, values[i - 1]);
            }
        }

        return new EffectCurve(places, values);
    }

    /// <summary>The value where this share of the life has passed.</summary>
    public float At(float life)
    {
        for (var i = 1; i < MaxPoints; i++)
        {
            if (life < Places[i])
            {
                var along = Math.Clamp((life - Places[i - 1]) / (Places[i] - Places[i - 1]), 0, 1);
                return Values[i - 1] + ((Values[i] - Values[i - 1]) * along);
            }
        }

        return Values.W;
    }

    /// <summary>The largest value on the way.</summary>
    public float Max => Math.Max(Math.Max(Values.X, Values.Y), Math.Max(Values.Z, Values.W));

    /// <summary>The points, for a collection expression.</summary>
    public IEnumerator<(double Place, double Value)> GetEnumerator()
    {
        for (var i = 0; i < MaxPoints; i++)
        {
            if (i == 0 || Places[i] <= 1)
            {
                yield return (Places[i], Values[i]);
            }
        }
    }

    internal void Write(ref RecipeWriter writer)
    {
        for (var i = 0; i < MaxPoints; i++)
        {
            writer.Write(Places[i]);
            writer.Write(Values[i]);
        }
    }
}
