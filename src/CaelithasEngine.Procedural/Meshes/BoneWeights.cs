using System.Runtime.InteropServices;

namespace CaelithasEngine.Procedural.Meshes;

/// <summary>Which bones a vertex hangs on, and how much of it each one carries: up to four, whose shares always add up to the whole.</summary>
/// <remarks>8 bytes, as the GPU reads it: four bone numbers, then their shares in 255ths, the largest first.</remarks>
/// <example>
/// <code>
/// var trunk = BoneWeights.On(0);
/// var knee = BoneWeights.Between(upper, lower, 0.5f);
/// var shoulder = BoneWeights.Of([(spine, 2), (neck, 1), (leg, 1)]);
/// </code>
/// </example>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct BoneWeights
{
    /// <summary>The most bones a vertex hangs on.</summary>
    public const int MaxBones = 4;

    /// <summary>The whole of a vertex, in shares.</summary>
    public const int Whole = 255;

    private readonly uint _bones;
    private readonly uint _shares;

    private BoneWeights(uint bones, uint shares) => (_bones, _shares) = (bones, shares);

    /// <summary>A vertex that one bone carries.</summary>
    /// <param name="bone">The bone, 0 to 255.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such bone.</exception>
    public static BoneWeights On(int bone) => Of([(bone, 1f)]);

    /// <summary>A vertex between two bones, such as at a joint.</summary>
    /// <param name="first">The first bone, 0 to 255.</param>
    /// <param name="second">The second.</param>
    /// <param name="part">How much of it the second carries, from 0 to 1.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such bone.</exception>
    public static BoneWeights Between(int first, int second, float part)
    {
        var second1 = Math.Clamp(part, 0, 1);
        return Of([(first, 1 - second1), (second, second1)]);
    }

    /// <summary>A vertex that several bones carry by these weights, whatever they add up to. Past four, the heaviest four carry it.</summary>
    /// <param name="weights">Each bone, 0 to 255, and its weight, 0 or more.</param>
    /// <exception cref="ArgumentOutOfRangeException">A bone or a weight is out of range.</exception>
    /// <exception cref="ArgumentException">No bone has a weight.</exception>
    public static BoneWeights Of(ReadOnlySpan<(int Bone, float Weight)> weights)
    {
        Span<(int Bone, float Weight)> kept = stackalloc (int, float)[MaxBones];
        kept.Clear();
        foreach (var (bone, weight) in weights)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)bone, 255u, nameof(weights));
            if (!(weight >= 0) || !float.IsFinite(weight))
            {
                throw new ArgumentOutOfRangeException(nameof(weights), weight, $"Bone {bone}'s weight must be 0 or more.");
            }

            // Into its place, the heaviest first; the lightest falls out.
            var at = MaxBones;
            while (at > 0 && weight > kept[at - 1].Weight)
            {
                at--;
                if (at + 1 < MaxBones)
                {
                    kept[at + 1] = kept[at];
                }
            }

            if (at < MaxBones)
            {
                kept[at] = (bone, weight);
            }
        }

        var sum = 0.0;
        foreach (var (_, weight) in kept)
        {
            sum += weight;
        }

        if (!(sum > 0))
        {
            throw new ArgumentException("A vertex hangs on at least one bone: give one a weight above 0.", nameof(weights));
        }

        // Rounded down, and what is left goes to the heaviest, so that the shares add up exactly.
        var (bones, shares, left) = (0u, 0u, Whole);
        for (var i = MaxBones - 1; i >= 0; i--)
        {
            var share = i == 0 ? left : (int)(kept[i].Weight / sum * Whole);
            left -= share;
            shares |= (uint)share << (i * 8);
            bones |= share == 0 ? 0 : (uint)kept[i].Bone << (i * 8);
        }

        return new BoneWeights(bones, shares);
    }

    /// <summary>One of the bones it hangs on.</summary>
    /// <param name="index">0 to 3, the heaviest first.</param>
    /// <returns>The bone and its share of <see cref="Whole"/>, 0 for none.</returns>
    public (int Bone, int Share) this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)MaxBones, nameof(index));
            return ((int)((_bones >> (index * 8)) & 0xFF), (int)((_shares >> (index * 8)) & 0xFF));
        }
    }
}
