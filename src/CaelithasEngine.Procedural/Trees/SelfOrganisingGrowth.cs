using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// Grows a broadleaf's Tree Skeleton by self-organisation (Palubicki et al. 2009), written from the paper: buds
/// compete for light through a shadow-propagation grid, light flows down the tree and resource flows back up by the
/// extended Borchert–Honda model with apical control, lit buds grow shoots bent by phototropism and an age-dependent
/// gravitropism, and branches that gather too little light per internode are shed. Radii follow the pipe model.
/// </summary>
/// <remarks>
/// <para>
/// Each growth cycle: every bud reads its light from the grid; light is summed down the tree; branches whose light per
/// internode is under <see cref="TreeRecipe.ShedThreshold"/> are shed, until none is; resource
/// <c>α · Q</c> leaves the base and splits at every node between the axis and its lateral by
/// <c>λQm : (1 − λ)Ql</c>; a bud with resource <c>v</c> grows <c>⌊v⌋</c> internodes, at most two, each
/// <c>v / ⌊v⌋</c> steps long; then the new internodes cast their shadow. Growth stops when the tallest node reaches
/// the Recipe's height, and the skeleton is scaled so its top is there; shed nodes are dropped from the working
/// arrays as they fill. A step is <see cref="TreeRecipe.SegmentLength"/>, or longer for a tree more than
/// <see cref="MaxStepsUp"/> of them tall. A crown that would need more than <see cref="MaxNodes"/> internodes stops
/// early and is scaled up to its height, so its internodes lengthen.
/// </para>
/// <para>
/// Deterministic by construction: the shadow grid holds integers, so adding and removing a pyramid is exact in any
/// order; light and resource are summed in node order and nodes grow in index order, with children after their parent;
/// angles and the stand's light use <see cref="DetMath"/>. The crown envelope (Weber and Penn's pruning envelope) and a
/// stand's shade (<see cref="TreeRecipe.Light"/>) enter as light, not as rules, so the crown's form, its interior
/// thinning and a stand-grown tree's clear bole come from the same competition (docs/research/nature-self-organising-growth.md).
/// </para>
/// <para>
/// A species' architecture is its Recipe's three <see cref="TreeOrder"/>s (docs/research/nature-species-architecture.md):
/// rhythmic branching sets a whorl of buds at the top of each growth unit, as zero-length spacer nodes that cast no
/// shadow and count no internode; a sympodial axis's terminal bud dies at the end of each unit and its last lateral bud
/// relays it, turned part of the way to that bud; a limb's or twig's buds turn from the horizontal, so two ranks lie flat.
/// </para>
/// </remarks>
[Deterministic]
internal static class SelfOrganisingGrowth
{
    /// <summary>
    /// The most living nodes the growth holds before it stops. When its arrays fill, shed nodes are dropped and new
    /// axes take phases by node index, so a change here changes Gameplay Output and bumps the Tree Generator's Version.
    /// </summary>
    public const int MaxNodes = 12_288;

    /// <summary>The most steps from the ground to the Recipe's height; a taller tree takes longer steps.</summary>
    public const int MaxStepsUp = 50;

    private const int MaxCycles = 160;
    private const int MaxShoot = 2;

    // A full step's internode in the fixed point that weighs shadows and shedding by internode length.
    private const int FullWeight = 256;
    private const int MaxSettle = 16;
    private const int MaxCellsPerAxis = 96;

    // The shadow a node casts: a at its own cell and a · b^−q on the q-th layer below, over a pyramid of half-width q,
    // q_max layers deep, in fixed point.
    private const int ShadowDepth = 5;
    private const int Unit = 1 << 12;
    private const float ShadowBase = 2;

    // Full light in shadow units (C), and resource per unit of light at the base (α).
    private const float FullLight = 16;
    private const float Vigour = 2;

    // A sympodial axis's relay shoot leaves along its terminal direction turned this share of the way to its last
    // lateral bud's, so the axis zig-zags by about a third of the branch angle from one growth unit to the next.
    private const float Relay = 0.35f;

    // The most a limb's or twig's two ranks tilt from the horizontal, in radians.
    private const float RankTilt = 0.6f;

    // A stand's leaf area times the extinction coefficient, for a stand as dark as a beech's (StandShade 1; the stand is
    // of the tree's own kind, so it scales with StandShade): light under neighbours of the same height falls as
    // e^(−K · depth / height).
    private const double StandExtinction = 2.5;

    // The unit directions to a cell's 26 neighbours (and a zero for itself), by (dz, dy, dx) + 1 in base 3.
    private static readonly Vector3[] Neighbours = UnitNeighbours();

    /// <summary>The most nodes and limbs the skeleton gets: a limb's first node repeats its parent's.</summary>
    public static (int Nodes, int Limbs) Capacity => (2 * MaxNodes, MaxNodes);

