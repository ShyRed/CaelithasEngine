using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>What grows on stonework, each an amount from 0, none, to 1, all it can hold.</summary>
/// <param name="Lichen">Crusts as large as a hand on stones that see the sky.</param>
/// <param name="Moss">Cushions on what faces up and in the damp near the ground.</param>
/// <param name="Turf">Grass sod on broken wall tops and on rubble.</param>
public readonly record struct StoneGrowth(float Lichen = 0, float Moss = 0, float Turf = 0) : IRecipe
{
    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Lichen);
        writer.Write(Moss);
        writer.Write(Turf);
    }
}

/// <summary>Where on a structure something grows.</summary>
[VisualOutput]
internal sealed class GrowthPattern(StoneGrowth growth, Seed seed)
{
    private readonly Fbm _crusts = new(seed.Derive("crusts"), 3, 7.5, 1);
    private readonly Fbm _colonies = new(seed.Derive("colonies"), 2, 0.7, 1);
    private readonly Fbm _sods = new(seed.Derive("sods"), 3, 0.9, 1);

    /// <summary>The lichen at a point, 0 to 1. A crust has an edge: between none and all lies a centimetre or two.</summary>
    public float Lichen(Vector3 at, Vector3 normal)
    {
        if (growth.Lichen <= 0)
        {
            return 0;
        }

        // Less towards the ground, where it is damp, and on undersides.
        var room = growth.Lichen * Math.Clamp(0.45f + (at.Y * 0.2f), 0, 1) * Math.Clamp(1.2f + normal.Y, 0, 1);
        return Math.Clamp((Sample(_crusts, at) + (0.7f * Sample(_colonies, at)) - 0.75f + (1.15f * room)) * 7, 0, 1);
    }

    /// <summary>The moss at a point, 0 to 1.</summary>
    public float Moss(Vector3 at, Vector3 normal, float cavity)
    {
        if (growth.Moss <= 0)
        {
            return 0;
        }

        var damp = Math.Clamp(1 - (at.Y * 0.8f), 0, 1);
        return Math.Clamp((Math.Max(normal.Y, 0) * 0.9f) + (damp * 0.45f) + (cavity * 0.2f) + (0.5f * Sample(_colonies, at)) + (0.2f * Sample(_crusts, at)) - 1.35f + (growth.Moss * 0.9f), 0, 1) * Math.Min(1, growth.Moss * 3);
    }

    /// <summary>How thick the sod lies at a point of a top, 0 to 1.</summary>
    public float Sod(Vector3 at) => growth.Turf <= 0 ? 0 : Math.Clamp(((growth.Turf * 1.3f) - 0.65f - (0.75f * Sample(_sods, at))) * 4, 0, 1);

    private static float Sample(Fbm noise, Vector3 at) => (float)noise.Sample(new Brutal.Numerics.double3(at.X, at.Y, at.Z));
}
