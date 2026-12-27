namespace CaelithasEngine.UI.Bodies;

/// <summary>How far a planet of the <see cref="BodyScreen"/> is.</summary>
public enum BodyTripState
{
    /// <summary>Nobody asked for it, or it was given up since.</summary>
    None,

    /// <summary>It is being made.</summary>
    Making,

    /// <summary>The player can go there at once.</summary>
    Ready,

    /// <summary>The player goes there as soon as it is ready.</summary>
    Leaving,

    /// <summary>The player is there.</summary>
    Here,

    /// <summary>It can't be made, or nobody can stand on it.</summary>
    Failed,
}

/// <summary>How far a planet is, and how many of its steps are done.</summary>
/// <param name="State">How far.</param>
/// <param name="StepsDone">Steps done of <paramref name="Steps"/>, while it is made.</param>
/// <param name="Steps">All its steps.</param>
public readonly record struct BodyTrip(BodyTripState State, int StepsDone = 0, int Steps = 0);

/// <summary>What the <see cref="BodyScreen"/> asks of a game: to make planets, and to take the player there and home.</summary>
/// <remarks>All members are called on the main thread while the Screen is drawn. None may throw on a player's choice: what
/// can't be done is <see cref="BodyTripState.Failed"/>.</remarks>
/// <example>
/// <code>
/// public void Ask(BodyChoice choice) => _body ??= game.Bodies.Add(choice.Recipe, _place);
/// public BodyTrip TripTo(BodyChoice choice) => _body?.Bake is { } bake ? new(BodyTripState.Making, bake.StagesDone, bake.Stages) : default;
/// </code>
/// </example>
public interface IBodyTrips
{
    /// <summary>Whether the player can travel. If not, the Screen only makes planets and has no buttons to go.</summary>
    bool CanTravel { get; }

    /// <summary>Whether the player is on one of these planets, so that there is a way home.</summary>
    bool IsAway { get; }

    /// <summary>Starts making a planet, unless it is there. The game may give up others for it, and calls off a trip to another: that
    /// one may no longer be in the list.</summary>
    void Ask(BodyChoice choice);

    /// <summary>How far a planet is. Asked every Frame, so it allocates nothing.</summary>
    BodyTrip TripTo(BodyChoice choice);

    /// <summary>Takes the player there as soon as it is ready, and starts making it if need be.</summary>
    void Go(BodyChoice choice);

    /// <summary>Calls <see cref="Go"/> off.</summary>
    void Stay();

    /// <summary>Takes the player home.</summary>
    void GoHome();
}
