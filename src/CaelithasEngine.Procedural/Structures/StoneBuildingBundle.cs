using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>What a stone of a building is for.</summary>
public enum BuildingStoneKind
{
    /// <summary>One of many in a face.</summary>
    Face,

    /// <summary>At a corner or beside an opening, long and short in turn.</summary>
    Corner,

    /// <summary>Across the top of an opening.</summary>
    Lintel,

    /// <summary>Flat on a sill, a ledge or a wall's top.</summary>
    Slab,

    /// <summary>The rough stones of the wall's inside, seen where it has broken off.</summary>
    Core,

    /// <summary>On the ground or on the mound.</summary>
    Fallen,
}

/// <summary>One stone of a building.</summary>
/// <param name="Kind">What it is for.</param>
/// <param name="Wall">Its wall; 0 for a fallen one.</param>
/// <param name="Side">1 on the outside, -1 on the inside, 0 for any other.</param>
/// <param name="From">Where it begins along the outside of its wall, in metres.</param>
/// <param name="To">Where it ends.</param>
/// <param name="Bottom">Its lower edge in metres.</param>
/// <param name="Top">Its upper edge.</param>
/// <param name="Bits">Bits of its own, which pick its shape and its tint.</param>
[VisualOutput]
public readonly record struct BuildingStone(BuildingStoneKind Kind, int Wall, int Side, float From, float To, float Bottom, float Top, uint Bits);

/// <summary>One piece of a building: a mesh with colliders, and where it stands.</summary>
/// <param name="Origin">The mesh's origin in the building's own axes.</param>
/// <param name="Mesh">The piece in the building's axes, from its origin. Its material slots are those of <see cref="StoneBuildingSlots"/>.</param>
public sealed record BuildingPanel(Vector3 Origin, MeshBundle Mesh);

/// <summary>The material slots of a building's meshes; a mesh has only those it needs.</summary>
public static class StoneBuildingSlots
{
    /// <summary>The stones.</summary>
    public const uint Stone = 0;

    /// <summary>The lime between and behind them, or the dark inside of a dry wall.</summary>
    public const uint Core = 1;

    /// <summary>Sod on tops and on the mound.</summary>
    public const uint Turf = 2;
}

/// <summary>What the <see cref="StoneBuildingGenerator"/> makes: the building in panels, and its stones.</summary>
/// <param name="Panels">The panels of the walls, and the mound as the last if there is one; a panel that has fallen altogether is left out.</param>
/// <param name="Stones">Every stone. Level 0 shows them all if its budget allows; a level with too little room leaves some out.</param>
public sealed record StoneBuildingBundle(ImmutableArray<BuildingPanel> Panels, ImmutableArray<BuildingStone> Stones);
