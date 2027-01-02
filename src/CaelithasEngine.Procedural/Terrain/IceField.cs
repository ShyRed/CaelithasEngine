using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>Where a body's water is under ice that carries (<see cref="LastingIce"/>), and how high the ground is there: the ice's top.</summary>
/// <remarks>
/// <para>
/// The ice floats: its top stands over the liquid's level by a part of its thickness. At its edge the top goes down through the level and on under the water, within some metres, so that
/// the water's line on it is drawn as at any shore, between the points of a grid. Were it to end at once, the line would run along the grid's squares.
/// </para>
/// <para>Immutable, allocates nothing on a read, and any thread may ask.</para>
/// </remarks>
[Deterministic]
internal sealed class IceField
{
    // How much of its thickness stands out of the water, by the weights of both, and the least where the water is deep, as the rims of ice are pushed up, in metres.
    private const double StandsOut = 0.08;
    private const double LeastOut = 0.12;

    // By a shore it comes down to the water, so that nobody steps up from the land. This much is left, more than single precision rounds a height by.
    private const double ByTheShore = 0.01;

    // And it rises from there by so much of the water's depth.
    private const double ByDepth = 0.5;

    // It rises from the water's line to that over so much more thickness, in metres: some 2 m of way, as the edges' noise changes by about 6 mm in each.
    private const double Rises = 0.01;

    // How it goes down from there, in metres for each metre that is missing to the thinnest ice, and for the square of that; and how deep at most. At the line both sides are about as steep:
    // else the line would lie at the points of the grid on one side, and run in teeth. No flatter than that, as shallow water shows the sea floor's mud; at the depth in which somebody
    // floats it is some 35 degrees steep, so they can walk up it.
    private const double Falls = 12;
    private const double FallsOn = 3_000;
    private const double Deepest = 12;

    // Away from its edge and from the land the liquid below counts as lying so far under its level, in metres: from so much more thickness on, and by so much for each metre of that.
    // A plane of water some centimetres under the ice shone through it from space, where depths are known to half a metre.
    private const double Sinks = 40;
    private const double SinksFrom = 0.1;
    private const double SinksBy = 150;

    // And only where the water is deeper than this, in metres, as by a shore the ice's height over the level tells the depth.
    private const double SinksWhere = 0.3;

    private readonly LastingIce _ice;
    private readonly BodyField _mean;
    private readonly BodyField _cosine;
    private readonly BodyField _sine;
    private readonly RaggedEdge? _ragged;
    private readonly double _degrees;
    private readonly double _radius;
    private readonly double _lapse;
    private readonly LiquidSample _sea;

    private IceField(in BodyRecipe recipe, BodyMap map, in LiquidSample sea)
    {
        (_ice, _lapse, _radius, _sea) = (recipe.Ice, BodyNature.Of(recipe).Lapse, recipe.Radius, sea);
        (_mean, _cosine, _sine) = (Read(ClimateStage.Temperature), Read(ClimateStage.Cosine), Read(ClimateStage.Sine));

        // As ragged as the borders of the classes, by the same noise.
        var edges = recipe.SurfaceClasses.Edges;
        (_ragged, _degrees) = (edges.Degrees > 0 ? new RaggedEdge(edges, recipe.Seed) : null, edges.Degrees);

        BodyField Read(string layer) => new(map, layer, unfinished: false, isForSamples: true);
    }

    /// <summary>A body's ice; null where its Recipe asks for none, or its map has no Climate yet.</summary>
    public static IceField? Of(in BodyRecipe recipe, BodyMap map, in LiquidSample sea) =>
        recipe.Ice.Growth > 0 && map.Find<float>(ClimateStage.Temperature) is not null ? new IceField(recipe, map, sea) : null;

    /// <summary>The level of the body's sea; negative infinity without one.</summary>
    public double Sea => _sea.Level;

    /// <summary>The most by which the liquid below it counts as lower than its level, in metres.</summary>
    public static double Below => Sinks;

    /// <summary>The most that any of it stands out of the water, in metres.</summary>
    public double Highest => Math.Max(LeastOut, StandsOut * _ice.Thickest);

    /// <summary>How far ice so thick stands out of deep water, in metres, but for its edge.</summary>
    public static double StandsOver(double thickness) => Math.Max(LeastOut, StandsOut * thickness);

    /// <summary>How deep the water is under ice by a shore, in metres, told by how far its top stands over that water. Right as long as that is less than <see cref="StandsOver"/>, and less than the truth where it isn't.</summary>
    public static double DepthBelow(double over) => Math.Max(0, (over - ByTheShore) / ByDepth);

    /// <summary>The height of ground with a river's water near: the ice's top where there is any.</summary>
    /// <param name="direction">A unit direction.</param>
    /// <param name="height">The ground's.</param>
    /// <param name="water">The water, and then what is left of it.</param>
    [HotPath]
    public double Over(double3 direction, double height, ref RiverWater water)
    {
        var level = water.Highest(Sea);
        if (!(level > height) && water.Width == 0 && water.OtherWidth == 0)
        {
            return height;
        }

        // Beside a river too: what draws it by its line reads both of its banks.
        var thickness = ThicknessAt(direction, level);
        var top = TopAt(thickness, level, height);
        if (thickness >= _ice.Thinnest || top > height)
        {
            water = water.Under((float)Math.Max(thickness, _ice.Thinnest), top > height, SunkAt(thickness, level - height));
        }

        return Math.Max(top, height);
    }

