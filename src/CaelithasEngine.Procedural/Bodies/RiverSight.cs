using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How much of a body's rivers shows from far above, worked out pixel by pixel as the water's shader does (water.slang), without a graphics
/// card: each stretch that should be a line and isn't, and why.</summary>
/// <remarks>For tests and tools: a view takes seconds. A game never does.</remarks>
internal sealed class RiverSight
{
    /// <summary>Lines of the picture, and how many degrees it shows from top to bottom.</summary>
    public const int Lines = 1_080;

    private const double Degrees = 65;

    // What the renderer draws High with: TerrainOptions.PixelError, TerrainStreamer.LeastSpacing, RenderingSettings.OrbitReach and the height it is whole from. And as fine as ground is
    // for who stands on it (TerrainOptions.ContactLevel), by distance alone.
    private const double PixelError = 8;
    private const double LeastSpacing = 2;
    private const double OrbitReach = 4;
    private const double OrbitReachFrom = 60_000;

    // water.slang's.
    private const double SteepestAcross = 1.4143;
    private const double FullLineFrom = 0.25;
    private const double NoLineBelow = 0.125;
    private const double NoLiquid = -1e30;

    // A line may lie so many pixels beside its river, and beyond that as far as a bend there swings from the river's course: a coarse grid shows that alone.
    private const double Beside = 3;

    private static readonly double TanHalf = Math.Tan(Degrees * Math.PI / 360);

    private readonly ISurface _ground;
    private readonly RiverField _field;
    private readonly RiverLines _lines;
    private readonly IceField? _ice;
    private readonly List<(RiverEnds Ends, int Node, double3 Place, bool IsSmall)> _reaches = [];

    /// <param name="ground">What is drawn.</param>
    /// <param name="coarse">What lies beneath it, with its rivers.</param>
    public RiverSight(ISurface ground, MapGround coarse) => (_ground, _field, _lines, _ice) = (ground, coarse.Rivers!, coarse.Lines!, coarse.Ice);

    /// <summary>Makes the ground around some places as the game draws it once all is there, and no more of the body: some seconds.</summary>
    /// <param name="recipe">What the body is made from.</param>
    /// <param name="map">Its coarse map, with every stage.</param>
    /// <param name="places">Unit directions.</param>
    /// <param name="away">How far around them, in metres.</param>
    /// <param name="threads">How many regions are made at once.</param>
    public static RiverSight Of(in BodyRecipe recipe, BodyMap map, IReadOnlyList<double3> places, double away, int threads)
    {
        var (body, shape) = (recipe, new MapShape(recipe, map));
        var wear = CoarseWear.Of(recipe, map, shape)!;
        wear.Lay(int.MaxValue);
        var waters = wear.BodyWaters;
        waters.Ends.Go(int.MaxValue);
        var cut = new BakeRegions(map.Grid.Size) { Looks = RegionRivers.LooksFrom };
        var hasSea = BodyNature.Of(recipe).OceanShare is not 0;
        var field = new RiverField(recipe.Seed, recipe.Radius, cut.FineSize, waters, RiverField.ShareOf(recipe, map), waters.Lakes, hasSea);
        var limit = new RegionErosionStage().For(new BodyInput(recipe)).Limit;
        var sea = hasSea ? new LiquidSample(LiquidKind.Water, 0) : LiquidSample.None;
        var coarse = new MapGround(shape, field, shape.LevelErrors(cut.FineSize, limit.Mixed.Near, limit.Most, MapGround.SmoothOctaves), IceField.Of(recipe, map, sea));
        var errors = coarse.LevelErrors(shape.Strongest);

        // A region's half diagonal on the cube's face, where its cells are widest.
        var around = (away / recipe.Radius) + (1.2 * Math.PI / 2 / cut.Across);
        var near = Enumerable.Range(0, cut.Count).Where(region => places.Any(place => (MiddleOf(region) - place).Length() < around)).ToArray();
        var solves = new BodyMap?[cut.Count];
        Parallel.ForEach(near.SelectMany(cut.Needs).Distinct().ToArray(), new ParallelOptions { MaxDegreeOfParallelism = threads }, () => new GenScratch(1 << 20), (region, _, scratch) =>
        {
            scratch.Reset();
            solves[region] = RiverSums.Solve(body, map, shape, wear, cut.SolveGrid(region), region, new GenContext(scratch));
            return scratch;
        }, _ => { });
        var small = new SmallRivers(cut, shape, waters, recipe);
        var ground = new DrawnGround(cut, coarse, errors, sea, recipe.Radius).To(solves, small).After;
        var (sight, grid) = (new RiverSight(ground, coarse), BodyGrid.Whole(cut.FineSize));
        sight.Add(waters.Ends, grid, isSmall: false);
        foreach (var region in near)
        {
            if (small.Of(region, Array.ConvertAll(cut.Needs(region), need => solves[need])) is { } rivers)
            {
                sight.Add(rivers.Ends, grid, isSmall: true, cell => cut.RegionOf(cell) == region);
            }
        }

        return sight;

        double3 MiddleOf(int region)
        {
            var middle = CubeSphere.LatticeDirection(cut.NodeOf(region), 1, 1, 2);
            return middle * (1 / middle.Length());
        }
    }

