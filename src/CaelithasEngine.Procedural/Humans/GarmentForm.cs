using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>What a <see cref="LooseGarment"/> is fitted to: points on a skin, what each hangs on, and the bones by name. A Human has one, and so has any mesh with bones, such as a scarecrow's two sticks.</summary>
[VisualOutput]
public sealed class GarmentForm
{
    /// <summary>A form of these points.</summary>
    /// <param name="points">Points on the skin, two or three centimetres apart at most where cloth lies on it.</param>
    /// <param name="weights">For each point, what it hangs on.</param>
    /// <param name="names">What the bones are called.</param>
    /// <param name="joints">Each bone's joint at rest.</param>
    /// <exception cref="ArgumentException">There isn't one weight for each point, or one name for each joint.</exception>
    public GarmentForm(ImmutableArray<Vector3> points, ImmutableArray<BoneWeights> weights, BoneNames names, ImmutableArray<Vector3> joints)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (points.Length != weights.Length || names.All.Length != joints.Length)
        {
            throw new ArgumentException($"{points.Length} points need as many weights, not {weights.Length}, and {joints.Length} joints as many names, not {names.All.Length}.", nameof(weights));
        }

        (Points, Weights, Names, Joints) = (points, weights, names, joints);
    }

    /// <summary>The points on the skin.</summary>
    public ImmutableArray<Vector3> Points { get; }

    /// <summary>What each point hangs on.</summary>
    public ImmutableArray<BoneWeights> Weights { get; }

    /// <summary>What the bones are called.</summary>
    public BoneNames Names { get; }

    /// <summary>Each bone's joint at rest.</summary>
    public ImmutableArray<Vector3> Joints { get; }
}