    /// <summary>Grows the skeleton: the trunk, its crown, and each limb's light per internode.</summary>
    /// <param name="skeleton">Receives the limbs.</param>
    /// <param name="recipe">The height, crown envelope, growth parameters, pipe exponent and Seed.</param>
    /// <param name="scratch">Working memory.</param>
    public static void Grow(ref SkeletonDraft skeleton, in TreeRecipe recipe, GenScratch scratch)
    {
        var seed = recipe.Seed.Derive("self-organising");
        var tree = new Tree(scratch, seed.Derive("phyllotaxis"));
        var grid = new ShadowGrid(scratch, recipe, seed.Derive("crown"));
        var growth = new Growth(recipe);

        // The seedling: the trunk's foot with one bud, leaning slightly.
        var lean = seed.Derive("lean");
        var up = TreeMaths.Normalize(new Vector3(0.03f * TreeMaths.Signed(lean, 0), 1, 0.03f * TreeMaths.Signed(lean, 1)), Vector3.UnitY);
        tree.Add(Vector3.Zero, up, -1, order: 0, step: 0, phase: tree.NewPhase(lateral: false), budDirection: up, suppressed: true, bud: false, spacer: false, weight: growth.Of(0, reiterated: false).Weight);
        grid.Cast(tree.Cell[0] = grid.CellOf(Vector3.Zero), +tree.Weight[0]);

        var top = 0f;
        var light = scratch.Take<float>(MaxNodes);
        var budResource = scratch.Take<float>(MaxNodes);
        var lateralResource = scratch.Take<float>(MaxNodes);
        var inflow = scratch.Take<float>(MaxNodes);
        var layerShade = scratch.Take<float>(grid.Y);
        var remap = scratch.Take<int>(MaxNodes);
        var full = false;
        var stand = recipe.Light == TreeLight.Open ? 0 : 1;
        for (var cycle = 0; cycle < MaxCycles && !full && top < recipe.Height; cycle++)
        {
            grid.StandShade(layerShade, stand, top);
            Settle(ref tree, grid, light, layerShade, recipe.ShedThreshold, top * (1 - recipe.KeptTop), MaxSettle);

            // Shed nodes are dropped once they crowd the arrays, keeping the order, so children still follow parents.
            if (tree.Count > MaxNodes - (MaxNodes / 4))
            {
                tree.Compact(remap);
            }

            // Resource flows up from the base and splits at each node by apical control, which the trunk loses once the
            // tree reiterates.
            var age = Math.Clamp(top / recipe.Height, 0, 1);
            var reiterated = age >= recipe.ReiterationAge;
            var count = tree.Count;
            inflow[..count].Clear();
            budResource[..count].Clear();
            lateralResource[..count].Clear();
            inflow[0] = Vigour * tree.Q[0];
            for (var n = 0; n < count; n++)
            {
                if (!tree.Alive[n] || inflow[n] <= 0)
                {
                    continue;
                }

                // A whorl splits once: the axis above it against all its buds by apical control, then the buds by
                // their light, so no bud of a whorl competes with its siblings as if they were the axis.
                var last = n;
                var ql = tree.Ql[n];
                while (tree.Main[last] >= 0 && tree.Spacer[tree.Main[last]])
                {
                    last = tree.Main[last];
                    ql += tree.Ql[last];
                }

                var qm = tree.Qm[last];
                var lambda = reiterated && tree.Order[n] == 0 ? Math.Min(growth.Lambda, 0.5f) : growth.Lambda;
                var weight = (lambda * qm) + ((1 - lambda) * ql);
                if (weight <= 0)
                {
                    continue;
                }

                var vm = inflow[n] * lambda * qm / weight;
                var vl = inflow[n] - vm;
                if (tree.Main[last] >= 0)
                {
                    inflow[tree.Main[last]] = vm;
                }
                else
                {
                    budResource[last] = vm;
                }

                for (var g = n; ; g = tree.Main[g])
                {
                    var share = g == last && g == n ? vl : ql > 0 ? vl * tree.Ql[g] / ql : 0;
                    if (tree.Lateral[g] >= 0)
                    {
                        inflow[tree.Lateral[g]] = share;
                    }
                    else
                    {
                        lateralResource[g] = share;
                    }

                    if (g == last)
                    {
                        break;
                    }
                }
            }

            // Buds grow in node order: each node's terminal bud, then its lateral bud. A sympodial axis's relay leaves
            // turned towards its last lateral bud, which still grows: one internode here is a whole growth unit, whose
            // other buds that lateral stands for.
            for (var n = 0; n < count && !full; n++)
            {
                if (!tree.Alive[n])
                {
                    continue;
                }

                if (tree.Main[n] < 0 && budResource[n] >= 1)
                {
                    var direction = tree.Direction[n];
                    if (n > 0 && growth.Of(tree.Order[n], reiterated).Sympodial)
                    {
                        direction = TreeMaths.Normalize(TreeMaths.AddScaled(direction, TreeMaths.Sub(tree.BudDirection[n], direction), Relay), direction);
                    }

                    GrowShoot(ref tree, grid, growth, n, direction, tree.Order[n], tree.Step[n], lateral: false, budResource[n], age, reiterated, layerShade, ref full);
                }

                if (tree.LateralBud[n] && !tree.Suppressed[n] && lateralResource[n] >= 1)
                {
                    GrowShoot(ref tree, grid, growth, n, tree.BudDirection[n], tree.Order[n] + 1, 0, lateral: true, lateralResource[n], age, reiterated, layerShade, ref full);
                }
            }

            // The new internodes cast their shadow once the cycle's growth is done, so no bud sees another's this cycle;
            // a whorl's spacers share their internode's cell and cast nothing of their own.
            for (var n = count; n < tree.Count; n++)
            {
                tree.Cell[n] = grid.CellOf(tree.Position[n]);
                if (!tree.Spacer[n])
                {
                    grid.Cast(tree.Cell[n], +tree.Weight[n]);
                }

                top = Math.Max(top, tree.Position[n].Y);
            }
        }

        // The last shoots get their light, and shaded branches go until none is left under the threshold, so every
        // surviving limb below the kept top is over it; each pass sheds at least one node, so this ends.
        grid.StandShade(layerShade, stand, top);
        Settle(ref tree, grid, light, layerShade, recipe.ShedThreshold, top * (1 - recipe.KeptTop), int.MaxValue);

        // The tallest living node goes to the Recipe's height.
        top = 0;
        for (var n = 0; n < tree.Count; n++)
        {
            top = tree.Alive[n] ? Math.Max(top, tree.Position[n].Y) : top;
        }

        var scale = top > 0 ? recipe.Height / top : 1;
        ToLimbs(ref skeleton, tree, scratch, scale, recipe.PipeExponent, recipe.TrunkRadius);
    }

