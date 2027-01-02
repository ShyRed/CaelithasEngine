using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Gameplay.Movement;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// How one kind of animal grazes, in shares of its shoulder height.
internal sealed record GrazingPlan(HerdPlan Herd)
{
    // From the head's joint to the muzzle, in the body's axes at rest.
    public required Vector3 Muzzle { get; init; }

    // About how far ahead the grass is, for how high the ground is there.
    public required float Ahead { get; init; }

    // How far over the ground its muzzle stays, and how far it pulls at a bite.
    public float Over { get; init; } = 0.1f;

    public float Pull { get; init; } = 0.03f;

    // How often it bites, and how many times at one tuft.
    public double BitesASecond { get; init; } = 0.9;

    public int BitesATuft { get; init; } = 4;

    // How far to either side a tuft is, and how the head is held there: 0 upright, more with the muzzle ahead of the nape.
    public float Aside { get; init; } = 0.13f;

    public (float Least, float Most) Tilt { get; init; } = (-0.1f, 0.35f);

    // 48 to 60 bites a minute (docs/design/herds.md). Set by a photograph of a grazing hind from the side: her muzzle 0.85 ahead at the ground.
    public static GrazingPlan Hind { get; } = new(WalkerHerds.Hinds) { Muzzle = new(0, -0.16f, 0.35f), Ahead = 0.82f };

    // 36 bites a minute, as measured in grass of middling height. By a photograph her muzzle is 0.27 ahead of her fore hoof, her head upright. Her withers don't come down as a real one's do, so she takes the grass a little
    // higher and nearer.
    public static GrazingPlan Horse { get; } = new(WalkerHerds.Horses)
    {
        Muzzle = new(0, -0.3f, 0.14f), Ahead = 0.64f, Over = 0.13f, Pull = 0.025f, BitesASecond = 0.6, BitesATuft = 5, Aside = 0.11f, Tilt = (-0.15f, 0.25f),
    };
}

// What an animal's habits look like: with "graze" and "step on" her muzzle goes down into the grass before her and bites, a few times at each tuft, with any
// other her head comes up again. Her neck is straight from withers to nape, as on photographs, so she takes the grass that a straight neck gets to, nearer or farther by how she
// holds her head. Hers stops a hand's breadth higher, as her shoulders don't come down along. Owned by the main thread.
internal sealed class Grazing(GrazingPlan plan, Skeleton skeleton, BoneNames names, Seed own, float height)
{
    // How long her head takes down to the grass, from one tuft to the next, and up again, in seconds.
    private const double Down = 1.5;
    private const double Across = 0.7;
    private const double Up = 1.1;

    private readonly int _graze = plan.Herd.IndexOf(WalkerHerds.Graze);
    private readonly int _stepOn = plan.Herd.IndexOf(WalkerHerds.StepOn);
    private readonly int _lookUp = plan.Herd.IndexOf(WalkerHerds.LookUp);

    private readonly Reach _muzzle = new(skeleton, names, new ReachPlan("neck", "head", plan.Muzzle * height) { Bend = new Vector3(0, 0.66f, 0.75f) });
    private readonly Seed _seed = own.Derive("bites");
    private double _isDownFor;

    // Where she looks while her head is up, from where her last pose stood: some way off to one side, and after some seconds elsewhere.
    [HotPath]
    public double3? LookAt(in WalkerState now, Pose pose)
    {
        if (now.Habit != _lookUp)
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
        if (habit == _graze || habit == _stepOn)
        {
            // Her own time, or all would bite at once.
            var bites = (age * plan.BitesASecond) + (100 * _seed.At(0).ToUnitDouble());
            var tuft = _seed.At(1 + (ulong)(bites / plan.BitesATuft));
            var (side, tilt) = (plan.Aside * ((2 * tuft.At(0).ToUnitSingle()) - 1), float.Lerp(plan.Tilt.Least, plan.Tilt.Most, tuft.At(1).ToUnitSingle()));

            // A bite is a short pull up. On her way to the next tuft she only skims the grass.
            var pull = habit == _graze ? plan.Pull * MathF.Pow(MathF.Sin((float)(Math.PI * (bites % 1))), 4) : 0.05f;
            var (x, z) = (side * height, plan.Ahead * height);
            var left = double3.Cross(motion.Direction, motion.Heading);
            var at = pose.Origin + (left * x) + (motion.Heading * z);
            var direction = at / at.Length();
            var y = ground.Radius + ground.Sample(direction).Height - double3.Dot(at, motion.Direction);
            var facing = new Vector3(side, -1, tilt);
            _muzzle.Go(_muzzle.Stretched(pose, x, (float)y + ((plan.Over + pull) * height), facing), facing, fade: _isDownFor < Down ? Down : Across);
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