    /// <summary>What is drawn.</summary>
    public ISurface Ground => _ground;

    /// <summary>Its rivers in the ground.</summary>
    public RiverField Field => _field;

    /// <summary>What its far Nodes are told of their rivers.</summary>
    public RiverLines FarLines => _lines;

    /// <summary>Why a stretch isn't drawn.</summary>
    public enum Cause
    {
        /// <summary>Small rivers aren't in Nodes so coarse.</summary>
        Level,

        /// <summary>A corner of the triangle there knows of no river.</summary>
        Unknown,

        /// <summary>A corner knows of others, and not of this one.</summary>
        Other,

        /// <summary>Unpacked it would be drawn.</summary>
        Rounding,

        /// <summary>Its bends are tighter than the grid, or none of these.</summary>
        Bend,
    }

    /// <summary>A view's rivers.</summary>
    public sealed class Count
    {
        /// <summary>Metres of river that are meant to be drawn in full, by their width against a pixel and the limit for far rivers.</summary>
        public double Length { get; set; }

        /// <summary>By <see cref="Cause"/> how many of them aren't.</summary>
        public double[] Missing { get; } = new double[5];

        /// <summary>How often a line breaks off.</summary>
        public int Gaps { get; set; }

        /// <summary>Pixels that show a line where no river is near; counted only with a picture.</summary>
        public int Strays { get; set; }

        /// <summary>By level how many of the metres lie in Nodes of it.</summary>
        public double[] Levels { get; } = new double[NodeId.MaxLevel + 1];

        /// <summary>By level how many Nodes are in the picture, of which each is built on arrival.</summary>
        public int[] Nodes { get; } = new int[NodeId.MaxLevel + 1];

        /// <summary>The share that isn't drawn.</summary>
        public double Lost => Length == 0 ? 0 : Missing.Sum() / Length;

        /// <summary>Adds another view's.</summary>
        public void Add(Count other)
        {
            (Length, Gaps, Strays) = (Length + other.Length, Gaps + other.Gaps, Strays + other.Strays);
            for (var k = 0; k < Missing.Length; k++)
            {
                Missing[k] += other.Missing[k];
            }

            for (var k = 0; k < Levels.Length; k++)
            {
                Levels[k] += other.Levels[k];
                Nodes[k] += other.Nodes[k];
            }
        }
    }

    /// <summary>Takes rivers in: a body's large ones, or those of a region.</summary>
    /// <param name="ends">The rivers.</param>
    /// <param name="grid">The body's fine cells.</param>
    /// <param name="isSmall">Whether they are a region's.</param>
    /// <param name="counts">Which cells of theirs count; null for all.</param>
    public void Add(RiverEnds ends, BodyGrid grid, bool isSmall, Func<int, bool>? counts = null)
    {
        var rivers = ends.Rivers;
        for (var node = 0; node < rivers.Nodes; node++)
        {
            if (rivers.DownOf(node) >= 0 && ends.HasWater(node) && counts?.Invoke(rivers.CellOf(node)) != false)
            {
                _reaches.Add((ends, node, grid.Direction(rivers.CellOf(node)), isSmall));
            }
        }
    }