    // Reads every bud's light, sums it down the tree, and sheds branches under the threshold until none is or the
    // passes run out; the sums always come from the last pass's living nodes.
    private static void Settle(ref Tree tree, scoped in ShadowGrid grid, Span<float> light, ReadOnlySpan<float> layerShade, float threshold, float kept, int passes)
    {
        for (var pass = 0; ; pass++)
        {
            var count = tree.Count;
            for (var n = 0; n < count; n++)
            {
                light[n] = tree.Alive[n] ? grid.Light(tree.Cell[n], tree.Weight[n], layerShade) : 0;
            }

            for (var n = count - 1; n >= 0; n--)
            {
                if (!tree.Alive[n])
                {
                    continue;
                }

                var main = tree.Main[n];
                var lateral = tree.Lateral[n];
                tree.Qm[n] = main >= 0 ? tree.Q[main] : light[n];
                tree.Ql[n] = lateral >= 0 ? tree.Q[lateral] : (tree.LateralBud[n] && !tree.Suppressed[n] ? light[n] : 0);
                tree.Q[n] = tree.Qm[n] + tree.Ql[n];
                tree.Internodes[n] = (n == 0 || tree.Spacer[n] ? 0 : tree.Weight[n]) + (main >= 0 ? tree.Internodes[main] : 0) + (lateral >= 0 ? tree.Internodes[lateral] : 0);
            }

            if (pass + 1 >= passes)
            {
                return;
            }

            // A lateral branch whose light per internode is under the threshold is shed whole, but a limb on the trunk
            // above `kept` stays.
            var shed = false;
            for (var n = 0; n < count; n++)
            {
                var lateral = tree.Lateral[n];
                if (tree.Alive[n] && lateral >= 0 && tree.Q[lateral] < threshold * tree.Internodes[lateral] / FullWeight
                    && (tree.Order[n] > 0 || tree.Position[n].Y <= kept))
                {
                    tree.Lateral[n] = -1;
                    tree.Alive[lateral] = false;
                    shed = true;
                }
            }

            if (!shed)
            {
                return;
            }

            // Children follow their parents in index order, so one pass marks every shed subtree and lifts its shadow.
            for (var n = 1; n < count; n++)
            {
                if (tree.Alive[n] && !tree.Alive[tree.Parent[n]])
                {
                    tree.Alive[n] = false;
                }

                if (!tree.Alive[n] && tree.Cell[n] >= 0)
                {
                    if (!tree.Spacer[n])
                    {
                        grid.Cast(tree.Cell[n], -tree.Weight[n]);
                    }

                    tree.Cell[n] = -1;
                }
            }
        }
    }

