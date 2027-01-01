using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// One Surface's Scatter: places a <see cref="ScatterRecipe"/>'s layers one Node at a time, by hash-priority thinning
/// (Matérn type II), from the ground around the Node alone.
/// </summary>
/// <remarks>
/// <para>
/// Every layer has a lattice of cells per cube face, <see cref="LayerPlan.Cells"/> to a Node's side at
/// <see cref="Level"/>, with one candidate per cell. A candidate's offset in its cell, its priority, its density roll
/// and its attributes come from <c>Seed.At</c> of its cell on its own face, so any Node recomputes any candidate. A
/// candidate passes its masks (density, altitude, slope) on its own Node's Surface Chunk, then survives unless another
/// passing candidate of its layer within the spacing has a higher priority, ties going to the larger cell key. A
/// survivor becomes an instance unless it stands within its layer's clearance of an earlier layer's instance. Nothing
/// is stored between Nodes, so the result does not depend on the order Nodes are placed in.
/// </para>
/// <para>
/// Distances are compared in fixed point: offsets in 2^-20 of a cell and whole cells between them, as 64-bit integers,
/// so two Nodes that compare the same pair get the same answer, even across a face edge, where the neighbouring face's
/// lattice is folded on as an isometry (<see cref="CubeLattice"/>). The spacing in cells is set per Node from the
/// lattice's smallest stretch around it, so it holds in metres everywhere, and a pair takes the larger of its two
/// Nodes' radii. Within a few cells of a cube corner only the corner's lowest-numbered face keeps candidates, since a
/// pair on the two other faces can be closer around the corner than either face's lattice shows.
/// </para>
/// <para>
/// The masks use only float adds and multiplies on the chunk's heights and integer compares, so a GPU twin can match
/// every decision bit for bit (M3 slice 19). Positions use the chunk's double ground points: on the exact triangles
/// the renderer draws. Immutable: <see cref="Place"/> may run on many threads at once, each with its own ground and
/// output buffers, and allocates nothing.
/// </para>
/// </remarks>
[Deterministic]
public sealed class SurfaceScatter
{
    /// <summary>The largest mean Node side in metres at <see cref="Level"/>.</summary>
    public const double MaxNodeSide = CubeSphere.ContactNodeSide;

    /// <summary>Cells a candidate's neighbours may lie away along each axis: the spacing is at most this many cells.</summary>
    internal const int Reach = 2;

    private const int One = CubeLattice.One;
    private const float OneOver = 1f / One;

    internal SurfaceScatter(in ScatterRecipe recipe, int level, LayerPlan[] layers, int cpuLayers, double margin)
    {
        Recipe = recipe;
        Radius = recipe.Radius;
        Level = level;
        Layers = layers;
        CpuLayers = cpuLayers;
        Margin = margin;
    }

    /// <summary>The Node level placing works at on a body of <paramref name="radius"/> metres: the coarsest, from 1,
    /// whose mean Node side is at most <see cref="MaxNodeSide"/>.</summary>
    /// <remarks>Objects stand on this level's ground, so terrain refines at least this deep near the camera
    /// (<see cref="DetailView.ContactLevel"/>).</remarks>
    public static int LevelFor(double radius) => CubeSphere.ContactLevel(radius);

    /// <summary>The Recipe this Scatter was made from.</summary>
    public ScatterRecipe Recipe { get; }

    /// <summary>The Surface's radius in metres.</summary>
    public double Radius { get; }

    /// <summary>The Node level placing works at: the coarsest whose mean Node side is at most
    /// <see cref="MaxNodeSide"/>.</summary>
    public int Level { get; }

    internal LayerPlan[] Layers { get; }

    /// <summary>The rings of Nodes around a placed one whose ground is read: 1, or more where a layer looks uphill
    /// (<see cref="ScatterLayer.Below"/>).</summary>
    internal int GroundRings
    {
        get
        {
            var rings = 0;
            foreach (var plan in Layers)
            {
                rings = Math.Max(rings, plan.BelowRings);
            }

            return rings + 1;
        }
    }

    /// <summary>Whether all the exact ground is there that placing <paramref name="node"/> reads: the Node's, that of the Nodes
    /// around, and farther where a layer looks uphill (<see cref="ScatterLayer.Below"/>).</summary>
    /// <param name="ground">The body's exact ground.</param>
    /// <param name="node">A Node at <see cref="Level"/>.</param>
    /// <returns><see cref="GroundState.Failed"/> if some can't be made, so waiting won't help; else
    /// <see cref="GroundState.Missing"/> until all is there.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ground"/> is null.</exception>
    public GroundState StateOf(IExactGround ground, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(ground);
        var (around, all) = (new UphillGround.Around(node, GroundRings), GroundState.Exact);
        for (var i = 0; i < around.Count; i++)
        {
            if (around.TryNode(i, out var near) && ground.StateOf(near) is var state and not GroundState.Exact)
            {
                if (state == GroundState.Failed)
                {
                    return state;
                }

                all = state;
            }
        }

        return all;
    }

    /// <summary>The layers <see cref="Place"/> places: every layer before the first GPU layer.</summary>
    public int CpuLayers { get; }

    /// <summary>
    /// The metres past a Node's edges within which <see cref="Place"/> also writes every CPU layer's instances, into
    /// <see cref="ScatterChunk.Around"/>; 0 for none. <see cref="ScatterGenerator"/> makes it 0, and
    /// <see cref="WithMargin"/> widens it.
    /// </summary>
    public double Margin { get; }

    /// <summary>
    /// The same Scatter with a margin: <see cref="Place"/> also writes the CPU layers' instances of the Nodes around,
    /// every one within <paramref name="margin"/> metres of the Node's edges, such as the trees whose crowns shade a
    /// Grass Field. The Node's own instances do not change.
    /// </summary>
    /// <param name="margin">Metres, from 0 up to about a Node's side less each layer's spacing.</param>
    /// <returns>A new Scatter; buffers made for this one do not fit it.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="margin"/> is negative or not finite, or its cells
    /// do not fit in the Nodes around; or with a layer's clearance halo they do not (named <c>recipe</c>).</exception>
    public SurfaceScatter WithMargin(double margin)
    {
        if (!(margin >= 0 && double.IsFinite(margin)))
        {
            throw new ArgumentOutOfRangeException(nameof(margin), margin, "Expected a finite margin from 0 m.");
        }

        return ScatterGenerator.Plan(Recipe, margin);
    }

