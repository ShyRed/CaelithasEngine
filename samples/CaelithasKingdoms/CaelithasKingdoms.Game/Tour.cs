using System.Collections.Immutable;
using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Core.Actions;

namespace CaelithasKingdoms.Game;

// What the player does at set times while a clip or a measurement runs: --tour 3:go,7:down:15,26:home. Seconds from its start, then
// go (to the world asked for last), down with the seconds the way takes, land (at once) or home; use, as the key for using things; ride, the horse goes to the places of --ride; or to with a bearing and metres from the start, where they walk. press, hold and release take a key, such as 5:hold:Key/W, once a --press or --hold came before.
internal sealed record Tour(ImmutableArray<(double At, string What, double Seconds, double Bearing, Key Key)> Steps)
{
    private double _time;
    private int _next;

    public static Tour Parse(string value)
    {
        var steps = ImmutableArray.CreateBuilder<(double, string, double, double, Key)>();
        var last = 0.0;
        foreach (var part in value.Split(','))
        {
            var words = part.Split(':');
            var (takes, bearing, key) = (0.0, 0.0, default(DeviceInput));
            if (words.Length is < 2 or > 4
                || !double.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var at) || !(at >= last)
                || words[1] is not ("go" or "down" or "land" or "home" or "use" or "ride" or "to" or "press" or "hold" or "release")
                || words.Length != words[1] switch { "down" or "press" or "hold" or "release" => 3, "to" => 4, _ => 2 }
                || (words.Length == 4 && !(double.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out bearing) && double.IsFinite(bearing) && double.TryParse(words[3], NumberStyles.Float, CultureInfo.InvariantCulture, out takes) && takes is >= 0 and <= 300))
                || (words[1] is "press" or "hold" or "release" && !(DeviceInput.TryParse(words[2], out key) && key.Kind == DeviceInputKind.Key))
                || (words[1] == "down" && !(double.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out takes) && takes is >= 1 and <= 600)))
            {
                throw new ArgumentException($"--tour needs times in seconds, each with go, down and its seconds, land, home, use, ride, to with a bearing in degrees and metres, or press, hold or release with a key, such as --tour 3:go,7:down:15,26:home, not '{part}'.", nameof(value));
            }

            steps.Add((at, words[1], takes, bearing, (Key)key.Code));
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
            var (_, what, seconds, bearing, key) = Steps[_next++];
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
                case "press":
                    scene.Game.ScriptedRun.Input?.Press(key);
                    break;
                case "hold":
                    scene.Game.ScriptedRun.Input?.At(0, DeviceEvent.KeyDown(key));
                    break;
                case "release":
                    scene.Game.ScriptedRun.Input?.At(0, DeviceEvent.KeyUp(key));
                    break;
                case "ride":
                    scene.Ride?.Goes = true;
                    break;
                case "to":
                    var (sin, cos) = Math.SinCos(bearing * Math.PI / 180);
                    scene.WalksTo = new double2(sin, cos) * seconds;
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
