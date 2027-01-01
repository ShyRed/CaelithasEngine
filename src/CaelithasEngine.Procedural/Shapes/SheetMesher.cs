using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>Lays a <see cref="Sheet"/>: a grid of nodes on its surface, then the outer side, the inner side and the hems from it.</summary>
[Deterministic]
internal ref struct SheetMesher
{
    // Pieces a length is measured in, for texture coordinates that are the same in every level; and rows looked at for the widest.
    private const int Measures = 64;
    private const int Widths = 16;

    // How far to each side the surface is asked for its slope, as a share of the whole way.
    private const float Hair = 1e-3f;

    private readonly Sheet _sheet;
    private readonly SheetSurface _surface;
    private readonly Span<Node> _nodes;
    private readonly Span<float> _across;
    private readonly Span<float> _down;
    private readonly Lines _rows;
    private readonly Lines _columns;
    private readonly int _stride;
    private readonly int _first;
    private float _start;
    private float _end;
    private float _widest;

    private SheetMesher(Sheet sheet, SheetSurface surface, Span<Node> nodes, Span<float> measures, Span<int> counts, int first)
    {
        (_sheet, _surface, _stride, _first) = (sheet, surface, sheet.Columns + 1, first);
        _rows = new Lines(measures.Slice(2 * (Measures + 1), 2 * Lines.Most), counts[..(Lines.Most + sheet.Rows)]);
        _columns = new Lines(measures.Slice((2 * (Measures + 1)) + (2 * Lines.Most), 2 * Lines.Most), counts[(Lines.Most + sheet.Rows)..]);
        _nodes = nodes;
        _across = measures[..(Measures + 1)];
        _down = measures.Slice(Measures + 1, Measures + 1);
    }

    /// <summary>How many lengths it writes down on its way.</summary>
    public const int Lengths = (2 * (Measures + 1)) + (4 * Lines.Most);

    /// <summary>How many counts it writes down.</summary>
    public static int Counts(Sheet sheet) => (2 * Lines.Most) + sheet.Rows + sheet.Columns;

    /// <summary>Adds a Sheet to a draft. See <see cref="MeshDraft.Lay"/>.</summary>
    /// <param name="sheet">The Sheet, with at least a row and a column.</param>
    /// <param name="surface">Where it lies.</param>
    /// <param name="mesh">The draft.</param>
    /// <param name="nodes">Working memory: rows + 1 times columns + 1.</param>
    /// <param name="measures">Working memory: <see cref="Lengths"/>.</param>
    /// <param name="counts">Working memory: <see cref="Counts"/>.</param>
    /// <param name="spots">Where each new vertex lies, or empty.</param>
    /// <returns>The first new vertex.</returns>
    public static int Lay(Sheet sheet, SheetSurface surface, scoped ref MeshDraft mesh, Span<Node> nodes, Span<float> measures, Span<int> counts, scoped Span<SheetSpot> spots)
    {
        var mesher = new SheetMesher(sheet, surface, nodes, measures, counts, mesh.VertexCount);
        mesher.Share();
        mesher.Place();
        mesher.Face();
        mesher.Measure();
        mesher.Outer(ref mesh, spots);
        if (sheet.Thickness > 0)
        {
            mesher.Inner(ref mesh, spots);
            mesher.Hems(ref mesh, spots);
        }

        return mesher._first;
    }

    // Which rows and columns stay where they are in every level, and how many of the others lie between any two.
    private readonly void Share()
    {
        Refuse(_sheet.Keep, _sheet.Openings);
        foreach (var along in _sheet.Keep)
        {
            _rows.Keep(along);
        }

        foreach (var opening in _sheet.Openings)
        {
            _rows.Keep(opening.AlongFrom);
            _rows.Keep(opening.AlongTo);
            _columns.Keep(opening.AroundFrom);
            _columns.Keep(opening.AroundTo);
        }

        // The rows by how long each stretch is down the middle, the columns by how far round it reaches.
        const int Pieces = 8;
        for (var k = 0; k < _rows.Stretches; k++)
        {
            var before = Ask(Middle(k, 0));
            for (var i = 1; i <= Pieces; i++)
            {
                var here = Ask(Middle(k, i / (float)Pieces));
                _rows.Lengths[k] += (here - before).Length();
                before = here;
            }
        }

        var (from, to) = Part(Middle(0, 0).Along);
        for (var k = 0; k < _columns.Stretches; k++)
        {
            _columns.Lengths[k] = (k + 1 < _columns.Stretches ? _columns.Kept[k] : to) - (k > 0 ? _columns.Kept[k - 1] : from);
        }

        _rows.Share(_sheet.Rows, "Rows");
        _columns.Share(_sheet.Columns, "Columns");
    }

    private static void Refuse(ImmutableArray<float> keep, ImmutableArray<SheetOpening> openings)
    {
        foreach (var along in keep)
        {
            if (!float.IsFinite(along))
            {
                throw new ArgumentException($"Keep has {along}; every place in it is finite.");
            }
        }

        foreach (var opening in openings)
        {
            if (!(opening.AroundFrom < opening.AroundTo && opening.AlongFrom < opening.AlongTo) || !float.IsFinite(opening.AroundFrom + opening.AroundTo))
            {
                throw new ArgumentException($"{opening} opens nothing: it runs from less to more, both ways, and ends somewhere round the Sheet.");
            }
        }
    }

    private readonly void Place()
    {
        for (var row = 0; row <= _sheet.Rows; row++)
        {
            var line = _nodes.Slice(row * _stride, _stride);
            for (var c = 0; c < _stride; c++)
            {
                var place = Find(row, c);
                line[c] = new Node(Ask(place), default, place.Along, place.Around, float.PositiveInfinity, -1, -1);
            }

            // All the way round: the two edges are one, to the last bit.
            if (Math.Abs(line[^1].Around - line[0].Around - MathF.Tau) < 1e-4f)
            {
                if (_sheet.Columns < 3)
                {
                    throw new ArgumentOutOfRangeException(nameof(Sheet.Columns), _sheet.Columns, "A Sheet that closes needs 3 Columns at least.");
                }

                line[^1] = line[^1] with { Position = line[0].Position, Along = line[0].Along };
            }
        }
    }

    // A node's place. Where round it lies depends on how far along it is, and at a hem that isn't level the other way round too; the two settle
    // within a few turns.
    private readonly (float Along, float Around) Find(int row, int column)
    {
        var ((stretch, way), (side, share)) = (_rows.Find(row), _columns.Find(column));
        var along = stretch > 0 ? _rows.Kept[stretch - 1] : _rows.Stretches > 1 ? _rows.Kept[0] : _sheet.Start?.Invoke(0) ?? 0;
        var around = Around(along, side, share);
        for (var turn = 0; turn < 16; turn++)
        {
            along = Along(stretch, way, around);
            var next = Around(along, side, share);
            if (next == around)
            {
                break;
            }

            around = next;
        }

        return (along, around);
    }

    // As Find, down the middle, whatever columns there are.
    private readonly (float Along, float Around) Middle(int stretch, float way)
    {
        var (along, around) = (0f, 0f);
        for (var turn = 0; turn < 16; turn++)
        {
            along = Along(stretch, way, around);
            var (from, to) = Part(along);
            around = (from + to) / 2;
        }

        return (along, around);
    }

    private readonly float Along(int stretch, float way, float around)
    {
        var from = stretch > 0 ? _rows.Kept[stretch - 1] : _sheet.Start?.Invoke(around) ?? 0;
        var to = stretch + 1 < _rows.Stretches ? _rows.Kept[stretch] : _sheet.End?.Invoke(around) ?? 1;
        return from <= to
            ? way >= 1 ? to : from + ((to - from) * way)
            : throw new ArgumentException($"At around {around} the Sheet's rows run from {from} back to {to}. Its Start lies before every place in Keep and every opening, and its End behind; an opening that reaches past them has no AlongFrom or AlongTo.");
    }

    private readonly float Around(float along, int side, float share)
    {
        var (from, to) = Part(along);
        from = side > 0 ? _columns.Kept[side - 1] : from;
        to = side + 1 < _columns.Stretches ? _columns.Kept[side] : to;
        return from < to
            ? share >= 1 ? to : from + ((to - from) * share)
            : throw new ArgumentException($"At along {along} an opening reaches past the edge of the Sheet's Part, or lies on it. Move it in, or make the Part narrower instead.");
    }

    private readonly (float From, float To) Part(float along)
    {
        var (from, to) = _sheet.Part?.Invoke(along) ?? Sheet.AllRound;
        return from < to ? (from, to) : throw new ArgumentException($"At along {along} the Sheet's Part runs from {from} to {to}, so nothing is left of it. End the Sheet there, or leave it a little.");
    }

    private readonly Vector3 Ask((float Along, float Around) place)
    {
        var at = _surface(place.Along, place.Around);
        return float.IsFinite(at.X + at.Y + at.Z) ? at : throw new ArgumentException($"The surface gives {at} at along {place.Along}, around {place.Around}.");
    }

    // Every node's normal, from the surface itself or from the quads round it. Where a row shrinks to a point all of them share one.
    private readonly void Face()
    {
        var (first, last) = (_nodes[0], _nodes[^1]);
        var far = Math.Max(Math.Abs(last.Along - first.Along) * Hair, 1e-6f);
        for (var row = 0; row <= _sheet.Rows; row++)
        {
            var line = _nodes.Slice(row * _stride, _stride);
            var wide = Math.Max((line[^1].Around - line[0].Around) * Hair, 1e-6f);
            var isPoint = true;
            var sum = Vector3.Zero;
            for (var c = 0; c < _stride; c++)
            {
                line[c].Normal = _sheet.HasQuadNormals && Quads(row, c) is { } across ? across : Slope(line[c].Along, line[c].Around, far, wide, inwards: row * 2 <= _sheet.Rows ? 1 : -1);
                isPoint &= line[c].Position == line[0].Position;

                // Each as much as it reaches round, or a crown would lean to where the columns are close.
                sum += c > 0 ? (line[c].Normal + line[c - 1].Normal) * (line[c].Around - line[c - 1].Around) : Vector3.Zero;
            }

            if (isPoint)
            {
                sum = sum.Length() > 1e-6f ? Vector3.Normalize(sum) : line[0].Normal;
                for (var c = 0; c < _stride; c++)
                {
                    line[c].Normal = sum;
                }
            }
            else if (line[^1].Position == line[0].Position)
            {
                line[^1].Normal = line[0].Normal;
            }
        }
    }

    // Square to the up to four quads that meet at a node, each as much as it is large. None where they have no size or cancel out.
    private readonly Vector3? Quads(int row, int column)
    {
        var sum = Vector3.Zero;
        for (var r = row - 1; r <= row; r++)
        {
            for (var c = column - 1; c <= column; c++)
            {
                if (Has(r, c))
                {
                    // Round a closed one the first column follows the last.
                    var at = (r * _stride) + ((c + _sheet.Columns) % _sheet.Columns);
                    sum += Vector3.Cross(_nodes[at + 1].Position - _nodes[at + _stride].Position, _nodes[at + _stride + 1].Position - _nodes[at].Position);
                }
            }
        }

        var size = sum.Length();
        return size > 1e-12f ? sum / size : null;
    }

    // Square to the surface. At a point where it doesn't widen, as at the crown of a helm, a little further in.
    private readonly Vector3 Slope(float along, float around, float far, float wide, int inwards)
    {
        for (var step = 0; step < 8; step++)
        {
            var place = along + (inwards * step * 2 * far);
            var ahead = Ask((place + far, around)) - Ask((place - far, around));
            var round = Ask((place, around + wide)) - Ask((place, around - wide));
            var across = Vector3.Cross(round, ahead);
            var (size, most) = (across.Length(), round.Length() * ahead.Length());
            if (most > 1e-14f && size > 1e-3f * most)
            {
                return across / size;
            }
        }

        throw new ArgumentException($"The surface doesn't spread out at along {along}, around {around}: going along or around changes nothing, or both go the same way.");
    }

    // How long the way down the middle is, and how long the widest row, both from their beginning to each of a number of shares.
    private void Measure()
    {
        (_start, _end) = (Middle(0, 0).Along, Middle(_rows.Stretches - 1, 1).Along);
        var most = -1f;
        for (var k = 0; k <= Widths; k++)
        {
            var along = _start + ((_end - _start) * k / Widths);
            var wide = Width(along);
            (_widest, most) = wide > most ? (along, wide) : (_widest, most);
        }

        _ = Width(_widest);
        _down[0] = 0;
        var before = Vector3.Zero;
        for (var i = 0; i <= Measures; i++)
        {
            var along = _start + ((_end - _start) * i / Measures);
            var (from, to) = Part(along);
            var here = Ask((along, (from + to) / 2));
            _down[i] = i > 0 ? _down[i - 1] + (here - before).Length() : 0;
            before = here;
        }
    }

    private readonly float Width(float along)
    {
        var (from, to) = Part(along);
        var before = Vector3.Zero;
        for (var i = 0; i <= Measures; i++)
        {
            var here = Ask((along, from + ((to - from) * i / Measures)));
            _across[i] = i > 0 ? _across[i - 1] + (here - before).Length() : 0;
            before = here;
        }

        return _across[Measures];
    }

    // A texture coordinate in metres. A column keeps one from top to bottom, so cloth doesn't shear, and a place along has one whatever its hem.
    private readonly Vector2 Uv(int node)
    {
        // Past the ends of the measured column, as at a hem that isn't level, it goes on evenly.
        var share = _end > _start ? (_nodes[node].Along - _start) / (_end - _start) : 0;
        var inside = Math.Clamp(share, 0, 1);
        var (from, to) = Part(_widest);
        var (side, way) = _columns.Find(node % _stride);
        var u = Read(_across, Math.Clamp((Around(_widest, side, way) - from) / (to - from), 0, 1));
        return new Vector2(u, Read(_down, inside) + ((share - inside) * _down[Measures]));

        static float Read(ReadOnlySpan<float> table, float share)
        {
            var at = share * Measures;
            var i = Math.Min((int)at, Measures - 1);
            return table[i] + ((at - i) * (table[i + 1] - table[i]));
        }
    }

    // Whether there is a quad, from its row and column; around a closed Sheet the last column lies before the first.
    private readonly bool Has(int row, int column)
    {
        if (row < 0 || row >= _sheet.Rows)
        {
            return false;
        }

        if (column < 0 || column >= _sheet.Columns)
        {
            return IsClosed(row) && IsClosed(row + 1) && Has(row, column < 0 ? _sheet.Columns - 1 : 0);
        }

        var (down, over) = (_rows.Stretch(row), _columns.Stretch(column));
        foreach (ref readonly var opening in _sheet.Openings.AsSpan())
        {
            if (_rows.Lies(down, opening.AlongFrom, opening.AlongTo) && _columns.Lies(over, opening.AroundFrom, opening.AroundTo))
            {
                return false;
            }
        }

        return true;
    }

    private readonly void Outer(scoped ref MeshDraft mesh, scoped Span<SheetSpot> spots)
    {
        for (var i = 0; i < _nodes.Length - _stride; i++)
        {
            if (Has(i / _stride, i % _stride) && i % _stride < _sheet.Columns)
            {
                var (one, other) = Halves(i);
                Front(ref mesh, spots, one);
                Front(ref mesh, spots, other);
            }
        }
    }

    private readonly void Front(scoped ref MeshDraft mesh, scoped Span<SheetSpot> spots, (int A, int B, int C) triangle)
    {
        var (a, b, c) = triangle;
        if (_nodes[a].Position != _nodes[b].Position && _nodes[b].Position != _nodes[c].Position && _nodes[c].Position != _nodes[a].Position)
        {
            mesh.AddTriangle(Shown(ref mesh, spots, a), Shown(ref mesh, spots, b), Shown(ref mesh, spots, c));
        }
    }

    // A node's vertex on the outer side, made when it is first asked for.
    private readonly int Shown(scoped ref MeshDraft mesh, scoped Span<SheetSpot> spots, int node)
    {
        ref var at = ref _nodes[node];
        at.Outer = at.Outer >= 0 ? at.Outer : Add(ref mesh, spots, node, at.Position, at.Normal, Uv(node), SheetSide.Outer);
        return at.Outer;
    }

    // As the outer side, turned round, for every quad that is near enough to an edge.
    private readonly void Inner(scoped ref MeshDraft mesh, scoped Span<SheetSpot> spots)
    {
        if (_sheet.Lining is not null)
        {
            Near();
        }

        for (var i = 0; i < _nodes.Length - _stride; i++)
        {
            if (i % _stride == _sheet.Columns || !Has(i / _stride, i % _stride))
            {
                continue;
            }

            var near = Math.Min(Math.Min(_nodes[i].Edge, _nodes[i + 1].Edge), Math.Min(_nodes[i + _stride].Edge, _nodes[i + _stride + 1].Edge));
            if (!(near >= _sheet.Lining))
            {
                var (one, other) = Halves(i);
                Back(ref mesh, spots, one);
                Back(ref mesh, spots, other);
            }
        }
    }

    private readonly void Back(scoped ref MeshDraft mesh, scoped Span<SheetSpot> spots, (int A, int B, int C) triangle)
    {
        var (a, b, c) = triangle;
        var (p, q, s) = (Behind(a), Behind(b), Behind(c));
        if (p == q || q == s || s == p)
        {
            return;
        }

        if (Vector3.Dot(Vector3.Cross(q - p, s - p), _nodes[a].Normal + _nodes[b].Normal + _nodes[c].Normal) < 0)
        {
            throw new ArgumentException($"The Sheet is {_sheet.Thickness} m thick and bends more sharply at along {_nodes[a].Along}, around {_nodes[a].Around}, so its inner side would fold over. Make it thinner or the bend wider.");
        }

        Triangle(ref mesh, Lined(ref mesh, spots, a), Lined(ref mesh, spots, c), Lined(ref mesh, spots, b));
    }

    // A node's vertex on the inner side, made when it is first asked for.
    private readonly int Lined(scoped ref MeshDraft mesh, scoped Span<SheetSpot> spots, int node)
    {
        ref var at = ref _nodes[node];
        at.Inner = at.Inner >= 0 ? at.Inner : Add(ref mesh, spots, node, Behind(node), -at.Normal, Uv(node), SheetSide.Inner);
        return at.Inner;
    }

    // How far every node is from the nearest edge, over the sheet: from the edges on, forth and back until it settles.
    private readonly void Near()
    {
        for (var i = 0; i < _nodes.Length; i++)
        {
            // On an edge if not all four quads around it are there. The first and the last row's outer neighbours never are, but at a point there is no edge.
            var (row, c) = (i / _stride, i % _stride);
            var isInside = (Has(row - 1, c - 1) && Has(row - 1, c) && Has(row, c - 1) && Has(row, c)) || IsPoint(row);
            _nodes[i].Edge = isInside ? float.PositiveInfinity : 0;
        }

        for (var pass = 0; pass < 3; pass++)
        {
            for (var i = 0; i < _nodes.Length; i++)
            {
                Reach(i, -1);
            }

            for (var i = _nodes.Length - 1; i >= 0; i--)
            {
                Reach(i, 1);
            }
        }
    }

    private readonly void Reach(int i, int way)
    {
        var (row, column) = (i / _stride, i % _stride);
        ref var node = ref _nodes[i];
        for (var c = Math.Max(column - 1, 0); c <= Math.Min(column + 1, _sheet.Columns); c++)
        {
            if (row + way >= 0 && row + way <= _sheet.Rows)
            {
                ref readonly var other = ref _nodes[((row + way) * _stride) + c];
                node.Edge = Math.Min(node.Edge, other.Edge + (other.Position - node.Position).Length());
            }
        }

        if (column + way >= 0 && column + way <= _sheet.Columns)
        {
            ref readonly var other = ref _nodes[i + way];
            node.Edge = Math.Min(node.Edge, other.Edge + (other.Position - node.Position).Length());
        }

        if (column == (way < 0 ? _sheet.Columns : 0) && IsClosed(row))
        {
            ref var twin = ref _nodes[i + (way * _sheet.Columns)];
            twin.Edge = node.Edge = Math.Min(node.Edge, twin.Edge);
        }
    }

    // The narrow side along every edge, each line of the grid looked at from both sides, the way the outer side runs along it.
    private readonly void Hems(scoped ref MeshDraft mesh, scoped Span<SheetSpot> spots)
    {
        var t = _sheet.Thickness;
        for (var row = 0; row <= _sheet.Rows; row++)
        {
            if (!IsPoint(row))
            {
                Hem(ref mesh, spots, row * _stride, 1, _sheet.Columns, new Vector2(0, -t));
                Hem(ref mesh, spots, (row * _stride) + _sheet.Columns, -1, _sheet.Columns, new Vector2(0, t));
            }
        }

        for (var c = 0; c <= _sheet.Columns; c++)
        {
            Hem(ref mesh, spots, (_sheet.Rows * _stride) + c, -_stride, _sheet.Rows, new Vector2(-t, 0));
            Hem(ref mesh, spots, c, _stride, _sheet.Rows, new Vector2(t, 0));
        }
    }

    // One line of it, with vertices of its own so that it stays sharp.
    private readonly void Hem(scoped ref MeshDraft mesh, scoped Span<SheetSpot> spots, int from, int step, int pieces, Vector2 over)
    {
        var last = -1;
        for (var i = 0; i < pieces; i++)
        {
            var node = from + (i * step);
            if (!IsEdge(node, step))
            {
                last = -1;
                continue;
            }

            var one = last >= 0 ? last : Pair(ref mesh, spots, node, _nodes[node + step].Position - _nodes[node].Position, over);
            var next = i + 1 < pieces && IsEdge(node + step, step) ? node + (2 * step) : node + step;
            last = Pair(ref mesh, spots, node + step, _nodes[next].Position - _nodes[node].Position, over);
            Triangle(ref mesh, last, one, one + 1);
            Triangle(ref mesh, last, one + 1, last + 1);
        }
    }

    // Whether the Sheet has an edge from a node to the next one a step on, with the outer side to the left of the way.
    private readonly bool IsEdge(int node, int step)
    {
        var (row, c) = (node / _stride, node % _stride);
        return step switch
        {
            1 => Has(row, c) && !Has(row - 1, c),
            -1 => Has(row - 1, c - 1) && !Has(row, c - 1),
            < 0 => c < _sheet.Columns && Has(row - 1, c) && !Has(row - 1, c - 1),
            _ => c > 0 && Has(row, c - 1) && !Has(row, c),
        };
    }

    // A hem's two vertices at a node, facing out of the edge: square to the way it runs and to the Sheet.
    private readonly int Pair(scoped ref MeshDraft mesh, scoped Span<SheetSpot> spots, int node, Vector3 way, Vector2 over)
    {
        var out_ = Vector3.Cross(way, _nodes[node].Normal);
        out_ = out_.Length() > 0 ? Vector3.Normalize(out_) : _nodes[node].Normal;
        var uv = Uv(node);
        var vertex = Add(ref mesh, spots, node, _nodes[node].Position, out_, uv, SheetSide.Hem);
        _ = Add(ref mesh, spots, node, Behind(node), out_, uv + over, SheetSide.Hem);
        return vertex;
    }

    private readonly bool IsClosed(int row) => _nodes[row * _stride].Position == _nodes[(row * _stride) + _sheet.Columns].Position;

    private readonly bool IsPoint(int row) => IsClosed(row) && _nodes[row * _stride].Position == _nodes[(row * _stride) + 1].Position;

    private readonly Vector3 Behind(int node) => _nodes[node].Position - (_nodes[node].Normal * _sheet.Thickness);

    // A quad's two triangles, counter-clockwise from outside and cut the shorter way.
    private readonly ((int A, int B, int C) One, (int A, int B, int C) Other) Halves(int corner)
    {
        var (a, b, d, e) = (corner, corner + 1, corner + _stride, corner + _stride + 1);
        var (falling, rising) = ((_nodes[a].Position - _nodes[e].Position).LengthSquared(), (_nodes[b].Position - _nodes[d].Position).LengthSquared());
        return rising <= falling * 1.0001f ? ((a, b, d), (b, e, d)) : ((a, b, e), (a, e, d));
    }

    private readonly int Add(scoped ref MeshDraft mesh, scoped Span<SheetSpot> spots, int node, Vector3 position, Vector3 normal, Vector2 uv, SheetSide side)
    {
        var vertex = mesh.AddVertex(new MeshFileVertex { Position = position, Normal = normal, TexCoord0 = uv, Color = uint.MaxValue });
        if (!spots.IsEmpty)
        {
            spots[vertex - _first] = new SheetSpot(_nodes[node].Along, _nodes[node].Around, side);
        }

        return vertex;
    }

    // One that has shrunk to a line or a point is left out.
    private static void Triangle(scoped ref MeshDraft mesh, int a, int b, int c)
    {
        var (p, q, s) = (mesh.Vertices[a].Position, mesh.Vertices[b].Position, mesh.Vertices[c].Position);
        if (p != q && q != s && s != p)
        {
            mesh.AddTriangle(a, b, c);
        }
    }

    /// <summary>A place on the surface.</summary>
    /// <param name="Position">Where it lies.</param>
    /// <param name="Normal">Which way the outer side looks there.</param>
    /// <param name="Along">As the surface was asked.</param>
    /// <param name="Around">As the surface was asked.</param>
    /// <param name="Edge">How far the nearest edge is, in metres.</param>
    /// <param name="Outer">Its vertex on the outer side, or -1.</param>
    /// <param name="Inner">Its vertex on the inner side, or -1.</param>
    internal record struct Node(Vector3 Position, Vector3 Normal, float Along, float Around, float Edge, int Outer, int Inner);

    /// <summary>The rows or the columns: which are kept in place, and how many quads lie in each stretch between them.</summary>
    private readonly ref struct Lines
    {
        /// <summary>The most stretches.</summary>
        public const int Most = 64;

        private readonly Span<int> _counts;

        public Lines(Span<float> measures, Span<int> counts)
        {
            Kept = measures[..Most];
            Lengths = measures[Most..];
            _counts = counts;
            measures.Clear();
            counts.Clear();
        }

        /// <summary>The kept places, in rising order.</summary>
        public Span<float> Kept { get; }

        /// <summary>How long each stretch is.</summary>
        public Span<float> Lengths { get; }

        /// <summary>How many stretches there are: one more than kept places.</summary>
        public int Stretches => _counts[0] + 1;

        /// <summary>Keeps a place, once.</summary>
        public void Keep(float place)
        {
            if (!float.IsFinite(place) || Kept[.._counts[0]].Contains(place))
            {
                return;
            }

            if (_counts[0] == Most - 1)
            {
                throw new ArgumentException($"Keep and the openings hold more than {Most - 1} rows or columns in place.");
            }

            Kept[_counts[0]++] = place;
            Kept[.._counts[0]].Sort();
        }

        /// <summary>Shares the quads out: one for each stretch, then each to where they are longest.</summary>
        public void Share(int quads, string what)
        {
            if (quads < Stretches)
            {
                throw new ArgumentException($"The Sheet keeps {Stretches - 1} {what.ToLowerInvariant()} in place, so it needs {Stretches} {what} at least, not {quads}.");
            }

            Span<int> shares = stackalloc int[Most];
            shares[..Stretches].Fill(1);
            for (var spare = quads - Stretches; spare > 0; spare--)
            {
                var longest = 0;
                for (var k = 1; k < Stretches; k++)
                {
                    longest = Lengths[k] / shares[k] > Lengths[longest] / shares[longest] ? k : longest;
                }

                shares[longest]++;
            }

            var quad = 0;
            for (var k = 0; k < Stretches; k++)
            {
                for (var i = 0; i < shares[k]; i++)
                {
                    _counts[Most + quad++] = k;
                }
            }
        }

        /// <summary>The stretch a quad lies in.</summary>
        public int Stretch(int quad) => _counts[Most + quad];

        /// <summary>The stretch a line of nodes lies in, and how far through it: 1 at its end.</summary>
        public (int Stretch, float Way) Find(int line)
        {
            if (line == 0)
            {
                return (0, 0);
            }

            var stretch = Stretch(line - 1);
            var (first, last) = (line - 1, line - 1);
            while (first > 0 && Stretch(first - 1) == stretch)
            {
                first--;
            }

            while (Most + last + 1 < _counts.Length && Stretch(last + 1) == stretch)
            {
                last++;
            }

            return (stretch, (line - first) / (float)(last + 1 - first));
        }

        /// <summary>Whether a stretch lies between two places.</summary>
        public bool Lies(int stretch, float from, float to)
            => (stretch > 0 ? Kept[stretch - 1] : float.NegativeInfinity) >= from && (stretch + 1 < Stretches ? Kept[stretch] : float.PositiveInfinity) <= to;
    }
}
