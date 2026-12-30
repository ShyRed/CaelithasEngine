using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>
/// The stone walker Generator: lays out a <see cref="StoneWalkerRecipe"/>'s bones, picks a gait for its size and hangs
/// boulders and slabs on the bones (docs/design/creatures.md).
/// </summary>
/// <remarks>
/// It makes no mesh: the stones are Recipes for the <see cref="RockGenerator"/>, of which it asks only where they end. So it
/// takes well under a millisecond and may run inline. All of its output is Gameplay Output.
/// </remarks>
[Deterministic]
public sealed class StoneWalkerGenerator : Generator<StoneWalkerRecipe, StoneWalker>
{
    // Half the gap at a knee or an elbow, in shares of the hip height: a dark line between two stones, so that they stay stones
    // and don't melt into one figure.
    private const double Gap = 0.012;

    // How far a limb reaches into the trunk past its joint: hips and shoulders are sockets, or a wide step tears them open.
    private const double Socket = 0.06;

    // Two stones that fractures have both cut short leave a hole between them, under a slab or over a foot. With more air than
    // Hole, in shares of the hip height, they close up to a Line.
    private const double Hole = 0.025;
    private const double Line = 0.01;

    /// <inheritdoc/>
    public override string Id => "stone-walker";

    /// <inheritdoc/>
    public override int Version => 2;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The legs, the height, gravity, the pace or the stones' look are out of range.</exception>
    public override StoneWalker Generate(in StoneWalkerRecipe recipe, in GenContext context)
    {
        if (recipe.Legs is not (2 or 4 or 6))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Legs, "A stone walker has 2, 4 or 6 legs.");
        }

        if (!(recipe.HipHeight is >= 0.2f and <= 10))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.HipHeight, "The hips are 0.2 to 10 m high. Start from StoneWalkerRecipe.From.");
        }

        if (!(recipe.Gravity is > 0 and <= 100))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Gravity, "Gravity is above 0 and at most 100 m/s². Start from StoneWalkerRecipe.From.");
        }

        if (!(recipe.Pace is >= 0.02 and <= 0.1))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Pace, "The pace is 0.02 to 0.1, or its legs don't reach. Start from StoneWalkerRecipe.From.");
        }

        if (!recipe.Boulders.IsInRange || !recipe.Slabs.IsInRange)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), "A stone's Roundness is 0.2 to 0.7, its Roughness 0 to 0.4 and its Fractures 0 to 5. Start from StoneWalkerRecipe.From.");
        }

        var plan = new Plan(recipe);
        switch (recipe.Legs)
        {
            case 2:
                TwoLegs(plan);
                break;
            case 4:
                FourLegs(plan);
                break;
            default:
                SixLegs(plan);
                break;
        }

        // Dynamic similarity: speed from Froude's number, the stride from Alexander's fit (docs/research/skeletal-animation.md).
        var speed = Math.Sqrt(recipe.Pace * recipe.Gravity * recipe.HipHeight);
        var stride = 2.3 * recipe.HipHeight * DetMath.Pow(recipe.Pace, 0.3);
        return plan.Build(speed, stride);
    }

    // Hunched: a heavy chest over small hips, a slab on its back, long arms of which one is heavier, and two slabs for a head,
    // sunk between the shoulders, with a dark crack between them where one looks for eyes.
    private static void TwoLegs(Plan plan)
    {
        var body = plan.Bone(-1, 0, 1.12, -0.02);
        var chest = plan.Bone(body, 0, 1.3, 0);
        var head = plan.Bone(chest, 0, 1.5, 0.34);
        plan.Head = head;
        plan.Call(body, HumanoidBones.Hips);
        plan.Call(chest, HumanoidBones.Chest);
        plan.Call(head, HumanoidBones.Head);

        var (thigh, shin, foot) = (plan.Boulder("thigh", 0.36, 0.38, 0.38), plan.Boulder("shin", 0.31, 0.36, 0.33), plan.Slab("foot", 0.42, 0.15, 0.54));
        foreach (var side in Sides)
        {
            var thighs = plan.Leg(body, side, hip: (0.24, 0.98, -0.02), sole: (0.3, 0), ankle: 0.14, pole: (0.2, 0, 1), phase: side > 0 ? 0 : 0.5, bend: 0.87, thigh, shin, foot);
            plan.Call(thighs, side > 0 ? HumanoidBones.LeftUpperLeg : HumanoidBones.RightUpperLeg);
            plan.Call(thighs + 1, side > 0 ? HumanoidBones.LeftLowerLeg : HumanoidBones.RightLowerLeg);
            plan.Call(thighs + 2, side > 0 ? HumanoidBones.LeftFoot : HumanoidBones.RightFoot);
        }

        plan.Stone(plan.Boulder("hips", 0.72, 0.4, 0.54, holder: body), body, (0, 0, 0));
        var trunk = plan.Stone(plan.Boulder("chest", 1.14, 0.66, 0.76), chest, (0, 0.27, 0.06), lean: 0.22);
        plan.Stone(plan.Slab("back", 0.9, 0.2, 0.74), chest, (0.04, 0.64, -0.13), turn: 0.12, lean: -0.5, on: trunk);
        var brow = plan.Slab("head", 0.62, 0.3, 0.58);
        plan.Stone(brow, head, (0, -0.1, 0.02), lean: 0.12);
        plan.Stone(brow, head, (0.02, 0.16, 0.01), turn: Math.PI + 0.1, lean: -0.02, scale: 1.05);

        var fist = plan.Boulder("fist", 0.42, 0.36, 0.44);
        foreach (var side in Sides)
        {
            // The right arm is the longer and thicker one.
            const double Shoulder = 1.68;
            var size = side > 0 ? 1 : 1.1;
            var (elbow, wrist) = (Shoulder - (0.47 * size), Shoulder - (0.91 * size));
            var upper = plan.Bone(chest, side * 0.58, Shoulder, 0.1);
            var lower = plan.Bone(upper, side * 0.8, elbow, 0.1);
            plan.Call(upper, side > 0 ? HumanoidBones.LeftUpperArm : HumanoidBones.RightUpperArm);
            plan.Call(lower, side > 0 ? HumanoidBones.LeftLowerArm : HumanoidBones.RightLowerArm);
            plan.Between(thigh, upper, (0, 0, 0), (side * 0.22, elbow - Shoulder, 0), side, start: -Socket, end: Gap / 2);
            plan.Between(shin, lower, (0, 0, 0), (side * -0.02, wrist - elbow, 0.12), -side, start: Gap / 2, end: 0);
            plan.Stone(fist, lower, (side * -0.02, wrist - elbow - (0.16 * size), 0.15), turn: 0.7 * side, scale: size);

            // An arm goes ahead with the other side's leg.
            plan.Swing(upper, side > 0 ? 0.5 : 0, 0.2);
            plan.Swing(lower, side > 0 ? 0.58 : 0.08, 0.12);
        }

        plan.Gait(duty: 0.68, lift: 0.15, bob: 0.012, sway: 0.12);
    }

    // A heavy front and lower hips, a slab on each, and one long slab for a head, hung low.
    private static void FourLegs(Plan plan)
    {
        var body = plan.Bone(-1, 0, 1.1, 0);
        var chest = plan.Bone(body, 0, 1.22, 0.33);
        var rump = plan.Bone(body, 0, 1.12, -0.41);
        var head = plan.Bone(chest, 0, 1.26, 0.68);
        plan.Head = head;

        var (thigh, shin, foot) = (plan.Boulder("thigh", 0.37, 0.34, 0.41), plan.Boulder("shin", 0.3, 0.32, 0.32), plan.Slab("foot", 0.4, 0.15, 0.45));

        // The walk of four legs: left hind, left fore, right hind, right fore, a quarter of a stride apart.
        foreach (var side in Sides)
        {
            var late = side > 0 ? 0 : 0.5;
            plan.Leg(rump, side, hip: (0.27, 0.92, -0.48), sole: (0.38, -0.52), ankle: 0.14, pole: (0.25, 0, 1), phase: late, bend: 0.85, thigh, shin, foot);
            plan.Leg(chest, side, hip: (0.35, 0.92, 0.42), sole: (0.48, 0.46), ankle: 0.14, pole: (0.3, 0, -1), phase: late + 0.25, bend: 0.85, thigh, shin, foot, footScale: 1.08);
        }

        var behind = plan.Stone(plan.Boulder("rump", 0.8, 0.54, 0.84, holder: rump), rump, (0, 0, 0));
        var front = plan.Stone(plan.Boulder("chest", 1.0, 0.78, 0.94, holder: chest), chest, (0, 0, 0));
        plan.Stone(plan.Slab("back", 0.8, 0.19, 0.86), chest, (0.04, 0.46, -0.1), turn: 0.2, lean: -0.16, on: front);
        plan.Stone(plan.Slab("loin", 0.6, 0.15, 0.76), rump, (-0.05, 0.29, 0), turn: -0.2, lean: -0.2, on: behind);
        plan.Stone(plan.Slab("head", 0.5, 0.34, 0.8), head, (0, -0.14, 0.24), lean: 0.62);

        plan.Gait(duty: 0.72, lift: 0.12, bob: 0.008, sway: 0.04);
    }

    // Wide, with knees as high as its back, under one great domed stone, like a tortoise.
    private static void SixLegs(Plan plan)
    {
        var body = plan.Bone(-1, 0, 0.98, 0);
        var chest = plan.Bone(body, 0, 0.97, 0.34);
        var rump = plan.Bone(body, 0, 0.98, -0.42);
        var head = plan.Bone(chest, 0, 0.99, 0.58);
        plan.Head = head;

        var (thigh, shin) = (plan.Boulder("thigh", 0.33, 0.6, 0.36), plan.Boulder("shin", 0.27, 0.72, 0.29));
        ReadOnlySpan<int> parents = [rump, rump, chest];
        ReadOnlySpan<double> hips = [-0.55, -0.12, 0.44];
        for (var row = 0; row < 3; row++)
        {
            foreach (var side in Sides)
            {
                // The tripod: the outer two of one side with the middle one of the other. A tenth of a stride apart from back to
                // front, so that the feet don't strike as one.
                var phase = ((side > 0) == (row == 1) ? 0 : 0.5) + (0.06 * row);
                var ahead = row - 1;
                plan.Leg(parents[row], side, hip: (0.34, 0.96, hips[row]), sole: (0.92, ahead * 0.7), ankle: 0, pole: (0.5, 1, ahead * 0.3), phase, bend: 0.84, thigh, shin, foot: -1, kneeGap: 0);
            }
        }

        plan.Stone(plan.Boulder("rump", 0.86, 0.5, 0.8, holder: rump), rump, (0, 0, 0));
        plan.Stone(plan.Boulder("chest", 0.8, 0.46, 0.8, holder: chest), chest, (0, 0, 0));
        plan.Stone(plan.Boulder("shell", 1.24, 0.72, 1.5), body, (0.02, 0.15, -0.06), turn: 0.12, lean: -0.05);
        plan.Stone(plan.Slab("head", 0.5, 0.3, 0.7), head, (0, -0.04, 0.34), lean: 0.2);

        plan.Gait(duty: 0.64, lift: 0.18, bob: 0.006, sway: 0.02);
    }

    private static ReadOnlySpan<int> Sides => [1, -1];

    // Collects a walker in shares of its hip height; the Seed moves every size and place a little.
    private sealed class Plan(StoneWalkerRecipe recipe)
    {
        private const double Density = RockRecipe.GraniteDensity;

        private readonly Seed _seed = recipe.Seed;
        private readonly double _hipHeight = recipe.HipHeight;
        private readonly ImmutableArray<Bone>.Builder _bones = ImmutableArray.CreateBuilder<Bone>();
        private readonly ImmutableArray<string>.Builder _names = ImmutableArray.CreateBuilder<string>();
        private readonly ImmutableArray<Leg>.Builder _legs = ImmutableArray.CreateBuilder<Leg>();
        private readonly ImmutableArray<float>.Builder _phases = ImmutableArray.CreateBuilder<float>();
        private readonly ImmutableArray<Swing>.Builder _swings = ImmutableArray.CreateBuilder<Swing>();
        private readonly ImmutableArray<RockRecipe>.Builder _rocks = ImmutableArray.CreateBuilder<RockRecipe>();
        private readonly ImmutableArray<WalkerStone>.Builder _stones = ImmutableArray.CreateBuilder<WalkerStone>();
        private readonly List<(double Down, double Up)> _ends = [];
        private readonly List<(int Bone, double X, double Y, double Z, double Ball)> _sockets = [];
        private double _duty, _lift, _bob, _sway, _radius;
        private ulong _drawn;

        public int Head { get; set; } = -1;

        public int Bone(int parent, double x, double y, double z)
        {
            _bones.Add(new Bone(parent, Metres(x, y, z)));
            _names.Add("");
            return _bones.Count - 1;
        }

        public void Call(int bone, string name) => _names[bone] = name;

        // With a holder it sits on that bone's joint, and the legs that hang there so far have to end in it.
        public int Boulder(string name, double x, double y, double z, int holder = -1) =>
            Rock(name, RockShape.Boulder, recipe.Boulders, x, y, z, holder);

        public int Slab(string name, double x, double y, double z) =>
            Rock(name, RockShape.Slab, recipe.Slabs, x, y, z, holder: -1);

        // A stone at a place from a bone's joint: tipped forward by its lean, then turned about the way up.
        // One that lies on an earlier stone of the bone comes down to it over a hole.
        public int Stone(int rock, int bone, (double X, double Y, double Z) offset, double turn = 0, double lean = 0, double scale = 1, int on = -1)
        {
            var way = Multiply(About(turn + (0.1 * Jitter())), Tipped(lean + (0.03 * Jitter())));
            scale *= 1 + (0.03 * Jitter());
            if (on >= 0)
            {
                offset = Settled(on, rock, offset, way, scale);
            }

            Add(rock, bone, offset, way, scale);
            return _stones.Count - 1;
        }

        // Where a stone lies on another: as given, or over a hole moved along the line between their middles, on which both end.
        private (double X, double Y, double Z) Settled(int on, int rock, (double X, double Y, double Z) offset, Quaternion way, double scale)
        {
            var below = _stones[on];
            var (x, y, z) = (offset.X - (below.Offset.X / _hipHeight), offset.Y - (below.Offset.Y / _hipHeight), offset.Z - (below.Offset.Z / _hipHeight));
            var apart = Math.Sqrt((x * x) + (y * y) + (z * z));
            (x, y, z) = (x / apart, y / apart, z / apart);
            var air = apart - (Reach(_rocks[below.Rock], below.Turn, x, y, z) * below.Scale) - (Reach(_rocks[rock], way, -x, -y, -z) * scale);
            var closer = air > Hole ? air - Line : 0;
            return (offset.X - (x * closer), offset.Y - (y * closer), offset.Z - (z * closer));
        }

        // How far a turned rock reaches from its middle along a unit direction of the bone, in shares of the hip height.
        private double Reach(in RockRecipe rock, Quaternion turn, double x, double y, double z)
        {
            // The direction in the rock's own axes, by the turn backwards.
            var (qx, qy, qz) = ((double)-turn.X, (double)-turn.Y, (double)-turn.Z);
            var (tx, ty, tz) = (2 * ((qy * z) - (qz * y)), 2 * ((qz * x) - (qx * z)), 2 * ((qx * y) - (qy * x)));
            return new RockField(rock).Exit(
                x + (turn.W * tx) + (qy * tz) - (qz * ty), y + (turn.W * ty) + (qz * tx) - (qx * tz), z + (turn.W * tz) + (qx * ty) - (qy * tx)) / _hipHeight;
        }

        // A stone along a bone, from one place to another, both from the bone's joint: its long side, Y, along the line. It fits
        // between the two joints with a gap at either end; below 0 it reaches past the joint. The rock's real ends count, not its
        // box: a fracture may have cut one off.
        public void Between(int rock, int bone, (double X, double Y, double Z) from, (double X, double Y, double Z) to, int side, double start = Gap, double end = Gap)
        {
            var (x, y, z) = (from.X - to.X, from.Y - to.Y, from.Z - to.Z);
            var length = Math.Sqrt((x * x) + (y * y) + (z * z));
            (x, y, z) = (x / length, y / length, z / length);
            var turn = Multiply(FromUp(x, y, z), About((side > 0 ? 0 : Math.PI) + (0.2 * Jitter())));
            var (down, up) = _ends[rock];
            var scale = (length - start - end) / (down + up);
            var middle = start + (up * scale);
            Add(rock, bone, (from.X - (x * middle), from.Y - (y * middle), from.Z - (z * middle)), turn, scale);
        }

        // A leg on one side, 1 for the left: its hip, where it stands, and how much of its length it uses at rest: little enough to
        // reach its foot over a whole stance on the flat. Without a foot of its own its shin ends in the ground. A knee bent sharply
        // needs no gap: two round ends that meet at an angle leave more air than two in a line. Returns the thigh's bone; shin and foot follow it.
        public int Leg(
            int parent, int side, (double X, double Y, double Z) hip, (double X, double Z) sole, double ankle, (double X, double Y, double Z) pole,
            double phase, double bend, int thigh, int shin, int foot, double footScale = 1, double kneeGap = Gap)
        {
            var from = (X: side * hip.X, hip.Y, hip.Z);
            var to = (X: side * sole.X, Y: ankle, Z: sole.Z);
            var ahead = (X: side * pole.X, pole.Y, pole.Z);
            var knee = Knee(from, to, ahead, bend);
            var upper = Bone(parent, from.X, from.Y, from.Z);
            var lower = Bone(upper, knee.X, knee.Y, knee.Z);
            var end = Bone(lower, to.X, to.Y, to.Z);
            _legs.Add(new Leg(upper, lower, end, Metres(to.X, 0, to.Z), new Vector3((float)ahead.X, (float)ahead.Y, (float)ahead.Z)));
            _phases.Add((float)(phase - Math.Floor(phase)));

            // The ball that fits the thigh's round end in the trunk: as an ellipsoid's, half its width squared over half its height.
            var (x, y, z) = (from.X - knee.X, from.Y - knee.Y, from.Z - knee.Z);
            var length = Math.Sqrt((x * x) + (y * y) + (z * z));
            var size = _rocks[thigh].Size;
            var wide = Math.Min(size.X, size.Z) / _hipHeight / 2;
            var ball = wide * wide / (size.Y / _hipHeight / 2);
            var past = (Socket - ball) / length;
            _sockets.Add((parent, from.X + (x * past), from.Y + (y * past), from.Z + (z * past), ball));
            Between(thigh, upper, (0, 0, 0), (knee.X - from.X, knee.Y - from.Y, knee.Z - from.Z), side, start: -Socket, end: kneeGap);
            var shinTo = (to.X - knee.X, to.Y - knee.Y, to.Z - knee.Z);
            if (foot < 0)
            {
                Between(shin, lower, (0, 0, 0), shinTo, side, start: kneeGap, end: -0.05);
                return upper;
            }

            // Its underside a little in the ground, its middle a little ahead of the ankle; the shin reaches down to it over a hole.
            var sunk = (_rocks[foot].Size.Y / _hipHeight / 2 * footScale) - ankle - 0.02;
            var air = -sunk - (_ends[foot].Up * footScale);
            Between(shin, lower, (0, 0, 0), shinTo, side, start: kneeGap, end: air > Hole ? Line - air : 0);
            Add(foot, end, (0, sunk, 0.06), About(side > 0 ? 0.1 : Math.PI - 0.1), footScale);
            return upper;
        }

        public void Swing(int bone, double phase, double angle) => _swings.Add(new Swing(bone, (float)phase, (float)angle));

        public void Gait(double duty, double lift, double bob, double sway) => (_duty, _lift, _bob, _sway) = (duty, lift, bob, sway);

        public StoneWalker Build(double speed, double stride)
        {
            // An ellipsoid fills 0.52 of its box and a box all of it; these stones lie between.
            var mass = 0.0;
            foreach (var stone in _stones)
            {
                var size = _rocks[stone.Rock].Size;
                mass += 0.6 * Density * size.X * size.Y * size.Z * stone.Scale * stone.Scale * stone.Scale;
            }

            var gait = new Gait
            {
                Phases = _phases.ToImmutable(),
                Duty = (float)_duty,
                Stride = (float)stride,
                Speed = (float)speed,
                Lift = (float)(_lift * _hipHeight),
                Bob = (float)(_bob * _hipHeight),
                Sway = (float)(_sway * _hipHeight),
                Swings = _swings.ToImmutable(),
            };
            return new StoneWalker(
                new Skeleton(_bones.ToImmutable(), _legs.ToImmutable(), Head), gait, _rocks.ToImmutable(), _stones.ToImmutable(), (float)mass, (float)_radius)
            {
                Names = new BoneNames(_names.ToImmutable()),
            };
        }

        private void Add(int rock, int bone, (double X, double Y, double Z) offset, Quaternion turn, double scale)
        {
            var (at, size) = (_bones[bone].Position, _rocks[rock].Size);
            var (x, z) = (at.X + (offset.X * _hipHeight), at.Z + (offset.Z * _hipHeight));
            _radius = Math.Max(_radius, Math.Sqrt((x * x) + (z * z)) + (0.25 * (size.X + size.Z) * scale));
            _stones.Add(new WalkerStone(rock, bone, Metres(offset.X, offset.Y, offset.Z), turn, (float)scale));
        }

        // Fractures may take 40% off any side of a rock, and what hangs there would float. So it takes the first of a few rocks that
        // nearly fills its box on all six sides, or the fullest of them; its corners stay chipped, but not where a leg hangs.
        private int Rock(string name, RockShape shape, StoneLook look, double x, double y, double z, int holder)
        {
            const int Tries = 12;
            const double Full = 0.88;

            var own = _seed.Derive(name);
            var size = Metres(x * (1 + (0.1 * Spread(own.At(1)))), y * (1 + (0.06 * Spread(own.At(2)))), z * (1 + (0.1 * Spread(own.At(3)))));
            var (best, fullest, ends) = (default(RockRecipe), double.NegativeInfinity, (0.0, 0.0));
            for (var i = 0; i < Tries && fullest < Full; i++)
            {
                // Half a scattered rock's triangles: a walker is many small stones, seen from a few metres at the nearest.
                var rock = RockRecipe.From(shape, own.At((ulong)(4 + i))) with
                {
                    Size = size, Roundness = look.Roundness, Roughness = look.Roughness, Fractures = look.Fractures,
                    Details = new DetailBudgets(4_000, 1_200, 300, 80),
                };
                var field = new RockField(rock);
                var (hx, hy, hz) = field.HalfExtents;
                var (down, up) = (field.Exit(0, -1, 0), field.Exit(0, 1, 0));
                var full = Math.Min(down, up) / hy;
                full = Math.Min(full, Math.Min(field.Exit(-1, 0, 0), field.Exit(1, 0, 0)) / hx);
                full = Math.Min(full, Math.Min(field.Exit(0, 0, -1), field.Exit(0, 0, 1)) / hz);
                full -= 10 * Math.Max(0, Open(field, holder));
                (best, fullest, ends) = full > fullest ? (rock, full, (down / _hipHeight, up / _hipHeight)) : (best, fullest, ends);
            }

            _rocks.Add(best);
            _ends.Add(ends);
            return _rocks.Count - 1;
        }

        // How far the legs that hang on a bone end outside a rock on its joint, in shares of the hip height; below 0 inside it.
        private double Open(RockField field, int holder)
        {
            var most = double.NegativeInfinity;
            foreach (var socket in _sockets)
            {
                if (socket.Bone == holder)
                {
                    var at = _bones[holder].Position;
                    most = Math.Max(most, (field.Distance((socket.X * _hipHeight) - at.X, (socket.Y * _hipHeight) - at.Y, (socket.Z * _hipHeight) - at.Z) / _hipHeight) - socket.Ball);
                }
            }

            return most;
        }

        private double Jitter() => Spread(_seed.Derive("jitter").At(_drawn++));

        private static double Spread(Seed own) => (2 * own.ToUnitDouble()) - 1;

        private Vector3 Metres(double x, double y, double z) => new((float)(x * _hipHeight), (float)(y * _hipHeight), (float)(z * _hipHeight));

        // The knee of a leg whose two bones are equally long and together stretch 1 / bend times the way from hip to ankle.
        private static (double X, double Y, double Z) Knee((double X, double Y, double Z) hip, (double X, double Y, double Z) ankle, (double X, double Y, double Z) pole, double bend)
        {
            var (x, y, z) = (ankle.X - hip.X, ankle.Y - hip.Y, ankle.Z - hip.Z);
            var reach = Math.Sqrt((x * x) + (y * y) + (z * z));
            var along = ((pole.X * x) + (pole.Y * y) + (pole.Z * z)) / (reach * reach);
            var (px, py, pz) = (pole.X - (along * x), pole.Y - (along * y), pole.Z - (along * z));
            var bulge = reach / 2 * Math.Sqrt((1 / (bend * bend)) - 1) / Math.Sqrt((px * px) + (py * py) + (pz * pz));
            return (hip.X + (x / 2) + (px * bulge), hip.Y + (y / 2) + (py * bulge), hip.Z + (z / 2) + (pz * bulge));
        }

        // The turn about the way up.
        private static Quaternion About(double angle) => new(0, (float)DetMath.Sin(angle / 2), 0, (float)DetMath.Cos(angle / 2));

        // The turn about the way to the left: forward and down.
        private static Quaternion Tipped(double angle) => new((float)DetMath.Sin(angle / 2), 0, 0, (float)DetMath.Cos(angle / 2));

        // The shortest turn from the way up onto a unit direction.
        private static Quaternion FromUp(double x, double y, double z)
        {
            var w = 1 + y;
            if (w < 1e-6)
            {
                return new Quaternion(1, 0, 0, 0);
            }

            var length = Math.Sqrt((z * z) + (x * x) + (w * w));
            return new Quaternion((float)(z / length), 0, (float)(-x / length), (float)(w / length));
        }

        private static Quaternion Multiply(Quaternion second, Quaternion first) => new(
            (second.W * first.X) + (second.X * first.W) + (second.Y * first.Z) - (second.Z * first.Y),
            (second.W * first.Y) - (second.X * first.Z) + (second.Y * first.W) + (second.Z * first.X),
            (second.W * first.Z) + (second.X * first.Y) - (second.Y * first.X) + (second.Z * first.W),
            (second.W * first.W) - (second.X * first.X) - (second.Y * first.Y) - (second.Z * first.Z));
    }
}
