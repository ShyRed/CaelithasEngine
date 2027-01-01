using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Views;

// The mesh table's rows of rigid meshes for instances with a MeshInstance.DetailBias: one for each mesh and bias, a proxy that draws the
// mesh's own levels with its own draws and differs in its switch heights alone. A row lives while an instance draws it. Owned by the main thread.
internal sealed class BiasedRows(MeshBuffer buffer)
{
    private readonly Dictionary<(Mesh Mesh, float Bias), Entry> _rows = [];
    private readonly Stack<Mesh> _free = new();

    public int Count => _rows.Count;

    // In each Frame an instance draws it. Allocates only for more rows at once than ever before.
    [HotPath]
    public Mesh RowFor(Mesh mesh, float bias, float scale, long frame)
    {
        if (!_rows.TryGetValue((mesh, bias), out var entry))
        {
            if (!_free.TryPop(out var row))
            {
                row = NewRow();
            }

            row.Target = row.Own = mesh;
            entry = new Entry(row, frame);
        }

        entry.Row.SwitchScale = scale;
        _rows[(mesh, bias)] = entry with { Frame = frame };
        return entry.Row;
    }

    // Once every instance has asked: takes back what none did. Its row stays for the next bias.
    [HotPath]
    public void Sweep(long frame)
    {
        foreach (var (key, entry) in _rows)
        {
            if (entry.Frame != frame)
            {
                _rows.Remove(key);
                entry.Row.Target = entry.Row.Own = null;
                _free.Push(entry.Row);
            }
        }
    }

    private Mesh NewRow()
    {
        // Its instances name their own vertex kind, and its draws are its mesh's.
        var row = new Mesh(VertexKind.Static);
        buffer.Register(row);
        return row;
    }

    private readonly record struct Entry(Mesh Row, long Frame);
}
