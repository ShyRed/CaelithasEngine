using Brutal.Numerics;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>
/// The Surface seam: one Orbital Body's ground, spoken in cube-sphere Nodes so the renderer, physics and gameplay read
/// the same data.
/// </summary>
/// <remarks>
/// <para>
/// Implementations are pure (ADR 0006): every answer depends only on the Surface's Recipe and Generator version, and
/// every member is safe to call from any thread at once. The built-in kinds live in <c>CaelithasEngine.Procedural</c>.
/// </para>
/// <para>
/// Positions are in the body-fixed frame, in metres from the body's centre. Heights are metres above
/// <see cref="Radius"/>, along the direction. A Node's level is its Detail Level, so <see cref="Build"/> needs no level
/// of its own. Collision Surface Chunks and Scatter hooks join this seam later (<c>docs/design/universe.md</c>).
/// </para>
/// <para>
/// A Surface has no liquid unless it says so: <see cref="SampleLiquid"/> answers none by default, and
/// <see cref="BuildLiquid"/> asks it for every sample. So a Surface with a sea needs only the first, and may write the
/// second to be faster. One whose liquid stands at more than one level writes <see cref="LiquidBounds"/> too. A Surface
/// that wraps another must forward all three, or it answers none. It forwards <see cref="IsForLookingOnly"/> and
/// <see cref="SampleClass"/> as well.
/// </para>
/// </remarks>
public interface ISurface
{
    /// <summary>The reference radius in metres, the zero of every height.</summary>
    double Radius { get; }

    /// <summary>Whether this ground is only to be drawn, as finer ground will take its place later: false for a
    /// body's own ground.</summary>
    /// <remarks>Whoever keeps a height or stands something on it checks this first and refuses: placing does today
    /// (<c>ScatterGround.Build</c>), and saving and collision must. A camera may fly over it. Every Surface answers it itself,
    /// without a default, so that one that wraps another can't lose the answer.</remarks>
    bool IsForLookingOnly { get; }

    /// <summary>Conservative bounds on a Node's heights, cheap enough for every Detail Level selection.</summary>
    /// <remarks>Tighter bounds at finer Nodes refine less. <see cref="CubeSphere.Bounds"/> turns them into a bounding
    /// sphere. They hold the ground only: liquid may stand above them
    /// (<see cref="LiquidBounds"/>).</remarks>
    HeightRange Bounds(NodeId node);

