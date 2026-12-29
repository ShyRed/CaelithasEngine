using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms;

/// <summary>Where a creature may go around a place on the home body: how far every metre of it is from trees, rocks, a wall, other obstacles, steep ground and the rim.</summary>
/// <remarks>
/// Made once from the body's exact ground and the forest's authoritative Scatter, at its full density: a Graphics Quality with
/// fewer trees draws some of them. Places are metres east and north of the middle. After that a look costs four array reads.
/// </remarks>
[Deterministic]
public sealed class WalkerGround
{
    // The furthest clearance it knows, in metres: more than any walker needs.
    private const double Most = 6;

    // Half a cell's diagonal: what a place may lie nearer to something than its cell's middle does.
    private const double Rounding = 0.71;

    // Half a field wall's width at its foot, with room for a strip's length between two discs.
    private const double WallRadius = 0.6;

    private readonly float[] _clearance;
    private readonly int _side;
    private readonly double3 _middle;
    private readonly double3 _east;
    private readonly double3 _north;
    private readonly double _radius;

    /// <summary>Looks at the ground within <paramref name="reach"/> metres of a direction.</summary>
    public WalkerGround(ISurface ground, ForestRecipe forest, double3 direction, double reach, ReadOnlySpan<GrassStrip> wall = default, ReadOnlySpan<Obstacle> obstacles = default, double maxSlopeDegrees = 25)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(forest);
        (_radius, Reach) = (ground.Radius, reach);
        _side = (2 * (int)Math.Ceiling(reach)) + 1;
        _middle = Unit(direction);
        _east = Unit(new double3(-_middle.Y, _middle.X, 0));
        _north = Cross(_middle, _east);
        _clearance = new float[_side * _side];
        Array.Fill(_clearance, (float)Most);
        AddSteepGround(ground, forest, DetMath.Cos(maxSlopeDegrees * Math.PI / 180));
        AddScatter(ground, forest);
        foreach (ref readonly var strip in wall)
        {
            // Strips are about a metre long, so a disc at each end covers one.
            Keep(PlaceAt(Unit(strip.From)), WallRadius);
            Keep(PlaceAt(Unit(strip.To)), WallRadius);
        }

        foreach (ref readonly var obstacle in obstacles)
        {
            Keep(PlaceAt(obstacle.Direction), obstacle.Radius);
        }
    }

    /// <summary>How far from the middle it goes, in metres.</summary>
    public double Reach { get; }

    /// <summary>The unit direction of a place.</summary>
    public double3 DirectionAt(double2 place) => Unit(_middle + (((_east * place.X) + (_north * place.Y)) * (1 / _radius)));

    /// <summary>The place of a unit direction.</summary>
    public double2 PlaceAt(double3 direction)
    {
        var way = direction * (_radius / Dot(direction, _middle));
        return new double2(Dot(way, _east), Dot(way, _north));
    }

    /// <summary>A heading of a place's axes as a direction along the body.</summary>
    public double3 Along(double2 way) => (_east * way.X) + (_north * way.Y);

    /// <summary>The part of a direction along the ground, east and north.</summary>
    public double2 Flat(double3 way) => new(Dot(way, _east), Dot(way, _north));

    /// <summary>The room around a place, in metres: at least that far from anything. 0 on something, on steep ground and outside.</summary>
    [HotPath]
    public double Clearance(double2 place)
    {
        // Blended between the four middles around it: from cell to cell it may change by a metre, and whoever walks there would
        // see a wall only once it stands at it.
        var (across, along) = (place.X + (_side / 2), place.Y + (_side / 2));
        var (x, y) = ((int)Math.Floor(across), (int)Math.Floor(along));
        if (x < 0 || y < 0 || x + 1 >= _side || y + 1 >= _side)
        {
            return 0;
        }

        var (u, v) = (across - x, along - y);
        var at = (y * _side) + x;
        var near = _clearance[at] + ((_clearance[at + 1] - _clearance[at]) * u);
        var far = _clearance[at + _side] + ((_clearance[at + _side + 1] - _clearance[at + _side]) * u);
        return Math.Max(0, near + ((far - near) * v) - Rounding);
    }

    private double2 Middle(int x, int y) => new(x - (_side / 2), y - (_side / 2));

    private void AddSteepGround(ISurface ground, ForestRecipe forest, double leastUp)
    {
        for (var y = 0; y < _side; y++)
        {
            for (var x = 0; x < _side; x++)
            {
                var place = Middle(x, y);
                var direction = DirectionAt(place);
                var sample = ground.Sample(direction);
                var isOut = (place.X * place.X) + (place.Y * place.Y) > Reach * Reach;
                if (isOut || Dot(sample.Normal, direction) < leastUp || sample.Height > forest.TreeLine - forest.ShrubFringe || sample.Height < ground.SampleLiquid(direction).Level + 0.3)
                {
                    Keep(place, 0.5);
                }
            }
        }
    }

    // Every tree, shrub and rock of the Nodes that the reach touches.
    private void AddScatter(ISurface ground, ForestRecipe forest)
    {
        var scatter = new ScatterGenerator().Generate(forest.Scatter(ground.Radius), new GenContext(new GenScratch(0)));
        var (around, chunk) = (new ScatterGround(), new ScatterChunk(scatter));
        var done = new HashSet<NodeId>();
        for (var y = -Reach; ; y = Math.Min(Reach, y + 30))
        {
            for (var x = -Reach; ; x = Math.Min(Reach, x + 30))
            {
                var node = CubeSphere.NodeAt(DirectionAt(new double2(x, y)), scatter.Level);
                if (done.Add(node))
                {
                    around.Build(ground, node);
                    scatter.Place(around, chunk);
                    for (var layer = 0; layer < scatter.CpuLayers; layer++)
                    {
                        foreach (var instance in chunk.Layer(layer))
                        {
                            var at = chunk.Origin + new double3(instance.Position.X, instance.Position.Y, instance.Position.Z);
                            Keep(PlaceAt(Unit(at)), Radius(layer) * instance.Scale);
                        }
                    }
                }

                if (x >= Reach)
                {
                    break;
                }
            }

            if (y >= Reach)
            {
                break;
            }
        }
    }

    // How wide something of a layer is at a creature's height, at scale 1.
    private static double Radius(int layer) => layer switch
    {
        ForestRecipe.TreeLayer => 0.5,
        ForestRecipe.ShrubLayer => 0.9,
        ForestRecipe.RockLayer => 0.8,
        ForestRecipe.YoungLayer => 1.0,
        _ => 0.9,
    };

    // Keeps the cells around a disc as far from it as they are.
    private void Keep(double2 place, double radius)
    {
        var reach = radius + Most;
        var (x0, x1) = (Cell(place.X - reach), Cell(place.X + reach));
        var (y0, y1) = (Cell(place.Y - reach), Cell(place.Y + reach));
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var way = Middle(x, y) - place;
                var room = Math.Max(0, Math.Sqrt((way.X * way.X) + (way.Y * way.Y)) - radius);
                ref var clearance = ref _clearance[(y * _side) + x];
                clearance = Math.Min(clearance, (float)room);
            }
        }

        int Cell(double at) => Math.Clamp((int)Math.Floor(at + (_side * 0.5)), 0, _side - 1);
    }

    private static double3 Unit(double3 v) => v * (1 / Math.Sqrt(Dot(v, v)));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));
}
