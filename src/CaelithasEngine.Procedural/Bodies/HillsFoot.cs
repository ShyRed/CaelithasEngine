using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How low the hills of <see cref="RiverField"/> stand in a fine cell: what a river there has to come down to.</summary>
/// <remarks>
/// A fine cell's height is the mean of some 10 km, and a river that lies on it has land beside it that is no higher than the river. Hills stand
/// on the river's level, so they would come out as a rim along it.
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class HillsFoot
{
    private readonly MapShape _shape;
    private readonly BodyGrid _grid;
    private readonly double _size;
    private readonly double _share;
    private readonly Fbm _broad;
    private readonly Fbm _fine;

    /// <param name="shape">The body's coarse map.</param>
    /// <param name="grid">The whole body's fine cells.</param>
    /// <param name="share">The share of its hills that water makes (<see cref="RiverField.Share"/>): hills of noise have no foot.</param>
    public HillsFoot(MapShape shape, BodyGrid grid, double share)
    {
        (_shape, _grid, _share, _size) = (shape, grid, share, RiverField.SizeOf(shape.Radius, grid.Size));
        (_broad, _fine) = shape.Noise(0, MapGround.SmoothOctaves);
    }

    /// <summary>How far a river would come down in a cell, in metres; 0 where it lies low enough.</summary>
    /// <param name="cell">The fine cell's number on the body.</param>
    /// <param name="level">How high it lies.</param>
    /// <param name="change">What the region's stages change there.</param>
    public double Below(int cell, double level, double change)
    {
        if (_share == 0)
        {
            return 0;
        }

        var direction = _grid.Direction(cell);
        var strength = _shape.StrengthAt(direction, grid: 0, out var steep);
        var smooth = _shape.Map.Sample(direction) + steep + (strength * (_broad.Sample(direction) + _fine.Sample(direction))) + change;
        return _share * Math.Max(0, level - (_size * ValleyShape.Foot(smooth / _size, ValleyShape.Tall(strength / _size, smooth / _size))));
    }
}
