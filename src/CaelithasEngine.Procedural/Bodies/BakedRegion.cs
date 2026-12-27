using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A Bake Region's finished ground, as far as the solves that were there when it was made reach.</summary>
/// <remarks>
/// Immutable: when another solve arrives, <see cref="BakeRegions.Finish"/> makes a new one, and what was final in this one
/// has the same bits there. Ground that will still change can't be taken for exact: it is only given out for a Node whose
/// solves were all there (<see cref="TryGround"/>) or when all of it is final (<see cref="TryComplete"/>), and a read that
/// strays from that Node to a cell that isn't final gives NaN.
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class BakedRegion
{
    private readonly BakeRegions _regions;
    private readonly int[] _needs;
    private readonly int _there;
    private readonly BodyMap _map;
    private readonly BodyField _field;

    /// <param name="regions">How the body is cut.</param>
    /// <param name="region">The region's number.</param>
    /// <param name="needs">The regions whose solves it needs, ascending.</param>
    /// <param name="there">Which of them were there, a bit each.</param>
    /// <param name="map">Its cells; NaN where a solve was missing.</param>
    /// <param name="layer">The layer's name.</param>
    internal BakedRegion(BakeRegions regions, int region, int[] needs, int there, BodyMap map, string layer)
    {
        _regions = regions;
        Region = region;
        _needs = needs;
        _there = there;
        _map = map;
        _field = new BodyField(map, layer, unfinished: true);
        Cells = map.Layer<float>(layer);
    }

    /// <summary>The region's number.</summary>
    public int Region { get; }

    /// <summary>The same cell by cell, on <see cref="BakeRegions.FinishedGrid"/>; NaN where a solve is missing.</summary>
    public BodyLayer<float> Cells { get; }

    /// <summary>All of its ground, final or not: only read where <see cref="IsFinal"/>.</summary>
    public BodyField Field => _field;

    /// <summary>Whether every solve that shares in a Node was there. False for a Node outside the region or larger than
    /// one.</summary>
    [HotPath]
    public bool IsFinal(NodeId node)
    {
        if (_regions.RegionOf(node) != Region)
        {
            return false;
        }

        Span<int> wanted = stackalloc int[BakeRegions.MostNeeded];
        var count = _regions.Needs(node, wanted);
        for (var k = 0; k < count; k++)
        {
            if ((_there & (1 << _needs.AsSpan().IndexOf(wanted[k]))) == 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The ground of a Node in this region, if every solve that shares in it was there.</summary>
    /// <param name="node">A Node of the region.</param>
    /// <param name="ground">Exact ground for this Node and its border samples. Ask again for another Node.</param>
    /// <returns>False while a solve is missing, and for a Node outside the region or larger than one.</returns>
    [HotPath]
    public bool TryGround(NodeId node, [NotNullWhen(true)] out BodyField? ground)
    {
        ground = IsFinal(node) ? _field : null;
        return ground is not null;
    }

    /// <summary>The whole region with its finished rows, for the Asset Cache, if no solve was missing.</summary>
    public bool TryComplete([NotNullWhen(true)] out BodyMap? map)
    {
        map = _there == (1 << _needs.Length) - 1 ? _map : null;
        return map is not null;
    }
}
