using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>Heights from a Body Map: its smooth ground, and noise for all that is finer than its cells.</summary>
/// <remarks>A height is <c>map + strength · noise</c>. The map is the coarse one or a Bake Region's; strength and noise come
/// from the coarse map in both cases (<see cref="MapShape"/>).</remarks>
[Deterministic]
internal sealed class MapGround : IHeightField
{
    private readonly BodyField _map;
    private readonly BodyField _strength;
    private readonly Fbm _broad;
    private readonly Fbm _fine;

    /// <param name="shape">What the body's coarse map gives.</param>
    /// <param name="map">The heights to read: the coarse map's, or finer ones made from it.</param>
    /// <param name="held">How many of the noise's first octaves those heights hold already.</param>
    public MapGround(MapShape shape, BodyField map, int held)
    {
        _map = map;
        _strength = shape.Strength;
        (_broad, _fine) = shape.Noise(held, int.MaxValue);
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
    public HeightRange Bounds(NodeId node)
    {
        var centre = RockyGround.Centre(node, out var reach);
        var (mapMin, mapMax) = _map.Range(node);
        var (weakest, strongest) = _strength.Range(node);
        var (broadMin, broadMax) = _broad.Range(centre, reach);
        var (fineMin, fineMax) = _fine.Range(centre, reach);
        var (low, high) = (broadMin + fineMin, broadMax + fineMax);
        return RockyGround.Padded(mapMin + (low * (low < 0 ? strongest : weakest)), mapMax + (high * (high > 0 ? strongest : weakest)));
    }
}
