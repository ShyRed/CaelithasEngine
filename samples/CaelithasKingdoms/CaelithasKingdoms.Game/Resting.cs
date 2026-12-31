using System.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;

namespace CaelithasKingdoms.Game;

// What a hind does by herself while she stands or grazes: an ear turns elsewhere, stays and comes back, or twitches; the tail flicks. The ears'
// turn is measured in a film of a mule deer (docs/design/herds.md). No film at hand shows a flick of the tail, so that is set by eye.
internal static class Resting
{
    // An ear turns about its own length, from root to tip, on her left.
    private static readonly Vector3 Ear = Vector3.Normalize(new Vector3(0.72f, 0.68f, -0.15f));

    private static readonly int Graze = WalkerHerds.Hinds.IndexOf(WalkerHerds.Graze);
    private static readonly int StepOn = WalkerHerds.Hinds.IndexOf(WalkerHerds.StepOn);
    private static readonly int LookUp = WalkerHerds.Hinds.IndexOf(WalkerHerds.LookUp);
    private static readonly int Flee = WalkerHerds.Hinds.IndexOf("trot off");

    public static RestPlan Hind { get; } = new()
    {
        Movements =
        [
            new(["left ear"], [Turn("left ear", 1, 1.3f, 0.2f), Turn("left ear", 1, 1.3f, 0.5f), Turn("left ear", 1, 0.8f, 0.5f), Twitch("left ear", 1)], Every: (3, 9)) { Hold = (0.4, 3), Back = 0.7f },
            new(["right ear"], [Turn("right ear", -1, 1.3f, 0.2f), Turn("right ear", -1, 1.3f, 0.5f), Turn("right ear", -1, 0.8f, 0.5f), Twitch("right ear", -1)], Every: (3, 9)) { Hold = (0.4, 3), Back = 0.7f },
            new(["tail"], [Flick(1), Flick(-1), Wag(1), Wag(-1)], Every: (9, 30)) { Back = 0.2f },
        ],
    };

    // How restless she is: while she listens her ears are still for seconds, and while she flees all of it is.
    [HotPath]
    public static double Often(int habit) => habit == Graze || habit == StepOn ? 1 : habit == LookUp ? 0.4 : habit == Flee ? 0 : 0.6;

    // Its opening goes from ahead to her side, and it tips back: turned alone, so narrow an ear hardly looks any different.
    private static Clip Turn(string ear, int side, float angle, float back) =>
        new ClipDraft("turn", 0.5).Turn(ear, 0, Quaternion.Identity).Turn(ear, 0.5, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -back) * About(side, angle)).Build();

    // Twice to and fro in a third of a second, as against a fly.
    private static Clip Twitch(string ear, int side) =>
        new ClipDraft("twitch", 0.34).Turn(ear, 0, Quaternion.Identity).Turn(ear, 0.08, About(side, 0.5f)).Turn(ear, 0.17, Quaternion.Identity).Turn(ear, 0.25, About(side, 0.4f))
            .Turn(ear, 0.34, Quaternion.Identity).Build();

    private static Quaternion About(int side, float angle) => Quaternion.CreateFromAxisAngle(new Vector3(side * Ear.X, Ear.Y, Ear.Z), side * angle);

    private static Clip Flick(int side) => new ClipDraft("flick", 0.4).Turn("tail", 0, Quaternion.Identity).Turn("tail", 0.13, Lifted(side * 0.7f)).Turn("tail", 0.4, Quaternion.Identity).Build();

    private static Clip Wag(int side) => new ClipDraft("wag", 1).Turn("tail", 0, Quaternion.Identity).Turn("tail", 0.14, Lifted(side * 0.6f)).Turn("tail", 0.34, Lifted(side * -0.6f))
        .Turn("tail", 0.54, Lifted(side * 0.5f)).Turn("tail", 0.74, Lifted(side * -0.35f)).Turn("tail", 1, Quaternion.Identity).Build();

    // To one side, and a little away from her rump.
    private static Quaternion Lifted(float side) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, side) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.6f);
}
