using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>Heights from a body's coarse map: its smooth ground, and noise for all that is finer than its cells.</summary>
/// <remarks>A height is <c>map + strength · noise</c> (<see cref="MapShape"/>). It is all of coarse ground, and what exact
/// ground's changes are added to.</remarks>
[Deterministic]
internal sealed class MapGround : IHeightField
{
    private readonly BodyField _map;
    private readonly BodyField _strength;
    private readonly Fbm _broad;
    private readonly Fbm _fine;

    /// <param name="shape">What the body's coarse map gives.</param>
    public MapGround(MapShape shape)
    {
        _map = shape.Map;
        _strength = shape.Strength;
        (_broad, _fine) = shape.Noise(0, int.MaxValue);
    }

    /// <inheritdoc/>
    public double Height(double3 direction) =>
        _map.Sample(direction) + (_strength.Sample(direction) * (_broad.Sample(direction) + _fine.Sample(direction)));

    /// <inheritdoc/>
    public double Height(double3 direction, out double3 gradient)
    {
        var map = _map.Sample(direction, out var mapGradient);
        var strength = _strength.Sample(direction, out var strengthGradient);
        var noise = _broad.Sample(direction, out var broadGradient) + _fine.Sample(direction, out var fineGradient);
        gradient = mapGradient + (strengthGradient * noise) + ((broadGradient + fineGradient) * strength);
        return map + (strength * noise);
    }

    /// <summary>As <see cref="ISurface.Bounds"/>.</summary>
    public HeightRange Bounds(NodeId node) => Bounds(node, 0, 0);

    /// <summary>Bounds on this ground with a change on top that lies in a range of its own.</summary>
    public HeightRange Bounds(NodeId node, double least, double most)
    {
        var centre = RockyGround.Centre(node, out var reach);
        var (mapMin, mapMax) = _map.Range(node);
        var (weakest, strongest) = _strength.Range(node);
        var (broadMin, broadMax) = _broad.Range(centre, reach);
        var (fineMin, fineMax) = _fine.Range(centre, reach);
        var (low, high) = (broadMin + fineMin, broadMax + fineMax);
        return RockyGround.Padded(mapMin + (low * (low < 0 ? strongest : weakest)) + least, mapMax + (high * (high > 0 ? strongest : weakest)) + most);
    }
}
