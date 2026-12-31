using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// What a hind's habits look like: with "graze" and "step on" her muzzle goes down into the grass before her and bites, a few times at each tuft, with any
// other her head comes up again. Shares are of her shoulder height, set by a photograph of a grazing hind from the side: her muzzle 0.85 ahead
// at the ground, her head upright, her neck straight from withers to nape. So she takes the grass that a straight neck gets to, nearer or farther by how she
// holds her head. Hers stops a hand's breadth higher, as her shoulders don't come down along. Owned by the main thread.
internal sealed class Grazing(WalkerBody body, BoneNames names, float height)
{
    // 48 to 60 bites a minute, so many at one tuft (docs/design/herds.md).
    private const double BitesASecond = 0.9;
    private const int BitesATuft = 4;

    // How long her head takes down to the grass, from one tuft to the next, and up again, in seconds.
    private const double Down = 1.5;
    private const double Across = 0.7;
    private const double Up = 1.1;

    // About how far ahead the grass is, for how high the ground is there.
    private const float Ahead = 0.82f;

    private static readonly int Graze = WalkerHerds.Hinds.IndexOf(WalkerHerds.Graze);
    private static readonly int StepOn = WalkerHerds.Hinds.IndexOf(WalkerHerds.StepOn);
    private static readonly int LookUp = WalkerHerds.Hinds.IndexOf(WalkerHerds.LookUp);

    private readonly Reach _muzzle = new(body.Skeleton, names, new ReachPlan("neck", "head", new Vector3(0, -0.16f, 0.35f) * height) { Bend = new Vector3(0, 0.66f, 0.75f) });
    private readonly Seed _seed = body.Seed.Derive("bites");
    private double _isDownFor;

    // Where she looks while her head is up, from where her last pose stood: some way off to one side, and after some seconds elsewhere.
    [HotPath]
    public double3? LookAt(in WalkerState now, Pose pose)
    {
        if (now.Habit != LookUp)
        {
            return null;
        }

        var (at, heading) = (now.Walker.Direction, now.Walker.Heading);
        var turn = 1.6 * (_seed.Derive("looks").At((ulong)(now.Age / 3.5)).ToUnitDouble() - 0.5);
        var way = (heading * Math.Cos(turn)) + (double3.Cross(at, heading) * Math.Sin(turn));
        return pose.Origin + (at * height) + (way * 40);
    }

    [HotPath]
    public void Apply(ISurface ground, in CreatureMotion motion, int habit, double age, double seconds, Pose pose)
    {
        if (habit == Graze || habit == StepOn)
        {
            // Her own time, or all would bite at once.
            var bites = (age * BitesASecond) + (100 * _seed.At(0).ToUnitDouble());
            var tuft = _seed.At(1 + (ulong)(bites / BitesATuft));
            var (side, tilt) = ((0.26f * tuft.At(0).ToUnitSingle()) - 0.13f, (0.45f * tuft.At(1).ToUnitSingle()) - 0.1f);

            // A bite is a short pull up. On her way to the next tuft she only skims the grass.
            var pull = habit == Graze ? 0.03f * MathF.Pow(MathF.Sin((float)(Math.PI * (bites % 1))), 4) : 0.05f;
            var (x, z) = (side * height, Ahead * height);
            var left = double3.Cross(motion.Direction, motion.Heading);
            var at = pose.Origin + (left * x) + (motion.Heading * z);
            var direction = at / at.Length();
            var y = ground.Radius + ground.Sample(direction).Height - double3.Dot(at, motion.Direction);
            var facing = new Vector3(side, -1, tilt);
            _muzzle.Go(_muzzle.Stretched(pose, x, (float)y + ((0.1f + pull) * height), facing), facing, fade: _isDownFor < Down ? Down : Across);
            _isDownFor += seconds;
        }
        else
        {
            _isDownFor = 0;
            _muzzle.Stop(Up);
        }

        _muzzle.Apply(pose, seconds);
    }
}