    // Grows up to MaxShoot internodes from node `from`'s bud, as one growth unit of an axis of `order`: continuous
    // branching sets a lateral bud at every new node, rhythmic branching a whorl at the unit's top.
    private static void GrowShoot(ref Tree tree, scoped in ShadowGrid grid, in Growth growth, int from, Vector3 direction, int order, int step, bool lateral, float resource, float age, bool reiterated, ReadOnlySpan<float> layerShade, ref bool full)
    {
        // ⌊v⌋ internodes, each v / ⌊v⌋ of the order's internode long as in the paper, at most MaxShoot of them.
        var axis = growth.Of(order, reiterated);
        var whole = (int)resource;
        var internodes = Math.Min(whole, MaxShoot);
        var vigour = order > 0 ? growth.VigourAt(tree.Position[from].Y) : 1;
        var length = growth.Step * axis.Internode * vigour * resource / whole;
        var weight = (int)MathF.Round(axis.Weight * vigour);
        var tip = from;
        var buds = growth.Of(order + 1, reiterated: false);
        var gravitropism = axis.Gravitropism + ((axis.LateGravitropism - axis.Gravitropism) * age);
        var phototropism = growth.Phototropism + ((growth.LatePhototropism - growth.Phototropism) * age);
        var phase = lateral ? tree.NewPhase(lateral: true) : tree.Phase[from];
        for (var k = 0; k < internodes; k++)
        {
            if (tree.Count == MaxNodes)
            {
                full = true;
                return;
            }

            var p = tree.Position[tip];
            var optimal = grid.Optimal(p, direction, layerShade);
            var d = TreeMaths.AddScaled(TreeMaths.AddScaled(direction, optimal, phototropism), Vector3.UnitY, gravitropism);

            // A shoot that would sink under two steps above the ground levels off and runs along it, as a spruce's
            // lowest limbs skirt the ground; the leaves hanging from it then stay above it.
            var floored = p.Y + (d.Y * length) < 2 * growth.Step && d.Y < 0;
            if (floored)
            {
                d = d with { Y = 0 };
            }

            direction = TreeMaths.Normalize(d, floored ? TreeMaths.Perpendicular(Vector3.UnitY) : direction);
            var position = TreeMaths.AddScaled(p, direction, length);
            step++;
            var whorl = k == internodes - 1;
            var bud = Growth.LateralDirection(direction, axis, buds, step, 0, phase);
            var node = tree.Add(position, direction, tip, order, step, phase, bud, position.Y < growth.CrownBase, bud: axis.Whorl == 0 || whorl, spacer: false, weight);
            Link(ref tree, from, tip, node, lateral);
            tip = node;
        }

        // A whorl: spacers at the unit's top, each with one more of its buds, evenly round the axis.
        for (var w = 1; w < axis.Whorl; w++)
        {
            if (tree.Count == MaxNodes)
            {
                full = true;
                return;
            }

            var bud = Growth.LateralDirection(direction, axis, buds, step, w, phase);
            var node = tree.Add(tree.Position[tip], direction, tip, order, step, phase, bud, tree.Suppressed[tip], bud: true, spacer: true, tree.Weight[tip]);
            Link(ref tree, from, tip, node, lateral);
            tip = node;
        }
    }

    // Links a new node to the shoot's last: as the bud's lateral or the axis's continuation.
    private static void Link(ref Tree tree, int from, int tip, int node, bool lateral)
    {
        if (tip == from && lateral)
        {
            tree.Lateral[from] = node;
            tree.LateralBud[from] = false;
        }
        else
        {
            tree.Main[tip] = node;
        }
    }

    // One internode's length: the Recipe's step, or longer so the height takes at most MaxStepsUp of them.
    private static float StepOf(in TreeRecipe recipe) => Math.Max(recipe.SegmentLength, recipe.Height / MaxStepsUp);

    private static Vector3[] UnitNeighbours()
    {
        var table = new Vector3[27];
        for (var i = 0; i < 27; i++)
        {
            table[i] = TreeMaths.Normalize(new Vector3((i % 3) - 1, (i / 3 % 3) - 1, (i / 9) - 1), Vector3.Zero);
        }

        return table;
    }

