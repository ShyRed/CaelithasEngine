using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.UI.Bodies;

// Makes the planets of a BodyScreen in one place of a game's list, one at a time: for games that have no travel of their own.
internal sealed class ListedBody(BodyList bodies, BodyPlace? place) : IBodyTrips
{
    private BodyChoice? _choice;
    private Body? _body;

    public bool CanTravel => false;

    public bool IsAway => false;

    public void Ask(BodyChoice choice)
    {
        if (choice == _choice && _body is { IsRemoved: false })
        {
            return;
        }

        _body = _body is { IsRemoved: false } ? bodies.Replace(_body, choice.Recipe) : bodies.Add(choice.Recipe, place);
        _choice = choice;
    }

    public BodyTrip TripTo(BodyChoice choice) => choice != _choice || _body?.Bake is not { } bake
        ? default
        : new BodyTrip(
            bake.State switch
            {
                BodyBakeState.Baking => BodyTripState.Making,
                BodyBakeState.Done => BodyTripState.Ready,
                _ => BodyTripState.Failed,
            },
            bake.StagesDone,
            bake.Stages);

    public void Go(BodyChoice choice) => throw new NotSupportedException("This game has no travel: give BodyScreen an IBodyTrips.");

    public void Stay()
    {
    }

    public void GoHome()
    {
    }
}
