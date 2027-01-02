using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasKingdoms.Game;

// A place where the traveller sits or rides, as their figure sees it: the bench by the fire, a saddle. Owned by the main thread; a Frame allocates nothing.
internal abstract class PlayerSeat
{
    // At most so many things their cloak may lie on there.
    public const int Things = 6;

    // How they get there, once it is fitted to them.
    protected SeatWalk? Walk { get; set; }

    public bool IsFitted => Walk is not null;

    // Whether it has the player: they don't walk by themselves then.
    public bool IsBusy => Walk is { IsBusy: true };

    public bool IsSitting => Walk is { Seated.IsSitting: true };

    // How far they are on their way onto it, from 0 to 1.
    public float Share => Walk?.Seated.Share ?? 0;

    // Which way their figure is to face; null for where they walk.
    public double3? Faces => Walk?.Faces;

    // How quickly they turn, as PlayerFigure has it: calmly round before it, in about a second.
    public virtual double TurnPull => Faces is null ? PlayerFigure.TurnPull : 4.5;

    // What their gait goes on standing on while the seat takes them elsewhere; null for where the player is.
    public virtual FootPlace? StandsOn => null;

    // Whether their fingers are the seat's.
    public virtual bool HasHands => false;

    // How they breathe and look round on it, from 0 for not at all to 1.
    public virtual double AtEase => IsSitting ? 1 : 0;

    // Fits it to who sits there.
    public abstract void Fit(Skeleton skeleton, BoneNames names);

    // Puts their pose on it, once their gait and breath are in it.
    [HotPath]
    public abstract void Apply(Pose pose, double seconds);

    // Puts under what hangs on them what it lies on there.
    [HotPath]
    public abstract void Lay(SwingingChains hangs);

    // And takes it away.
    [HotPath]
    public static void Clear(SwingingChains hangs)
    {
        for (var i = 0; i < Things; i++)
        {
            hangs.RemoveThing(i);
        }
    }
}
