using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// Meshes a finished Tree Skeleton into Detail Levels by rule (four for a tree, two for a bush), never by simplifying: limb tubes with rotation-minimising
/// frames and tiling bark, and leaf cards merged so every level casts Level 0's silhouette.
/// </summary>
/// <remarks>
/// <para>
/// Each level gives its tubes a share of its budget and fills the rest with leaf cards, so it lands just under its
/// budget. Tubes take limbs thickest first while they fit, a limb only after its parent, with 8, 6, 4 and 3 sides and
/// one ring in every 1, 2, 3 and 4 nodes. Level 0's cards are placed along the leafy limbs; a coarser level merges
/// runs of them in Morton order, so each merged card stands for nearby leaves, at their mean centre with their mean
/// lever and size and the first one's phase.
/// </para>
/// <para>
/// A merged card keeps its members' summed shadow along X, Y and Z: its normal is that shadow vector and its area the
/// vector's length. Nearby leaves overlap, so summed shadows overstate what they cover; each coarser level therefore
/// rasterises itself and Level 0 on a 96² grid per axis and scales its cards' shadow along each axis until the
/// covered cells agree, in at most four corrections (docs/research/flora-generators.md, section 4).
/// </para>
/// <para>
/// Frames are carried along each limb by Wang et al.'s double reflection (2008), which needs only dot products, so
/// the bark does not twist. Bark <c>u</c> wraps a whole number of tiles around the limb and <c>v</c> runs in metres
/// over the tile height. Every vertex's <see cref="MeshFileVertex.Color"/> holds the Wind Word.
/// </para>
/// </remarks>
[Deterministic]
internal ref struct TreeMesher
{
    private const int CoverCells = 96;
    private const int Corrections = 4;
    private const float CloseEnough = 0.02f;

    // The lowest a self-organised tree's leaf card reaches, in metres above the ground.
    private const float CardFloor = 0.02f;

    // A leaf-cluster atlas's dense cell, which merged cards show.
    private const int DenseCell = 3;

    private readonly Span<SkeletonDraft.Node> _nodes;
    private readonly Span<SkeletonDraft.Limb> _limbs;
    private readonly Span<ulong> _thickestFirst;
    private readonly Span<bool> _included;
    private readonly Span<int> _rings;
    private readonly Span<Vector3> _starts;
    private readonly TreeRecipe _recipe;
    private readonly Vector3 _crownCentre;
    private readonly TreeRoots.Flare _flare;
    private readonly float _sink;
    private readonly int _firstRoot;
    private readonly int _trunkFrom;
    private bool _skirt;
    private int _flareSteps;
    private Span<Site> _sites;
    private Span<ulong> _siteOrder;
    private float _siteArea;
    private readonly Span<bool> _cover;
    private readonly Span<bool> _barkCover;
    private Vector3 _coverMin;
    private float _coverCell;

    private TreeMesher(scoped in SkeletonDraft skeleton, scoped in TreeRecipe recipe, GenScratch scratch)
    {
        _nodes = skeleton.Nodes;
        _limbs = skeleton.Limbs;
        _recipe = recipe;
        _crownCentre = new Vector3(0, (1 + recipe.CrownBase) * 0.5f * recipe.Height, 0);
        _thickestFirst = scratch.Take<ulong>(_limbs.Length);
        _included = scratch.Take<bool>(_limbs.Length);
        _rings = scratch.Take<int>(_limbs.Length);
        _starts = scratch.Take<Vector3>(_limbs.Length);
        _cover = scratch.Take<bool>(3 * CoverCells * CoverCells);
        _barkCover = scratch.Take<bool>(3 * CoverCells * CoverCells);
        _firstRoot = Math.Min(skeleton.FirstRoot, _limbs.Length);
        var trunk = _limbs[0];
        _flare = new TreeRoots.Flare(recipe.FlareStrength, skeleton.FlareTop, _nodes[trunk.First].Radius);
        _sink = recipe.RootDepth * recipe.TrunkRadius;

        // Under a flare, the trunk's own rings start a quarter of a segment above its top; its rings take the flare.
        if (_flare.On)
        {
            var gap = 0.25f * trunk.Length / (trunk.Count - 1);
            _trunkFrom = trunk.Count - 1;
            for (var k = 0; k < trunk.Count; k++)
            {
                if (_nodes[trunk.First + k].Distance > _flare.Top + gap)
                {
                    _trunkFrom = k;
                    break;
                }
            }
        }

        // Limbs by base radius, thickest first and in index order on a tie: radii are positive, so their bits order
        // as they do.
        for (var l = 0; l < _limbs.Length; l++)
        {
            var bits = (uint)BitConverter.SingleToInt32Bits(_nodes[_limbs[l].First].Radius);
            _thickestFirst[l] = ((ulong)~bits << 32) | (uint)l;
        }

        _thickestFirst.Sort();
    }

    // Bytes, so the compiler keeps them in the assembly's data instead of allocating an array per read.
    private static ReadOnlySpan<byte> Sides => [8, 6, 4, 3];

    private static ReadOnlySpan<byte> Strides => [1, 2, 3, 4];

    // Steps of the flare's profile by level: rings at (i / steps)² of its height for i = 0 to steps; 0 widens only the
    // ground ring.
    private static ReadOnlySpan<byte> FlareSteps => [4, 3, 2, 0];

    // Rings per root by level; a level without them keeps only the flare.
    private static ReadOnlySpan<byte> RootRings => [TreeRoots.NodesPerRoot, 4, 0, 0];

    /// <summary>A tree's four levels: each its own budget and style, handing over at half, a quarter and a seventh of the screen's height, then to the Impostor.</summary>
    public static void TreePlan(in DetailBudgets details, Span<MeshLevel> plan)
    {
        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            var share = level == 3 ? 0.4f : level == 0 ? 0.35f : 0.3f;
            var switchHeight = level switch
            {
                0 => 0.5f,
                1 => 0.25f,
                2 => 0.14f,
                _ => ImpostorRequest.DefaultSwitchScreenHeight,
            };
            plan[level] = new MeshLevel(details.Of(level), level, share, switchHeight);
        }
    }

    /// <summary>The most vertices and indices a first level of <paramref name="budget"/> triangles needs in a <see cref="MeshDraft"/>.</summary>
    public static (int Vertices, int Indices) DraftSize(int budget, bool lowPoly)
    {
        var indices = 3 * budget;
        return (lowPoly ? indices : (2 * budget) + 64, indices);
    }

    /// <summary>The wind word, RGBA8 unorm with R in the low byte: branch lever, phase, flutter and size.</summary>
    public static uint WindWord(float lever, float phase, float flutter, float size) =>
        Unorm8(lever) | (Unorm8(phase) << 8) | (Unorm8(flutter) << 16) | (Unorm8(size) << 24);

    /// <summary>
    /// Builds the levels of <paramref name="plan"/> into the same places of <paramref name="levels"/>, reusing one
    /// draft; the first is the finest, whose leaf sites the others merge. A tree passes the ground as
    /// <paramref name="floor"/>, so its levels are bounded, switched and baked by what shows above it. With
    /// <paramref name="caster"/>, it also returns the Caster Level (<see cref="MeshBundle.Caster"/>): the last level's
    /// tubes and cards, the cards opaque and shrunk until they cover what Level 0 covers, everything in the bark slot,
    /// which no alpha test cuts, and every wind word 0, so it casts still.
    /// </summary>
    /// <returns>The Caster Level, or null without <paramref name="caster"/>.</returns>
    public static DetailLevel? Build(
        in SkeletonDraft skeleton, in TreeRecipe recipe, GenScratch scratch, ReadOnlySpan<MeshLevel> plan, Span<DetailLevel> levels, in GenContext context, float floor = float.NegativeInfinity, bool caster = false)
    {
        var mesher = new TreeMesher(skeleton, recipe, scratch);
        var (vertices, indices) = DraftSize(plan[0].Budget, recipe.Details.LowPoly);
        var mesh = MeshDraft.Take(scratch, vertices, indices, maxParts: 2);
        Span<int> target = stackalloc int[3];
        Span<int> covered = stackalloc int[3];
        for (var level = 0; level < plan.Length; level++)
        {
            context.ThrowIfCancelled();
            var (budget, style) = (plan[level].Budget, plan[level].Style);
            var tubes = mesher.ChooseLimbs(style, plan[level].TubeShare, budget);
            var cards = Math.Max(0, (budget - tubes) / 2);
            mesh.Clear();
            mesh.StartPart(TreeGenerator.BarkSlot);
            mesher.AddTubes(ref mesh, style);
            if (level == 0)
            {
                mesher.PlaceLeaves(cards, scratch);
                mesher.FrameCoverage(mesh);
            }

            cards = Math.Min(cards, mesher._sites.Length);
            mesher.CoverBark(mesh);

            // Scale the merged cards' shadow along each axis until they cover what Level 0 covers.
            var gain = Vector3.One;
            if (level == 0)
            {
                mesher.CoverLeaves(cards, gain, target, solid: false);
            }
            else
            {
                gain = mesher.FitCover(cards, target, covered, solid: false);
            }

            mesh.StartPart(TreeGenerator.LeafSlot);
            for (var g = 0; g < cards; g++)
            {
                AddCard(ref mesh, mesher.Merge(g, cards, gain));
            }

            if (recipe.Details.LowPoly)
            {
                mesh.Unweld();
                mesh.Normals(NormalSmoothing.PerVertex);
                mesh.Tangents();
            }

            levels[level] = mesh.ToDetailLevel(error: 0, switchScreenHeight: plan[level].SwitchHeight, floor: floor);
        }

        if (!caster)
        {
            return null;
        }

        // The Caster Level: the last level's tubes and as many cards, each solid, so the fit shrinks them to the area
        // their cut-out leaves would cover.
        var last = plan[^1];
        var casterTubes = mesher.ChooseLimbs(last.Style, last.TubeShare, last.Budget);
        var casterCards = Math.Min(Math.Max(0, (last.Budget - casterTubes) / 2), mesher._sites.Length);
        mesh.Clear();
        mesh.StartPart(TreeGenerator.BarkSlot);
        mesher.AddTubes(ref mesh, last.Style);
        mesher.CoverBark(mesh);
        var casterGain = mesher.FitCover(casterCards, target, covered, solid: true);
        // Inside the levels' box, which MeshBundle.Create holds it to: a card that reaches out shrinks about its centre.
        var (boxMin, boxMax) = (levels[0].BoundsMin, levels[0].BoundsMax);
        for (var l = 1; l < levels.Length; l++)
        {
            (boxMin, boxMax) = (Vector3.Min(boxMin, levels[l].BoundsMin), Vector3.Max(boxMax, levels[l].BoundsMax));
        }

        for (var g = 0; g < casterCards; g++)
        {
            var card = mesher.Merge(g, casterCards, casterGain);
            for (var step = 0; step < 8 && !Inside(card, boxMin, boxMax); step++)
            {
                card = card with { Half = card.Half * 0.75f };
            }

            if (Inside(card, boxMin, boxMax))
            {
                AddCard(ref mesh, card);
            }
        }

        foreach (ref var vertex in mesh.Vertices)
        {
            vertex = vertex with { Color = 0 };
        }

        return mesh.ToDetailLevel(error: 0, switchScreenHeight: last.SwitchHeight, floor: floor);
    }

    private static bool Inside(in Card card, Vector3 min, Vector3 max)
    {
        var (a, b, c, d) = card.Corners();
        return Within(a, min, max) && Within(b, min, max) && Within(c, min, max) && Within(d, min, max);

        static bool Within(Vector3 p, Vector3 min, Vector3 max) => p.X >= min.X && p.Y >= min.Y && p.Z >= min.Z && p.X <= max.X && p.Y <= max.Y && p.Z <= max.Z;
    }

    // The gain along each axis that makes `cards` merged cards, with the level's tubes, cover what Level 0 covers
    // (target), corrected up to Corrections times; covered holds the last count.
    private readonly Vector3 FitCover(int cards, ReadOnlySpan<int> target, Span<int> covered, bool solid)
    {
        var gain = Vector3.One;
        CoverLeaves(cards, gain, covered, solid);
        for (var pass = 0; pass < Corrections; pass++)
        {
            var close = true;
            for (var axis = 0; axis < 3; axis++)
            {
                close &= Math.Abs(((target[axis] + 1f) / (covered[axis] + 1f)) - 1) < CloseEnough;
            }

            if (close)
            {
                break;
            }

            // Covered cells grow more slowly than area as cards overlap, so step a little past the ratio.
            for (var axis = 0; axis < 3; axis++)
            {
                var factor = Math.Clamp((float)DetMath.Pow((target[axis] + 1.0) / (covered[axis] + 1.0), 1.25), 0.5f, 2);
                gain = axis switch
                {
                    0 => gain with { X = Math.Clamp(gain.X * factor, 0.05f, 20) },
                    1 => gain with { Y = Math.Clamp(gain.Y * factor, 0.05f, 20) },
                    _ => gain with { Z = Math.Clamp(gain.Z * factor, 0.05f, 20) },
                };
            }

            CoverLeaves(cards, gain, covered, solid);
        }

        return gain;
    }

    // Picks the limbs a level draws and their rings; returns their triangles. The trunk always fits: it loses rings
    // until it does.
    private int ChooseLimbs(int level, float tubeShare, int budget)
    {
        var share = (int)(tubeShare * budget);
        var stride = Strides[level];
        _included.Clear();
        var trunk = _limbs[0];
        var trunkSides = SidesOf(level, 0);
        var detail = _recipe.Details.LowPoly ? Math.Min(level + 1, 3) : level;

        // The trunk: its tip and foot first, then the skirt below the ground, the flare's steps and its own rings.
        var rings = Math.Max(2, (share / (2 * trunkSides)) + 1);
        _skirt = _sink > 0 && rings >= 3;
        var below = _skirt ? 1 : 0;
        if (_flare.On)
        {
            _flareSteps = Math.Min(FlareSteps[detail], rings - 2 - below);
            _rings[0] = Math.Clamp(rings - below - (_flareSteps + 1), 1, RingsOf(trunk.Count - _trunkFrom, stride));
            rings = below + _flareSteps + 1 + _rings[0];
        }
        else
        {
            _rings[0] = Math.Min(RingsOf(trunk.Count, stride), rings - below);
            rings = below + _rings[0];
        }

        _included[0] = true;
        var used = (rings - 1) * trunkSides * 2;

        // The roots, while they fit, before any limb: they hold the tree to the ground.
        var rootSides = SidesOf(level, 1);
        for (var l = _firstRoot; l < _limbs.Length && RootRings[detail] >= 2; l++)
        {
            var root = Math.Min((int)RootRings[detail], _limbs[l].Count);
            var cost = (root - 1) * rootSides * 2;
            if (used + cost <= share)
            {
                _included[l] = true;
                _rings[l] = root;
                used += cost;
            }
        }

        foreach (var key in _thickestFirst)
        {
            var l = (int)(uint)key;
            var limb = _limbs[l];
            if (l == 0 || l >= _firstRoot || !_included[limb.Parent])
            {
                continue;
            }

            var limbRings = RingsOf(limb.Count, stride);
            var cost = (limbRings - 1) * SidesOf(level, limb.Order) * 2;
            if (used + cost <= share)
            {
                _included[l] = true;
                _rings[l] = limbRings;
                used += cost;
            }
        }

        return used;
    }

    private readonly int SidesOf(int level, int order)
    {
        var sides = Sides[_recipe.Details.LowPoly ? Math.Min(level + 1, 3) : level];
        return Math.Max(3, sides - (2 * Math.Min(order, 2)));
    }

    private static int RingsOf(int nodes, int stride) => Math.Min(nodes, Math.Max(2, ((nodes - 2 + stride) / stride) + 1));

    // The node index of a limb's ring, spread evenly from its base to its tip.
    private static int RingNode(int ring, int rings, int nodes) => ring >= rings ? -1 : ((ring * (nodes - 1)) + ((rings - 1) / 2)) / (rings - 1);

    // The same over the nodes from `from` on; a single ring is the tip's.
    private static int RingNode(int ring, int rings, int from, int nodes) =>
        ring >= rings ? -1 : rings == 1 ? nodes - 1 : from + RingNode(ring, rings, nodes - from);

    private readonly void AddTubes(ref MeshDraft mesh, int level)
    {
        Span<float> cos = stackalloc float[8];
        Span<float> sin = stackalloc float[8];
        for (var l = 0; l < _limbs.Length; l++)
        {
            if (!_included[l])
            {
                continue;
            }

            var limb = _limbs[l];
            var sides = l >= _firstRoot ? SidesOf(level, 1) : SidesOf(level, limb.Order);
            for (var j = 0; j < sides; j++)
            {
                var angle = 2 * Math.PI * j / sides;
                (cos[j], sin[j]) = ((float)DetMath.Cos(angle), (float)DetMath.Sin(angle));
            }

            if (l >= _firstRoot)
            {
                AddRoot(ref mesh, limb, _rings[l], cos[..sides], sin[..sides]);
                continue;
            }

            if (l == 0 && (_flare.On || _skirt))
            {
                _starts[0] = _nodes[limb.First].Position;
                AddTrunk(ref mesh, cos[..sides], sin[..sides]);
                continue;
            }

            var repeat = Math.Max(1, (int)((2 * MathF.PI * _nodes[limb.First].Radius / _recipe.BarkTileMetres) + 0.5f));
            var rings = _rings[l];
            _starts[l] = l == 0 ? _nodes[limb.First].Position : DrawnStart(limb);

            // Carry the frame along every node by double reflection, and lay a ring at each chosen node.
            var tangent = TangentAt(limb, 0);
            var reference = TreeMaths.Perpendicular(tangent);
            var ring = 0;
            for (var k = 0; k < limb.Count; k++)
            {
                if (k > 0)
                {
                    var next = TangentAt(limb, k);
                    reference = Transport(_nodes[limb.First + k - 1].Position, _nodes[limb.First + k].Position, tangent, next, reference);
                    tangent = next;
                }

                if (k != RingNode(ring, rings, limb.Count))
                {
                    continue;
                }

                var node = _nodes[limb.First + k];
                var side = TreeMaths.Cross(tangent, reference);
                var word = WindWord(node.Lever, limb.Phase, 0, limb.Size);
                var first = mesh.VertexCount;
                for (var j = 0; j <= sides; j++)
                {
                    var (c, s) = (cos[j % sides], sin[j % sides]);
                    var normal = new Vector3((c * reference.X) + (s * side.X), (c * reference.Y) + (s * side.Y), (c * reference.Z) + (s * side.Z));
                    var around = new Vector3((c * side.X) - (s * reference.X), (c * side.Y) - (s * reference.Y), (c * side.Z) - (s * reference.Z));
                    mesh.AddVertex(new MeshFileVertex
                    {
                        Position = TreeMaths.AddScaled(ring == 0 ? _starts[l] : node.Position, normal, node.Radius),
                        Normal = normal,
                        Tangent = new Vector4(around, 1),
                        TexCoord0 = new Vector2((float)repeat * j / sides, node.Distance / _recipe.BarkTileMetres),
                        Color = word,
                    });
                }

                if (ring > 0)
                {
                    var below = first - (sides + 1);
                    for (var j = 0; j < sides; j++)
                    {
                        mesh.AddTriangle(below + j, below + j + 1, first + j);
                        mesh.AddTriangle(below + j + 1, first + j + 1, first + j);
                    }
                }

                ring++;
            }
        }
    }

    // Where a limb's first ring goes: its first node lies on its parent's axis, but a level that skips the parent's nodes
    // draws a tube that cuts across their bends, so the ring moves by as much as the tube's axis passes that node. A node
    // the parent has a ring at moves only with that ring, so a level that keeps every node, as Level 0 does unless its budget
    // is tiny, stays as it is.
    private readonly Vector3 DrawnStart(in SkeletonDraft.Limb limb)
    {
        var start = _nodes[limb.First].Position;
        var parent = _limbs[limb.Parent];
        var at = limb.ParentNode - parent.First;
        var from = limb.Parent == 0 && _flare.On ? _trunkFrom : 0;
        var rings = _rings[limb.Parent];

        // Below the trunk's own rings, the flare's lie on the axis and it is thick and nearly straight. A trunk of one ring, at a
        // tiny budget, has no tube above the flare to follow but the one to its tip.
        if (at < from || rings < 2)
        {
            return start;
        }

        var ring = 0;
        while (RingNode(ring + 1, rings, from, parent.Count) < at)
        {
            ring++;
        }

        var (below, above) = (RingNode(ring, rings, from, parent.Count), RingNode(ring + 1, rings, from, parent.Count));
        if (above == at)
        {
            return start;
        }

        var a = below == 0 ? _starts[limb.Parent] : _nodes[parent.First + below].Position;
        var node = _nodes[parent.First + at].Position;
        if (below == at)
        {
            return TreeMaths.Add(start, TreeMaths.Sub(a, node));
        }

        var axis = TreeMaths.Sub(_nodes[parent.First + above].Position, a);
        var length2 = TreeMaths.Dot(axis, axis);
        var t = length2 > 0 ? Math.Clamp(TreeMaths.Dot(TreeMaths.Sub(node, a), axis) / length2, 0, 1) : 0;
        return TreeMaths.Add(start, TreeMaths.Sub(TreeMaths.AddScaled(a, axis, t), node));
    }

    // The trunk with its foot: the skirt below the ground and the flare's steps, each placed on the segment it falls in
    // with that segment's frame, then the trunk's own rings above the flare.
    private readonly void AddTrunk(ref MeshDraft mesh, scoped ReadOnlySpan<float> cos, scoped ReadOnlySpan<float> sin)
    {
        var limb = _limbs[0];
        Span<float> steps = stackalloc float[8];
        var count = 0;
        if (_skirt)
        {
            steps[count++] = -_sink;
        }

        for (var i = 0; _flare.On && i <= _flareSteps; i++)
        {
            var t = _flareSteps == 0 ? 0 : (float)i / _flareSteps;
            steps[count++] = t * t * _flare.Top;
        }

        var repeat = Math.Max(1, (int)((2 * MathF.PI * _nodes[limb.First].Radius / _recipe.BarkTileMetres) + 0.5f));
        var tangent = TangentAt(limb, 0);
        var reference = TreeMaths.Perpendicular(tangent);
        var (next, ring, laid) = (0, 0, 0);
        var from = _flare.On ? _trunkFrom : 0;
        for (var k = 0; k < limb.Count; k++)
        {
            if (k > 0)
            {
                var ahead = TangentAt(limb, k);
                reference = Transport(_nodes[limb.First + k - 1].Position, _nodes[limb.First + k].Position, tangent, ahead, reference);
                tangent = ahead;
            }

            var node = _nodes[limb.First + k];
            var after = _nodes[limb.First + Math.Min(k + 1, limb.Count - 1)];
            var span = after.Distance - node.Distance;
            while (next < count && (steps[next] < after.Distance || k == limb.Count - 1))
            {
                var d = steps[next++];
                var t = span > 0 ? (d - node.Distance) / span : 0;
                var radius = node.Radius + ((after.Radius - node.Radius) * Math.Max(t, 0));
                var centre = TreeMaths.Lerp(node.Position, after.Position, t);
                AddRing(ref mesh, centre, tangent, reference, radius * _flare.Scale(d), radius * _flare.ScaleSlope(d), _flare.Arc(d), repeat, node.Lever, limb, cos, sin, ref laid);
            }

            if (k == RingNode(ring, _rings[0], from, limb.Count))
            {
                AddRing(ref mesh, node.Position, tangent, reference, node.Radius, 0, _flare.Arc(node.Distance), repeat, node.Lever, limb, cos, sin, ref laid);
                ring++;
            }
        }
    }

    // One ring of a round tube, joined to the ring before it; `slope` tilts its normals where the radius changes.
    private readonly void AddRing(
        ref MeshDraft mesh, Vector3 centre, Vector3 tangent, Vector3 reference, float radius, float slope, float along, int repeat, float lever,
        in SkeletonDraft.Limb limb, scoped ReadOnlySpan<float> cos, scoped ReadOnlySpan<float> sin, ref int laid)
    {
        var sides = cos.Length;
        var side = TreeMaths.Cross(tangent, reference);
        var word = WindWord(lever, limb.Phase, 0, limb.Size);
        var first = mesh.VertexCount;
        for (var j = 0; j <= sides; j++)
        {
            var (c, s) = (cos[j % sides], sin[j % sides]);
            var radial = new Vector3((c * reference.X) + (s * side.X), (c * reference.Y) + (s * side.Y), (c * reference.Z) + (s * side.Z));
            var around = new Vector3((c * side.X) - (s * reference.X), (c * side.Y) - (s * reference.Y), (c * side.Z) - (s * reference.Z));
            mesh.AddVertex(new MeshFileVertex
            {
                Position = TreeMaths.AddScaled(centre, radial, radius),
                Normal = slope == 0 ? radial : TreeMaths.Normalize(TreeMaths.AddScaled(radial, tangent, -slope), radial),
                Tangent = new Vector4(around, 1),
                TexCoord0 = new Vector2((float)repeat * j / sides, along / _recipe.BarkTileMetres),
                Color = word,
            });
        }

        if (laid++ > 0)
        {
            var below = first - (sides + 1);
            for (var j = 0; j < sides; j++)
            {
                mesh.AddTriangle(below + j, below + j + 1, first + j);
                mesh.AddTriangle(below + j + 1, first + j + 1, first + j);
            }
        }
    }

    // A root: elliptical rings in its vertical plane, taller than wide for a buttress. Near the trunk its normals turn
    // towards the flare's, so the two shade alike where the root leaves it (SpeedTree welds a branch's normals so).
    private readonly void AddRoot(ref MeshDraft mesh, in SkeletonDraft.Limb limb, int rings, scoped ReadOnlySpan<float> cos, scoped ReadOnlySpan<float> sin)
    {
        var sides = cos.Length;
        var repeat = Math.Max(1, (int)((2 * MathF.PI * _nodes[limb.First].Radius / _recipe.BarkTileMetres) + 0.5f));
        var axis = _nodes[_limbs[0].First].Position;
        for (var ring = 0; ring < rings; ring++)
        {
            var k = RingNode(ring, rings, limb.Count);
            var node = _nodes[limb.First + k];
            var tangent = TangentAt(limb, k);
            var up = TreeMaths.Normalize(TreeMaths.AddScaled(Vector3.UnitY, tangent, -tangent.Y), TreeMaths.Perpendicular(tangent));
            var side = TreeMaths.Cross(tangent, up);
            var (tall, wide) = (node.Radius * TreeRoots.TallAt(limb.Tall, node.Distance / limb.Length), node.Radius);
            var word = WindWord(node.Lever, limb.Phase, 0, limb.Size);
            var first = mesh.VertexCount;
            for (var j = 0; j <= sides; j++)
            {
                var (c, s) = (cos[j % sides], sin[j % sides]);
                var position = TreeMaths.AddScaled(TreeMaths.AddScaled(node.Position, up, c * tall), side, s * wide);
                var normal = TreeMaths.Normalize(TreeMaths.AddScaled(TreeMaths.Scale(up, c * wide), side, s * tall), up);
                var around = TreeMaths.Normalize(TreeMaths.AddScaled(TreeMaths.Scale(up, -s * tall), side, c * wide), side);

                // Weld: within a radius and a half of the flared trunk's surface, lean on its normal.
                var (dx, dz) = (position.X - axis.X, position.Z - axis.Z);
                var reach = MathF.Sqrt((dx * dx) + (dz * dz));
                var weld = Math.Clamp(1 - ((reach - (_flare.Foot * _flare.Scale(position.Y))) / (1.5f * wide)), 0, 1);
                if (weld > 0 && reach > 1e-6f)
                {
                    var trunk = TreeMaths.Normalize(new Vector3(dx / reach, -_flare.Foot * _flare.ScaleSlope(position.Y), dz / reach), normal);
                    normal = TreeMaths.Normalize(TreeMaths.Lerp(normal, trunk, weld), normal);
                    around = TreeMaths.Normalize(TreeMaths.AddScaled(around, normal, -TreeMaths.Dot(around, normal)), TreeMaths.Perpendicular(normal));
                }

                mesh.AddVertex(new MeshFileVertex
                {
                    Position = position,
                    Normal = normal,
                    Tangent = new Vector4(around, 1),
                    TexCoord0 = new Vector2((float)repeat * j / sides, node.Distance / _recipe.BarkTileMetres),
                    Color = word,
                });
            }

            if (ring > 0)
            {
                var below = first - (sides + 1);
                for (var j = 0; j < sides; j++)
                {
                    mesh.AddTriangle(below + j, below + j + 1, first + j);
                    mesh.AddTriangle(below + j + 1, first + j + 1, first + j);
                }
            }
        }
    }

    private readonly Vector3 TangentAt(in SkeletonDraft.Limb limb, int k)
    {
        var before = _nodes[limb.First + Math.Max(k - 1, 0)].Position;
        var after = _nodes[limb.First + Math.Min(k + 1, limb.Count - 1)].Position;
        return TreeMaths.Normalize(TreeMaths.Sub(after, before), Vector3.UnitY);
    }

    // Wang, Jüttler, Zheng and Liu (2008), "Computation of rotation minimizing frames", the double reflection method.
    private static Vector3 Transport(Vector3 from, Vector3 to, Vector3 tangent, Vector3 next, Vector3 reference)
    {
        var v1 = TreeMaths.Sub(to, from);
        var c1 = TreeMaths.Dot(v1, v1);
        if (c1 < 1e-12f)
        {
            return reference;
        }

        var r = TreeMaths.AddScaled(reference, v1, -2 / c1 * TreeMaths.Dot(v1, reference));
        var t = TreeMaths.AddScaled(tangent, v1, -2 / c1 * TreeMaths.Dot(v1, tangent));
        var v2 = TreeMaths.Sub(next, t);
        var c2 = TreeMaths.Dot(v2, v2);
        if (c2 >= 1e-12f)
        {
            r = TreeMaths.AddScaled(r, v2, -2 / c2 * TreeMaths.Dot(v2, r));
        }

        // Keep it a unit vector at right angles to the tangent despite rounding.
        return TreeMaths.Normalize(TreeMaths.AddScaled(r, next, -TreeMaths.Dot(r, next)), TreeMaths.Perpendicular(next));
    }

    // Level 0's cards: spread evenly along the leafy limbs, weighted by each limb's light up to full sky (1 unless the
    // growth models light, so a self-organised crown's shaded twigs carry fewer), each facing out of the crown, with its
    // wind from the skeleton. Their leaves' total area is the leaf area index over the crown's ground area. A leaf-cluster card is
    // LeafCluster across and carries its atlas's coverage (TreeRecipe.LeafClusterFootprint) of that in leaves, and there
    // are as many as that area needs, up to the budget's `count`; single leaves fill the budget, each card one leaf.
    // None stands in the trunk's bark (Clear): the leaves a limb's base would carry go to the rest of the crown.
    private void PlaceLeaves(int count, GenScratch scratch)
    {
        var crownRadius = _recipe.CrownRadius * _recipe.Height;
        var leafArea = _recipe.LeafAreaIndex * MathF.PI * crownRadius * crownRadius;
        var leafCluster = _recipe.LeafCluster;
        if (leafCluster > 0 && count > 0)
        {
            count = (int)Math.Clamp(MathF.Ceiling(leafArea / (_recipe.LeafClusterFootprint.Coverage * leafCluster * leafCluster)), 1, count);
        }

        _sites = scratch.Take<Site>(count);
        _siteOrder = scratch.Take<ulong>(count);
        if (count == 0)
        {
            return;
        }

        if (count >= 1 << 21)
        {
            throw new InvalidOperationException($"A tree holds at most {(1 << 21) - 1} leaf cards; its Level 0 budget asks for {count}.");
        }

        _siteArea = leafArea / ((leafCluster > 0 ? _recipe.LeafClusterFootprint.Coverage : 1) * count);
        var side = MathF.Sqrt(_siteArea);
        var tipRadius = float.MaxValue;
        foreach (var node in _nodes[..(_firstRoot < _limbs.Length ? _limbs[_firstRoot].First : _nodes.Length)])
        {
            tipRadius = Math.Min(tipRadius, node.Radius);
        }

        var (offset, thickest) = TrunkReach();
        var total = 0f;
        foreach (var limb in _limbs)
        {
            for (var k = 1; k < limb.Count; k++)
            {
                total += Leafy(limb, k, tipRadius)
                    ? (_nodes[limb.First + k].Distance - _nodes[limb.First + k - 1].Distance) * Needled(limb, k) * Share(Clear(limb, k, side, offset, thickest))
                    : 0;
            }
        }

        // Without leafy limbs, the trunk carries the leaves.
        var trunkOnly = total <= 0;
        if (trunkOnly)
        {
            total = _limbs[0].Length;
        }

        var seeds = _recipe.Seed.Derive("leaves");
        var (j, walked) = (0, 0f);
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var l = 0; l < _limbs.Length && j < count; l++)
        {
            var limb = _limbs[l];
            for (var k = 1; k < limb.Count && j < count; k++)
            {
                if (!(trunkOnly ? l == 0 : Leafy(limb, k, tipRadius)))
                {
                    continue;
                }

                var a = _nodes[limb.First + k - 1];
                var b = _nodes[limb.First + k];
                var clear = trunkOnly ? (0, 1) : Clear(limb, k, side, offset, thickest);
                var length = (b.Distance - a.Distance) * (trunkOnly ? 1 : Needled(limb, k) * Share(clear));
                while (j < count)
                {
                    // Sites sit at even steps of leafy length, jittered within their step; the last segment takes any
                    // left over by rounding.
                    var s = seeds.At((ulong)j);
                    var at = ((j + 0.5f + (0.4f * TreeMaths.Signed(s, 0))) / count * total) - walked;
                    if (at > length && walked + length < total)
                    {
                        break;
                    }

                    var t = length > 0 ? clear.From + (Share(clear) * Math.Clamp(at / length, 0, 1)) : clear.To;
                    var root = TreeMaths.Lerp(a.Position, b.Position, t);
                    var axis = TreeMaths.Normalize(TreeMaths.Sub(b.Position, a.Position), Vector3.UnitY);
                    var outward = TreeMaths.Normalize(TreeMaths.Sub(root, _crownCentre), Vector3.UnitY);
                    var turn = s.Derive("turn");
                    var jitter = new Vector3(TreeMaths.Signed(turn, 0), TreeMaths.Signed(turn, 1), TreeMaths.Signed(turn, 2));
                    var normal = TreeMaths.Normalize(TreeMaths.AddScaled(TreeMaths.AddScaled(new Vector3(0, 0.3f, 0), outward, 0.7f), jitter, 0.6f), outward);
                    var up = TreeMaths.AddScaled(TreeMaths.AddScaled(axis, outward, 0.5f), jitter, -0.5f);
                    up = TreeMaths.Normalize(TreeMaths.AddScaled(up, normal, -TreeMaths.Dot(up, normal)), TreeMaths.Perpendicular(normal));
                    var centre = TreeMaths.AddScaled(root, up, 0.5f * side);
                    _sites[j++] = new Site
                    {
                        Centre = centre,
                        Normal = normal,
                        Up = up,
                        Lever = a.Lever + ((b.Lever - a.Lever) * t),
                        Phase = limb.Phase,
                        Size = limb.Size,
                        Cell = leafCluster > 0 ? Math.Min((int)(TreeMaths.Unit(s.Derive("cell")) * 3), 2) : (int)(TreeMaths.Unit(s.Derive("cell")) * 4) & 3,
                    };
                    (min, max) = (Vector3.Min(min, centre), Vector3.Max(max, centre));
                }

                walked += length;
            }
        }

        // Morton order of the centres, so a run of sites is a group of nearby leaves.
        var extent = TreeMaths.Sub(max, min);
        var scale = 1023 / Math.Max(extent.X, Math.Max(extent.Y, Math.Max(extent.Z, 1e-6f)));
        for (var i = 0; i < count; i++)
        {
            var p = TreeMaths.Scale(TreeMaths.Sub(_sites[i].Centre, min), scale);
            _siteOrder[i] = (Morton((uint)p.X, (uint)p.Y, (uint)p.Z) << 21) | (uint)i;
        }

        _siteOrder.Sort();
    }

    // The share of its leafy length that node k's segment carries leaves for: the limb's light, up to full sky, and all of
    // it in the top a Recipe keeps, whose young limbs hold their needles in each other's shade.
    private readonly float Needled(in SkeletonDraft.Limb limb, int k) =>
        _recipe.KeptTop > 0 && _nodes[limb.First + k].Position.Y > _recipe.Height * (1 - _recipe.KeptTop) ? 1 : Math.Min(limb.Light, 1);

    // The part of node k's segment, as shares of it, whose leaves stand clear of the trunk: a limb starts on the trunk's axis,
    // so its base runs through the wood, and a card rooted there lies flat against the bark, where a spruce's needle spray
    // reads as one huge leaf. A card stands clear half its side out of the bark, or the trunk's radius where that is less, so a
    // leader's short limbs keep their needles. A single leaf is small enough to grow anywhere, so a bush's stay. TrunkReach's
    // numbers pass most segments by.
    private readonly (float From, float To) Clear(in SkeletonDraft.Limb limb, int k, float side, float offset, float thickest)
    {
        var (from, to) = (_nodes[limb.First + k - 1].Position, _nodes[limb.First + k].Position);
        var reach = offset + thickest + Math.Min(0.5f * side, thickest);
        if (limb.Parent < 0 || _recipe.LeafCluster <= 0 || (from.X * from.X) + (from.Z * from.Z) >= reach * reach)
        {
            return (0, 1);
        }

        var (a, b) = (ClearOfTrunk(from, side), ClearOfTrunk(to, side));
        return (a, b) switch
        {
            ( >= 0, >= 0) => (0, 1),
            ( < 0, > 0) => (-a / (b - a), 1),
            ( > 0, < 0) => (0, a / (a - b)),
            _ => (1, 1),
        };
    }

    private static float Share((float From, float To) part) => part.To - part.From;

    // How far a point is past where a card of this side stands clear of the trunk, in metres, under 0 before it: from the
    // trunk's segment at its height, or from its nearest end above or below it.
    private readonly float ClearOfTrunk(Vector3 point, float side)
    {
        var trunk = _limbs[0];
        var k = 1;
        while (k < trunk.Count - 1 && _nodes[trunk.First + k].Position.Y < point.Y)
        {
            k++;
        }

        var (below, above) = (_nodes[trunk.First + k - 1], _nodes[trunk.First + k]);
        var rise = above.Position.Y - below.Position.Y;
        var t = rise > 0 ? Math.Clamp((point.Y - below.Position.Y) / rise, 0, 1) : 0;
        var radius = below.Radius + ((above.Radius - below.Radius) * t);
        return TreeMaths.Length(TreeMaths.Sub(point, TreeMaths.Lerp(below.Position, above.Position, t))) - radius - Math.Min(0.5f * side, radius);
    }

    // The farthest the trunk's axis strays sideways from its foot, and its largest radius, in metres.
    private readonly (float Offset, float Thickest) TrunkReach()
    {
        var trunk = _limbs[0];
        var (offset, thickest) = (0f, 0f);
        foreach (var node in _nodes[trunk.First..(trunk.First + trunk.Count)])
        {
            offset = Math.Max(offset, (node.Position.X * node.Position.X) + (node.Position.Z * node.Position.Z));
            thickest = Math.Max(thickest, node.Radius);
        }

        return (MathF.Sqrt(offset), thickest);
    }

    // Weber–Penn trees carry needles on their twigs and the outer 80% of their limbs; space-colonised trees on limbs
    // up to LeafLimbRadius times the finest twig's radius, where a limb holds no more than about that to the pipe
    // exponent's power of tips: 10 reaches into the crown, 4 keeps the leaves at the tips. A self-organised leader's
    // top fifth is leafy by the same rule, as a spruce's is to its tip; roots never are.
    private readonly bool Leafy(in SkeletonDraft.Limb limb, int k, float tipRadius) => _recipe.Growth switch
    {
        TreeGrowth.WeberPenn => limb.Order >= 2 || (limb.Order == 1 && _nodes[limb.First + k].Distance >= 0.2f * limb.Length),
        TreeGrowth.SelfOrganising => (limb.Order >= 1 || (limb.Parent < 0 && _nodes[limb.First + k].Distance >= 0.8f * limb.Length))
            && _nodes[limb.First + k].Radius <= _recipe.LeafLimbRadius * tipRadius,
        _ => limb.Order >= 1 && _nodes[limb.First + k].Radius <= _recipe.LeafLimbRadius * tipRadius,
    };

    // Card g of a level of `cards`: the run of Level 0's sites it stands for, merged. It casts the members' summed
    // shadow along each axis times the gain. A merged leaf-cluster card shows the atlas's dense cell where its members stand,
    // which leaves reach inside the crown; a single-leaf card shows its first member's leaf and moves into the crown by
    // as much as it grew, as its members sit on the crown's surface.
    private readonly Card Merge(int g, int cards, Vector3 gain)
    {
        var sites = _sites.Length;
        var (from, to) = ((int)((long)g * sites / cards), (int)((long)(g + 1) * sites / cards));
        var first = _sites[(int)(_siteOrder[from] & 0x1F_FFFF)];
        var (centre, normal, shadow, up, lever, size) = (Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0f, 0f);
        for (var i = from; i < to; i++)
        {
            var site = _sites[(int)(_siteOrder[i] & 0x1F_FFFF)];
            centre = TreeMaths.Add(centre, site.Centre);
            normal = TreeMaths.Add(normal, site.Normal);
            shadow = TreeMaths.Add(shadow, new Vector3(Math.Abs(site.Normal.X), Math.Abs(site.Normal.Y), Math.Abs(site.Normal.Z)));
            up = TreeMaths.Add(up, site.Up);
            lever += site.Lever;
            size += site.Size;
        }

        var members = to - from;
        centre = TreeMaths.Scale(centre, 1f / members);
        var cast = new Vector3(shadow.X * gain.X, shadow.Y * gain.Y, shadow.Z * gain.Z);
        normal = TreeMaths.Normalize(new Vector3(normal.X < 0 ? -cast.X : cast.X, normal.Y < 0 ? -cast.Y : cast.Y, normal.Z < 0 ? -cast.Z : cast.Z), first.Normal);
        up = TreeMaths.Normalize(TreeMaths.AddScaled(up, normal, -TreeMaths.Dot(up, normal)), TreeMaths.Perpendicular(normal));
        var half = 0.5f * MathF.Sqrt(_siteArea * TreeMaths.Length(cast));
        var inward = TreeMaths.Normalize(TreeMaths.Sub(centre, _crownCentre), Vector3.UnitY);
        centre = _recipe.LeafCluster > 0 ? centre : TreeMaths.AddScaled(centre, inward, -Math.Max(0, half - (0.5f * MathF.Sqrt(_siteArea))));
        var cell = members > 1 && _recipe.LeafCluster > 0 ? DenseCell : first.Cell;
        var card = new Card(centre, normal, up, half, cell, lever / members, first.Phase, size / members);
        if (_recipe.Growth != TreeGrowth.SelfOrganising)
        {
            return card;
        }

        // A self-organised crown may reach the ground, as a spruce's does: a card that would dip under it sits on it.
        var (a, b, c, d) = card.Corners();
        var lowest = Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y));
        return lowest >= CardFloor ? card : card with { Centre = card.Centre with { Y = card.Centre.Y + CardFloor - lowest } };
    }

    // A two-sided card, stem at the bottom, showing one cell of the 2 × 2 leaf atlas with its tip at the top.
    private static void AddCard(ref MeshDraft mesh, in Card card)
    {
        var (a, b, c, d) = card.Corners();
        var (u0, v0) = (0.5f * (card.Cell & 1), 0.5f * (card.Cell >> 1));
        var stem = WindWord(card.Lever, card.Phase, 0, card.Size);
        var tip = WindWord(card.Lever, card.Phase, 1, card.Size);
        var tangent = new Vector4(TreeMaths.Cross(card.Up, card.Normal), -1);
        var ia = mesh.AddVertex(new MeshFileVertex { Position = a, Normal = card.Normal, Tangent = tangent, TexCoord0 = new Vector2(u0, v0 + 0.5f), Color = stem });
        var ib = mesh.AddVertex(new MeshFileVertex { Position = b, Normal = card.Normal, Tangent = tangent, TexCoord0 = new Vector2(u0 + 0.5f, v0 + 0.5f), Color = stem });
        var ic = mesh.AddVertex(new MeshFileVertex { Position = c, Normal = card.Normal, Tangent = tangent, TexCoord0 = new Vector2(u0 + 0.5f, v0), Color = tip });
        var id = mesh.AddVertex(new MeshFileVertex { Position = d, Normal = card.Normal, Tangent = tangent, TexCoord0 = new Vector2(u0, v0), Color = tip });
        mesh.AddTriangle(ia, ib, ic);
        mesh.AddTriangle(ia, ic, id);
    }

    // The coverage grid: a cube around Level 0's bark and leaves, one 96 × 96 layer per axis.
    private void FrameCoverage(in MeshDraft bark)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var vertex in bark.Vertices)
        {
            (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
        }

        var reach = 0.5f * MathF.Sqrt(2 * _siteArea);
        foreach (var site in _sites)
        {
            (min, max) = (Vector3.Min(min, TreeMaths.Sub(site.Centre, new Vector3(reach))), Vector3.Max(max, TreeMaths.Add(site.Centre, new Vector3(reach))));
        }

        var extent = TreeMaths.Sub(max, min);
        _coverCell = Math.Max(extent.X, Math.Max(extent.Y, Math.Max(extent.Z, 1e-3f))) * 1.02f / CoverCells;
        _coverMin = TreeMaths.AddScaled(min, extent, -0.01f);
    }

    // Rasterises the level's tubes, which the corrections do not change.
    private readonly void CoverBark(in MeshDraft bark)
    {
        _barkCover.Clear();
        var vertices = bark.Vertices;
        var indices = bark.Indices;
        for (var axis = 0; axis < 3; axis++)
        {
            var layer = _barkCover.Slice(axis * CoverCells * CoverCells, CoverCells * CoverCells);
            for (var t = 0; t < indices.Length; t += 3)
            {
                Rasterise(layer, Project(vertices[(int)indices[t]].Position, axis), Project(vertices[(int)indices[t + 1]].Position, axis), Project(vertices[(int)indices[t + 2]].Position, axis));
            }
        }
    }

    // The cells the level's tubes and merged cards cover seen straight along X, Y and Z: overlapping cards count once,
    // as the shadow they cast. A leaf-cluster card is solid in each of its 4 × 4 blocks with the chance its atlas cell's
    // leaves cover that block, by a hash of card and block, so overlapping cards fill in as their cut-out leaves do,
    // with gaps where every card has them: a few large half-empty cards are held to what many small ones show. A solid
    // card, as the Caster Level's, covers every block.
    private readonly void CoverLeaves(int cards, Vector3 gain, Span<int> counts, bool solid)
    {
        _barkCover.CopyTo(_cover);
        for (var g = 0; g < cards; g++)
        {
            var card = Merge(g, cards, gain);
            var footprint = solid || _recipe.LeafCluster <= 0 ? default : card.Cell == DenseCell ? _recipe.LeafClusterFootprint.Dense.AsSpan() : _recipe.LeafClusterFootprint.Twig.AsSpan();
            var (a, b, c, d) = card.Corners();
            for (var axis = 0; axis < 3; axis++)
            {
                var layer = _cover.Slice(axis * CoverCells * CoverCells, CoverCells * CoverCells);
                var (pa, pb, pc, pd) = (Project(a, axis), Project(b, axis), Project(c, axis), Project(d, axis));
                Rasterise(layer, pa, pb, pc, (uint)g, footprint, new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1));
                Rasterise(layer, pa, pc, pd, (uint)g, footprint, new Vector2(0, 0), new Vector2(1, 1), new Vector2(0, 1));
            }
        }

        for (var axis = 0; axis < 3; axis++)
        {
            var count = 0;
            foreach (var cell in _cover.Slice(axis * CoverCells * CoverCells, CoverCells * CoverCells))
            {
                count += cell ? 1 : 0;
            }

            counts[axis] = count;
        }
    }

    // Marks the cells whose centres a triangle covers, either winding; with a footprint, only where the card block under
    // the centre, from the corners' card coordinates t0 to t2, hashes with the salt to below its share.
    private static void Rasterise(
        Span<bool> layer, Vector2 p0, Vector2 p1, Vector2 p2, uint salt = 0, scoped ReadOnlySpan<byte> footprint = default, Vector2 t0 = default, Vector2 t1 = default, Vector2 t2 = default)
    {
        var area = Edge(p0, p1, p2);
        if (area == 0)
        {
            return;
        }

        var x0 = Math.Max(0, (int)MathF.Ceiling(Math.Min(p0.X, Math.Min(p1.X, p2.X)) - 0.5f));
        var x1 = Math.Min(CoverCells - 1, (int)MathF.Floor(Math.Max(p0.X, Math.Max(p1.X, p2.X)) - 0.5f));
        var y0 = Math.Max(0, (int)MathF.Ceiling(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y)) - 0.5f));
        var y1 = Math.Min(CoverCells - 1, (int)MathF.Floor(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y)) - 0.5f));
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                ref var cell = ref layer[(y * CoverCells) + x];
                if (cell)
                {
                    continue;
                }

                var p = new Vector2(x + 0.5f, y + 0.5f);
                var (w0, w1, w2) = (Edge(p1, p2, p), Edge(p2, p0, p), Edge(p0, p1, p));
                cell = area > 0 ? w0 >= 0 && w1 >= 0 && w2 >= 0 : w0 <= 0 && w1 <= 0 && w2 <= 0;
                if (cell && !footprint.IsEmpty)
                {
                    var t = ((w0 * t0) + (w1 * t1) + (w2 * t2)) / area;
                    var block = (Math.Clamp((int)(t.Y * 4), 0, 3) * 4) + Math.Clamp((int)(t.X * 4), 0, 3);
                    cell = Hash((salt * 16) + (uint)block) % 20 < footprint[block];
                }
            }
        }
    }

    private readonly Vector2 Project(Vector3 p, int axis)
    {
        var d = TreeMaths.Sub(p, _coverMin);
        return axis switch
        {
            0 => new Vector2(d.Y / _coverCell, d.Z / _coverCell),
            1 => new Vector2(d.X / _coverCell, d.Z / _coverCell),
            _ => new Vector2(d.X / _coverCell, d.Y / _coverCell),
        };
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => ((b.X - a.X) * (p.Y - a.Y)) - ((b.Y - a.Y) * (p.X - a.X));

    // Wellons' 32-bit integer mix, lowbias32 (hash-prospector).
    private static uint Hash(uint x)
    {
        x ^= x >> 16;
        x *= 0x7FEB_352Du;
        x ^= x >> 15;
        x *= 0x846C_A68Bu;
        x ^= x >> 16;
        return x;
    }

    private static uint Unorm8(float x) => (uint)((Math.Clamp(x, 0, 1) * 255) + 0.5f);

    private static ulong Morton(uint x, uint y, uint z) => Spread(Math.Min(x, 1023)) | (Spread(Math.Min(y, 1023)) << 1) | (Spread(Math.Min(z, 1023)) << 2);

    // Spreads 10 bits to every third bit.
    private static ulong Spread(uint v)
    {
        ulong x = v;
        x = (x | (x << 16)) & 0x0300_00FFUL;
        x = (x | (x << 8)) & 0x0300_F00FUL;
        x = (x | (x << 4)) & 0x030C_30C3UL;
        x = (x | (x << 2)) & 0x0924_9249UL;
        return x;
    }

    /// <summary>One Detail Level to build.</summary>
    /// <param name="Budget">Its most triangles.</param>
    /// <param name="Style">The tree level whose tube sides and ring stride it takes, 0 to 3.</param>
    /// <param name="TubeShare">The share of the budget the limb tubes may take; leaf cards fill the rest.</param>
    /// <param name="SwitchHeight">The share of the screen's height below which it hands over.</param>
    public readonly record struct MeshLevel(int Budget, int Style, float TubeShare, float SwitchHeight);

    private struct Site
    {
        public Vector3 Centre;
        public Vector3 Normal;
        public Vector3 Up;
        public float Lever;
        public float Phase;
        public float Size;
        public int Cell;
    }

    private readonly record struct Card(Vector3 Centre, Vector3 Normal, Vector3 Up, float Half, int Cell, float Lever, float Phase, float Size)
    {
        // Bottom left, bottom right, top right and top left, counter-clockwise seen from the normal's side.
        public (Vector3 A, Vector3 B, Vector3 C, Vector3 D) Corners()
        {
            var right = TreeMaths.Cross(Up, Normal);
            var bottom = TreeMaths.AddScaled(Centre, Up, -Half);
            var top = TreeMaths.AddScaled(Centre, Up, Half);
            return (TreeMaths.AddScaled(bottom, right, -Half), TreeMaths.AddScaled(bottom, right, Half), TreeMaths.AddScaled(top, right, Half), TreeMaths.AddScaled(top, right, -Half));
        }
    }
}
