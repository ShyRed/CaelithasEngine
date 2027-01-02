using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// What a horse that is ridden costs a Frame of 1/60 s, part by part: <c>Animation.HorseByClips</c> its gait half way between trot and canter, where both are read and mixed,
/// <c>Animation.HorseHair</c> the chains of mane, tail and fetlocks in wind, and <c>Animation.RiderInSaddle</c> who sits on it, with reins and stirrups.
/// Its Long Body is <c>Physics.LongBodyInForest</c>, and the rider's cloak <c>Animation.ChainJointOnShapes</c>.
/// </summary>
internal sealed class HorseRidden(HorseRidden.Part part) : Benchmark
{
    private const int Frames = 200;
    private const double Speed = 3.9;
    private const double Step = 1.0 / 60;

    private readonly WalkingPerson.Level _ground = new();
    private GaitDriver _driver = null!;
    private SwingingChains _hair = null!;
    private SwingingChains _lines = null!;
    private Rider _rider = null!;
    private Pose _mount = null!;
    private Pose _stands = null!;
    private Pose _pose = null!;
    private int _bones;
    private double _way;

    public enum Part
    {
        Gait,
        Hair,
        Rider,
    }

    public override string Name => part switch { Part.Gait => "Animation.HorseByClips", Part.Hair => "Animation.HorseHair", _ => "Animation.RiderInSaddle" };

    public override int OperationsPerInvoke => Frames;

    public override void Setup(BenchContext context)
    {
        var recipe = AnimalRecipe.From(AnimalPlan.BlackForestHorse, 1.5f, Seed.From(5)) with { Variety = 0, GirthVariety = 0 };
        var horse = new AnimalGenerator().Generate(recipe, Fresh());
        var hair = new HairGenerator().Generate(new HairRecipe(recipe, HairPlan.BlackForestHorse), Fresh());
        var tack = new TackGenerator().Generate(new TackRecipe(recipe, TackPlan.Riding), Fresh());
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)), Fresh());
        var strides = new StrideClips(hair.Skeleton, hair.Names).Add(1.5f, WalkingPerson.Clip("horse-walk")).Add(3.3f, WalkingPerson.Clip("horse-trot")).Add(4.5f, WalkingPerson.Clip("horse-canter"));
        (_driver, _bones) = (new GaitDriver(hair.Skeleton, strides), horse.Skeleton.Bones.Length);
        _hair = new SwingingChains(hair.Skeleton, hair.Names, ChainPlan.Of(horse, hair)!);
        (_lines, _mount) = (new SwingingChains(tack.Skeleton, tack.Names, ChainPlan.Of(tack)!), new Pose(tack.Skeleton));
        (_rider, _stands, _pose) = (new Rider(human.Skeleton, human.Names, tack), new Pose(human.Skeleton), new Pose(human.Skeleton));
        _rider.Seated.Put();
        for (var i = 0; i < 10; i++)
        {
            Invoke();
        }
    }

    // Only the part that is asked for goes on with each Frame. Hair and rider are on a back that goes by the strides of one Frame in eight, whose cost is taken along: an eighth of the gait's.
    public override void Invoke()
    {
        for (var i = 0; i < Frames; i++)
        {
            if (part == Part.Gait || i % 8 == 0)
            {
                _way += Speed * Step;
                var (sin, cos) = Math.SinCos(_way / _ground.Radius);
                _driver.Advance(_ground, new CreatureMotion(new double3(0, cos, sin), new double3(0, -sin, cos), Speed), Step);
            }

            var down = _driver.Pose.Origin * (-9.81 / _driver.Pose.Origin.Length());
            if (part == Part.Hair)
            {
                _hair.Apply(_driver.Pose, down, new double3(7, 0, 0), Step);
            }
            else if (part == Part.Rider)
            {
                _mount.Follow(_driver.Pose, _bones);
                _pose.Follow(_stands, _stands.Bones.Length);
                _rider.Apply(_pose, _mount, _lines, Step);
                _lines.Apply(_mount, down, default, Step);
            }
        }
    }

    private static GenContext Fresh() => new(new GenScratch(64 << 20));
}
