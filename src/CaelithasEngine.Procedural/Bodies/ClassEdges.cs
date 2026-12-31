using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How ragged the borders between a body's Surface Classes run: the snow's edge, a forest's, a beach's.</summary>
/// <remarks>
/// <para>
/// A class ends at a number, such as a mean of 0 °C, and that alone would draw a smooth line. So each place counts as a little warmer and drier
/// or colder and wetter than it is, and as a little higher or lower over the sea, by one noise for all of these: tongues and islands of one class
/// reach into the next, large ones with smaller ones on them. The Climate itself stays as it is.
/// </para>
/// <para>
/// What of it is finer than the points drawn shows as a blend of the two classes. <see cref="Universe.Surfaces.ISurface.SampleClass"/> has the
/// same borders. Borders at a slope, at a river's water and below steeper ground follow the ground, which is ragged itself.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var softer = recipe with { SurfaceClasses = SurfaceClasses.Default.With(new ClassEdges { Degrees = 3, Roughness = 0.8 }) };
/// var straight = recipe with { SurfaceClasses = SurfaceClasses.Default.With(ClassEdges.None) };
/// </code>
/// </example>
[GameplayOutput]
public sealed record ClassEdges : IRecipe
{
    /// <summary>How much warmer or colder a place counts at most, in kelvin: 1.5 by default, some 230 m down or up a mountain on Earth. A row that asks
    /// for a <see cref="Universe.Surfaces.SurfaceClass.Height"/> sees it as so much lower or higher.</summary>
    public double Degrees { get; init; } = 1.5;

    /// <summary>How much drier or wetter it counts at most, as a share of its rain: 0.2 by default.</summary>
    public double Rain { get; init; } = 0.2;

    /// <summary>How much more or less it counts at most as young ground and as a volcano's flank: 0.3 by default.</summary>
    public double Share { get; init; } = 0.3;

    /// <summary>How much higher or lower over the sea it counts at most, in metres: 1 by default.</summary>
    public double Metres { get; init; } = 1;

    /// <summary>The width of its largest tongues, in metres: 6,000 by default.</summary>
    public double Largest { get; init; } = 6_000;

    /// <summary>The width of its smallest, in metres: 12 by default.</summary>
    public double Smallest { get; init; } = 12;

    /// <summary>How strong each halving of the width is against the one before: 0.7 by default. Near 1 the edge is frayed, near 0 it only winds.</summary>
    public double Roughness { get; init; } = 0.7;

    /// <summary>Borders just where the numbers are.</summary>
    public static ClassEdges None { get; } = new() { Degrees = 0, Rain = 0, Share = 0, Metres = 0 };

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Degrees);
        writer.Write(Rain);
        writer.Write(Share);
        writer.Write(Metres);
        writer.Write(Largest);
        writer.Write(Smallest);
        writer.Write(Roughness);
    }

    internal void ThrowIfUnworkable(string name)
    {
        Check(nameof(Degrees), Degrees, 0, 20);
        Check(nameof(Rain), Rain, 0, 0.9);
        Check(nameof(Share), Share, 0, 1);
        Check(nameof(Metres), Metres, 0, 100);
        Check(nameof(Smallest), Smallest, 1, 1e6);
        Check(nameof(Largest), Largest, Smallest, 1e6);
        Check(nameof(Roughness), Roughness, 0, 1);

        void Check(string value, double given, double least, double most)
        {
            if (!(given >= least && given <= most))
            {
                throw new ArgumentOutOfRangeException(name, given, $"The edges' {value} goes from {least} to {most}.");
            }
        }
    }
}

/// <summary>The noise of a body's <see cref="ClassEdges"/>.</summary>
[Deterministic]
internal sealed class RaggedEdge
{
    // Gradient noise rarely passes a half, so this brings a sum of it near to 1.
    private const double Contrast = 2.2;

    // From so many waves on, eight at once are quicker than one after another.
    private const int Few = 3;

    // Each wave with half the length of the one before and less of the whole, and eight of them at a time; the last eight end with the last one,
    // over and over.
    private readonly Fbm _waves;
    private readonly EightNoises[] _eights;
    private readonly double _largest;

    public RaggedEdge(ClassEdges edges, Seed body)
    {
        (Edges, _largest) = (edges, edges.Largest);
        var (count, all) = (0, 0.0);
        for (var (wave, share) = (edges.Largest, 1.0); wave >= edges.Smallest && share > 0.01; wave /= 2, share *= edges.Roughness)
        {
            (count, all) = (count + 1, all + share);
        }

        _waves = new Fbm(body.Derive("class-edges"), count, 1 / edges.Largest, 1 / all, period: 0, edges.Roughness, first: 0);
        _eights = new EightNoises[(count + 7) / 8];
        for (var k = 0; k < _eights.Length; k++)
        {
            _eights[k] = new EightNoises([.. Enumerable.Range(8 * k, 8).Select(wave => (_waves, Math.Min(wave, count - 1)))]);
        }
    }

    public ClassEdges Edges { get; }

    /// <summary>Whether there are any.</summary>
    public bool Any => Edges.Degrees > 0 || Edges.Rain > 0 || Edges.Share > 0 || Edges.Metres > 0;

    /// <summary>How much the noise usually changes from one point to the next, of all waves that points so far apart can show.</summary>
    /// <param name="spacing">In metres.</param>
    public double Change(double spacing)
    {
        var (squares, wave) = (0.0, _largest);
        for (var k = 0; k < _waves.Octaves && wave >= 2 * spacing; k++, wave /= 2)
        {
            var one = _waves.OctaveAt(k).Amplitude * Contrast * spacing / wave;
            squares += one * one;
        }

        return Math.Sqrt(squares);
    }

    /// <summary>How much of the noise points so far apart can't show, at most: the second number of <see cref="At"/>.</summary>
    /// <param name="spacing">In metres.</param>
    public double Finer(double spacing)
    {
        var (rest, wave) = (0.0, _largest);
        for (var k = 0; k < _waves.Octaves; k++, wave /= 2)
        {
            rest += wave >= 2 * spacing ? 0 : _waves.OctaveAt(k).Amplitude;
        }

        return rest;
    }

    /// <summary>The noise at a place, from −1 to 1, of all waves that points so far apart can show, and how much the others would add at most.</summary>
    /// <param name="place">On the body's sphere, in metres.</param>
    /// <param name="spacing">In metres; 0 for all waves.</param>
    [HotPath]
    public (double Value, double Finer) At(double3 place, double spacing)
    {
        var count = 0;
        for (var wave = _largest; count < _waves.Octaves && wave >= 2 * spacing; wave /= 2)
        {
            count++;
        }

        var (value, rest) = (0.0, 0.0);
        for (var k = 0; k < count;)
        {
            if (count - k < Few)
            {
                value += _waves.OctaveAt(k).Amplitude * _waves.OctaveNoise(k, place);
                k++;
                continue;
            }

            var eight = _eights[k / 8].At(place);
            for (var lane = 0; lane < 8 && k < count; lane++, k++)
            {
                value += eight.GetElement(lane);
            }
        }

        for (var k = count; k < _waves.Octaves; k++)
        {
            rest += _waves.OctaveAt(k).Amplitude;
        }

        return (Math.Clamp(value * Contrast, -1, 1), rest);
    }
}