    /// <summary>Places on rivers, to look at from above.</summary>
    public IEnumerable<double3> Places(Random random)
    {
        while (_reaches.Count > 0)
        {
            var (ends, node, _, _) = _reaches[random.Next(_reaches.Count)];
            yield return ends.Reach(node).At(0.5).Direction;
        }
    }

    /// <summary>Counts what shows straight down from a height over a place.</summary>
    /// <param name="place">A unit direction.</param>
    /// <param name="height">Metres over the Surface's radius.</param>
    /// <param name="pixels">Gets what each pixel of a square picture shows: 1 for water, 2 for a river that is missing, 3 for a river's line and 4 for a line where no river is; null for none.</param>
    public Count Look(double3 place, double height, byte[]? pixels = null)
    {
        var view = new View(_ground, place, height);
        var count = new Count();
        view.CountNodes(count.Nodes);
        if (pixels is not null)
        {
            view.Draw(pixels);
        }

        var isBeside = pixels is null ? null : new bool[pixels.Length];
        var near = (1.5 * view.Across / _ground.Radius) + (40_000 / _ground.Radius);
        foreach (var (ends, node, cell, isSmall) in _reaches)
        {
            if ((cell - place).Length() < near)
            {
                Follow(view, ends.Reach(node), isSmall, count, pixels, isBeside);
                for (var arm = isBeside is null ? 0 : ends.Rivers.ArmsOf(node); arm > 0; arm--)
                {
                    var side = ends.Rivers.Arm(node, arm - 1);
                    for (var k = 0; k <= 100; k++)
                    {
                        if (side.At(k / 100.0) is var point && view.Sees(point.Direction))
                        {
                            view.Allow(isBeside!, point.Direction, (Beside * view.Pixel) + (point.Width / 2));
                        }
                    }
                }
            }
        }

        for (var at = 0; pixels is not null && at < pixels.Length; at++)
        {
            if (pixels[at] == 3 && !isBeside![at])
            {
                count.Strays++;
                pixels[at] = 4;
            }
        }

        return count;
    }

    private void Follow(View view, in RiverReach reach, bool isSmall, Count count, byte[]? pixels, bool[]? isBeside)
    {
        // Two places a pixel, and some more as it winds.
        var steps = Math.Max(4, Math.Min(reach.Steps, (int)(3 * (reach.At(1).Direction - reach.At(0).Direction).Length() * _ground.Radius / view.Pixel)));
        Span<double> at = new double[steps + 1];
        var places = new double3[steps + 1];
        for (var k = 0; k <= steps; k++)
        {
            at[k] = reach.End * k / steps;
        }

        reach.Lay(at, places);
        var course = new double3[steps + 1];
        reach.LayCourse(at, course);
        var isGap = false;
        for (var k = 0; k < steps; k++)
        {
            var (here, next, width) = (places[k], places[k + 1], RiverShape.WidthOf(reach.DischargeAt(at[k])));
            if (isBeside is not null)
            {
                view.Allow(isBeside, here, (Beside * view.Pixel) + (width / 2));
                view.Allow(isBeside, course[k], (Beside * view.Pixel) + (width / 2));
            }

            // Under ice a river is meant to be hidden.
            if (!view.Sees(here) || view.WidthAt(here, width, FarLines) < FullLineFrom * view.Pixel || (_ice is not null && _ice.IsOver(here, _ground.Sample(here).Height)))
            {
                isGap = false;
                continue;
            }

            var way = next - here;
            var length = way.Length() * _ground.Radius;
            count.Length += length;
            count.Levels[view.LevelAt(here)] += length;
            if (view.Shows(here, way, Math.Max(Beside * view.Pixel, width / 2) + ((course[k] - here).Length() * _ground.Radius)) || view.ShowsBetween(here, course[k], Beside * view.Pixel))
            {
                isGap = false;
                continue;
            }

            count.Gaps += isGap ? 0 : 1;
            isGap = true;
            var cause = isSmall && !_field.HoldsSmall(view.LevelAt(here)) ? Cause.Level : view.WhyNot(here, places, width);
            count.Missing[(int)cause] += length;
            if (pixels is not null)
            {
                view.Mark(pixels, here);
            }
        }
    }

