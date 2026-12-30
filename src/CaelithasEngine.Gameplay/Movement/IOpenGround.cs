using Brutal.Numerics;

namespace CaelithasEngine.Gameplay.Movement;

/// <summary>The ground somebody may walk on: how much room there is at every place, before trees, walls, water, slopes or whatever else a game keeps them out of.</summary>
/// <remarks>Asked dozens of times a Tick for each who walks, so an answer should take well under a microsecond and allocate nothing. It is pure: the same place has the same room all through a Tick.</remarks>
public interface IOpenGround
{
    /// <summary>The metres its places are given in.</summary>
    FlatMap Map { get; }

    /// <summary>How far a place is from the nearest thing, in metres. 0 on something and outside.</summary>
    double RoomAt(double2 place);
}
