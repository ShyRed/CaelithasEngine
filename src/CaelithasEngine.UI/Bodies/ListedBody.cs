using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.UI.Bodies;

// Makes the planets of a BodyScreen in one place of a game's list, one at a time: for games that have no travel of their own.
internal sealed class ListedBody(BodyList bodies, BodyPlace? place) : IBodyTrips
{
    private BodyChoice? _choice;

    // The one in the list, and the one that is to take its place once it has a shape. The list drops that if it fails before.
    private Body? _body;
    private Body? _next;

    public bool CanTravel => false;

    public bool IsAway => false;

    public void Ask(BodyChoice choice)
    {
        if (TripTo(choice).State is not (BodyTripState.None or BodyTripState.Failed))
        {
            return;
        }

        if (_body is { IsRemoved: false })
        {
            _next = bodies.Replace(_body, choice.Recipe);
        }
        else
        {
            (_body, _next) = (bodies.Add(choice.Recipe, place), null);
        }

        _choice = choice;
    }

    public BodyTrip TripTo(BodyChoice choice)
    {
        if (_next is not null && _body is { IsRemoved: true })
        {
            (_body, _next) = (_next, null);
        }

        if (choice != _choice || _body is null)
        {
            return default;
        }

        // Asked each Frame that the Screen shows: so its maps stay, or come back if they were let go.
        bodies.Want(_next ?? _body);
        return (_next ?? _body).Bake is not { } bake
            ? new BodyTrip(_next is null ? BodyTripState.None : BodyTripState.Failed)
            : new BodyTrip(
                bake.State switch
                {
                    BodyBakeState.Baking or BodyBakeState.Resting => BodyTripState.Making,
                    BodyBakeState.Done => BodyTripState.Ready,
                    _ => BodyTripState.Failed,
                },
                bake.StagesDone,
                bake.Stages);
    }

    public void Go(BodyChoice choice) => throw new NotSupportedException("This game has no travel: give BodyScreen an IBodyTrips.");

    public void Stay()
    {
    }

    public void GoHome()
    {
    }
}