    // A camera and the Nodes drawn for it.
    private sealed class View
    {
        private readonly ISurface _ground;
        private readonly double3 _camera;
        private readonly double3 _down;
        private readonly double3 _east;
        private readonly double3 _north;
        private readonly Dictionary<NodeId, SelectedNode> _nodes = [];
        private readonly Dictionary<NodeId, (SurfaceChunk Chunk, LiquidSample[] Exact)> _built = [];
        private readonly int _finest;

        public View(ISurface ground, double3 place, double height)
        {
            _ground = ground;
            (_camera, _down) = (place * (ground.Radius + height), place);
            _east = Math.Abs(place.Z) < 0.9 ? double3.Cross(new double3(0, 0, 1), place) : double3.Cross(new double3(1, 0, 0), place);
            _east *= 1 / _east.Length();
            _north = double3.Cross(place, _east);
            Across = 2 * height * TanHalf;
            Pixel = Across / Lines;
            var detail = new DetailView(_camera, Lines / (2 * TanHalf), PixelError, NodeId.MaxLevel, CubeSphere.ContactLevel(ground.Radius), Math.Max(1, OrbitReach * Math.Min(1, height / OrbitReachFrom))) { LeastSpacing = LeastSpacing };
            foreach (var selected in new DetailSelector(32_768).Select(ground, detail))
            {
                _nodes[selected.Node] = selected;
                _finest = Math.Max(_finest, selected.Node.Level);
            }
        }

        /// <summary>Metres of ground from top to bottom, and for a pixel, in the picture's middle.</summary>
        public double Across { get; }

        public double Pixel { get; }

        public bool Sees(double3 place)
        {
            var (x, y) = On(place);
            return Math.Abs(x) < 0.5 && Math.Abs(y) < 0.5 && double3.Dot(place, _camera) > _ground.Radius;
        }

        // In the picture, a half at its edges.
        private (double X, double Y) On(double3 place)
        {
            var off = (place * _ground.Radius) - _camera;
            var deep = -2 * TanHalf * double3.Dot(off, _down);
            return (double3.Dot(off, _east) / deep, double3.Dot(off, _north) / deep);
        }

        public void Mark(byte[] pixels, double3 place)
        {
            var (x, y) = On(place);
            pixels[((int)((0.5 - y) * Lines) * Lines) + (int)((x + 0.5) * Lines)] = 2;
        }

        // What lies so many metres around a place may show a line.
        public void Allow(bool[] isBeside, double3 place, double around)
        {
            var (x, y) = On(place);
            var (column, row, most) = ((int)((x + 0.5) * Lines), (int)((0.5 - y) * Lines), (int)Math.Ceiling(around / Pixel));
            for (var j = Math.Max(0, row - most); j <= Math.Min(Lines - 1, row + most); j++)
            {
                for (var i = Math.Max(0, column - most); i <= Math.Min(Lines - 1, column + most); i++)
                {
                    isBeside[(j * Lines) + i] |= ((i - column) * (i - column)) + ((j - row) * (j - row)) <= most * most;
                }
            }
        }

        public void Draw(byte[] pixels)
        {
            for (var y = 0; y < Lines; y++)
            {
                for (var x = 0; x < Lines; x++)
                {
                    var (right, up) = (((x + 0.5) / Lines) - 0.5, 0.5 - ((y + 0.5) / Lines));
                    var ray = ((_east * right) + (_north * up)) * (2 * TanHalf) - _down;
                    ray *= 1 / ray.Length();
                    var (b, c) = (double3.Dot(_camera, ray), double3.Dot(_camera, _camera) - (_ground.Radius * _ground.Radius));
                    if ((b * b) - c is > 0 and var root)
                    {
                        var place = _camera + (ray * (-b - Math.Sqrt(root)));
                        pixels[(y * Lines) + x] = Shown(place * (1 / place.Length()), isExact: false);
                    }
                }
            }
        }