    /// <summary>Whether water at a level freezes so thick that no river is drawn there.</summary>
    /// <param name="direction">A unit direction.</param>
    /// <param name="level">The water's, in metres.</param>
    [HotPath]
    public bool IsOver(double3 direction, double level) => ThicknessAt(direction, level) >= _ice.Thinnest;

    /// <summary>Takes away the line of a river that is under ice, or beside it, where a far Node was told of one.</summary>
    /// <param name="direction">A unit direction.</param>
    /// <param name="height">The ground's there. So far apart no sample knows how high the river itself lies, so it counts as being as high.</param>
    /// <param name="water">The water, with the river.</param>
    [HotPath]
    public void Hide(double3 direction, double height, ref RiverWater water)
    {
        if ((water.Width != 0 || water.OtherWidth != 0) && (water.Ice > 0 || IsOver(direction, Math.Max(height, Sea))))
        {
            water = water.Under(water.Ice, water.Ice > 0, water.Sunk);
        }
    }

    /// <summary>The same where the sea is the only water.</summary>
    public IHeightField Over(IHeightField ground) => new SeaIce(ground, this);

    /// <summary>The sea at a direction, where it is the only water.</summary>
    /// <param name="ground">The ground without ice.</param>
    /// <param name="direction">A unit direction.</param>
    [HotPath]
    public LiquidSample SeaAt(IHeightField ground, double3 direction)
    {
        var height = ground.Height(direction);
        return height < Sea && ThicknessAt(direction, Sea) is var thickness && TopAt(thickness, Sea, height) > height
            ? new LiquidSample(_sea.Kind!, Sea - SunkAt(thickness, Sea - height)) { Ice = (float)Math.Max(thickness, _ice.Thinnest) }
            : _sea;
    }

    /// <summary>The same over a whole Node (<see cref="ISurface.BuildLiquid"/>).</summary>
    [HotPath]
    public void FillSea(IHeightField ground, NodeId node, Span<LiquidSample> samples)
    {
        for (var j = -SurfaceChunk.Border; j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
        {
            for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
            {
                samples[SurfaceChunk.IndexOf(i, j)] = SeaAt(ground, RockyGround.Direction(node, i, j));
            }
        }
    }

    // How thick the ice on water at a level would be, in metres; too thin to carry under the Recipe's least, and below 0 where summers melt more than winters make.
    [HotPath]
    private double ThicknessAt(double3 direction, double level)
    {
        var (cosine, sine) = (_cosine.Sample(direction), _sine.Sample(direction));
        var (mean, swing) = (_mean.Sample(direction) - LiquidKind.Water.FreezingPoint - (_lapse * Math.Max(0, level)), Math.Sqrt((cosine * cosine) + (sine * sine)));
        if (_ragged is null)
        {
            return _ice.ThicknessAt(mean, swing);
        }

        // Most places are far from any edge, and pay for no noise. It runs out towards them: if it stopped at once, the ice would have a step there.
        var (colder, warmer) = (_ice.ThicknessAt(mean - _degrees, swing), _ice.ThicknessAt(mean + _degrees, swing));
        return colder < _ice.Thinnest - 1 ? colder
            : warmer > _ice.Thinnest + 2 ? _ice.ThicknessAt(mean, swing)
            : _ice.ThicknessAt(mean + (_degrees * Math.Min(1, _ice.Thinnest + 2 - warmer) * _ragged.At(direction * _radius, 0).Value), swing);
    }

    // How far the liquid counts as lower there.
    private double SunkAt(double thickness, double depth) =>
        Math.Clamp((thickness - _ice.Thinnest - SinksFrom) * SinksBy, 0, Sinks) * Math.Clamp((depth - SinksWhere) / SinksWhere, 0, 1);

    // How high its top stands; negative infinity where there is none.
    private double TopAt(double thickness, double level, double height)
    {
        var more = thickness - _ice.Thinnest;
        if (more >= 0)
        {
            var stands = Math.Max(LeastOut, StandsOut * thickness) * (1 - DetMath.Exp(-more / Rises));
            return level + Math.Min(stands, ByTheShore + (ByDepth * (level - height)));
        }

        var under = -more * (Falls - (FallsOn * more));
        return under < Deepest ? level - under : double.NegativeInfinity;
    }

    private sealed class SeaIce(IHeightField ground, IceField ice) : IHeightField
    {
        public double Height(double3 direction)
        {
            var height = ground.Height(direction);
            return height < ice.Sea ? Math.Max(height, ice.TopAt(ice.ThicknessAt(direction, ice.Sea), ice.Sea, height)) : height;
        }

        public double Height(double3 direction, double grid, out double3 gradient)
        {
            var height = ground.Height(direction, grid, out gradient);
            if (!(height < ice.Sea) || !(ice.TopAt(ice.ThicknessAt(direction, ice.Sea), ice.Sea, height) is var top && top > height))
            {
                return height;
            }

            // Its edge is too narrow to shade.
            gradient = default;
            return top;
        }
    }
}
