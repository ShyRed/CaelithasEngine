using System.Collections.Immutable;
using System.Globalization;

namespace CaelithasKingdoms.Game;

// What the player does at set times while a clip or a measurement runs: --tour 3:go,7:down:15,26:home. Seconds from its start, then
// go (to the world asked for last), down with the seconds the way takes, land (at once) or home; or use, as the key for using things.
internal sealed record Tour(ImmutableArray<(double At, string What, double Seconds)> Steps)
{
    private double _time;
    private int _next;

    public static Tour Parse(string value)
    {
        var steps = ImmutableArray.CreateBuilder<(double, string, double)>();
        var last = 0.0;
        foreach (var part in value.Split(','))
        {
            var words = part.Split(':');
            var takes = 0.0;
            if (words.Length is < 2 or > 3
                || !double.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var at) || !(at >= last)
                || words[1] is not ("go" or "down" or "land" or "home" or "use")
                || (words.Length == 3) != (words[1] == "down")
                || (words.Length == 3 && !(double.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out takes) && takes is >= 1 and <= 600)))
            {
                throw new ArgumentException($"--tour needs times in seconds, each with go, down and its seconds, land, home or use, such as --tour 3:go,7:down:15,26:home, not '{part}'.", nameof(value));
            }

            steps.Add((at, words[1], takes));
            last = at;
        }

        return new Tour(steps.ToImmutable());
    }

    // Once a Frame; null once it is over. A step waits until the player has arrived where they go.
    public Tour? Advance(DawnScene scene, double delta)
    {
        _time += delta;
        while (_next < Steps.Length && Steps[_next].At <= _time && !scene.IsGoing)
        {
            var (_, what, seconds) = Steps[_next++];
            switch (what)
            {
                case "go":
                    scene.Go();
                    break;
                case "down":
                    scene.Descend(seconds);
                    break;
                case "use":
                    scene.Use();
                    break;
                case "land":
                    scene.Land();
                    break;
                default:
                    scene.GoHome();
                    break;
            }
        }

        return _next < Steps.Length ? this : null;
    }
}