        private NodeId NodeAt(double3 place)
        {
            for (var level = _finest; level >= 0; level--)
            {
                if (CubeSphere.NodeAt(place, level) is var node && _nodes.ContainsKey(node))
                {
                    return node;
                }
            }

            throw new InvalidOperationException("No Node is drawn there.");
        }

        public void CountNodes(int[] levels)
        {
            foreach (var node in _nodes.Keys)
            {
                var isSeen = false;
                for (var k = 0; k < 25 && !isSeen; k++)
                {
                    isSeen = Sees(CubeSphere.LatticeDirection(node, k % 5, k / 5, 4));
                }

                levels[node.Level] += isSeen ? 1 : 0;
            }
        }

        public int LevelAt(double3 place) => NodeAt(place).Level;

        // How wide a river is meant to be drawn there, on the way from its Node's grid to the coarser one's.
        public double WidthAt(double3 place, double width, RiverLines lines)
        {
            var node = NodeAt(place);
            var spacing = DetailView.Spacing(_ground.Radius, node.Level);
            return double.Lerp(lines.Drawn(width, spacing), lines.Drawn(width, 2 * spacing), MorphAt(_nodes[node], place * _ground.Radius));
        }

        private double MorphAt(in SelectedNode selected, double3 point)
        {
            // TerrainMorph.Range ends a hundredth early.
            var (start, end) = (selected.MorphStart, selected.MorphEnd - ((selected.MorphEnd - selected.MorphStart) * 0.01));
            return double.IsInfinity(selected.MorphEnd) ? 0 : Math.Clamp(((point - _camera).Length() - start) / (end - start), 0, 1);
        }

        // Whether a pixel across the river is drawn.
        public bool Shows(double3 place, double3 way, double reach)
        {
            var aside = double3.Cross(place, way);
            aside *= 1 / (aside.Length() * _ground.Radius);
            for (var off = 0.0; off <= reach; off += Pixel / 3)
            {
                if (Is(off) || Is(-off))
                {
                    return true;
                }
            }

            return false;

            bool Is(double off)
            {
                var there = place + (aside * off);
                return IsWater(there * (1 / there.Length()), isExact: false);
            }
        }

        // Whether one is drawn on the way from a bend to where its river's course is, or so far past that.
        public bool ShowsBetween(double3 bend, double3 course, double past)
        {
            var way = course - bend;
            var length = way.Length() * _ground.Radius;
            if (length < Pixel)
            {
                return false;
            }

            for (var on = 0.0; on <= length + past; on += Pixel / 3)
            {
                var there = bend + (way * (on / length));
                if (IsWater(there * (1 / there.Length()), isExact: false))
                {
                    return true;
                }
            }

            return false;
        }

        public Cause WhyNot(double3 place, double3[] river, double width)
        {
            var node = NodeAt(place);
            var (corners, _) = CornersAt(node, place);
            var exact = Built(node).Exact;
            var isOther = false;
            foreach (var (i, j) in corners)
            {
                ref readonly var sample = ref exact[SurfaceChunk.IndexOf(i, j)];
                if (sample is { RiverWidth: 0, OtherWidth: 0 })
                {
                    return Cause.Unknown;
                }

                var corner = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                var away = river.Min(there => (there - corner).Length()) * _ground.Radius;
                isOther |= !(Is(sample.Across, sample.RiverWidth) || Is(sample.OtherAcross, sample.OtherWidth)
                    || Is(sample.Narrowest.Through.Across, sample.Narrowest.Through.Width) || Is(sample.Narrowest.Joining.Across, sample.Narrowest.Joining.Width));

                bool Is(double across, double wide) => wide > 0 && Math.Abs(Math.Abs(across) - away) < (0.1 * away) + width;
            }

            return isOther ? Cause.Other : IsWater(place, isExact: true) ? Cause.Rounding : Cause.Bend;
        }

        private (SurfaceChunk Chunk, LiquidSample[] Exact) Built(NodeId node)
        {
            if (!_built.TryGetValue(node, out var built))
            {
                built = (new SurfaceChunk(), new LiquidSample[SurfaceChunk.TileLength]);
                _ground.Build(node, built.Chunk);
                _ground.BuildLiquid(node, built.Exact);
                built.Chunk.BuildLiquid(_ground);
                _built[node] = built;
            }

            return built;
        }

