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
/// stand's shade (<see cref="TreeRecipe.StandShade"/>) enter as light, not as rules, so the crown's form, its interior
/// thinning and a stand-grown tree's clear bole come from the same competition (docs/research/nature-self-organising-growth.md).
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

    // Golden-angle divergence between successive lateral buds on an axis, in radians.
    private const double Divergence = 2.399963229728653;

    // A stand's leaf area times the extinction coefficient: light under neighbours of the same height falls as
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
        tree.Add(Vector3.Zero, up, -1, order: 0, step: 0, phase: tree.NewPhase(), budDirection: up, suppressed: true);
        grid.Cast(tree.Cell[0] = grid.CellOf(Vector3.Zero), +1);

        var top = 0f;
        var light = scratch.Take<float>(MaxNodes);
        var budResource = scratch.Take<float>(MaxNodes);
        var lateralResource = scratch.Take<float>(MaxNodes);
        var inflow = scratch.Take<float>(MaxNodes);
        var layerShade = scratch.Take<float>(grid.Y);
        var remap = scratch.Take<int>(MaxNodes);
        var full = false;
        for (var cycle = 0; cycle < MaxCycles && !full && top < recipe.Height; cycle++)
        {
            grid.StandShade(layerShade, recipe.StandShade, top);
            Settle(ref tree, grid, light, layerShade, recipe.ShedThreshold, MaxSettle);

            // Shed nodes are dropped once they crowd the arrays, keeping the order, so children still follow parents.
            if (tree.Count > MaxNodes - (MaxNodes / 4))
            {
                tree.Compact(remap);
            }

            // Resource flows up from the base and splits at each node by apical control.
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

                var (qm, ql) = (tree.Qm[n], tree.Ql[n]);
                var weight = (growth.Lambda * qm) + ((1 - growth.Lambda) * ql);
                if (weight <= 0)
                {
                    continue;
                }

                var vm = inflow[n] * growth.Lambda * qm / weight;
                var vl = inflow[n] - vm;
                if (tree.Main[n] >= 0)
                {
                    inflow[tree.Main[n]] = vm;
                }
                else
                {
                    budResource[n] = vm;
                }

                if (tree.Lateral[n] >= 0)
                {
                    inflow[tree.Lateral[n]] = vl;
                }
                else
                {
                    lateralResource[n] = vl;
                }
            }

            // Buds grow in node order: each node's terminal bud, then its lateral bud.
            var age = Math.Clamp(top / recipe.Height, 0, 1);
            for (var n = 0; n < count && !full; n++)
            {
                if (!tree.Alive[n])
                {
                    continue;
                }

                if (tree.Main[n] < 0 && budResource[n] >= 1)
                {
                    GrowShoot(ref tree, grid, growth, n, tree.Direction[n], tree.Order[n], tree.Step[n], lateral: false, budResource[n], age, layerShade, ref full);
                }

                if (tree.LateralBud[n] && !tree.Suppressed[n] && lateralResource[n] >= 1)
                {
                    GrowShoot(ref tree, grid, growth, n, tree.BudDirection[n], tree.Order[n] + 1, 0, lateral: true, lateralResource[n], age, layerShade, ref full);
                }
            }

            // The new internodes cast their shadow once the cycle's growth is done, so no bud sees another's this cycle.
            for (var n = count; n < tree.Count; n++)
            {
                grid.Cast(tree.Cell[n] = grid.CellOf(tree.Position[n]), +1);
                top = Math.Max(top, tree.Position[n].Y);
            }
        }

        // The last shoots get their light, and shaded branches go until none is left under the threshold, so every
        // surviving limb is over it; each pass sheds at least one node, so this ends.
        grid.StandShade(layerShade, recipe.StandShade, top);
        Settle(ref tree, grid, light, layerShade, recipe.ShedThreshold, int.MaxValue);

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
    private static void Settle(ref Tree tree, scoped in ShadowGrid grid, Span<float> light, ReadOnlySpan<float> layerShade, float threshold, int passes)
    {
        for (var pass = 0; ; pass++)
        {
            var count = tree.Count;
            for (var n = 0; n < count; n++)
            {
                light[n] = tree.Alive[n] ? grid.Light(tree.Cell[n], layerShade) : 0;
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
                tree.Internodes[n] = (n == 0 ? 0 : 1) + (main >= 0 ? tree.Internodes[main] : 0) + (lateral >= 0 ? tree.Internodes[lateral] : 0);
            }

            if (pass + 1 >= passes)
            {
                return;
            }

            // A lateral branch whose light per internode is under the threshold is shed whole.
            var shed = false;
            for (var n = 0; n < count; n++)
            {
                var lateral = tree.Lateral[n];
                if (tree.Alive[n] && lateral >= 0 && tree.Q[lateral] < threshold * tree.Internodes[lateral])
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
                    grid.Cast(tree.Cell[n], -1);
                    tree.Cell[n] = -1;
                }
            }
        }
    }

    // Grows up to MaxShoot internodes from node `from`'s bud.
    private static void GrowShoot(ref Tree tree, scoped in ShadowGrid grid, in Growth growth, int from, Vector3 direction, int order, int step, bool lateral, float resource, float age, ReadOnlySpan<float> layerShade, ref bool full)
    {
        // ⌊v⌋ internodes, each v / ⌊v⌋ steps long as in the paper, at most MaxShoot of them.
        var whole = (int)resource;
        var internodes = Math.Min(whole, MaxShoot);
        var length = growth.Step * resource / whole;
        var tip = from;
        var gravitropism = growth.Gravitropism + ((growth.LateGravitropism - growth.Gravitropism) * age);
        var phototropism = growth.Phototropism + ((growth.LatePhototropism - growth.Phototropism) * age);
        var phase = lateral ? tree.NewPhase() : tree.Phase[from];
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
            direction = TreeMaths.Normalize(d, direction);
            var position = TreeMaths.AddScaled(p, direction, length);
            step++;
            var bud = growth.LateralDirection(direction, step, phase);
            var node = tree.Add(position, direction, tip, order, step, phase, bud, position.Y < growth.CrownBase);
            if (tip == from)
            {
                if (lateral)
                {
                    tree.Lateral[from] = node;
                    tree.LateralBud[from] = false;
                }
                else
                {
                    tree.Main[from] = node;
                }
            }
            else
            {
                tree.Main[tip] = node;
            }

            tip = node;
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
    // lateral starts a limb, queued so parents come first. Shed nodes are skipped.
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
        skeleton.SetLight(0, tree.Q[0] / Math.Max(tree.Internodes[0], 1));
        var n0 = 0;
        while (true)
        {
            var limb = skeleton.LimbCount - 1;
            for (var n = n0; n >= 0; n = tree.Main[n])
            {
                skeleton.AddNode(TreeMaths.Scale(tree.Position[n], scale), radius[n] * radiusScale);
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
            skeleton.SetLight(started, tree.Q[n0] / tree.Internodes[n0]);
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
        public readonly float Gravitropism;
        public readonly float LateGravitropism;
        public readonly float CrownBase;
        private readonly float _cosAngle;
        private readonly float _sinAngle;

        public Growth(in TreeRecipe recipe)
        {
            Step = StepOf(recipe);
            Lambda = recipe.ApicalControl;
            Phototropism = recipe.Phototropism;
            LatePhototropism = recipe.LatePhototropism;
            Gravitropism = recipe.Gravitropism;
            LateGravitropism = recipe.LateGravitropism;
            CrownBase = recipe.CrownBase * recipe.Height;
            _cosAngle = (float)DetMath.Cos(recipe.BranchAngle);
            _sinAngle = (float)DetMath.Sin(recipe.BranchAngle);
        }

        // The lateral bud of an axis's step-th node: the branch angle off the axis, turned by the golden angle per node.
        public Vector3 LateralDirection(Vector3 axis, int step, float phase)
        {
            var u = TreeMaths.Perpendicular(axis);
            var w = TreeMaths.Cross(axis, u);
            var turn = phase + (step * Divergence);
            var around = TreeMaths.AddScaled(TreeMaths.Scale(u, (float)DetMath.Cos(turn)), w, (float)DetMath.Sin(turn));
            return TreeMaths.Normalize(TreeMaths.AddScaled(TreeMaths.Scale(axis, _cosAngle), around, _sinAngle), axis);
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
        public readonly Span<int> Internodes;
        public readonly Span<bool> Alive;
        public readonly Span<bool> LateralBud;
        public readonly Span<bool> Suppressed;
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
            Alive = scratch.Take<bool>(MaxNodes);
            LateralBud = scratch.Take<bool>(MaxNodes);
            Suppressed = scratch.Take<bool>(MaxNodes);
            Q = scratch.Take<float>(MaxNodes);
            Qm = scratch.Take<float>(MaxNodes);
            Ql = scratch.Take<float>(MaxNodes);
            Phase = scratch.Take<float>(MaxNodes);
        }

        public int Count { get; private set; }

        public int Add(Vector3 position, Vector3 direction, int parent, int order, int step, float phase, Vector3 budDirection, bool suppressed)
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
            LateralBud[n] = n > 0;
            Suppressed[n] = suppressed;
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
                Alive[to] = true;
                LateralBud[to] = LateralBud[n];
                Suppressed[to] = Suppressed[n];
                Q[to] = Q[n];
                Qm[to] = Qm[n];
                Ql[to] = Ql[n];
                Phase[to] = Phase[n];
            }

            Count = k;
        }

        // A new axis's phase, from the Seed and the index its first node will take.
        public readonly float NewPhase() => (float)(2 * Math.PI) * TreeMaths.Unit(_phases.At((ulong)Count));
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
            _cast = scratch.Take<int>(ShadowDepth + 1);
            var shadow = (double)Unit;
            for (var q = 0; q <= ShadowDepth; q++)
            {
                _cast[q] = (int)(shadow + 0.5);
                shadow /= ShadowBase;
            }

            // The envelope: an ellipsoid from the crown base to the top, its lower half widened to a cylinder down to the
            // ground, so an open-grown tree may keep limbs low; outside it, a bud gets no light.
            // Its top clears the height by two cells, so the leader is not dark on its way there.
            var centreY = crownBase + (0.5f * (height - crownBase));
            var halfY = height + (2 * _cell) - centreY;
            for (var z = 0; z < Z; z++)
            {
                for (var y = 0; y < Y; y++)
                {
                    for (var x = 0; x < X; x++)
                    {
                        var c = Centre(x, y, z);
                        var (ex, ez) = (c.X / radiusX, c.Z / radiusZ);
                        var ey = c.Y > centreY ? (c.Y - centreY) / halfY : 0;
                        _outside[Index(x, y, z)] = c.Y < 0 || (ex * ex) + (ey * ey) + (ez * ez) > 1;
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

        // Adds (+1) or lifts (−1) a node's shadow pyramid: a at its own cell, a · b^−q on each layer q below.
        public void Cast(int cell, int sign)
        {
            var x0 = cell % X;
            var y0 = cell / X % Y;
            var z0 = cell / (X * Y);
            for (var q = 0; q <= _depth && y0 - q >= 0; q++)
            {
                var add = sign * _cast[q];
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
        public float Light(int cell, ReadOnlySpan<float> layerShade)
        {
            if (cell < 0 || _outside[cell])
            {
                return 0;
            }

            var others = (_shadow[cell] - _cast[0]) / (float)Unit;
            return Math.Max(0, 1 - (others * _leafShade) - layerShade[cell / X % Y]);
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

                        var shade = (_shadow[c] / (float)Unit * _leafShade) + layerShade[y];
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
        // as the tree leave e^(−K · depth / height) of the light.
        public void StandShade(Span<float> layerShade, float stand, float top)
        {
            for (var y = 0; y < Y; y++)
            {
                var depth = top - (_origin.Y + ((y + 1) * _cell));
                layerShade[y] = stand > 0 && depth > 0 && top > 0
                    ? stand * (float)(1 - DetMath.Exp(-StandExtinction * depth / top))
                    : 0;
            }
        }

        private Vector3 Centre(int x, int y, int z) => new(_origin.X + ((x + 0.5f) * _cell), _origin.Y + ((y + 0.5f) * _cell), _origin.Z + ((z + 0.5f) * _cell));

        private int Index(int x, int y, int z) => (((z * Y) + y) * X) + x;
    }
}
