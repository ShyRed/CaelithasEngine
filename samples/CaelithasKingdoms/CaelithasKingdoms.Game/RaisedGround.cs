using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// Where the player's feet are, and what is under them. At: from the world's middle, in metres. Normal: which way that faces. IsCarried: whether anything is there; not in a leap or a fall.
internal readonly record struct FootPlace(double3 At, double3 Normal, bool IsCarried);

// The ground for the feet of who may stand on something that is no Surface: a wall, a rock, a bench. The physics knows those and the gait doesn't, so on them the ground is the plane the player's body stands on.
internal sealed class RaisedGround(ISurface surface) : ISurface
{
    // From how far over the Surface on something else carries them, in metres. A body stands some centimetres off a steep Surface itself.
    private const double Off = 0.15;

    // How much a plane may be tilted, by the cosine: steeper than 32 degrees it isn't what they stand on but an edge they touch.
    private const double MostTilt = 0.85;

    // How quickly the plane tilts, a second. A wall's stones and a rock's bumps would make it flicker.
    private const double Tilts = 10;

    private bool _isRaised;
    private double3 _at;
    private double3 _normal;

    public double Radius => surface.Radius;

    public bool IsForLookingOnly => surface.IsForLookingOnly;

    public bool IsOf(ISurface other) => ReferenceEquals(surface, other);

    // What their feet stand on, once a Frame: this plane or the Surface itself. A gait sets its feet anew on ground it didn't have before, and those of somebody who stands still wouldn't come up onto a wall otherwise.
    [HotPath]
    public ISurface Under(in FootPlace feet, double seconds)
    {
        var height = feet.At.Length();
        var up = feet.At * (1 / height);
        if (!feet.IsCarried)
        {
            // As long as a leap takes the ground stays where it was. Who falls below it has left it.
            _isRaised = _isRaised && height > _at.Length() - Off;
            return _isRaised ? this : surface;
        }

        var faces = double3.Dot(feet.Normal, up) > MostTilt ? feet.Normal : up;
        var isNew = !_isRaised;
        _isRaised = height - Radius - surface.Sample(up).Height > Off;
        _at = feet.At;
        _normal = isNew ? faces : _normal + ((faces - _normal) * (1 - Math.Exp(-Tilts * seconds)));
        _normal *= 1 / _normal.Length();
        return _isRaised ? this : surface;
    }

    [HotPath]
    public SurfaceSample Sample(double3 direction) => new((double3.Dot(_at, _normal) / double3.Dot(direction, _normal)) - Radius, _normal);

    public HeightRange Bounds(NodeId node) => surface.Bounds(node);

    public SurfaceEstimate Estimate(NodeId node) => surface.Estimate(node);

    public void Build(NodeId node, SurfaceChunk chunk) => surface.Build(node, chunk);
}