        // The triangle a place lies in, and what each of its corners weighs there.
        private static ((int I, int J)[] Corners, double3 Weights) CornersAt(NodeId node, double3 place)
        {
            _ = CubeSphere.FaceOf(place, out var s, out var t);
            var size = (double)((long)SurfaceChunk.Quads << node.Level);
            var (u, v) = ((s * size) - ((double)node.X * SurfaceChunk.Quads), (t * size) - ((double)node.Y * SurfaceChunk.Quads));
            var (i, j) = (Math.Clamp((int)u, 0, SurfaceChunk.Quads - 1), Math.Clamp((int)v, 0, SurfaceChunk.Quads - 1));
            (u, v) = (u - i, v - j);
            return u >= v ? ([(i, j), (i + 1, j), (i + 1, j + 1)], new double3(1 - u, u - v, v)) : ([(i, j), (i + 1, j + 1), (i, j + 1)], new double3(1 - v, u, v - u));
        }

        // water.slang's waterPrepass at a place, and the depth test where nothing is laid on the ground.
        private bool IsWater(double3 place, bool isExact) => Shown(place, isExact) != 0;

        // 1 for water by its depth, 3 for a line.
        private byte Shown(double3 place, bool isExact)
        {
            var node = NodeAt(place);
            var (chunk, _) = Built(node);
            if (chunk.Liquid is null)
            {
                return 0;
            }

            var (corners, weights) = CornersAt(node, place);
            var (a, b, c) = (SideAt(node, corners[0], isExact), SideAt(node, corners[1], isExact), SideAt(node, corners[2], isExact));
            if (Math.Min(a.Own, Math.Min(b.Own, c.Own)) < NoLiquid)
            {
                return 0;
            }

            var (share, depth) = (Mixed(a.Share, b.Share, c.Share), Mixed(a.Depth, b.Depth, c.Depth));
            if (!(share > 0 && depth <= 0))
            {
                return depth > 0 ? (byte)1 : (byte)0;
            }

            var origin = chunk.Points[SurfaceChunk.IndexOf(corners[0].I, corners[0].J)];
            var (one, two) = (Flat(corners[1]), Flat(corners[2]));
            var area = (one.X * two.Y) - (one.Y * two.X);
            for (var river = 0; river < 3; river++)
            {
                var across = new double3(a.Across[river], b.Across[river], c.Across[river]);
                var half = Mixed(a.Half[river], b.Half[river], c.Half[river]);
                var (first, second) = (across.Y - across.X, across.Z - across.X);
                var (slopeX, slopeY) = (((first * two.Y) - (second * one.Y)) / area, ((second * one.X) - (first * two.X)) / area);
                if ((slopeX * slopeX) + (slopeY * slopeY) > SteepestAcross * SteepestAcross)
                {
                    continue;
                }

                var pixel = Math.Max(Pixel * (Math.Abs(slopeX) + Math.Abs(slopeY)), 1e-3);
                var wide = 2 * half / pixel;
                half = half > 0 && wide < 1 ? 0.5 * pixel * Math.Clamp((wide - NoLineBelow) / (FullLineFrom - NoLineBelow), 0, 1) : half;
                if (half - Math.Abs(double3.Dot(across, weights)) > 0)
                {
                    return 3;
                }
            }

            return 0;

            double Mixed(double x, double y, double z) => (x * weights.X) + (y * weights.Y) + (z * weights.Z);

            (double X, double Y) Flat((int I, int J) corner)
            {
                var off = chunk.Points[SurfaceChunk.IndexOf(corner.I, corner.J)] - origin;
                return (double3.Dot(off, _east), double3.Dot(off, _north));
            }
        }

        private readonly record struct Side(double Own, double3 Across, double3 Half, double Share, double Depth);

