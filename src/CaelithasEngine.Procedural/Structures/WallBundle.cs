using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>Where a stone of a wall lies.</summary>
public enum WallStoneKind
{
    /// <summary>In one of the two faces.</summary>
    Face,

    /// <summary>In a finished end, across the whole width.</summary>
    End,

    /// <summary>On edge along the top.</summary>
    Cope,

    /// <summary>On the ground, where the wall has fallen.</summary>
    Fallen,
}

/// <summary>One stone of a wall's layout. Places are measured along the line and up from the ground under it.</summary>
/// <param name="Kind">Where it lies.</param>
/// <param name="Side">1 for the face to the left of the line, -1 for the one to the right, 0 for a stone across both.</param>
/// <param name="From">Where it begins along the line, in metres.</param>
/// <param name="To">Where it ends along the line.</param>
/// <param name="Bottom">Its lower edge, in metres above the ground; below 0 in the footing.</param>
/// <param name="Top">Its upper edge.</param>
/// <param name="Through">Whether it reaches through the wall and stands out of the face a little.</param>
/// <param name="Bits">Bits of its own, which pick its shape and its tint.</param>
[VisualOutput]
public readonly record struct WallStone(WallStoneKind Kind, int Side, float From, float To, float Bottom, float Top, bool Through, uint Bits);

/// <summary>One stretch of a wall: a mesh with colliders, and where it stands.</summary>
/// <param name="Origin">The mesh's origin in the wall's own axes: the ground under the middle of the stretch.</param>
/// <param name="Mesh">The stretch in the wall's axes, from its origin, with a box collider about every metre.</param>
public sealed record WallStretch(Vector3 Origin, MeshBundle Mesh);

/// <summary>What the <see cref="WallGenerator"/> makes: the wall in stretches, and its stones.</summary>
/// <param name="Stretches">The stretches along the line; a stretch that has fallen altogether is left out.</param>
/// <param name="Stones">Every stone, the same ones that the meshes show.</param>
public sealed record WallBundle(ImmutableArray<WallStretch> Stretches, ImmutableArray<WallStone> Stones);
