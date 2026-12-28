using System.Numerics;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>A wall's line by the distance along it.</summary>
/// <remarks>Only <c>+ − × ÷</c> and square roots, as colliders are made from it (ADR 0006).</remarks>
internal sealed class WallLine
{
    private readonly WallPoint[] _points;
    private readonly float[] _along;

    public WallLine(in WallRecipe recipe)
    {
        _points = [.. recipe.Line];
        _along = new float[_points.Length];
        for (var i = 1; i < _points.Length; i++)
        {
            var step = _points[i].Position - _points[i - 1].Position;
            _along[i] = _along[i - 1] + MathF.Sqrt((step.X * step.X) + (step.Z * step.Z));
        }
    }

    /// <summary>The length along the ground's plane, in metres.</summary>
    public float Length => _along[^1];

    /// <summary>The line at a distance along it.</summary>
    /// <param name="along">Metres from its beginning; clamped to the line.</param>
    public Place At(float along)
    {
        along = Math.Clamp(along, 0, Length);
        var (low, high) = (0, _points.Length - 1);
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            (low, high) = _along[middle] <= along ? (middle, high) : (low, middle);
        }

        var (a, b) = (_points[low], _points[high]);
        var length = _along[high] - _along[low];
        var t = (along - _along[low]) / length;
        var forward = Direction(low) + ((Direction(high) - Direction(low)) * t);
        forward /= MathF.Sqrt((forward.X * forward.X) + (forward.Z * forward.Z));
        return new Place(
            a.Position + ((b.Position - a.Position) * t), forward, (b.Position.Y - a.Position.Y) / length,
            a.Across + ((b.Across - a.Across) * t), Math.Clamp(a.Standing + ((b.Standing - a.Standing) * t), 0, 1));
    }

    /// <summary>Whether any of the wall stands between two distances.</summary>
    public bool Stands(float from, float to)
    {
        var stands = At(from).Standing > 0 || At(to).Standing > 0;
        for (var i = 0; i < _points.Length && !stands; i++)
        {
            stands = _along[i] >= from && _along[i] <= to && _points[i].Standing > 0;
        }

        return stands;
    }

    // The horizontal direction at a point: the mean of the two pieces that meet there, so a bend turns evenly.
    private Vector3 Direction(int point)
    {
        var sum = Vector3.Zero;
        for (var i = Math.Max(point, 1); i <= Math.Min(point + 1, _points.Length - 1); i++)
        {
            var step = _points[i].Position - _points[i - 1].Position;
            sum += new Vector3(step.X, 0, step.Z) / (_along[i] - _along[i - 1]);
        }

        return sum / MathF.Sqrt((sum.X * sum.X) + (sum.Z * sum.Z));
    }

    /// <summary>The line at one place.</summary>
    /// <param name="Ground">The ground's point.</param>
    /// <param name="Forward">The horizontal unit direction along the line.</param>
    /// <param name="Grade">Metres the ground rises per metre along the line.</param>
    /// <param name="Across">Metres it rises per metre to the left.</param>
    /// <param name="Standing">The share of the wall that stands.</param>
    public readonly record struct Place(Vector3 Ground, Vector3 Forward, float Grade, float Across, float Standing)
    {
        /// <summary>The horizontal unit direction to the left.</summary>
        public Vector3 Left => new(Forward.Z, 0, -Forward.X);
    }
}