    // Pipe radii tips first, then limbs along botanical axes: each node continues along its main child, and each
    // lateral starts a limb, queued so parents come first. Shed nodes and whorls' spacers are skipped.
    private static void ToLimbs(ref SkeletonDraft skeleton, in Tree tree, GenScratch scratch, float scale, float pipeExponent, float trunkRadius)
    {
        var count = tree.Count;
        var power = scratch.Take<double>(count);
        var radius = scratch.Take<float>(count);
        var inverse = 1 / (double)pipeExponent;
        for (var n = count - 1; n >= 0; n--)
        {
            if (!tree.Alive[n])
            {
                continue;
            }

            if (tree.Main[n] < 0 && tree.Lateral[n] < 0)
            {
                power[n] = 1;
            }

            radius[n] = (float)DetMath.Pow(power[n], inverse);
            if (n > 0)
            {
                power[tree.Parent[n]] += power[n];
            }
        }

        var radiusScale = trunkRadius / radius[0];
        var queueNode = scratch.Take<int>(count);
        var queueLimb = scratch.Take<int>(count);
        var queueAt = scratch.Take<int>(count);
        var (head, tail) = (0, 0);
        skeleton.StartLimb(-1, -1);
        skeleton.SetLight(0, tree.Q[0] * FullWeight / (float)Math.Max(tree.Internodes[0], FullWeight));
        var n0 = 0;
        while (true)
        {
            var limb = skeleton.LimbCount - 1;
            for (var n = n0; n >= 0; n = tree.Main[n])
            {
                // A whorl's spacers sit on their internode's top: their laterals leave from it.
                if (!tree.Spacer[n])
                {
                    skeleton.AddNode(TreeMaths.Scale(tree.Position[n], scale), radius[n] * radiusScale);
                }

                if (tree.Lateral[n] >= 0)
                {
                    (queueNode[tail], queueLimb[tail], queueAt[tail]) = (tree.Lateral[n], limb, skeleton.NodeCount - 1);
                    tail++;
                }
            }

            if (head == tail)
            {
                return;
            }

            n0 = queueNode[head];
            var started = skeleton.StartLimb(queueLimb[head], queueAt[head]);
            skeleton.SetLight(started, tree.Q[n0] * FullWeight / (float)tree.Internodes[n0]);
            skeleton.AddNode(skeleton.Nodes[queueAt[head]].Position, radius[n0] * radiusScale);
            head++;
        }
    }

    // The growth's parameters from the Recipe, in the tree's own units.
    private readonly struct Growth
    {
        public readonly float Step;
        public readonly float Lambda;
        public readonly float Phototropism;
        public readonly float LatePhototropism;
        public readonly float CrownBase;

        // The kept top starts at this height, in metres, and is this deep.
        private readonly float _keptFrom;
        private readonly float _keptDepth;
        private readonly float _topVigour;
        private readonly Axis _trunk;
        private readonly Axis _limb;
        private readonly Axis _twig;

        public Growth(in TreeRecipe recipe)
        {
            Step = StepOf(recipe);
            Lambda = recipe.ApicalControl;
            Phototropism = recipe.Phototropism;
            LatePhototropism = recipe.LatePhototropism;
            CrownBase = recipe.CrownBase * recipe.Height;
            _keptDepth = recipe.Height * recipe.KeptTop;
            _keptFrom = recipe.Height - _keptDepth;
            _topVigour = recipe.TopVigour;
            _trunk = new Axis(recipe.TrunkAxis, flat: false);
            _limb = new Axis(recipe.LimbAxis, flat: true);
            _twig = new Axis(recipe.TwigAxis, flat: true);
        }

        // An axis of an order: the trunk, a limb on it, or any finer twig. Once the tree reiterates, its limbs grow as
        // the trunk does.
        public Axis Of(int order, bool reiterated) => order == 0 || (order == 1 && reiterated) ? _trunk : order == 1 ? _limb : _twig;

        // How much longer a limb's or twig's internode is at a height: the Recipe's TopVigour in the kept top, falling to 1
        // over as much height below it, so the crown swells towards its spire without a step.
        public float VigourAt(float y) => _keptDepth > 0 ? 1 + ((_topVigour - 1) * Math.Clamp(1 - ((_keptFrom - y) / _keptDepth), 0, 1)) : 1;

        // Bud w of a whorl (0 for continuous branching) at an axis's step-th node: the lateral order's angle off the
        // axis, turned about it by the bearing axis's divergence per node and evenly round a whorl. A limb or twig
        // counts the turn from the horizontal, so two ranks lie flat; the trunk from any perpendicular, by its phase.
        public static Vector3 LateralDirection(Vector3 direction, in Axis bearing, in Axis lateral, int step, int w, float phase)
        {
            var side = new Vector3(direction.Z, 0, -direction.X);
            var u = bearing.Flat && TreeMaths.Dot(side, side) > 0.01f ? TreeMaths.Normalize(side, side) : TreeMaths.Perpendicular(direction);
            var v = TreeMaths.Cross(direction, u);
            var turn = phase + (step * bearing.Divergence) + (bearing.Whorl > 0 ? w * 2 * Math.PI / bearing.Whorl : 0);
            var around = TreeMaths.AddScaled(TreeMaths.Scale(u, (float)DetMath.Cos(turn)), v, (float)DetMath.Sin(turn));
            return TreeMaths.Normalize(TreeMaths.AddScaled(TreeMaths.Scale(direction, lateral.Cos), around, lateral.Sin), direction);
        }
    }

