using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// What the player sees of themselves from behind: a small stone walker on two legs until M4's person is there (docs/plans/m4-person.md).
// Made only once somebody looks from behind. It turns to where the player walks, not to where they look.
internal sealed class PlayerFigure(GameContext game) : IDisposable
{
    // As tall as a person, and as brisk as such a walker gets.
    private const float HipHeight = 0.95f;
    private const double Pace = 0.1;

    // Half a turn a third of a second.
    private const double TurnSpeed = 9;

    private StoneFigures? _stones;
    private double3 _heading;

    // Whether all of it is there.
    public bool IsMade => _stones is { IsMade: true };

    // walker: where the player is. ground: exact, for the feet. velocity: how they move, in m/s, with a leap or a fall in it.
    [HotPath]
    public void Frame(GroundCamera walker, ISurface ground, double3 velocity, FrameId frame, double seconds)
    {
        var stones = Make();
        var up = walker.Direction;
        // Only its level part says where to: what is left of a leap on the spot is rounding, and points anywhere.
        var along = velocity - (up * double3.Dot(velocity, up));
        var speed = along.Length();
        var wanted = speed > 0.1 ? along * (1 / speed) : _heading;
        _heading -= up * double3.Dot(_heading, up);
        _heading = _heading.Length() > 0.1 ? _heading * (1 / _heading.Length()) : walker.Heading;
        var left = Math.Atan2(double3.Dot(double3.Cross(_heading, wanted), up), double3.Dot(_heading, wanted));
        var turn = wanted == default ? 0 : Math.Clamp(left, -TurnSpeed * seconds, TurnSpeed * seconds);
        var (sin, cos) = Math.SinCos(turn);
        _heading = (_heading * cos) + (double3.Cross(up, _heading) * sin);
        var figure = stones[0];
        figure.Driver.Advance(ground, new CreatureMotion(up, _heading, double3.Dot(along, _heading), seconds > 0 ? turn / seconds : 0), seconds);
        stones.Show(figure, frame);
    }

    // Asks for its stones with the first call. Before it is seen too, so that it is there once the camera has come behind.
    public StoneFigures Make()
    {
        var stones = _stones ??= Create(game);
        stones.Make();
        return stones;
    }

    private static StoneFigures Create(GameContext game)
    {
        var recipe = StoneWalkerRecipe.From(legs: 2, Seed.From(7)) with { HipHeight = HipHeight, Pace = Pace };
        return new StoneFigures(game, [new StoneWalkerGenerator().Generate(recipe, new GenContext(new GenScratch(0)))]);
    }

    // Not drawn from now on.
    public void Hide() => _stones?.Clear();

    public void Dispose() => _stones?.Dispose();
}
