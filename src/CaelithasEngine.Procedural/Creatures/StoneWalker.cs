using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>A creature made of loose stones: its bones, how it walks, and which stone hangs on which bone.</summary>
/// <remarks>The stones' meshes are the <see cref="RockGenerator"/>'s, one for each of <see cref="Rocks"/>.</remarks>
[GameplayOutput]
public sealed class StoneWalker
{
    /// <summary>A walker of a game's own arrangement; <see cref="StoneWalkerGenerator"/> makes one from a Recipe.</summary>
    /// <param name="skeleton">Its bones and legs.</param>
    /// <param name="gait">How it walks, with a phase for each leg.</param>
    /// <param name="rocks">The different stones.</param>
    /// <param name="stones">Which of them hangs where.</param>
    /// <param name="mass">Its mass in kilograms, above 0.</param>
    /// <param name="radius">The room it takes on the ground, as a circle's radius in metres, above 0.</param>
    /// <exception cref="ArgumentException">A stone names a rock or a bone there isn't, or the gait has another number of legs.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The mass or the radius isn't above 0.</exception>
    public StoneWalker(Skeleton skeleton, Gait gait, ImmutableArray<RockRecipe> rocks, ImmutableArray<WalkerStone> stones, float mass, float radius)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(gait);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(mass);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius);
        if (rocks.IsDefault || stones.IsDefault || gait.Phases.IsDefault || gait.Phases.Length != skeleton.Legs.Length)
        {
            throw new ArgumentException($"A walker needs its rocks, its stones and a gait with one phase for each of its {skeleton.Legs.Length} legs.", nameof(gait));
        }

        foreach (var stone in stones)
        {
            if ((uint)stone.Rock >= (uint)rocks.Length || (uint)stone.Bone >= (uint)skeleton.Bones.Length)
            {
                throw new ArgumentException($"{stone}: there are {rocks.Length} rocks and {skeleton.Bones.Length} bones.", nameof(stones));
            }
        }

        (Skeleton, Gait, Rocks, Stones, Mass, Radius) = (skeleton, gait, rocks, stones, mass, radius);
        Physics = TrunkCollider.Of(this);
    }

    /// <summary>Its bones and legs.</summary>
    public Skeleton Skeleton { get; }

    /// <summary>What its bones are called: a walker on two legs has a person's names for body, chest, head, arms and legs, any other none
    /// yet.</summary>
    public BoneNames Names
    {
        get => field ??= new BoneNames([.. Enumerable.Repeat("", Skeleton.Bones.Length)]);
        init;
    }

    /// <summary>How it walks.</summary>
    public Gait Gait { get; }

    /// <summary>The different stones it is made of; several of <see cref="Stones"/> may share one.</summary>
    public ImmutableArray<RockRecipe> Rocks { get; }

    /// <summary>Its stones; the Generator gives it 12 to 20.</summary>
    public ImmutableArray<WalkerStone> Stones { get; }

    /// <summary>Its mass in kilograms.</summary>
    public float Mass { get; }

    /// <summary>The room it takes on the ground, as a circle's radius around it, in metres.</summary>
    public float Radius { get; }

    /// <summary>What others run into: its trunk and head, with upright sides from knee height up, in its axes at rest.</summary>
    /// <remarks>Put it at a Pose's origin and axes. Legs and what swings aren't part of it. The sides are upright because a belly at
    /// head height would press people to the ground instead of pushing them aside.</remarks>
    public PhysicsDescription Physics { get; }
}

/// <summary>One stone of a <see cref="StoneWalker"/>.</summary>
/// <param name="Rock">Which of <see cref="StoneWalker.Rocks"/> it is.</param>
/// <param name="Bone">The bone it hangs on.</param>
/// <param name="Offset">Its middle from the bone's joint, in the creature's axes at rest.</param>
/// <param name="Turn">Its turn at rest, from the rock's axes to the creature's.</param>
/// <param name="Scale">Its size, as a multiple of the rock's.</param>
[GameplayOutput]
public readonly record struct WalkerStone(int Rock, int Bone, Vector3 Offset, Quaternion Turn, float Scale);