        // placedWater: a vertex's own sample, morphed towards its parent's two.
        private Side SideAt(NodeId node, (int I, int J) at, bool isExact)
        {
            var (chunk, exact) = Built(node);
            var (index, selected) = (SurfaceChunk.IndexOf(at.I, at.J), _nodes[node]);
            var k = MorphAt(selected, chunk.Points[index]);
            var edge = (at.I == 0 ? NodeEdges.MinX : at.I == SurfaceChunk.Quads ? NodeEdges.MaxX : NodeEdges.None) | (at.J == 0 ? NodeEdges.MinY : at.J == SurfaceChunk.Quads ? NodeEdges.MaxY : NodeEdges.None);
            k = (selected.CoarserEdges & edge) != 0 ? 1 : (selected.FinerEdges & edge) != 0 ? 0 : k;
            var spacing = DetailView.Spacing(_ground.Radius, node.Level);
            var own = BesideRiver(chunk, exact, index, spacing * (1 + k), isExact);
            if (k == 0 || node.Level == 0)
            {
                return own;
            }

            var (coarse, coarseExact) = Built(node.Parent);
            if (coarse.LiquidDepths.IsEmpty)
            {
                return own;
            }

            var (left, low) = ((node.X & 1) * SurfaceChunk.Quads, (node.Y & 1) * SurfaceChunk.Quads);
            var (di, dj) = (at.I & 1, at.J & 1);
            var (a, b) = (OfParent(at.I - di, at.J - dj), OfParent(at.I + di, at.J + dj));
            return Math.Min(a.Own, b.Own) < NoLiquid ? own : Between(own, Between(a, b, 0.5) with { Own = own.Own }, k);

            Side OfParent(int i, int j) => BesideRiver(coarse, coarseExact, SurfaceChunk.IndexOf((left + i) / 2, (low + j) / 2), 2 * spacing, isExact);

            static Side Between(in Side x, in Side y, double k) =>
                new(x.Own + ((y.Own - x.Own) * k), x.Across + ((y.Across - x.Across) * k), x.Half + ((y.Half - x.Half) * k), x.Share + ((y.Share - x.Share) * k), x.Depth + ((y.Depth - x.Depth) * k));
        }

        private static Side BesideRiver(SurfaceChunk chunk, LiquidSample[] exact, int index, double spacing, bool isExact)
        {
            var (line, depth) = (chunk.RiverLines[index], (double)chunk.LiquidDepths[index]);
            var (one, other) = (SurfaceChunk.UnpackRiver(line), SurfaceChunk.UnpackRiver(line >> 15));
            var third = chunk.ThirdLines.IsEmpty ? (Across: 0, Width: SurfaceChunk.NoRiver) : SurfaceChunk.UnpackRiver(chunk.ThirdLines[index]);
            if (isExact)
            {
                ref readonly var sample = ref exact[index];
                (one, other) = sample.IsJoining ? ((sample.OtherAcross, Or(sample.OtherWidth)), (sample.Across, Or(sample.RiverWidth))) : ((sample.Across, Or(sample.RiverWidth)), (sample.OtherAcross, Or(sample.OtherWidth)));
            }

            var (across, width) = (new double3(one.Across, other.Across, third.Across), new double3(one.Width, other.Width, third.Width));
            var share = new double3(ShareOf(width.X), ShareOf(width.Y), ShareOf(width.Z));
            var half = new double3(HalfOf(width.X, share.X), HalfOf(width.Y, share.Y), HalfOf(width.Z, share.Z));
            var most = Math.Max(share.X, Math.Max(share.Y, share.Z));
            var bed = Math.Min(InOf(across.X, width.X, share.X), Math.Min(InOf(across.Y, width.Y, share.Y), InOf(across.Z, width.Z, share.Z)));
            bed = bed == 2 ? most : bed;
            var shown = (line >> 31) != 0 ? depth + ((Math.Min(depth, -0.01) - depth) * bed) : depth;
            return new Side(depth, across, half, most, shown);

            static float Or(float width) => width == 0 ? SurfaceChunk.NoRiver : width;

            double ShareOf(double wide) => wide > 0 ? Math.Clamp((4 * spacing / Math.Max(wide, 1e-3)) - 1, 0, 1) : 0;

            static double HalfOf(double wide, double share) => 0.5 * wide * (wide > 0 ? share : 1);

            static double InOf(double across, double wide, double share) => Math.Abs(across) < 0.5 * wide ? share : 2;
        }
    }
}
