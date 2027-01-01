using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Gameplay.Movement;

namespace CaelithasKingdoms.Game;

// What a hind or a horse does by herself while she stands or grazes: an ear turns elsewhere, stays and comes back, or twitches; the tail flicks. The ears'
// turn is measured in a film of a mule deer (docs/design/herds.md). No film at hand shows a flick of the tail, so that is set by eye.
internal static class Resting
{
    // An ear turns about its own length, from root to tip, on her left.
    private static readonly Vector3 Ear = Vector3.Normalize(new Vector3(0.72f, 0.68f, -0.15f));

    // A horse's stand upright.
    private static readonly Vector3 UprightEar = Vector3.Normalize(new Vector3(0.16f, 0.98f, 0.02f));

    public static RestPlan Hind { get; } = new()
    {
        Movements =
        [
            new(["left ear"], [Turn("left ear", 1, 1.3f, 0.2f), Turn("left ear", 1, 1.3f, 0.5f), Turn("left ear", 1, 0.8f, 0.5f), Twitch("left ear", 1)], Every: (3, 9)) { Hold = (0.4, 3), Back = 0.7f },
            new(["right ear"], [Turn("right ear", -1, 1.3f, 0.2f), Turn("right ear", -1, 1.3f, 0.5f), Turn("right ear", -1, 0.8f, 0.5f), Twitch("right ear", -1)], Every: (3, 9)) { Hold = (0.4, 3), Back = 0.7f },
            new(["tail"], [Flick(1), Flick(-1), Wag(1), Wag(-1)], Every: (9, 30)) { Back = 0.2f },
        ],
    };

    // A horse's ears turn farther, and its tail, which is hair to the hocks, goes to and fro against flies. Set by eye.
    public static RestPlan Horse { get; } = new()
    {
        Movements =
        [
            new(["left ear"], [Turn("left ear", 1, 1.2f, 0.1f, UprightEar), Turn("left ear", 1, 2.1f, 0.15f, UprightEar), Twitch("left ear", 1, UprightEar)], Every: (3, 9)) { Hold = (0.5, 4), Back = 0.7f },
            new(["right ear"], [Turn("right ear", -1, 1.2f, 0.1f, UprightEar), Turn("right ear", -1, 2.1f, 0.15f, UprightEar), Twitch("right ear", -1, UprightEar)], Every: (3, 9)) { Hold = (0.5, 4), Back = 0.7f },
            new(["tail"], [Flick(1), Flick(-1), Wag(1), Wag(-1)], Every: (5, 16)) { Back = 0.3f },
        ],
    };

    // How restless one is with each of its herd's habits: while it listens its ears are still for seconds, and while it flees all of it is.
    public static ImmutableArray<double> Often(HerdPlan herd) => [.. herd.Habits.Select(static habit => habit.Name switch { WalkerHerds.Graze or WalkerHerds.StepOn => 1, WalkerHerds.LookUp => 0.4, "trot off" => 0, _ => 0.6 })];

    // Its opening goes from ahead to her side, and it tips back: turned alone, so narrow an ear hardly looks any different.
    private static Clip Turn(string ear, int side, float angle, float back, Vector3? length = null) =>
        new ClipDraft("turn", 0.5).Turn(ear, 0, Quaternion.Identity).Turn(ear, 0.5, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -back) * About(side, angle, length)).Build();

    // Twice to and fro in a third of a second, as against a fly.
    private static Clip Twitch(string ear, int side, Vector3? length = null) =>
        new ClipDraft("twitch", 0.34).Turn(ear, 0, Quaternion.Identity).Turn(ear, 0.08, About(side, 0.5f, length)).Turn(ear, 0.17, Quaternion.Identity).Turn(ear, 0.25, About(side, 0.4f, length))
            .Turn(ear, 0.34, Quaternion.Identity).Build();

    private static Quaternion About(int side, float angle, Vector3? length) => (length ?? Ear) is var ear ? Quaternion.CreateFromAxisAngle(new Vector3(side * ear.X, ear.Y, ear.Z), side * angle) : default;

    private static Clip Flick(int side) => new ClipDraft("flick", 0.4).Turn("tail", 0, Quaternion.Identity).Turn("tail", 0.13, Lifted(side * 0.7f)).Turn("tail", 0.4, Quaternion.Identity).Build();

    private static Clip Wag(int side) => new ClipDraft("wag", 1).Turn("tail", 0, Quaternion.Identity).Turn("tail", 0.14, Lifted(side * 0.6f)).Turn("tail", 0.34, Lifted(side * -0.6f))
        .Turn("tail", 0.54, Lifted(side * 0.5f)).Turn("tail", 0.74, Lifted(side * -0.35f)).Turn("tail", 1, Quaternion.Identity).Build();

    // To one side, and a little away from her rump.
    private static Quaternion Lifted(float side) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, side) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.6f);
}
