using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Galaxy;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One <see cref="GalaxySky.Query(in UniversePosition, Span{SkyObject})"/> of the physical Milky Way to magnitude 6.5,
/// from the Sun's place 8.2 kpc out and 25 pc up. <c>Universe.GalaxySky</c> steps 0.01 light-year a query, so each Star
/// Tier redraws its stars now and then, as it does for an observer moving slowly. <c>Universe.GalaxySkyJump</c> jumps
/// 64 Sectors each query, so the glow and every Tier are drawn afresh: the cost of a cold sky.
/// <c>Universe.GalaxySkyInner</c> steps like the first from 190 pc off the centre, where the sky holds more stars than
/// the output, so it measures the work the output's length bounds (M2 slice 6).
/// </summary>
internal sealed class GalaxySkyQuery(bool jump, bool inner = false) : Benchmark
{
    private readonly SkyObject[] _output = new SkyObject[GalaxySky.GlowTileCount + 16_000];
    private GalaxySky? _sky;
    private UniversePosition _at;
    private long _step;
    private int _stars;

    public override string Name => inner ? "Universe.GalaxySkyInner" : jump ? "Universe.GalaxySkyJump" : "Universe.GalaxySky";

    public override void Setup(BenchContext context)
    {
        _sky = new GalaxySky(new GalaxyRecipe(Seed.From((ulong)context.Seed), GalaxyShape.MilkyWay));
        _at = new UniversePosition(default, inner ? new long3(40, -25, 3) : new long3(3_343, 0, 10), default);
        _sky.Query(_at, _output);
    }

    public override void Invoke()
    {
        var at = jump
            ? _at with { Sector = new long3(_at.Sector.X + ((++_step & 1) * 64), _at.Sector.Y, _at.Sector.Z) }
            : _at with { Offset = new double3(++_step * 0.01 * GalaxyShape.LightYear % UniversePosition.SectorEdge, 0, 0) };
        _stars = _sky!.Query(at, _output).Stars;
    }
}

/// <summary>
/// One <see cref="GalaxyGenerator.Generate"/> per operation, over 64 Sectors near the Sun's place in the physical Milky
/// Way: every Star Tier's Sector Block around each. Allocates the output; not a hot path.
/// </summary>
internal sealed class GalaxySectorGenerate : Benchmark
{
    private const int Sectors = 64;

    private readonly GalaxyGenerator _generator = new();
    private readonly SectorRecipe[] _recipes = new SectorRecipe[Sectors];
    private GenContext _context;
    private int _stars;

    public override string Name => "Universe.GalaxySector";

    public override int OperationsPerInvoke => Sectors;

    public override void Setup(BenchContext context)
    {
        var galaxy = new GalaxyRecipe(Seed.From((ulong)context.Seed), GalaxyShape.MilkyWay);
        for (var i = 0; i < Sectors; i++)
        {
            _recipes[i] = new SectorRecipe(galaxy, new long3(3_343 + (i % 4), i / 16, 10 + ((i / 4) % 4)));
        }

        _context = new GenContext(new GenScratch(0));
    }

    public override void Invoke()
    {
        foreach (var recipe in _recipes)
        {
            _stars += _generator.Generate(recipe, _context).Stars.Length;
        }
    }
}
