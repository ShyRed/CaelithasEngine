using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Grass;

/// <summary>What something long does to the grass, such as a wall: none grows under it, and beside it, where nobody treads
/// or mows, it stands taller.</summary>
/// <param name="From">One end, a ground point in metres from the body's centre.</param>
/// <param name="To">The other end, at most 16 m away.</param>
/// <param name="HalfWidth">How far the bare ground reaches to each side, in metres, above 0 to 16.</param>
/// <param name="Fade">The metres past it over which the grass comes back, from 0 to 16; at least one texel's width.</param>
/// <example>
/// <code>
/// var fields = grass.Around([new GrassStrip(from, to, HalfWidth: 0.1f, Fade: 0.4f) { Verge = 0.9f, VergeHeight = 1.7f }]);
/// </code>
/// </example>
[VisualOutput]
public readonly record struct GrassStrip(double3 From, double3 To, float HalfWidth, float Fade)
{
    /// <summary>How far past <see cref="HalfWidth"/> the taller grass reaches, in metres, 0 to 16; 0 for none.</summary>
    public float Verge { get; init; }

    /// <summary>Metres from the beginning of the whole line to <see cref="From"/>, where several strips follow each other: the
    /// rim's waves run on from one to the next.</summary>
    public float Start { get; init; }

    /// <summary>How many times as tall it stands next to the strip, 1 to 4; it falls off over the verge.</summary>
    public float VergeHeight { get; init; } = 1;
}