    // One order's architecture: sympodial or not, its laterals' angle, its buds' divergence and whorl, its tropism.
    private readonly struct Axis
    {
        public readonly bool Sympodial;
        public readonly bool Flat;
        public readonly float Cos;
        public readonly float Sin;
        public readonly double Divergence;
        public readonly int Whorl;
        public readonly float Internode;
        public readonly int Weight;
        public readonly float Gravitropism;
        public readonly float LateGravitropism;

        public Axis(in TreeOrder order, bool flat)
        {
            Sympodial = order.Axes == TreeAxes.Sympodial;
            Flat = flat;
            Cos = (float)DetMath.Cos(order.Angle);
            Sin = (float)DetMath.Sin(order.Angle);
            Divergence = order.Divergence;
            Whorl = order.Whorl;
            Internode = order.Internode;
            Weight = (int)MathF.Round(FullWeight * order.Internode);
            Gravitropism = order.Gravitropism;
            LateGravitropism = order.LateGravitropism;
        }
    }

    // The growing tree: per node its position, internode direction, parent, main and lateral child, buds, light sums
    // and grid cell, in the order nodes were added.
    private ref struct Tree
    {
        public readonly Span<Vector3> Position;
        public readonly Span<Vector3> Direction;
        public readonly Span<Vector3> BudDirection;
        public readonly Span<int> Parent;
        public readonly Span<int> Main;
        public readonly Span<int> Lateral;
        public readonly Span<int> Order;
        public readonly Span<int> Step;
        public readonly Span<int> Cell;
        // Internodes in FullWeight units of a full step, summed over each node's subtree.
        public readonly Span<int> Internodes;

        // Each node's internode in FullWeight units: its shadow and its count against the shedding threshold. A whorl's
        // spacers carry their internode's, though they cast none and count none.
        public readonly Span<int> Weight;
        public readonly Span<bool> Alive;
        public readonly Span<bool> LateralBud;
        public readonly Span<bool> Suppressed;
        public readonly Span<bool> Spacer;
        public readonly Span<float> Q;
        public readonly Span<float> Qm;
        public readonly Span<float> Ql;

        // Each axis's phyllotaxis phase, in radians, a hash per axis.
        public readonly Span<float> Phase;
        private readonly Seed _phases;

        public Tree(GenScratch scratch, Seed phases)
        {
            _phases = phases;
            Position = scratch.Take<Vector3>(MaxNodes);
            Direction = scratch.Take<Vector3>(MaxNodes);
            BudDirection = scratch.Take<Vector3>(MaxNodes);
            Parent = scratch.Take<int>(MaxNodes);
            Main = scratch.Take<int>(MaxNodes);
            Lateral = scratch.Take<int>(MaxNodes);
            Order = scratch.Take<int>(MaxNodes);
            Step = scratch.Take<int>(MaxNodes);
            Cell = scratch.Take<int>(MaxNodes);
            Internodes = scratch.Take<int>(MaxNodes);
            Weight = scratch.Take<int>(MaxNodes);
            Alive = scratch.Take<bool>(MaxNodes);
            LateralBud = scratch.Take<bool>(MaxNodes);
            Suppressed = scratch.Take<bool>(MaxNodes);
            Spacer = scratch.Take<bool>(MaxNodes);
            Q = scratch.Take<float>(MaxNodes);
            Qm = scratch.Take<float>(MaxNodes);
            Ql = scratch.Take<float>(MaxNodes);
            Phase = scratch.Take<float>(MaxNodes);
        }

        public int Count { get; private set; }

        public int Add(Vector3 position, Vector3 direction, int parent, int order, int step, float phase, Vector3 budDirection, bool suppressed, bool bud, bool spacer, int weight)
        {
            var n = Count++;
            Position[n] = position;
            Direction[n] = direction;
            BudDirection[n] = budDirection;
            Parent[n] = parent;
            Main[n] = -1;
            Lateral[n] = -1;
            Order[n] = order;
            Step[n] = step;
            Cell[n] = -1;
            Alive[n] = true;
            LateralBud[n] = bud;
            Suppressed[n] = suppressed;
            Spacer[n] = spacer;
            Weight[n] = weight;
            Phase[n] = phase;
            return n;
        }

        // Drops shed nodes, keeping the rest in order with their links renumbered.
        public void Compact(Span<int> remap)
        {
            var k = 0;
            for (var n = 0; n < Count; n++)
            {
                remap[n] = Alive[n] ? k++ : -1;
            }

            for (var n = 0; n < Count; n++)
            {
                var to = remap[n];
                if (to < 0)
                {
                    continue;
                }

                Position[to] = Position[n];
                Direction[to] = Direction[n];
                BudDirection[to] = BudDirection[n];
                Parent[to] = Parent[n] < 0 ? -1 : remap[Parent[n]];
                Main[to] = Main[n] < 0 ? -1 : remap[Main[n]];
                Lateral[to] = Lateral[n] < 0 ? -1 : remap[Lateral[n]];
                Order[to] = Order[n];
                Step[to] = Step[n];
                Cell[to] = Cell[n];
                Internodes[to] = Internodes[n];
                Weight[to] = Weight[n];
                Alive[to] = true;
                LateralBud[to] = LateralBud[n];
                Suppressed[to] = Suppressed[n];
                Spacer[to] = Spacer[n];
                Q[to] = Q[n];
                Qm[to] = Qm[n];
                Ql[to] = Ql[n];
                Phase[to] = Phase[n];
            }

            Count = k;
        }

        // A new axis's phase, from the Seed and the index its first node will take: any turn for the trunk; for a limb
        // or twig, whose turns count from the horizontal, a half turn or none, tilted by up to RankTilt either way, so
        // two ranks lie in a sloping plane rather than in flat layers that would shade everything below them.
        public readonly float NewPhase(bool lateral)
        {
            var unit = TreeMaths.Unit(_phases.At((ulong)Count));
            return lateral ? (unit < 0.5f ? 0 : MathF.PI) + (RankTilt * ((4 * (unit % 0.5f)) - 1)) : (float)(2 * Math.PI) * unit;
        }
    }