    /// <summary>Cells along a Node's side in one layer's lattice; one candidate each.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layer"/> is not one of the Recipe's layers.</exception>
    public int CellsPerNode(int layer)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)layer, (uint)Layers.Length, nameof(layer));
        return Layers[layer].Cells;
    }

    /// <summary>Places every CPU layer on <paramref name="ground"/>'s centre Node into <paramref name="output"/>; GPU
    /// layers stay empty.</summary>
    /// <param name="ground">The ground around a Node at <see cref="Level"/>, built from a Surface of
    /// <see cref="Radius"/>.</param>
    /// <param name="output">A buffer made for this Scatter.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The ground's Node is not at <see cref="Level"/> or its Surface's radius
    /// differs, or <paramref name="output"/> was made for another Scatter.</exception>
    [HotPath]
    public void Place(ScatterGround ground, ScatterChunk output) => PlaceLayers(ground, output, CpuLayers);

    /// <summary>
    /// Places every layer, the GPU layers too, on the CPU: the mirror the GPU Scatter's parity probe compares with.
    /// </summary>
    /// <remarks>A GPU layer of grass may hold a hundred thousand candidates per Node, about 10 ms of one thread. The
    /// first call grows <paramref name="output"/> for the GPU layers.</remarks>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">As for <see cref="Place"/>.</exception>
    public void PlaceMirror(ScatterGround ground, ScatterChunk output)
    {
        ArgumentNullException.ThrowIfNull(output);
        output.GrowForGpuLayers();
        PlaceLayers(ground, output, Layers.Length);
    }

    [HotPath]
    private void PlaceLayers(ScatterGround ground, ScatterChunk output, int placed)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(output);
        if (ground.Surface is null || ground.Node.Level != Level || ground.Surface.Radius != Radius)
        {
            throw new ArgumentException($"Expected ground built around a level-{Level} Node of a Surface of radius {Radius} m.", nameof(ground));
        }

        if (!ReferenceEquals(output.Scatter, this))
        {
            throw new ArgumentException("The output buffer was made for another Scatter.", nameof(output));
        }

        var node = ground.Node;
        var centre = ground.Chunk(4)!;
        output.Node = node;
        output.Origin = centre.Points[SurfaceChunk.IndexOf(SurfaceChunk.Quads / 2, SurfaceChunk.Quads / 2)];
        var up = CubeSphere.LatticeDirection(node, SurfaceChunk.Quads / 2, SurfaceChunk.Quads / 2, SurfaceChunk.Quads);
        var along = CubeSphere.LatticeDirection(node, (SurfaceChunk.Quads / 2) + 1, SurfaceChunk.Quads / 2, SurfaceChunk.Quads)
            - CubeSphere.LatticeDirection(node, (SurfaceChunk.Quads / 2) - 1, SurfaceChunk.Quads / 2, SurfaceChunk.Quads);
        along -= up * Dot(along, up);
        output.Up = up;
        output.East = along * (1 / Math.Sqrt(Dot(along, along)));
        output.Stand = ScatterChunk.StandOf(output.East, up);

        // The lattice's axes at the Node's centre in East and North, for an Edge instance's turn: a step along x is
        // East, of length |along|, and a step along y is (yEast, yNorth), on the same scale.
        var north = Cross(up, output.East);
        var acrossY = CubeSphere.LatticeDirection(node, SurfaceChunk.Quads / 2, (SurfaceChunk.Quads / 2) + 1, SurfaceChunk.Quads)
            - CubeSphere.LatticeDirection(node, SurfaceChunk.Quads / 2, (SurfaceChunk.Quads / 2) - 1, SurfaceChunk.Quads);
        var frame = new LatticeFrame(Math.Sqrt(Dot(along, along)), Dot(acrossY, output.East), Dot(acrossY, north));

        var slots = output.Slots;
        for (var slot = 0; slot < ScatterSlots.Count; slot++)
        {
            slots.Present[slot] = ScatterGround.TryGetNeighbour(node, (slot % 3) - 1, (slot / 3) - 1, out slots.Node[slot]);
            if (slots.Present[slot])
            {
                SlotConstants(slots, slot);
            }
        }

        if (GroundRings is > 1 and var rings)
        {
            ground.Uphill.Prepare(node, rings);
        }

        for (var layer = 0; layer < Layers.Length; layer++)
        {
            output.BeginLayer(layer);
            if (layer >= placed)
            {
                continue;
            }

            var plan = Layers[layer];
            var window = output.Windows[layer]!;
            Candidates(plan, layer, ground, slots, window, node);
            Survivors(plan, layer, slots, window);
            Instances(layer, output);
            if (plan.Context is not null)
            {
                InstanceBits(window);
            }

            Emit(plan, layer, centre, window, output, slots.ContextLimit[(4 * slots.Layers) + layer], slots.ContextReach[(4 * slots.Layers) + layer], frame);
            if (Margin > 0 && !plan.Gpu)
            {
                EmitAround(plan, layer, ground, slots, window, output);
            }
        }
    }

    /// <summary>
    /// Writes what the GPU Scatter needs to place GPU layer <paramref name="layer"/> on <paramref name="ground"/>'s
    /// centre Node into <paramref name="input"/>.
    /// </summary>
    /// <param name="ground">The ground <paramref name="placed"/> was placed on.</param>
    /// <param name="placed">The CPU layers' result for the same Node, from <see cref="Place"/>: the GPU layer keeps its
    /// clearance from their instances.</param>
    /// <param name="layer">A GPU layer's index in the Recipe.</param>
    /// <param name="input">The buffer to fill.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layer"/> is not a GPU layer.</exception>
    /// <exception cref="ArgumentException"><paramref name="placed"/> was made for another Scatter or placed on another
    /// Node.</exception>
    [HotPath]
    public void WriteGpuInput(ScatterGround ground, ScatterChunk placed, int layer, ScatterGpuInput input)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(input);
        if ((uint)layer >= (uint)Layers.Length || !Layers[layer].Gpu)
        {
            throw new ArgumentOutOfRangeException(nameof(layer), layer, "Expected a GPU layer's index.");
        }

        if (!ReferenceEquals(placed.Scatter, this) || placed.Node != ground.Node || ground.Surface is null)
        {
            throw new ArgumentException("Expected the CPU layers' result for the ground's Node, from this Scatter.", nameof(placed));
        }

        var plan = Layers[layer];
        var node = ground.Node;
        var slots = placed.Slots;
        var earlier = plan.Clearance > 0 ? CpuLayers : 0;
        var clearanceStart = ScatterGpuInput.SlotWords + (ScatterSlots.Count * ScatterGpuInput.SlotStride);
        var windowStart = clearanceStart + (ScatterSlots.Count * earlier * ScatterGpuInput.ClearanceStride);
        var words = windowStart + (4 * earlier);
        for (var e = 0; e < earlier; e++)
        {
            words += 2 * Layers[e].Window * Layers[e].Window;
        }

        var w = input.Resize(words);
        input.Node = node;
        input.Layer = layer;
        input.Origin = placed.Origin;
        input.Up = placed.Up;
        input.East = placed.East;
        input.Capacity = plan.Cells * plan.Cells;
        input.Variants = plan.VariantLimits.Length;
        input.WindowCells = plan.Window * plan.Window;

        w[0] = (uint)plan.Cells;
        w[1] = (uint)plan.Origin;
        w[2] = (uint)plan.Window;
        w[3] = (uint)plan.Corner;
        w[4] = (uint)plan.FaceCells;
        w[5] = (uint)(plan.FaceCells >> 32);
        w[6] = (uint)plan.Seed.Value;
        w[7] = (uint)(plan.Seed.Value >> 32);
        w[8] = BitConverter.SingleToUInt32Bits(plan.MinAltitude);
        w[9] = BitConverter.SingleToUInt32Bits(plan.MaxAltitude);
        w[10] = BitConverter.SingleToUInt32Bits(plan.SlopeLimit);
        w[11] = BitConverter.SingleToUInt32Bits(plan.MinScale);
        w[12] = BitConverter.SingleToUInt32Bits(plan.ScaleRange);
        w[13] = BitConverter.SingleToUInt32Bits((float)SurfaceChunk.Quads / plan.Cells);
        w[14] = (uint)plan.VariantLimits.Length;
        w[15] = (uint)earlier;
        w[16] = (uint)input.Capacity;
        w[17] = (uint)clearanceStart;
        w[18] = (uint)windowStart;
        var limits = plan.VariantLimits;
        for (var i = 0; i < limits.Length; i++)
        {
            w[ScatterGpuInput.VariantWords + i] = (uint)limits[i];
        }

        var cells = plan.Cells;
        for (var slot = 0; slot < ScatterSlots.Count; slot++)
        {
            var at = ScatterGpuInput.SlotWords + (slot * ScatterGpuInput.SlotStride);
            var heights = input.Heights.AsSpan(slot * ScatterGpuInput.ChunkSamples, ScatterGpuInput.ChunkSamples);
            if (!slots.Present[slot])
            {
                heights.Clear();
                continue;
            }

            ground.Chunk(slot)!.Heights.CopyTo(heights);

            // The fold from three cells of the slot: its first, and one step along each axis.
            var owner = slots.Node[slot];
            long cx = ((slot % 3) - 1) * (long)cells;
            long cy = ((slot / 3) - 1) * (long)cells;
            var faceCells = plan.FaceCells;
            CubeLattice.Fold(node.Face, ((long)node.X * cells) + cx, ((long)node.Y * cells) + cy, faceCells, out var face, out var x0, out var y0, out var frame);
            CubeLattice.Fold(node.Face, ((long)node.X * cells) + cx + 1, ((long)node.Y * cells) + cy, faceCells, out _, out var x1, out var y1, out _);
            CubeLattice.Fold(node.Face, ((long)node.X * cells) + cx, ((long)node.Y * cells) + cy + 1, faceCells, out _, out var x2, out var y2, out _);
            var (a00, a10) = ((int)(x1 - x0), (int)(y1 - y0));
            var (a01, a11) = ((int)(x2 - x0), (int)(y2 - y0));
            var baseX = (long)owner.X * cells;
            var baseY = (long)owner.Y * cells;
            w[at] = 1;
            w[at + 1] = (uint)face;
            w[at + 2] = (uint)((a00 + 1) | ((a01 + 1) << 2) | ((a10 + 1) << 4) | ((a11 + 1) << 6));
            w[at + 3] = (uint)(int)(x0 - baseX - (a00 * cx) - (a01 * cy));
            w[at + 4] = (uint)(int)(y0 - baseY - (a10 * cx) - (a11 * cy));
            w[at + 5] = (uint)baseX;
            w[at + 6] = (uint)baseY;
            w[at + 7] = (uint)frame;
            var corners = 0u;
            for (var corner = 0; corner < 4; corner++)
            {
                corners |= CubeLattice.CornerOwner(face, (corner & 1) != 0, (corner & 2) != 0) != face ? 1u << corner : 0;
            }

            w[at + 8] = corners;
            var index = (slot * slots.Layers) + layer;
            w[at + 9] = (uint)slots.RadiusLimit[index];
            w[at + 10] = (uint)(slots.RadiusLimit[index] >> 32);
            w[at + 11] = (uint)slots.DensityLimit[index];
            w[at + 12] = BitConverter.SingleToUInt32Bits(slots.SlopeS[index]);
            w[at + 13] = BitConverter.SingleToUInt32Bits(slots.SlopeT[index]);
            for (var e = 0; e < earlier; e++)
            {
                var c = clearanceStart + (((slot * earlier) + e) * ScatterGpuInput.ClearanceStride);
                var bound = slots.ClearanceBound[(index * slots.Layers) + e];
                var limit = (UInt128)slots.ClearanceLimit[(index * slots.Layers) + e];
                w[c] = (uint)bound;
                w[c + 1] = (uint)(bound >> 32);
                w[c + 2] = (uint)limit;
                w[c + 3] = (uint)(limit >> 32);
                w[c + 4] = (uint)(limit >> 64);
                w[c + 5] = (uint)(limit >> 96);
            }
        }

        var data = windowStart + (4 * earlier);
        for (var e = 0; e < earlier; e++)
        {
            var earlierPlan = Layers[e];
            var window = placed.Windows[e]!;
            var header = windowStart + (4 * e);
            w[header] = (uint)earlierPlan.Cells;
            w[header + 1] = (uint)earlierPlan.Origin;
            w[header + 2] = (uint)window.Side;
            w[header + 3] = (uint)data;
            for (var i = 0; i < window.Side * window.Side; i++)
            {
                var instance = (window.Flags[i] & ScatterWindow.Instance) != 0;
                w[data++] = instance ? (uint)window.U[i] : uint.MaxValue;
                w[data++] = instance ? (uint)window.V[i] : uint.MaxValue;
            }
        }

        var origin = placed.Origin;
        var points = ground.Chunk(4)!.Points;
        for (var i = 0; i < points.Length; i++)
        {
            var p = points[i] - origin;
            input.Points[i] = new float3((float)p.X, (float)p.Y, (float)p.Z);
        }
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    /// <summary>A Node's spacing, density, slope and clearance constants, from the lattice's stretch around it.</summary>
    private void SlotConstants(ScatterSlots slots, int slot)
    {
        var node = slots.Node[slot];
        var scale = 1.0 / (1L << Level);

        // The smallest stretch within a Node of any corner bounds it over the 3 × 3 Nodes around: every point there is
        // within 1.5 Nodes of a corner, and the stretch changes by at most StretchSlope.
        var stretch = double.MaxValue;
        for (var corner = 0; corner < 4; corner++)
        {
            CubeLattice.Stretch((node.X + (corner & 1)) * scale, (node.Y + (corner >> 1)) * scale, out var cornerMin, out _, out _, out _);
            stretch = Math.Min(stretch, cornerMin);
        }

        stretch -= CubeLattice.StretchSlope * 1.5 * scale;
        CubeLattice.Stretch((node.X + 0.5) * scale, (node.Y + 0.5) * scale, out _, out var area, out var alongS, out var alongT);
        var quadS = alongS * Radius * scale / SurfaceChunk.Quads;
        var quadT = alongT * Radius * scale / SurfaceChunk.Quads;
        var layers = Layers.Length;
        for (var layer = 0; layer < layers; layer++)
        {
            var plan = Layers[layer];
            var index = (slot * layers) + layer;

            // Metres per cell, at their smallest around this Node.
            var cell = stretch * Radius * scale / plan.Cells;
            var radius = plan.Spacing / cell;
            slots.RadiusLimit[index] = (long)Math.Ceiling(radius * radius * ((double)One * One));
            var side = Radius * scale / plan.Cells;
            // A larger cell keeps its candidate more often, so a square metre holds as many anywhere.
            var kept = plan.CandidatesPerSquareMetre is { } wanted ? wanted * area * side * side : plan.Density * (area / CubeLattice.MaxArea);
            slots.DensityLimit[index] = (int)Math.Min(Math.Round(kept * 4096), 4096);
            slots.SlopeS[index] = (float)(1 / (quadS * quadS));
            slots.SlopeT[index] = (float)(1 / (quadT * quadT));
            var context = plan.Context is { } light ? light.Radius / cell : 0;
            slots.ContextLimit[index] = (long)Math.Ceiling(context * context * ((double)One * One));
            slots.ContextReach[index] = (int)Math.Ceiling(context);
            for (var earlier = 0; earlier < layer; earlier++)
            {
                // Pairs across two lattices compare in units of 2^-20 / (cells × cells) of a Node: see Clear.
                var cellsEarlier = plan.Clearance / (stretch * Radius * scale / Layers[earlier].Cells);
                var bound = cellsEarlier * plan.Cells * One;
                slots.ClearanceBound[(index * layers) + earlier] = (long)Math.Ceiling(bound);
                slots.ClearanceLimit[(index * layers) + earlier] = (Int128)Math.Ceiling(bound * bound);
            }
        }
    }

    /// <summary>Every candidate in a layer's window: where it is, and whether it passes its masks.</summary>
    private static void Candidates(LayerPlan plan, int layer, ScatterGround ground, ScatterSlots slots, ScatterWindow window, NodeId node)
    {
        var cells = plan.Cells;
        var faceCells = plan.FaceCells;
        var side = window.Side;
        var first = -plan.Origin;
        for (var wy = 0; wy < side; wy++)
        {
            var cy = wy + first;
            for (var wx = 0; wx < side; wx++)
            {
                var cx = wx + first;
                var w = (wy * side) + wx;
                window.Priority[w] = -1;
                window.Flags[w] = 0;
                if (!CubeLattice.Fold(node.Face, ((long)node.X * cells) + cx, ((long)node.Y * cells) + cy, faceCells, out var face, out var x, out var y, out var frame))
                {
                    continue;
                }

                var slot = ((Side(cy, cells) + 1) * 3) + Side(cx, cells) + 1;
                if (!slots.Present[slot] || plan.Dropped(face, x, y))
                {
                    continue;
                }

                var key = ((ulong)face << 58) | ((ulong)y << 29) | (ulong)x;
                var hash = plan.Seed.At(key).Value;
                var u = (int)(hash >> 44);
                var v = (int)((hash >> 24) & 0xFFFFF);
                var index = (slot * slots.Layers) + layer;
                if ((int)(hash & 0xFFF) >= slots.DensityLimit[index])
                {
                    continue;
                }

                var owner = slots.Node[slot];
                var chunk = ground.Chunk(slot)!;
                if (!plan.Grows(chunk.Heights, (int)(x - ((long)owner.X * cells)), (int)(y - ((long)owner.Y * cells)), u, v, slots.SlopeS[index], slots.SlopeT[index]))
                {
                    continue;
                }

                var share = 1.0;
                if (plan.Clumps is not null)
                {
                    // On its own Node's triangles, so every Node that recomputes the candidate asks at the same point.
                    var point = GroundPoint(chunk.Points, cells, (int)(x - ((long)owner.X * cells)), (int)(y - ((long)owner.Y * cells)), u, v, out _, out _);
                    share = plan.Clumped(point);
                }

                if (plan.Below is { } below && (int)(hash & 0xFFF) < slots.DensityLimit[index] * share)
                {
                    // By its own Node's grid too.
                    var along = ((double)(x - ((long)owner.X * cells)) + (u * (1.0 / One))) / cells;
                    var across = ((double)(y - ((long)owner.Y * cells)) + (v * (1.0 / One))) / cells;
                    share *= ground.Uphill.Share(owner, along, across, plan.BelowCosine, below.Reach, plan.BelowRings);
                }

                if ((int)(hash & 0xFFF) >= slots.DensityLimit[index] * share)
                {
                    continue;
                }

                (window.U[w], window.V[w]) = CubeLattice.ToCaller(frame, u, v);
                window.Priority[w] = (int)((hash >> 12) & 0xFFF);
                window.Key[w] = key;
                window.Slot[w] = (byte)slot;
            }
        }
    }

    /// <summary>Which of the window's inner candidates no higher-priority neighbour within the spacing beats.</summary>
    private static void Survivors(LayerPlan plan, int layer, ScatterSlots slots, ScatterWindow window)
    {
        var side = window.Side;
        var lo = plan.Origin - plan.Halo;
        var hi = plan.Origin + plan.Cells + plan.Halo;
        for (var wy = lo; wy < hi; wy++)
        {
            for (var wx = lo; wx < hi; wx++)
            {
                var w = (wy * side) + wx;
                var priority = window.Priority[w];
                if (priority < 0)
                {
                    continue;
                }

                var u = window.U[w];
                var v = window.V[w];
                var key = window.Key[w];
                var limit = slots.RadiusLimit[(window.Slot[w] * slots.Layers) + layer];
                var survives = true;
                for (var dy = -Reach; dy <= Reach && survives; dy++)
                {
                    for (var dx = -Reach; dx <= Reach; dx++)
                    {
                        var o = w + (dy * side) + dx;
                        var other = window.Priority[o];
                        if (other < priority || o == w || (other == priority && window.Key[o] < key))
                        {
                            continue;
                        }

                        var ddx = ((long)dx * One) + window.U[o] - u;
                        var ddy = ((long)dy * One) + window.V[o] - v;
                        var pair = Math.Max(limit, slots.RadiusLimit[(window.Slot[o] * slots.Layers) + layer]);
                        if ((ddx * ddx) + (ddy * ddy) < pair)
                        {
                            survives = false;
                            break;
                        }
                    }
                }

                window.Flags[w] = survives ? ScatterWindow.Survivor : (byte)0;
            }
        }
    }

    /// <summary>Which survivors keep their clearance from every earlier layer's instances.</summary>
    private void Instances(int layer, ScatterChunk output)
    {
        var plan = Layers[layer];
        var window = output.Windows[layer]!;
        var slots = output.Slots;
        var side = window.Side;
        var lo = plan.Origin - plan.Halo;
        var hi = plan.Origin + plan.Cells + plan.Halo;
        for (var wy = lo; wy < hi; wy++)
        {
            for (var wx = lo; wx < hi; wx++)
            {
                var w = (wy * side) + wx;
                if (window.Flags[w] == 0)
                {
                    continue;
                }

                var clear = true;
                if (plan.Clearance > 0)
                {
                    var x = ((long)(wx - plan.Origin) * One) + window.U[w];
                    var y = ((long)(wy - plan.Origin) * One) + window.V[w];
                    var index = ((window.Slot[w] * slots.Layers) + layer) * slots.Layers;
                    for (var earlier = 0; earlier < layer && earlier < CpuLayers && clear; earlier++)
                    {
                        clear = Clear(plan, Layers[earlier], output.Windows[earlier]!, x, y, slots.ClearanceBound[index + earlier], slots.ClearanceLimit[index + earlier]);
                    }
                }

                if (clear)
                {
                    window.Flags[w] |= ScatterWindow.Instance;
                }
            }
        }
    }

    /// <summary>
    /// Whether a point of one layer, at <c>(x, y)</c> in 2^-20 of its cells from the Node's corner, stands at least
    /// the clearance from every instance of an earlier layer.
    /// </summary>
    /// <remarks>
    /// Both points are scaled to a common unit, 2^-20 / (cells × earlier cells) of a Node, as exact integers: a Node
    /// at any distance shifts both by the same whole number, and a fold across a face edge turns both alike.
    /// </remarks>
    private static bool Clear(LayerPlan plan, LayerPlan earlier, ScatterWindow window, long x, long y, long bound, Int128 limit)
    {
        var px = x * earlier.Cells;
        var py = y * earlier.Cells;
        var reach = (int)((bound / ((long)plan.Cells * One)) + 2);
        var ex = (int)Math.Floor((double)px / ((double)plan.Cells * One));
        var ey = (int)Math.Floor((double)py / ((double)plan.Cells * One));
        var side = window.Side;
        for (var cy = ey - reach; cy <= ey + reach; cy++)
        {
            for (var cx = ex - reach; cx <= ex + reach; cx++)
            {
                var w = ((cy + earlier.Origin) * side) + cx + earlier.Origin;
                if ((window.Flags[w] & ScatterWindow.Instance) == 0)
                {
                    continue;
                }

                var dx = ((((long)cx * One) + window.U[w]) * plan.Cells) - px;
                var dy = ((((long)cy * One) + window.V[w]) * plan.Cells) - py;
                if (Math.Abs(dx) < bound && Math.Abs(dy) < bound && ((Int128)dx * dx) + ((Int128)dy * dy) < limit)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Writes the instances in the Node's own cells, on the chunk's triangles, each with its Light Context
    /// where the layer has one.</summary>
    private static void Emit(LayerPlan plan, int layer, SurfaceChunk centre, ScatterWindow window, ScatterChunk output, long contextLimit, int contextReach, in LatticeFrame frame)
    {
        var points = centre.Points;
        var origin = output.Origin;
        var side = window.Side;
        var cells = plan.Cells;
        for (var cy = 0; cy < cells; cy++)
        {
            for (var cx = 0; cx < cells; cx++)
            {
                var w = ((cy + plan.Origin) * side) + cx + plan.Origin;
                if ((window.Flags[w] & ScatterWindow.Instance) == 0)
                {
                    continue;
                }

                var ground = GroundPoint(points, cells, cx, cy, window.U[w], window.V[w], out var s, out var t);
                var light = LightContext.Interior;
                var turn = -1;
                if (plan.Context is not null)
                {
                    light = Light(plan, window, w, contextLimit, contextReach, frame, out turn);
                }

                if (TryInstance(plan, window.Key[w], ground, s, t, origin, light, turn, out var instance, out var axis))
                {
                    output.Add(layer, instance, window.Key[w], axis);
                }
            }
        }
    }

    /// <summary>Writes the window's <see cref="ScatterWindow.Instances"/> bits from its flags.</summary>
    private static void InstanceBits(ScatterWindow window)
    {
        var side = window.Side;
        var words = window.Words;
        var bits = window.Instances;
        Array.Clear(bits);
        for (var wy = 0; wy < side; wy++)
        {
            for (var wx = 0; wx < side; wx++)
            {
                if ((window.Flags[(wy * side) + wx] & ScatterWindow.Instance) != 0)
                {
                    bits[(wy * words) + (wx >> 6)] |= 1UL << (wx & 63);
                }
            }
        }
    }

    /// <summary>
    /// An instance's Light Context from the layer's instances within the radius (<see cref="ScatterLightContext"/>), in
    /// the window's fixed point: offsets in 2^-20 of a cell, exact as 64-bit integers, their squares summed in 128 bits.
    /// </summary>
    /// <param name="plan">The layer's plan, with its Light Context.</param>
    /// <param name="window">The layer's window, its instances flagged out to the Light Context's radius.</param>
    /// <param name="w">The instance's cell in the window.</param>
    /// <param name="limit">The radius squared, in (2^-20 cell)², for this Node.</param>
    /// <param name="reach">The radius in whole cells, rounded up, for this Node.</param>
    /// <param name="frame">The lattice's axes in East and North at this Node.</param>
    /// <param name="turn">An Edge instance's turn, its +X away from the instances around it, in 1,024 steps; otherwise -1.</param>
    private static LightContext Light(LayerPlan plan, ScatterWindow window, int w, long limit, int reach, in LatticeFrame frame, out int turn)
    {
        turn = -1;
        var side = window.Side;
        var u = window.U[w];
        var v = window.V[w];
        var count = 0;
        long sumX = 0, sumY = 0;
        Int128 squares = 0;
        // Only the cells holding an instance, by their bits, row by row: about one cell in ten in a forest.
        var words = window.Words;
        var bits = window.Instances;
        var wx = w % side;
        var wy = w / side;
        var lo = wx - reach;
        var hi = wx + reach;
        for (var dy = -reach; dy <= reach; dy++)
        {
            var row = (wy + dy) * words;
            for (var k = lo >> 6; k <= hi >> 6; k++)
            {
                var word = bits[row + k];
                if (k == lo >> 6)
                {
                    word &= ulong.MaxValue << (lo & 63);
                }

                if (k == hi >> 6 && (hi & 63) != 63)
                {
                    word &= (1UL << ((hi & 63) + 1)) - 1;
                }

                while (word != 0)
                {
                    var dx = (k << 6) + System.Numerics.BitOperations.TrailingZeroCount(word) - wx;
                    word &= word - 1;
                    var o = w + (dy * side) + dx;
                    if (o == w)
                    {
                        continue;
                    }

                    var ddx = ((long)dx * One) + window.U[o] - u;
                    var ddy = ((long)dy * One) + window.V[o] - v;
                    var square = (ddx * ddx) + (ddy * ddy);
                    if (square > limit)
                    {
                        continue;
                    }

                    count++;
                    sumX += ddx;
                    sumY += ddy;
                    squares += square;
                }
            }
        }

        var light = plan.Context!;
        if (count < light.OpenBelow || count == 0)
        {
            return LightContext.Open;
        }

        // Rayleigh's test, |S|² ≥ k · Σ|o|², with k in 1/256ths: exact in 128 bits.
        var lopsided = ((((Int128)sumX * sumX) + ((Int128)sumY * sumY)) << 8) >= plan.ContextThreshold * squares;
        if (!lopsided)
        {
            return LightContext.Interior;
        }

        // Away from S, in East and North: the sums are whole numbers below 2^53, so every operation is exact or
        // correctly rounded, and DetMath.Atan2 is the same on every OS.
        var east = -((sumX * frame.XEast) + (sumY * frame.YEast));
        var north = -(sumY * frame.YNorth);
        var angle = DetMath.Atan2(north, east);
        turn = (int)((long)Math.Floor(angle * (1024 / (2 * Math.PI))) & 1023);
        return LightContext.Edge;
    }

    /// <summary>
    /// Writes the instances in the halo's cells around the Node, each on its own Node's triangles as that Node's own
    /// <see cref="Emit"/> places it, from the chunk's origin.
    /// </summary>
    /// <remarks>
    /// Where a cube corner leaves a diagonal slot empty, the two Nodes beside it meet across a face edge the window
    /// cannot show, so a candidate there may miss a neighbour that would thin or clear it. Halo cells within
    /// <see cref="LayerPlan.Gap"/> of that edge are left out: <see cref="ScatterChunk.Around"/> may then miss an instance
    /// near a cube corner, but never holds one its own Node does not place.
    /// </remarks>
    private void EmitAround(LayerPlan plan, int layer, ScatterGround ground, ScatterSlots slots, ScatterWindow window, ScatterChunk output)
    {
        var origin = output.Origin;
        var side = window.Side;
        var cells = plan.Cells;
        var lo = plan.Origin - plan.Halo;
        var hi = plan.Origin + cells + plan.Halo;
        const ulong Mask = (1UL << 29) - 1;
        var band = plan.Gap;
        for (var wy = lo; wy < hi; wy++)
        {
            var inside = wy >= plan.Origin && wy < plan.Origin + cells;
            for (var wx = lo; wx < hi; wx++)
            {
                if (inside && wx >= plan.Origin && wx < plan.Origin + cells)
                {
                    wx = plan.Origin + cells - 1;
                    continue;
                }

                var w = (wy * side) + wx;
                if ((window.Flags[w] & ScatterWindow.Instance) == 0 || BesideGap(slots, wx - plan.Origin, wy - plan.Origin, cells, band))
                {
                    continue;
                }

                // The cell and its offset on its own Node and face, as that Node's Candidates read them before turning
                // them into this Node's frame.
                var key = window.Key[w];
                var slot = window.Slot[w];
                var owner = slots.Node[slot];
                var cx = (int)((long)(key & Mask) - ((long)owner.X * cells));
                var cy = (int)((long)((key >> 29) & Mask) - ((long)owner.Y * cells));
                var hash = plan.Seed.At(key).Value;
                var u = (int)(hash >> 44);
                var v = (int)((hash >> 24) & 0xFFFFF);
                var point = GroundPoint(ground.Chunk(slot)!.Points, cells, cx, cy, u, v, out var s, out var t);
                // Context-free: its Light Context would need instances past the window.
                if (TryInstance(plan, key, point, s, t, origin, LightContext.Interior, -1, out var instance, out _))
                {
                    output.AddAround(layer, instance);
                }
            }
        }
    }

    /// <summary>
    /// Whether a halo cell, in cells from the Node's first, lies in a side slot within <paramref name="band"/> cells of
    /// an empty diagonal slot: past a cube corner.
    /// </summary>
    private static bool BesideGap(ScatterSlots slots, int cx, int cy, int cells, int band)
    {
        var sx = Side(cx, cells);
        var sy = Side(cy, cells);
        if ((sx == 0) == (sy == 0))
        {
            return false;
        }

        // A side slot touches two diagonals: towards the low and the high end of its other axis.
        var along = sx == 0 ? cx : cy;
        for (var end = -1; end <= 1; end += 2)
        {
            var dx = sx != 0 ? sx : end;
            var dy = sy != 0 ? sy : end;
            if (!slots.Present[((dy + 1) * 3) + dx + 1] && (end < 0 ? along < band : along >= cells - band))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The ground point under cell <c>(cx, cy)</c>'s offset <c>(u, v)</c>, on the triangle the renderer draws:
    /// every quad's diagonal runs from (i, j) to (i + 1, j + 1). <paramref name="s"/> and <paramref name="t"/> are the
    /// triangle's edges along the lattice's axes.</summary>
    private static double3 GroundPoint(ReadOnlySpan<double3> points, int cells, int cx, int cy, int u, int v, out double3 s, out double3 t)
    {
        var fx = (cx + (u * (1.0 / One))) * SurfaceChunk.Quads / cells;
        var fy = (cy + (v * (1.0 / One))) * SurfaceChunk.Quads / cells;
        var i = Math.Min((int)fx, SurfaceChunk.Quads - 1);
        var j = Math.Min((int)fy, SurfaceChunk.Quads - 1);
        var tx = fx - i;
        var ty = fy - j;
        var p00 = points[SurfaceChunk.IndexOf(i, j)];
        var p11 = points[SurfaceChunk.IndexOf(i + 1, j + 1)];
        if (tx >= ty)
        {
            var p10 = points[SurfaceChunk.IndexOf(i + 1, j)];
            s = p10 - p00;
            t = p11 - p10;
        }
        else
        {
            var p01 = points[SurfaceChunk.IndexOf(i, j + 1)];
            s = p11 - p01;
            t = p01 - p00;
        }

        return p00 + (s * tx) + (t * ty);
    }

    /// <summary>The instance on a ground point, with the attributes its cell's key picks, sunk as its layer asks.</summary>
    /// <remarks>
    /// Its Light Context picks the weights its variant is rolled by; a <paramref name="turn"/> of 0 or more replaces the
    /// rolled turn. The slope is the triangle's own, against the way up at the point: the mask's
    /// (<see cref="LayerPlan.Grows"/>) takes the lattice's axes as square, so near a cube corner, where they meet at 120°,
    /// it reads up to 1.41 times too shallow. A layer with footprints leaves out what is steeper than its limit; it was
    /// thinned with the rest, so no neighbour moves, and later layers still keep their clearance of its place.
    /// </remarks>
    /// <returns>Whether the ground is within the layer's slope; with the unit axis the instance turns about, zero for the chunk's up.</returns>
    private static bool TryInstance(LayerPlan plan, ulong key, double3 ground, double3 s, double3 t, double3 origin, LightContext light, int turn, out ScatterInstance instance, out double3 axis)
    {
        axis = default;
        var attributes = new Seed(plan.Seed.At(key).Value).At(0).Value;
        var variant = plan.Variant((int)(attributes >> 48), light);
        turn = turn >= 0 ? turn : (int)((attributes >> 38) & 0x3FF);
        var scale = plan.MinScale + (plan.ScaleRange * ((attributes >> 14) & 0xFFFFFF) * (1f / (1 << 24)));
        var lean = plan.Lean.Length > 0 ? plan.Lean[variant] : 0;
        if (plan.Sinks || lean > 0)
        {
            var up = ground / Math.Sqrt(Dot(ground, ground));
            var depth = plan.Sink;
            var stands = up;
            if (lean > 0)
            {
                // Between the way up and the ground's normal by the share: no angle, so nothing but + - x / and roots.
                var normal = Cross(s, t);
                normal *= (Dot(normal, up) < 0 ? -1 : 1) / Math.Sqrt(Dot(normal, normal));
                stands = (up * (1 - lean)) + (normal * lean);
                stands *= 1 / Math.Sqrt(Dot(stands, stands));
                axis = stands;
            }

            if (plan.Footprints.Length > 0)
            {
                // tan² = |n × up|² / (n · up)²: never negative, as |n|² − (n · up)² is by rounding on level ground.
                var normal = Cross(s, t);
                var across = Cross(normal, up);
                var along = Dot(normal, up);
                var tanSquared = Dot(across, across) / (along * along);
                if (!(tanSquared <= plan.SlopeLimit))
                {
                    instance = default;
                    return false;
                }

                if (lean > 0)
                {
                    // What is left of the slope between its base and the ground.
                    across = Cross(normal, stands);
                    along = Dot(normal, stands);
                    tanSquared = Dot(across, across) / (along * along);
                }

                depth += plan.Footprints[variant] * Math.Sqrt(tanSquared);
            }

            ground -= stands * (depth * scale);
        }

        var offset = ground - origin;
        instance = new ScatterInstance(new float3((float)offset.X, (float)offset.Y, (float)offset.Z), variant, turn, scale);
        return true;
    }

    /// <summary>Which third of the 3 × 3 Nodes a cell coordinate falls in: −1, 0 or 1.</summary>
    private static int Side(int cell, int cells) => cell < 0 ? -1 : cell >= cells ? 1 : 0;

    /// <summary>The lattice's axes at a Node's centre in East and North, on one scale: x is (XEast, 0), y is (YEast, YNorth).</summary>
    private readonly record struct LatticeFrame(double XEast, double YEast, double YNorth);

    /// <summary>One layer's constants, fixed by the Recipe and the radius.</summary>
    internal sealed class LayerPlan
    {
        private readonly int[] _variantLimits;
        private readonly int[][]? _contextLimits;

        public LayerPlan(ScatterLayer layer, Seed seed, int cells, int level, int halo, int corner, float tanSquared, float leastTanSquared)
        {
            Seed = seed;
            Gpu = layer.Gpu;
            Spacing = layer.Spacing;
            Density = layer.Density;
            Clearance = layer.Clearance;
            if (layer.PerSquareMetre is { } count)
            {
                // Of c candidates a square metre, thinning by the spacing s keeps (1 − exp(−c·π·s²)) / (π·s²).
                var disc = Math.PI * layer.Spacing * layer.Spacing;
                CandidatesPerSquareMetre = -DetMath.Log(1 - (count * disc)) / disc;
            }

            Cells = cells;
            FaceCells = (long)cells << level;
            Halo = halo;
            Origin = halo + Reach;
            Window = cells + (2 * Origin);
            Corner = corner;
            MinAltitude = (float)layer.MinAltitude;
            MaxAltitude = (float)layer.MaxAltitude;
            SlopeLimit = tanSquared;
            LeastSlope = leastTanSquared;
            Clumps = layer.Clumps;
            Below = layer.Below;
            MinScale = layer.MinScale;
            ScaleRange = layer.MaxScale - layer.MinScale;
            Sink = layer.Sink;
            Footprints = layer.Footprints.IsDefaultOrEmpty ? [] : [.. layer.Footprints];
            Sinks = Sink > 0 || Footprints.Length > 0;
            Lean = layer.Lean.IsDefaultOrEmpty ? [] : [.. layer.Lean];

            _variantLimits = Limits(layer.Weights);
            Context = layer.Context;
            if (layer.Context is { } light)
            {
                _contextLimits = [Limits(light.Open), Limits(light.Edge), Limits(light.Interior)];
                ContextThreshold = (long)Math.Ceiling(light.Lopsidedness * 256);
            }
        }

        /// <summary>The layer's Light Context, or null.</summary>
        public ScatterLightContext? Context { get; }

        /// <summary>The Light Context's Lopsidedness in 1/256ths, rounded up.</summary>
        public long ContextThreshold { get; }

        public Seed Seed { get; }

        public bool Gpu { get; }

        public double Spacing { get; }

        public double Density { get; }

        public double Clearance { get; }

        /// <summary>The candidates that leave <see cref="ScatterLayer.PerSquareMetre"/>; null for <see cref="Density"/>.</summary>
        public double? CandidatesPerSquareMetre { get; }

        /// <summary>Cells along a Node's side.</summary>
        public int Cells { get; }

        /// <summary>Cells along a face's side.</summary>
        public long FaceCells { get; }

        /// <summary>Cells past the Node's edges whose instances later layers' clearance reads.</summary>
        public int Halo { get; }

        /// <summary>The window's cell index of the Node's first cell: <see cref="Halo"/> plus <see cref="Reach"/>.</summary>
        public int Origin { get; }

        /// <summary>Cells along the window's side.</summary>
        public int Window { get; }

        /// <summary>Cells along each side of a cube corner's square where only the owning face keeps candidates.</summary>
        public int Corner { get; }

        /// <summary>Cells from the face edge a cube corner hides from a Node's window within which a halo cell's
        /// spacing or clearance may be decided without its neighbours across that edge.</summary>
        public int Gap { get; init; }

        public float MinAltitude { get; }

        public float MaxAltitude { get; }

        /// <summary>The steepest slope's tangent, squared.</summary>
        public float SlopeLimit { get; }

        /// <summary>The least steep slope's tangent, squared.</summary>
        public float LeastSlope { get; }

        /// <summary>The layer's clumps, or null.</summary>
        public ScatterClumps? Clumps { get; }

        /// <summary>The noise of the clumps: every layer's the same, so that layers with clumps of one size gather in the same places.</summary>
        public NoiseKey ClumpKey { get; init; }

        /// <summary>The steeper ground the layer lies below, or null.</summary>
        public ScatterBelow? Below { get; }

        /// <summary>The cosine of <see cref="ScatterBelow.Steeper"/>.</summary>
        public double BelowCosine { get; init; }

        /// <summary>The rings of Nodes <see cref="ScatterBelow.Reach"/> spans; 0 without one.</summary>
        public int BelowRings { get; init; }

        public float MinScale { get; }

        public float ScaleRange { get; }

        /// <summary>Metres every instance sinks at scale 1.</summary>
        public double Sink { get; }

        /// <summary>Each variant's base radius in metres at scale 1; empty for none.</summary>
        public double[] Footprints { get; }

        /// <summary>Whether any instance sinks.</summary>
        public bool Sinks { get; }

        /// <summary>Each variant's share of the slope it leans by; empty for none.</summary>
        public double[] Lean { get; }

        /// <summary>Whether cell <c>(x, y)</c> of <paramref name="face"/> lies in a cube corner's square that another face
        /// owns.</summary>
        public bool Dropped(int face, long x, long y)
        {
            var highX = x >= FaceCells - Corner;
            var highY = y >= FaceCells - Corner;
            return (x < Corner || highX) && (y < Corner || highY) && CubeLattice.CornerOwner(face, highX, highY) != face;
        }

        /// <summary>
        /// Whether the ground under a candidate passes the altitude and slope masks: its height and gradient on the
        /// Surface Chunk's triangle, in float adds and multiplies only.
        /// </summary>
        /// <param name="heights">The candidate's own Node's heights.</param>
        /// <param name="cx">The candidate's cell column in its own Node.</param>
        /// <param name="cy">The cell's row.</param>
        /// <param name="u">The candidate's offset in its cell along its own face's <c>s</c>, in 2^-20 of a cell.</param>
        /// <param name="v">The offset along <c>t</c>.</param>
        /// <param name="slopeS">1 / (metres per quad along <c>s</c>)².</param>
        /// <param name="slopeT">1 / (metres per quad along <c>t</c>)².</param>
        public bool Grows(ReadOnlySpan<float> heights, int cx, int cy, int u, int v, float slopeS, float slopeT)
        {
            var toQuads = (float)SurfaceChunk.Quads / Cells;
            var fx = ((float)cx + (u * OneOver)) * toQuads;
            var fy = ((float)cy + (v * OneOver)) * toQuads;
            var i = Math.Min((int)fx, SurfaceChunk.Quads - 1);
            var j = Math.Min((int)fy, SurfaceChunk.Quads - 1);
            var tx = fx - i;
            var ty = fy - j;
            var h00 = heights[SurfaceChunk.IndexOf(i, j)];
            var h10 = heights[SurfaceChunk.IndexOf(i + 1, j)];
            var h01 = heights[SurfaceChunk.IndexOf(i, j + 1)];
            var h11 = heights[SurfaceChunk.IndexOf(i + 1, j + 1)];
            float gs;
            float gt;
            if (tx >= ty)
            {
                gs = h10 - h00;
                gt = h11 - h10;
            }
            else
            {
                gs = h11 - h01;
                gt = h01 - h00;
            }

            var height = h00 + (gs * tx) + (gt * ty);
            var tanSquared = (gs * gs * slopeS) + (gt * gt * slopeT);
            return height >= MinAltitude && height <= MaxAltitude && tanSquared <= SlopeLimit && tanSquared >= LeastSlope;
        }

        /// <summary>The share of the density at a point of the ground, by <see cref="Clumps"/>: gradient noise in two octaves,
        /// from none at its mean to all where a quarter of the ground lies higher.</summary>
        public double Clumped(double3 point)
        {
            var clumps = Clumps!;
            var at = point / clumps.Size;
            var noise = GradientNoise.Sample(ClumpKey, at) + (0.5 * GradientNoise.Sample(ClumpKey, (at * 2) + new double3(0.5, 0.5, 0.5)));
            var inside = Math.Clamp(noise * 4, 0, 1);
            inside *= inside * (3 - (2 * inside));
            return clumps.Between + ((1 - clumps.Between) * inside);
        }

        /// <summary>The 16-bit roll each variant is picked below, cumulative by the weights.</summary>
        public ReadOnlySpan<int> VariantLimits => _variantLimits;

        /// <summary>The variant a 16-bit roll picks by the weights of its Light Context, or the layer's own without one.</summary>
        public int Variant(int roll, LightContext light)
        {
            var limits = _contextLimits is null ? _variantLimits : _contextLimits[(int)light];
            for (var i = 0; i < limits.Length; i++)
            {
                if (roll < limits[i])
                {
                    return i;
                }
            }

            return limits.Length - 1;
        }

        // Cumulative 16-bit limits, the last 65,536.
        private static int[] Limits(System.Collections.Immutable.ImmutableArray<int> weights)
        {
            var total = 0L;
            foreach (var weight in weights)
            {
                total += weight;
            }

            var limits = new int[weights.Length];
            var sum = 0L;
            for (var i = 0; i < weights.Length; i++)
            {
                sum += weights[i];
                limits[i] = (int)(sum * 65536 / total);
            }

            return limits;
        }
    }
}
