using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Vessels;

/// <summary>A point of a vessel's outer line, from its foot up to its rim.</summary>
/// <param name="Height">Metres above the ground.</param>
/// <param name="Radius">Metres from the axis.</param>
public readonly record struct VesselPoint(float Height, float Radius);

/// <summary>A handle: from the wall high up, over its highest place and down again to the wall.</summary>
/// <param name="High">How high it leaves the wall, in metres.</param>
/// <param name="Top">How high its highest place lies; above the rim if you like.</param>
/// <param name="Low">How high it comes back to the wall.</param>
/// <param name="Reach">How far from the axis its middle runs at most.</param>
/// <param name="Thickness">How thick it is, seen from the side.</param>
/// <param name="Width">How wide, seen from outside.</param>
/// <param name="Turn">Where round the vessel it sits, in radians from +X towards −Z.</param>
public readonly record struct VesselHandle(float High, float Top, float Low, float Reach, float Thickness, float Width, float Turn = 0);

/// <summary>A clay vessel as a potter turns it: a jug, a bowl, a storage pot (docs/design/vessels.md).</summary>
/// <param name="Seed">Picks how it is uneven and where its clay is pale.</param>
/// <param name="Line">Its outer line from the foot up, four points or more, each higher than the one before. It flows through them.</param>
/// <example>
/// <code>
/// MeshBundle jug = new VesselGenerator().Generate(VesselRecipe.Jug(seed), context);
/// var pot = VesselRecipe.Bowl(seed) with { Clay = new Vector3(0.1f, 0.08f, 0.06f), Dent = 0 };
/// </code>
/// </example>
public readonly record struct VesselRecipe(Seed Seed, ImmutableArray<VesselPoint> Line) : IRecipe
{
    /// <summary>How thick its wall is, in metres.</summary>
    public float Wall { get; init; } = 0.007f;

    /// <summary>How high its floor lies inside, in metres: above a ring foot, if it has one.</summary>
    public float Floor { get; init; } = 0.012f;

    /// <summary>Its handles.</summary>
    public ImmutableArray<VesselHandle> Handles { get; init; } = [];

    /// <summary>How far it is from truly round, as a share of its widest radius: 0.02 is a good potter's.</summary>
    public float Uneven { get; init; } = 0.02f;

    /// <summary>How deep a dent from before the firing is, in metres; both sides of the wall give way alike.</summary>
    public float Dent { get; init; }

    /// <summary>The clay's colour where it isn't pale, linear RGB. Times a map, which carries what is finer than a few millimetres.</summary>
    public Vector3 Clay { get; init; } = new(0.4f, 0.13f, 0.05f);

    /// <summary>The colour of the pale bloom that slip, lime or wear leave, linear RGB.</summary>
    public Vector3 Bloom { get; init; } = new(0.43f, 0.21f, 0.12f);

    /// <summary>How much of it is pale, 0 to 1; what faces up is so first.</summary>
    public float Bloomed { get; init; } = 0.35f;

    /// <summary>
    /// A jug after a real one (Cleveland Museum of Art 1915.305): widest low down on a ring foot, a narrow neck, a handle that rises above the
    /// rim, and dented on one side.
    /// </summary>
    /// <param name="seed">The Seed.</param>
    /// <param name="height">Up to its rim, in metres.</param>
    public static VesselRecipe Jug(Seed seed, float height = 0.26f)
    {
        var k = height / 0.1515f;
        return new(seed, [At(0, 0.0222f), At(0.007f, 0.0212f), At(0.0135f, 0.0218f), At(0.0185f, 0.032f), At(0.026f, 0.0405f), At(0.036f, 0.0475f), At(0.049f, 0.0508f), At(0.0815f, 0.044f), At(0.1066f, 0.0323f), At(0.121f, 0.0205f), At(0.13f, 0.0118f), At(0.1425f, 0.0108f), At(0.1515f, 0.0145f)])
        {
            Wall = 0.0036f * k,
            Floor = 0.0205f * k,
            Handles = [new VesselHandle(0.138f * k, 0.157f * k, 0.0985f * k, 0.0345f * k, 0.0056f * k, 0.0092f * k)],
            Dent = 0.0065f * k,
            Uneven = 0.03f,
        };

        VesselPoint At(float up, float out_) => new(up * k, out_ * k);
    }

    /// <summary>A wide bowl without a handle.</summary>
    /// <param name="seed">The Seed.</param>
    /// <param name="width">Across its rim, in metres.</param>
    public static VesselRecipe Bowl(Seed seed, float width = 0.24f)
    {
        var k = width / 0.24f;
        return new(seed, [At(0, 0.045f), At(0.008f, 0.044f), At(0.02f, 0.066f), At(0.045f, 0.095f), At(0.075f, 0.113f), At(0.095f, 0.12f)]) { Wall = 0.0075f * k, Floor = 0.017f * k, Bloomed = 0.2f };

        VesselPoint At(float up, float out_) => new(up * k, out_ * k);
    }

    /// <summary>Throws if a value is out of its range.</summary>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public void Validate()
    {
        if (Line.IsDefault || Line.Length is < 4 or > 32 || Handles.IsDefault || Handles.Length > 4)
        {
            throw new ArgumentException("A vessel has a Line of 4 to 32 points and at most 4 Handles.");
        }

        for (var i = 0; i < Line.Length; i++)
        {
            if (!(Line[i].Radius >= 0.005f && Line[i].Radius < 2) || !(Line[i].Height >= 0 && Line[i].Height < 3) || (i > 0 && !(Line[i].Height > Line[i - 1].Height)))
            {
                throw new ArgumentException($"Point {i} of a vessel's Line is {Line[i]}. Each lies higher than the one before, below 3 m, and 0.005 to 2 m from the axis.");
            }
        }

        var top = Line[^1].Height;
        if (!(Wall is >= 0.002f and <= 0.1f && Floor >= Wall && Floor < 0.5f * top && Uneven is >= 0 and <= 0.1f && Dent >= 0 && Dent <= 0.2f * Widest && Bloomed is >= 0 and <= 1))
        {
            throw new ArgumentException($"A vessel {top} m high needs a Wall of 0.002 to 0.1 m, a Floor from that to half its height, an Uneven of 0 to 0.1, a Dent of at most a fifth of its widest radius and Bloomed of 0 to 1, not {Wall}, {Floor}, {Uneven}, {Dent} and {Bloomed}.");
        }

        if (!IsColour(Clay) || !IsColour(Bloom))
        {
            throw new ArgumentException($"Clay and Bloom are linear colours from 0 to 1, not {Clay} and {Bloom}.");
        }

        foreach (var handle in Handles)
        {
            if (!(handle.Low > Floor && handle.High > handle.Low && handle.High < top && handle.Top > handle.High && handle.Reach > 0 && handle.Thickness >= 0.002f && handle.Width >= 0.002f) || !float.IsFinite(handle.Top + handle.Reach + handle.Thickness + handle.Width + handle.Turn))
            {
                throw new ArgumentException($"A handle leaves the wall below the rim and comes back to it above the floor, and rises on its way: not {handle}.");
            }
        }

        static bool IsColour(Vector3 c) => c is { X: >= 0 and <= 1, Y: >= 0 and <= 1, Z: >= 0 and <= 1 };
    }

    internal float Widest
    {
        get
        {
            var most = 0f;
            foreach (var point in Line)
            {
                most = Math.Max(most, point.Radius);
            }

            return most;
        }
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Line.Length);
        foreach (var point in Line)
        {
            writer.Write(point.Height);
            writer.Write(point.Radius);
        }

        writer.Write(Wall);
        writer.Write(Floor);
        writer.Write(Handles.Length);
        foreach (var handle in Handles)
        {
            writer.Write(handle.High);
            writer.Write(handle.Top);
            writer.Write(handle.Low);
            writer.Write(handle.Reach);
            writer.Write(handle.Thickness);
            writer.Write(handle.Width);
            writer.Write(handle.Turn);
        }

        writer.Write(Uneven);
        writer.Write(Dent);
        foreach (var colour in (ReadOnlySpan<Vector3>)[Clay, Bloom])
        {
            writer.Write(colour.X);
            writer.Write(colour.Y);
            writer.Write(colour.Z);
        }

        writer.Write(Bloomed);
    }
}