    /// <summary>
    /// A bound on how far any point of a level's drawn grid lies from the ground, in metres: the grid's points joined by
    /// flat triangles, each quad split from vertex <c>(i, j)</c> to <c>(i + 1, j + 1)</c>, as terrain draws them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Selection splits a Node while this shows more than the pixel error, as long as its points aren't close together on
    /// screen anyway (<see cref="DetailView.Reach"/>), so a smaller
    /// bound draws coarser Nodes. It is the ordinary one, for the body as a whole: where a part of the ground is much
    /// rougher, such as a deep, narrow channel, <see cref="NodeError"/> says so for the Nodes it lies in, and
    /// this need not hold there. It must not grow with the level.
    /// </para>
    /// <para>
    /// The default is the level's nominal vertex spacing, <see cref="DetailView.Spacing"/>: a proxy, exact for no
    /// ground but far above the deviation of any smooth one.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is outside 0 to
    /// <see cref="NodeId.MaxLevel"/>.</exception>
    double LevelError(int level)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)level, (uint)NodeId.MaxLevel, nameof(level));
        return DetailView.Spacing(Radius, level);
    }

    /// <summary><see cref="LevelError"/> within one Node, edges included: a bound on how far a level's drawn grid lies from
    /// the ground there.</summary>
    /// <remarks>
    /// <para>
    /// The default is the level's own, for ground that is about as rough everywhere. A Surface with something deep and narrow in
    /// it says so here, and only the Nodes it lies in are refined for it, and those around them level by level down to the rest. It counts
    /// from <see cref="DetailView.Rougher"/> times the level's error on.
    /// </para>
    /// <para>
    /// Never less than <see cref="LevelError"/>. It must not grow with the level, nor from a Node to one inside it. It
    /// comes from the Recipe alone, never from what was built so far. Selection keeps the answers for the Nodes it sees, but
    /// asks up to some twenty times for each new one, and for all of them when the ground changes: keep it as cheap as
    /// <see cref="Bounds"/>.
    /// </para>
    /// <para>
    /// It is for what is drawn. On walls a point in 1,000 may lie farther off, up to three times as far, and seven times where points stand about a metre apart, so nothing that things stand on may count on it.
    /// </para>
    /// <para>
    /// A Surface that wraps another must forward it, or what is deep and narrow is drawn coarse.
    /// </para>
    /// </remarks>
    /// <param name="area">The Node, of any level.</param>
    /// <param name="level">The level of the grid, the Node's or a finer one.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is outside 0 to
    /// <see cref="NodeId.MaxLevel"/>.</exception>
    double NodeError(NodeId area, int level) => LevelError(level);

    /// <summary>Whether its Surface Chunks leave out what is too narrow for their grid, such as a gully seen from afar, so that they differ by
    /// <see cref="SurfaceChunk.GridStep"/>. False by default.</summary>
    /// <remarks>A level may then lie differently from the next: terrain morphs from one to the other. The finest levels, which things stand on, have
    /// to show the ground as <see cref="Sample"/> has it. A Surface that wraps another forwards this.</remarks>
    bool FitsGrid => false;

    /// <summary>What a far Detail Level shows of a Node, without generating it.</summary>
    SurfaceEstimate Estimate(NodeId node);

    /// <summary>Generates a Node's Surface Chunk into a buffer the caller owns and reuses.</summary>
    /// <remarks>The Surface writes all of the chunk: <see cref="SurfaceChunk.Node"/> and every
    /// height, normal and point, border included. The caller only provides the buffer. Building allocates
    /// nothing, and may run on any thread.</remarks>
    void Build(NodeId node, SurfaceChunk chunk);

    /// <summary>The ground below a unit direction: what gameplay, audio and pathfinding read, unless it
    /// <see cref="IsForLookingOnly"/>.</summary>
    SurfaceSample Sample(double3 direction);

    /// <summary>What covers the ground at a unit direction: one of the body's Surface Classes, or null where it has none.</summary>
    /// <remarks>
    /// <para>
    /// The row itself, so a caller may keep it and compare it, and asking allocates nothing. The default has none, as on any Surface that
    /// isn't a generated body's: whoever asks needs an answer for that.
    /// </para>
    /// <para>A Surface that wraps another must forward it, or it answers none.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var isSlippery = surface.SampleClass(direction)?.Name is "ice";
    /// </code>
    /// </example>
    SurfaceClass? SampleClass(double3 direction) => null;

    /// <summary>The liquid at a unit direction: its level, what it is and how it flows, or
    /// <see cref="LiquidSample.None"/>.</summary>
    /// <remarks>
    /// The level goes on past the shore, under dry ground, so liquid shows where it is above <see cref="Sample"/>'s
    /// height and nowhere else. A lake's or river's may end somewhere beyond its banks, so at a coarse Node a sample
    /// without liquid can sit beside a wet one: whoever joins levels then takes the wet neighbour's.
    /// </remarks>
    LiquidSample SampleLiquid(double3 direction) => LiquidSample.None;

    /// <summary>Bounds on the liquid's level over a Node, in metres above <see cref="Radius"/>, cheap enough for every
    /// Detail Level selection: negative infinity where there is none, as <see cref="LiquidSample.Level"/> has it.</summary>
    /// <remarks>
    /// <para>
    /// A Node without liquid has both ends at negative infinity, and one that liquid covers only in part has its
    /// <see cref="HeightRange.Min"/> there. Selection judges a Node by the higher of its ground and its liquid, which is
    /// what is seen of it.
    /// </para>
    /// <para>
    /// The default asks nine points of the Node: exact for no liquid and for one sea at one level. A Surface whose levels
    /// differ from place to place, such as one with lakes or rivers, must write its own: where the bounds show none, the
    /// Node's liquid is neither built nor drawn.
    /// </para>
    /// </remarks>
    HeightRange LiquidBounds(NodeId node)
    {
        var level = SampleLiquid(CubeSphere.Lattice(node, 1, 1, 2)).Level;
        var (min, max) = (level, level);
        for (var k = 0; k < 9; k++)
        {
            level = SampleLiquid(CubeSphere.Lattice(node, k % 3, k / 3, 2)).Level;
            min = Math.Min(min, level);
            max = Math.Max(max, level);
        }

        // Points that disagree say nothing of what lies between them, so no lowest level is claimed.
        return new HeightRange(min == max ? min : double.NegativeInfinity, max);
    }

    /// <summary><see cref="SampleLiquid"/> at every sample of a Node's lattice, to the bit, into a buffer the caller owns
    /// and reuses.</summary>
    /// <remarks>
    /// <para>
    /// The buffer has a Surface Chunk tile's layout, border included (<see cref="SurfaceChunk.IndexOf"/>). Samples hold
    /// references, so it can't be stack memory. The Surface writes the first <see cref="SurfaceChunk.TileLength"/> samples,
    /// allocates nothing and may run on any thread. Against <see cref="SurfaceChunk.Heights"/> a shoreline is exact to those heights' rounding to float.
    /// </para>
    /// <para>
    /// A Surface that writes its own keeps the bits equal: it works out the same directions, and where several liquids
    /// could answer it picks by a fixed order, never by which it found first.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="samples"/> is shorter than
    /// <see cref="SurfaceChunk.TileLength"/>.</exception>
    void BuildLiquid(NodeId node, Span<LiquidSample> samples)
    {
        SurfaceChunk.CheckTile(samples.Length, nameof(samples));
        for (var j = -SurfaceChunk.Border; j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
        {
            for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
            {
                samples[SurfaceChunk.IndexOf(i, j)] = SampleLiquid(CubeSphere.Lattice(node, i, j, SurfaceChunk.Quads));
            }
        }
    }

    /// <summary>The table that <see cref="SampleClass"/> picks from; empty for a Surface without classes. Its order gives each class the
    /// number <see cref="BuildClasses"/> writes. The same list each time, with the same rows.</summary>
    IReadOnlyList<SurfaceClass> Classes => [];

    /// <summary>What covers each point of a built Node, for its look: up to two classes, with how much of the second
    /// (<see cref="SurfaceChunk.PackClasses"/>). Where a class begins at a slope the two blend over some degrees, while
    /// <see cref="SampleClass"/> says one or the other.</summary>
    /// <remarks>
    /// The buffer has a Surface Chunk tile's layout (<see cref="SurfaceChunk.IndexOf"/>); the border isn't written. The Surface may run on any
    /// thread. The default asks <see cref="SampleClass"/> at each point, which is slow: a Surface with classes writes its own.
    /// </remarks>
    /// <param name="chunk">The Node, after <see cref="Build"/> and <see cref="SurfaceChunk.BuildLiquid"/>.</param>
    /// <param name="classes">At least <see cref="SurfaceChunk.TileLength"/> long.</param>
    void BuildClasses(SurfaceChunk chunk, Span<ushort> classes)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        SurfaceChunk.CheckTile(classes.Length, nameof(classes));
        for (var j = 0; j < SurfaceChunk.Samples; j++)
        {
            for (var i = 0; i < SurfaceChunk.Samples; i++)
            {
                var (found, number) = (SampleClass(CubeSphere.Lattice(chunk.Node, i, j, SurfaceChunk.Quads)), SurfaceChunk.NoClass);
                for (var row = 0; row < Classes.Count && found is not null && number == SurfaceChunk.NoClass; row++)
                {
                    number = Classes[row].Equals(found) ? row : number;
                }

                classes[SurfaceChunk.IndexOf(i, j)] = SurfaceChunk.PackClasses(number, number, 0);
            }
        }
    }
}
