using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Meshes;

/// <summary>What makes a mesh one that bends: where its bones' joints are at rest, and which bones each vertex hangs on.</summary>
/// <remarks>Any chain or tree of bones does: a Creature's <see cref="Skeleton"/>, a tail, a rope, a crane. Which bone hangs on which is the business of what poses them.</remarks>
/// <example>
/// <code>
/// var bones = new MeshBones(skeleton, weights);
/// var mesh = renderer.CreateMesh(vertices, indices, levels, hide, bones);
/// </code>
/// </example>
public sealed class MeshBones
{
    /// <summary>The most bones a mesh has.</summary>
    public const int MaxBones = 256;

    /// <summary>These bones and weights.</summary>
    /// <param name="joints">Each bone's joint at rest, about which it turns, in the mesh's own axes.</param>
    /// <param name="weights">For each vertex of the mesh, in its order, what it hangs on.</param>
    /// <exception cref="ArgumentException">There are no joints or too many, or a vertex hangs on a bone that isn't there.</exception>
    public MeshBones(ImmutableArray<Vector3> joints, ImmutableArray<BoneWeights> weights)
    {
        if (joints.IsDefaultOrEmpty || joints.Length > MaxBones)
        {
            throw new ArgumentException($"A mesh has 1 to {MaxBones} bones, not {(joints.IsDefault ? 0 : joints.Length)}.", nameof(joints));
        }

        if (weights.IsDefaultOrEmpty)
        {
            throw new ArgumentException("Every vertex hangs on a bone: give each its BoneWeights.", nameof(weights));
        }

        for (var v = 0; v < weights.Length; v++)
        {
            for (var i = 0; i < BoneWeights.MaxBones; i++)
            {
                if (weights[v][i] is var (bone, share) && share > 0 && bone >= joints.Length)
                {
                    throw new ArgumentException($"Vertex {v} hangs on bone {bone}, but there are {joints.Length} joints.", nameof(weights));
                }
            }

            if (weights[v][0].Share == 0)
            {
                throw new ArgumentException($"Vertex {v} hangs on no bone: give it BoneWeights.On(0), or what carries it.", nameof(weights));
            }
        }

        (Joints, Weights) = (joints, weights);
    }

    /// <summary>A Creature's bones and these weights.</summary>
    /// <param name="skeleton">The Skeleton whose <c>Pose</c> will bend the mesh.</param>
    /// <param name="weights">For each vertex of the mesh, in its order, what it hangs on.</param>
    /// <exception cref="ArgumentException">A vertex hangs on a bone that isn't there.</exception>
    public MeshBones(Skeleton skeleton, ImmutableArray<BoneWeights> weights)
        : this([.. (skeleton ?? throw new ArgumentNullException(nameof(skeleton))).Bones.Select(static bone => bone.Position)], weights)
    {
    }

    /// <summary>Each bone's joint at rest, in the mesh's own axes.</summary>
    public ImmutableArray<Vector3> Joints { get; }

    /// <summary>For each vertex, what it hangs on.</summary>
    public ImmutableArray<BoneWeights> Weights { get; }
}