    // Shadow by cell in fixed point, the crown envelope as cells with no light, and a stand's shade by layer.
    private readonly ref struct ShadowGrid
    {
        public readonly int X;
        public readonly int Y;
        public readonly int Z;
        private readonly Span<int> _shadow;
        private readonly Span<bool> _outside;
        private readonly Vector3 _origin;
        private readonly float _cell;
        private readonly int _depth;
        private readonly Span<int> _cast;

        // A neighbour's shadow, in a = 1 units, as a share of full light.
        private readonly float _leafShade;
        private readonly float _standShade;

        // How much of a stand's shade reaches each column of cells along x: all of it inside a stand, and at an edge
        // all on the forest's side (−X), none on the open side, half over the trunk.
        private readonly Span<float> _side;

        public ShadowGrid(GenScratch scratch, scoped in TreeRecipe recipe, Seed shape)
        {
            var height = recipe.Height;
            var crownBase = recipe.CrownBase * height;
            var radiusX = recipe.CrownRadius * height * (1 + (0.1f * TreeMaths.Signed(shape, 0)));
            var radiusZ = recipe.CrownRadius * height * (1 + (0.1f * TreeMaths.Signed(shape, 1)));
            var step = StepOf(recipe);
            var reach = Math.Max(radiusX, radiusZ) + (2 * step);
            _cell = Math.Max(step, Math.Max(2 * reach, height + (2 * step)) / (MaxCellsPerAxis - 1));
            _origin = new Vector3(-reach, -_cell, -reach);
            X = Z = Math.Min(MaxCellsPerAxis, (int)(2 * reach / _cell) + 1);
            Y = Math.Min(MaxCellsPerAxis, (int)((height + (2 * _cell)) / _cell) + 1);
            _shadow = scratch.Take<int>(X * Y * Z);
            _outside = scratch.Take<bool>(X * Y * Z);
            _depth = ShadowDepth;
            _leafShade = recipe.LeafShade / FullLight;
            _standShade = (recipe.StandShade > 0 ? recipe.StandShade : recipe.LeafShade) / FullLight;
            _cast = scratch.Take<int>(ShadowDepth + 1);
            _side = scratch.Take<float>(X);
            for (var x = 0; x < X; x++)
            {
                var at = _origin.X + ((x + 0.5f) * _cell);
                _side[x] = recipe.Light == TreeLight.Edge ? Math.Clamp(0.5f - (at / Math.Max(radiusX, radiusZ)), 0, 1) : 1;
            }

            var shadow = (double)Unit;
            for (var q = 0; q <= ShadowDepth; q++)
            {
                _cast[q] = (int)(shadow + 0.5);
                shadow /= ShadowBase;
            }

            // The envelope: an ellipsoid from the crown base to the top, its lower half widened to a cylinder down to the
            // ground, so an open-grown tree may keep limbs low; or a cone from the crown base, a cylinder below it.
            // Outside it, a bud gets no light. Its top clears the height by two cells, so the leader is not dark on its
            // way there.
            var centreY = crownBase + (0.5f * (height - crownBase));
            var halfY = height + (2 * _cell) - centreY;
            var apex = height + (2 * _cell);
            var conical = recipe.Crown == TreeCrown.Conical;

            // The cone keeps a cell and a half of radius at its tip, so the leader's column stays lit to the top
            // wherever the grid's cells fall about it.
            var coneTip = 1.5f * _cell / Math.Max(radiusX, radiusZ);
            for (var z = 0; z < Z; z++)
            {
                for (var y = 0; y < Y; y++)
                {
                    for (var x = 0; x < X; x++)
                    {
                        var c = Centre(x, y, z);
                        var (ex, ez) = (c.X / radiusX, c.Z / radiusZ);
                        var ey = c.Y > centreY ? (c.Y - centreY) / halfY : 0;
                        var down = Math.Clamp((apex - c.Y) / (apex - crownBase), 0, 1);
                        var half = Math.Max(1 - (2 * down), 0);
                        var cone = Math.Max(down * (1 + (recipe.Shoulder * half * half)), coneTip);
                        _outside[Index(x, y, z)] = c.Y < 0 || (conical
                            ? (ex * ex) + (ez * ez) > cone * cone
                            : (ex * ex) + (ey * ey) + (ez * ez) > 1);
                    }
                }
            }
        }

        public int CellOf(Vector3 p)
        {
            var x = (int)MathF.Floor((p.X - _origin.X) / _cell);
            var y = (int)MathF.Floor((p.Y - _origin.Y) / _cell);
            var z = (int)MathF.Floor((p.Z - _origin.Z) / _cell);
            return Index(Math.Clamp(x, 0, X - 1), Math.Clamp(y, 0, Y - 1), Math.Clamp(z, 0, Z - 1));
        }

        // Adds (positive weight) or lifts (negative) a node's shadow pyramid: a at its own cell, a · b^−q on each
        // layer q below, times its internode's weight over a full step's; lifting takes exactly what adding gave.
        public void Cast(int cell, int weight)
        {
            var x0 = cell % X;
            var y0 = cell / X % Y;
            var z0 = cell / (X * Y);
            for (var q = 0; q <= _depth && y0 - q >= 0; q++)
            {
                var add = weight * _cast[q] / FullWeight;
                for (var z = Math.Max(z0 - q, 0); z <= Math.Min(z0 + q, Z - 1); z++)
                {
                    for (var x = Math.Max(x0 - q, 0); x <= Math.Min(x0 + q, X - 1); x++)
                    {
                        _shadow[Index(x, y0 - q, z)] += add;
                    }
                }
            }
        }

        // A bud's light, 0 to 1: full light less the shadow others cast on its cell and the stand's shade.
        public float Light(int cell, int weight, ReadOnlySpan<float> layerShade)
        {
            if (cell < 0 || _outside[cell])
            {
                return 0;
            }

            var others = (_shadow[cell] - (weight * _cast[0] / FullWeight)) / (float)Unit;
            return Math.Max(0, 1 - (others * _leafShade) - (layerShade[cell / X % Y] * _side[cell % X]));
        }

        // The direction to the neighbouring cell in the bud's half-space with the least shadow, the most aligned on a tie.
        public Vector3 Optimal(Vector3 p, Vector3 direction, ReadOnlySpan<float> layerShade)
        {
            var cell = CellOf(p);
            var (x0, y0, z0) = (cell % X, cell / X % Y, cell / (X * Y));
            var best = Vector3.Zero;
            var (bestShade, bestAlign) = (float.MaxValue, float.MinValue);
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var (x, y, z) = (x0 + dx, y0 + dy, z0 + dz);
                        if ((dx | dy | dz) == 0 || x < 0 || y < 0 || z < 0 || x >= X || y >= Y || z >= Z)
                        {
                            continue;
                        }

                        var to = Neighbours[((dz + 1) * 9) + ((dy + 1) * 3) + dx + 1];
                        var align = TreeMaths.Dot(to, direction);
                        var c = Index(x, y, z);
                        if (align < 0 || _outside[c])
                        {
                            continue;
                        }

                        var shade = (_shadow[c] / (float)Unit * _leafShade) + (layerShade[y] * _side[x]);
                        if (shade < bestShade || (shade == bestShade && align > bestAlign))
                        {
                            (best, bestShade, bestAlign) = (to, shade, align);
                        }
                    }
                }
            }

            return best;
        }

        // A stand's shade by layer, from the layer's top so the tallest shoot's own layer is lit: neighbours as tall
        // as the tree leave e^(−K · StandShade · depth / height) of the light.
        public void StandShade(Span<float> layerShade, float stand, float top)
        {
            for (var y = 0; y < Y; y++)
            {
                var depth = top - (_origin.Y + ((y + 1) * _cell));
                layerShade[y] = stand > 0 && depth > 0 && top > 0
                    ? stand * (float)(1 - DetMath.Exp(-StandExtinction * _standShade * FullLight * depth / top))
                    : 0;
            }
        }

        private Vector3 Centre(int x, int y, int z) => new(_origin.X + ((x + 0.5f) * _cell), _origin.Y + ((y + 0.5f) * _cell), _origin.Z + ((z + 0.5f) * _cell));

        private int Index(int x, int y, int z) => (((z * Y) + y) * X) + x;
    }
}
