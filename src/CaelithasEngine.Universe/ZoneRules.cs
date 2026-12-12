using Brutal.Numerics;

namespace CaelithasEngine.Universe;

/// <summary>When Zones form, rebase, split, merge and retire. The defaults keep every body within 3 km of its Zone's origin.</summary>
/// <remarks>
/// Split and merge distances differ so players walking apart do not thrash between one Zone and two. The 1 km rebase
/// sits well inside single-precision Jolt's stable range (<c>docs/research/jolt-rebasing.md</c>).
/// </remarks>
public sealed record ZoneRules
{
    /// <summary>The rules every game starts with.</summary>
    public static ZoneRules Default { get; } = new();

    /// <summary>An entity farther than this from every Zone's origin makes a new Zone; nearer, it joins the nearest. Metres.</summary>
    public double CoreRadius { get; init; } = 2_000;

    /// <summary>The origin moves to the members' centroid once it is this far from it. Metres.</summary>
    public double RebaseDistance { get; init; } = 1_000;

    /// <summary>Groups of members farther apart than this, at their nearest, split into Zones of their own. Metres.</summary>
    public double SplitGap { get; init; } = 4_000;

    /// <summary>Zones in the same frame whose nearest members are closer than this merge. Metres; below <see cref="SplitGap"/>.</summary>
    public double MergeGap { get; init; } = 2_000;

    /// <summary>A Zone with no player and nothing awake retires after this long, counted in whole Ticks and rounded up.</summary>
    public TimeSpan RetireAfter { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>What happened to a Zone during <see cref="Zones.Update"/>.</summary>
public enum ZoneEventKind
{
    /// <summary>The Zone's origin moved by <see cref="ZoneEvent.Shift"/>; every member's local position moved back by it.</summary>
    Rebased,

    /// <summary>Some members left the Zone for a new one, <see cref="ZoneEvent.Other"/>, with origin <see cref="ZoneEvent.Shift"/> from the old.</summary>
    Split,

    /// <summary>Zone <see cref="ZoneEvent.Other"/>'s members joined the Zone; their local positions moved back by <see cref="ZoneEvent.Shift"/>. The other Zone is gone.</summary>
    Merged,

    /// <summary>The Zone is gone; its members and their positions are in <see cref="Zones.RetiredMembers"/>, to be saved and frozen.</summary>
    Retired,
}

/// <summary>One change to a Zone, for physics and streaming to follow: shift bodies, move them between scenes, or save them.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Zone">The Zone it happened to: the one that rebased, split, survived a merge or retired.</param>
/// <param name="Other">The new Zone of a split, or the Zone absorbed by a merge.</param>
/// <param name="Shift">How far the moved members' origin moved, in the parent frame: subtract it from their Zone-local positions.</param>
/// <param name="FirstMember">For <see cref="ZoneEventKind.Retired"/>, where its members start in <see cref="Zones.RetiredMembers"/>.</param>
/// <param name="MemberCount">For <see cref="ZoneEventKind.Retired"/>, how many members it had.</param>
public readonly record struct ZoneEvent(ZoneEventKind Kind, FrameId Zone, FrameId Other, double3 Shift, int FirstMember, int MemberCount);

/// <summary>A member of a retired Zone, handed back to be saved and frozen.</summary>
/// <param name="Id">The caller's id for it, as given to <see cref="Zones.Add"/>.</param>
/// <param name="Position">Where it was, in the frame its Zone sat in.</param>
public readonly record struct RetiredMember(long Id, UniversePosition Position);
