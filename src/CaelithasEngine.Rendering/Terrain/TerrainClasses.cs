using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// A terrain's own numbers for the Surface Classes of its Nodes. A Surface numbers them by its table's order, but while a terrain goes from one Surface
// to another (TerrainInstance.ChangeTo) its Tile Pool holds Nodes of both, whose tables may differ. So a class keeps its number as long as a
// Node may have it, and what a new table brings gets one that is free. Owned by the main thread.
internal sealed class TerrainClasses
{
    // What each number of the Surface's table is here; no class stays none.
    private readonly byte[] _numbers = new byte[SurfaceChunk.NoClass + 1];
    private IReadOnlyList<SurfaceClass> _table = [];
    private bool _hadAny;

    public TerrainClasses(IReadOnlyList<SurfaceClass> table)
    {
        Array.Fill(_numbers, (byte)SurfaceChunk.NoClass);
        Rows = new SurfaceClass?[SurfaceChunk.NoClass];
        Take(table);
    }

    // The classes by the terrain's numbers, null where one is free. Another list whenever a table brought others.
    public SurfaceClass?[] Rows { get; private set; }

    // What a Node of the Surface has, as here.
    public ReadOnlySpan<byte> Numbers => _numbers;

    // Whether to draw by them. As long as Nodes of both Surfaces are drawn, only if both have any.
    public bool IsShown(bool hasBoth) => _table.Count > 0 && (_hadAny || !hasBoth);

    // Goes over to another Surface's table. Every Node in use has the classes of the one so far.
    public void Follow(IReadOnlyList<SurfaceClass> table)
    {
        _hadAny = _table.Count > 0;
        if (!ReferenceEquals(table, _table) && !table.SequenceEqual(_table))
        {
            Take(table);
        }
    }

    // Two classes and a share, as SurfaceChunk.PackClasses has them, by a terrain's numbers.
    [HotPath]
    public static uint Of(ReadOnlySpan<byte> numbers, ushort packed) => numbers[packed & 63] | ((uint)numbers[(packed >> 6) & 63] << 6) | (packed & 0xF000u);

    private void Take(IReadOnlyList<SurfaceClass> table)
    {
        // Only what the table so far has stays: no Node has the others any more.
        var rows = new SurfaceClass?[SurfaceChunk.NoClass];
        foreach (var number in _numbers.AsSpan(0, _table.Count))
        {
            if (number != SurfaceChunk.NoClass)
            {
                rows[number] = Rows[number];
            }
        }

        Array.Fill(_numbers, (byte)SurfaceChunk.NoClass);
        for (var k = 0; k < table.Count; k++)
        {
            // What it looks like goes by its name, and the sea's floor by its liquid.
            var row = table[k];
            var at = Array.FindIndex(rows, one => one is not null && one.Name == row.Name && one.Liquid == row.Liquid);
            at = at < 0 ? Array.IndexOf(rows, null) : at;
            if (at >= 0)
            {
                (rows[at], _numbers[k]) = (row, (byte)at);
            }
        }

        (Rows, _table) = (rows, table);
    }
}
