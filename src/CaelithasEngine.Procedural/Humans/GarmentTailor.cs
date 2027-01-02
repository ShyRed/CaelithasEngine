using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>Lays a <see cref="LooseGarment"/> round a <see cref="GarmentForm"/>, with its folds, colours and Bone Weights.</summary>
/// <example>
/// <code>
/// // A tunic for a scarecrow, at Detail Level 0.
/// new GarmentTailor(Garment.Tunic, sticks, seed).Lay(ref mesh, level: 0);
/// </code>
/// </example>
[VisualOutput]
public sealed class GarmentTailor
{
    // The share of Level 0's rows and columns that each level has.
    private static ReadOnlySpan<float> Shares => [1, 0.5f, 0.26f, 0.15f];

    // How much further off each level lies, in metres: large triangles cut across what is round, and what is under them would come through.
    private static ReadOnlySpan<float> Spares => [0, 0.004f, 0.012f, 0.024f];

    // The least that cloth faces the way the skin below does, as the cosine between them: a steep fold's side does by more.
    private const float LeastFacing = 0.25f;

    private readonly LooseGarment _garment;
    private readonly GarmentForm _form;
    private readonly WrapSkin[] _skins;
    private readonly Fbm _mottle;

    /// <summary>Measures the form for a Garment.</summary>
    /// <param name="garment">The Garment.</param>
    /// <param name="form">What wears it.</param>
    /// <param name="seed">Picks where its folds lie.</param>
    /// <param name="under">The loose Garments it lies on (<see cref="LooseGarment.IsOuter"/>), innermost first. None by default.</param>
    /// <exception cref="ArgumentException">A piece is broken, or names a bone the form doesn't have.</exception>
    public GarmentTailor(LooseGarment garment, GarmentForm form, Seed seed, params ReadOnlySpan<GarmentTailor> under)
        : this(default, garment, form, seed, under)
    {
    }

    // Inside a Generator, which lets others in between the wraps. Without one the context does nothing.
    internal GarmentTailor(in GenContext context, LooseGarment garment, GarmentForm form, Seed seed, ReadOnlySpan<GarmentTailor> under)
    {
        ArgumentNullException.ThrowIfNull(garment);
        ArgumentNullException.ThrowIfNull(form);
        garment.Check();
        foreach (var tailor in under)
        {
            context.PausePoint();
            form = Clothed(form, tailor._skins, down: 48, round: 48);
        }

        (_garment, _form) = (garment, form);
        _skins = new WrapSkin[garment.Wraps.Length];
        for (var i = 0; i < _skins.Length; i++)
        {
            context.PausePoint();
            var wrap = garment.Wraps[i];
            _skins[i] = new WrapSkin(garment.Name, wrap, wrap.IsOnTop ? Clothed(form, _skins.AsSpan(0, i)) : form, seed.At((ulong)i));
        }

        _mottle = new Fbm(seed.Derive("mottle"), octaves: 3, frequency: 18, amplitude: 1);
    }

    /// <summary>Adds it to a draft.</summary>
    /// <param name="mesh">A draft with bones or an empty one.</param>
    /// <param name="level">0 to 3: every coarser one has fewer rows and columns in the same places.</param>
    public void Lay(ref MeshDraft mesh, int level) => Lay(ref mesh, level, material: null);

    // Only the pieces of one material.
    internal void Lay(ref MeshDraft mesh, int level, uint? material)
    {
        for (var i = 0; i < _skins.Length; i++)
        {
            var (wrap, skin) = (_garment.Wraps[i], _skins[i]);
            if (material is not null && material != MaterialOf(wrap))
            {
                continue;
            }

            // What lies over other cloth, further than that does.
            skin.Spare = (wrap.IsOnTop ? 1.5f : _garment.IsOuter ? 2 : 1) * Spares[level];
            var sheet = SheetOf(wrap, level) with { Start = skin.Start, End = skin.End };
            Lay(ref mesh, sheet, wrap, skin, isInner: false);
            if (wrap.LinedFrom < wrap.To)
            {
                // Laid the other way round, so that it faces inwards. Half the rows will do: only its folds are seen, and they run along it.
                // Not beside an opening, where both sides share an edge that bends.
                // The coarser levels have none above it: large triangles inside a dome would stick out of it.
                var lined = level > 0 && wrap.Opening.Width > 0 ? Math.Max(wrap.LinedFrom, wrap.Opening.From) : wrap.LinedFrom;
                ImmutableArray<float> keep = wrap.Opening.Width > 0 ? [.. sheet.Keep.Where(along => along > lined + 0.01f)] : [];
                var rows = Math.Max((int)(sheet.Rows * (wrap.To - lined) / (wrap.To - wrap.From) / (wrap.Opening.Width > 0 ? 1 : 2)), keep.Length + 1);
                Lay(ref mesh, sheet with { Rows = rows, Keep = keep, Start = _ => lined, End = around => skin.End(-around) }, wrap, skin, isInner: true);
            }
        }
    }

    private void Lay(ref MeshDraft mesh, Sheet sheet, GarmentWrap wrap, WrapSkin skin, bool isInner)
    {
        var turn = isInner ? -1 : 1;
        var spots = new SheetSpot[sheet.MaxVertices];
        var first = mesh.Lay(sheet, isInner ? (along, around) => skin.Inside(along, -around) : skin.At, spots);
        for (var v = first; v < mesh.VertexCount; v++)
        {
            var (along, around) = (spots[v - first].Along, turn * spots[v - first].Around);
            ref var vertex = ref mesh.Vertices[v];
            var at = vertex.Position;

            // In a hollow tighter than it stands off, as a coarse level does at a throat, the cloth folds over itself and its own slope looks inwards: there it faces as the skin below does.
            var way = turn * skin.Way(along, around);
            vertex = Vector3.Dot(vertex.Normal, way) < LeastFacing ? vertex with { Normal = way } : vertex;
            var light = isInner ? 0.4f : skin.Light(along, around);
            var colour = Vector3.Clamp((wrap.Colour ?? _garment.Colour) * light * (1 + (_garment.Mottle * (float)_mottle.Sample(new double3(at.X, at.Y, at.Z)))), Vector3.Zero, Vector3.One) * 255;
            vertex = vertex with { Color = (uint)(colour.X + 0.5f) | ((uint)(colour.Y + 0.5f) << 8) | ((uint)(colour.Z + 0.5f) << 16) | 0xFF000000, TexCoord1 = default, TexCoord0 = vertex.TexCoord0 / HumanMeshGenerator.TileMetres, Tangent = skin.Tangent(along, around, vertex.Normal, turn) };
            mesh.Weigh(v, skin.Weigh(along, around, at));
        }
    }

    // What its pieces are made of.
    internal IEnumerable<uint> Materials => _garment.Wraps.Select(MaterialOf);

    private uint MaterialOf(GarmentWrap wrap) => wrap.Material ?? _garment.Material;

    // The form with the pieces it wears already.
    private static GarmentForm Clothed(GarmentForm form, ReadOnlySpan<WrapSkin> pieces, int down = 128, int round = 72)
    {
        var (points, weights) = (form.Points.ToBuilder(), form.Weights.ToBuilder());
        foreach (var piece in pieces)
        {
            for (var i = 0; i < down * round; i++)
            {
                var (along, around) = (piece.Along(i / round / (down - 1f)), i % round * MathF.Tau / round);
                var at = piece.At(along, around);
                points.Add(at);
                weights.Add(piece.Weigh(along, around, at));
            }
        }

        return new GarmentForm(points.ToImmutable(), weights.ToImmutable(), form.Names, form.Joints);
    }

    internal bool IsOuter => _garment.IsOuter;

    // Whether a vertex of a Garment worn under it lies under it, so that nobody sees it: only what hangs on the bones it lies over, as a hand beside a cape isn't under it.
    internal bool Hides(Vector3 at, BoneWeights weights)
    {
        foreach (var skin in _skins)
        {
            if (skin.Hides(at, weights))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a point of the form lies under it, far enough from every edge that nobody sees it.</summary>
    /// <param name="point">Which of the form's points.</param>
    public bool Hides(int point)
    {
        foreach (var skin in _skins)
        {
            if (skin.Hides(point))
            {
                return true;
            }
        }

        return false;
    }

    private static Sheet SheetOf(GarmentWrap wrap, int level)
    {
        // A row at every stop, or a coarse level would cut across where a belt draws the cloth in. The coarsest two have one only there.
        var stops = wrap.Stops;
        var share = Shares[level];
        ImmutableArray<float> keep =
        [
            .. Enumerable.Range(0, stops.Length).Where(i => stops[i].Along > wrap.From + wrap.Neckline + 0.01f && stops[i].Along < wrap.To - 0.05f && (level < 2 || IsDrawnIn(i))).Select(i => stops[i].Along),
        ];
        if (wrap.Opening.Width > 0)
        {
            // An opening is round at both ends only if there are rows close to them. Instead of the stops: the two may lie too near each other.
            var (from, reach) = (wrap.Opening.From, wrap.Opening.To - wrap.Opening.From);

            // The coarsest two have one more halfway to the peak: straight from there to the brow they would cut through the round of a head, and what lies under it would show.
            keep = level < 2
                ? [from, from + (0.03f * reach), from + (0.12f * reach), from + (0.88f * reach), from + (0.97f * reach), from + reach]
                : [(wrap.From + from) / 2, from, from + (0.1f * reach), from + (0.9f * reach), from + reach];
        }

        return new Sheet
        {
            Rows = Math.Max((int)(wrap.Grid.Rows * share), Math.Max(keep.Length + 1, 3)), Columns = Math.Max((int)(wrap.Grid.Columns * share), 6),
            Start = _ => wrap.From, End = _ => wrap.To, Keep = keep,
            Part = wrap.IsOpen ? along => (wrap.EdgeAt(along), MathF.Tau - wrap.EdgeAt(along)) : null,
        };

        bool IsDrawnIn(int i) =>
            i > 0 && i < stops.Length - 1 && stops[i].Room <= stops[i - 1].Room && stops[i].Room <= stops[i + 1].Room && stops[i].Room < Math.Max(stops[i - 1].Room, stops[i + 1].Room);
    }

    // The skin under one piece as a distance from its axis, by along and around, and the cloth on it.
    private sealed class WrapSkin
    {
        private const int Rows = 56;
        private const int Around = 72;

        // Points this near to a ring's plane belong to it, in metres.
        private const float Near = 0.02f;

        private const int MovedRows = 12;
        private const int MovedAround = 24;

        // And this near for what lies on other cloth: a belt sits in the bulge that it makes, not round it.
        private const float NearCloth = 0.007f;

        // From which share on skin counts as hanging on the bones it lies over, though it hangs on others more.
        private const float Shared = 0.33f;

        // How thick cloth is, in metres, where one sees both of its sides.
        private const float Thickness = 0.004f;

        // How far off the skin it has to lie to hide it, in metres.
        private const float Clear = 0.0065f;

        // Over which length from its beginning a peak is drawn back, in metres.
        private const float Drawn = 0.09f;

        // How far from an edge that is open a point has to lie to be hidden.
        private const float Unseen = 0.05f;

        private readonly GarmentWrap _wrap;
        private readonly GarmentForm _form;
        private readonly Vector3[] _axis;
        private readonly float[] _skin = new float[(Rows + 1) * Around];

        // From the axis to the middle of what is measured, ahead and aside, for each ring: a spine lies close under the back, and seen from there
        // a back is only a few columns wide.
        private readonly Vector2[] _middles = new Vector2[Rows + 1];
        private readonly HashSet<int> _over;
        private readonly HashSet<int> _bared;
        private readonly float[] _moved;
        private readonly int[] _points;
        private readonly float[] _shares;
        private readonly bool[] _hides;
        private readonly float _length;
        private readonly (float Count, float Phase, float Part, float Drift)[] _folds;
        private readonly Vector4 _rings;
        private readonly int _left;
        private readonly int _right;

        public WrapSkin(string garment, GarmentWrap wrap, GarmentForm form, Seed seed)
        {
            (_wrap, _form) = (wrap, form);
            _axis = [.. wrap.Axis.Select(place => place.Aggregate(Vector3.Zero, (sum, bone) => sum + form.Joints[Bone(bone)]) / place.Length)];
            _over = wrap.Over.Select(Bone).ToHashSet();
            _bared = wrap.Bared.Select(Bone).ToHashSet();

            // What hangs on its bones by a third is its skin too: two pieces overlap where the skin moves with both, as behind a shoulder.
            _shares = new float[form.Weights.Length];
            for (var point = 0; point < _shares.Length; point++)
            {
                var sum = 0;
                for (var k = 0; k < BoneWeights.MaxBones; k++)
                {
                    var (bone, share) = form.Weights[point][k];
                    sum += _over.Contains(bone) ? share : 0;
                }

                _shares[point] = sum / 255f;
            }

            _points = [.. Enumerable.Range(0, form.Points.Length).Where(point => _shares[point] >= Shared)];
            (_left, _right) = wrap.Swings.Left.Length > 0 ? (Bone(wrap.Swings.Left), Bone(wrap.Swings.Right)) : (-1, -1);
            _length = Enumerable.Range(0, 32).Sum(i => Vector3.Distance(OnAxis(Along(i / 32f)), OnAxis(Along((i + 1) / 32f)))) / (wrap.To - wrap.From);
            float Lot(int i) => (float)seed.At((ulong)i).ToUnitDouble();
            _folds = [.. Enumerable.Range(0, 4).Select(i => (MathF.Round(wrap.FoldCount * (0.6f + (0.35f * i))), MathF.Tau * Lot(i), i == 1 ? 0.6f : 0.4f, 0.5f * (Lot(10 + i) - 0.5f)))];
            _rings = new Vector4(MathF.Tau * Lot(20), MathF.Tau * Lot(21), MathF.Tau * Lot(22), MathF.Tau * Lot(23));
            Measure();
            for (var time = 0; time < 2; time++)
            {
                Centre();
                Measure();
            }

            Even();
            _moved = Moved();
            _hides = new bool[form.Points.Length];
            foreach (var point in _points)
            {
                _hides[point] = Hides(form.Points[point], form.Weights[point]);
            }

            int Bone(string name) => form.Names.IndexOf(name) is >= 0 and var bone ? bone : throw new ArgumentException($"The {garment} goes round \"{name}\", and what wears it has no such bone.", nameof(wrap));
        }

        // Added to the room all over.
        public float Spare { get; set; }

        public bool Hides(int point) => _hides[point];

        // Under what a bared limb moves nothing is hidden: it slides away with the limb.
        public bool Hides(Vector3 at, BoneWeights weights) => _over.Contains(weights[0].Bone) && !_bared.Contains(weights[0].Bone) && IsHidden(at);

        // How much of the cloth hangs on bared limbs, by rows and columns.
        private float[] Moved()
        {
            var moved = new float[(MovedRows + 1) * MovedAround];
            for (var i = 0; i < moved.Length && _bared.Count > 0; i++)
            {
                var (along, around) = (Along(i / MovedAround / (float)MovedRows), i % MovedAround * MathF.Tau / MovedAround);
                var weights = Weigh(along, around, Under(along, around));
                for (var k = 0; k < BoneWeights.MaxBones; k++)
                {
                    moved[i] += _bared.Contains(weights[k].Bone) ? weights[k].Share / 255f : 0;
                }
            }

            return moved;
        }

        public float Start(float around) => _wrap.From + (_wrap.Neckline * Smooth((MathF.Cos(around) - 0.35f) / 0.65f));

        public float End(float around) => _wrap.To + (_wrap.Uneven / _length * ((0.6f * MathF.Sin((3 * around) + _rings.X)) + (0.4f * MathF.Sin((5 * around) + _rings.Y))));

        // Where the cloth lies: off the skin the way the skin faces, so that it lies on top of a shoulder too, and not only beside it.
        public Vector3 At(float along, float around) => At(along, around, inside: 0);

        // Its inner side: as far in as cloth is thick, and together with the outer one at the hem and along a slit.
        public Vector3 Inside(float along, float around)
        {
            var open = (End(around) - along) * _length;
            if (_wrap.EdgeAt(along) is > 0 and var edge)
            {
                open = Math.Min(open, (MathF.Abs(MathF.IEEERemainder(around, MathF.Tau)) - edge) * Skin(along, around));
            }

            return At(along, around, Thickness * Smooth(open / 0.015f));
        }

        // Which way the skin faces over as wide a place as cloth stands off it: over a narrower one every small bump turns it, and the cloth gets dents.
        public Vector3 Way(float along, float around)
        {
            const float Wide = 0.02f;
            var (length, turn) = (Wide / _length, Wide / Math.Max(Skin(along, around), 0.05f));
            var (down, round) = (Under(along + length, around) - Under(along - length, around), Under(along, around + turn) - Under(along, around - turn));
            var way = Vector3.Cross(round, down);

            // At the tip of a peak it has no width: there it faces along the axis.
            return Vector3.Normalize(way.LengthSquared() > 1e-14f ? way : OnAxis(along - length) - OnAxis(along + length));
        }

        private Vector3 At(float along, float around, float inside)
        {
            var stop = StopAt(along);

            // Close to the skin along a neckline, but only there: behind and on the shoulders it lies over everything.
            var start = Start(around);
            var dip = _wrap.Neckline > 0 ? (start - _wrap.From) / _wrap.Neckline : 0;
            var room = stop.Room * (1 - (0.65f * dip * (1 - Smooth((along - start) * _length / 0.04f))));

            // Never all of it to one side: cloth that lies on something has a thickness.
            room = Math.Max(room * (1 + (_wrap.Slack.Share * MathF.Cos(around - _wrap.Slack.Around))), Math.Min(room, Thickness));
            return Under(along, around) + (Way(along, around) * (room + Spare + Relief(along, around, stop).Height - inside));
        }

        // The skin itself.
        private Vector3 Under(float along, float around)
        {
            var (ahead, side) = Frame(along);

            // A peak closes like a dome.
            var closed = _wrap.Peak > 0 ? 1 - Math.Clamp((along - _wrap.From) * _length / Drawn, 0, 1) : 0;
            return Middle(along) + (((ahead * MathF.Cos(around)) + (side * MathF.Sin(around))) * Skin(along, around) * MathF.Sqrt(1 - (closed * closed)));
        }

        // The way u runs, round the cloth, laid onto its surface, and on which side of it v does.
        public Vector4 Tangent(float along, float around, Vector3 normal, int turn)
        {
            const float Hair = 0.01f;
            var round = (At(along, around + Hair) - At(along, around - Hair)) * turn;
            var down = At(along + Hair, around) - At(along - Hair, around);
            var tangent = BoxCharts.OnSurface(round.LengthSquared() > 1e-14f ? round : Vector3.UnitX, normal);
            return new Vector4(tangent, Vector3.Dot(Vector3.Cross(normal, tangent), down) > 0 ? -1 : 1);
        }

        // Darker in the depth of a fold.
        public float Light(float along, float around) => Math.Max(1 - Relief(along, around, StopAt(along)).Shade, 0.3f);

        // What the nearest of the skin hangs on, and where it hangs free, the more on the leg of its side the lower it is.
        public BoneWeights Weigh(float along, float around, Vector3 at)
        {
            Span<float> all = stackalloc float[_form.Joints.Length];
            all.Clear();
            AddNearest(Under(along, around), 1, all);
            var hangs = _left >= 0 && along > _wrap.HangsFrom;
            var hang = hangs ? Smooth((along - _wrap.HangsFrom) / 0.35f) : 0;

            // What hangs free over limbs is pushed by those beside it: a cape's back by an arm that swings back.
            if (_left < 0 && along > _wrap.HangsFrom)
            {
                var beside = Smooth((along - _wrap.HangsFrom) / 0.3f);
                foreach (var (turn, share) in (ReadOnlySpan<(float, float)>)[(0.3f, 0.8f), (0.6f, 0.5f)])
                {
                    AddNearest(Under(along, around + turn), share * beside, all);
                    AddNearest(Under(along, around - turn), share * beside, all);
                }
            }

            var sum = 0f;
            foreach (var weight in all)
            {
                sum += weight;
            }

            Span<(int, float)> carried = stackalloc (int, float)[all.Length];
            var low = hangs ? Math.Clamp((along - _wrap.HangsFrom) / (_wrap.To - _wrap.HangsFrom), 0, 1) : 0;

            // Nearly as far as the thigh itself from a hand's breadth down, or the raised one would come through in front.
            var leg = 0.82f * Smooth((low + 0.05f) / 0.4f);
            var isLeft = _left < 0 ? 0 : Smooth(0.5f + (0.5f * Math.Clamp((at.X - Middle(along).X) / 0.09f, -1, 1)));
            for (var bone = 0; bone < all.Length; bone++)
            {
                var free = bone == _left ? leg * isLeft : bone == _right ? leg * (1 - isLeft) : bone == 0 ? 1 - leg : 0;
                carried[bone] = (bone, ((1 - hang) * all[bone] / Math.Max(sum, 1e-6f)) + (hang * free));
            }

            return BoneWeights.Of(carried);
        }

        // Adds what the six points nearest to a place hang on, one part in all of them together.
        private void AddNearest(Vector3 place, float part, Span<float> all)
        {
            Span<(int Point, float Far)> near = stackalloc (int, float)[6];
            near.Fill((-1, float.MaxValue));
            foreach (var point in _points)
            {
                var far = Vector3.DistanceSquared(_form.Points[point], place);
                for (var i = 0; i < near.Length; i++)
                {
                    if (far < near[i].Far)
                    {
                        near[i..^1].CopyTo(near[(i + 1)..]);
                        near[i] = (point, far);
                        break;
                    }
                }
            }

            var sum = 0f;
            foreach (var (point, far) in near)
            {
                sum += point < 0 ? 0 : 1 / (MathF.Sqrt(far) + 0.004f);
            }

            foreach (var (point, far) in near)
            {
                for (var k = 0; point >= 0 && k < BoneWeights.MaxBones; k++)
                {
                    var (bone, share) = _form.Weights[point][k];
                    all[bone] += part * share / (MathF.Sqrt(far) + 0.004f) / sum;
                }
            }
        }

        // For each ring the distance of the hull round the points near its plane, as cloth spans a hollow. Then evened out.
        private void Measure()
        {
            Span<float> hull = stackalloc float[Around];
            for (var row = 0; row <= Rows; row++)
            {
                var along = Along(row / (float)Rows);
                var (middle, (ahead, side)) = (Middle(along), Frame(along));
                var way = Vector3.Cross(ahead, side);

                // Not where it begins: on top of a shoulder its edge would stand off.
                var least = 0.5f - ((0.5f - Shared) * Smooth((along - _wrap.From) / 0.6f));
                hull.Clear();
                foreach (var point in _points)
                {
                    var to = _form.Points[point] - middle;
                    if (_shares[point] >= least && Math.Abs(Vector3.Dot(to, way)) < (_wrap.IsOnTop ? NearCloth : Near))
                    {
                        var (x, y) = (Vector3.Dot(to, ahead), Vector3.Dot(to, side));
                        for (var a = 0; a < Around; a++)
                        {
                            var (sin, cos) = MathF.SinCos(a * MathF.Tau / Around);
                            hull[a] = Math.Max(hull[a], (x * cos) + (y * sin));
                        }
                    }
                }

                for (var a = 0; a < Around; a++)
                {
                    var far = float.MaxValue;
                    for (var turn = -17; turn <= 17; turn++)
                    {
                        far = Math.Min(far, hull[(a + turn + Around) % Around] / MathF.Cos(turn * MathF.Tau / Around));
                    }

                    // Where nothing is near, and where it hangs free, no closer than the ring before.
                    var before = row == 0 ? 0.01f : _skin[((row - 1) * Around) + a];
                    _skin[(row * Around) + a] = far < 0.01f || along > _wrap.HangsFrom ? Math.Max(far, before) : far;
                }
            }

        }

        private void Centre()
        {
            for (var row = 0; row <= Rows; row++)
            {
                var ring = _skin.AsSpan(row * Around, Around);
                _middles[row] += new Vector2(ring[0] - ring[Around / 2], ring[Around / 4] - ring[3 * Around / 4]) / 2;
            }

            for (var time = 0; time < 6; time++)
            {
                var old = (Vector2[])_middles.Clone();
                for (var row = 0; row <= Rows; row++)
                {
                    _middles[row] = (old[Math.Max(row - 1, 0)] + (2 * old[row]) + old[Math.Min(row + 1, Rows)]) / 4;
                }
            }
        }

        private void Even()
        {
            // Dents are filled, as wide as the widest place beside each and back again, which leaves the outline as wide as it was. Then it is evened out:
            // cloth laid square to a rough outline would get pits.
            Beside(Math.Max, 2, 0);
            Beside(Math.Min, 2, 0);
            var rows = (int)MathF.Round(_wrap.Spanning / 2 / ((_wrap.To - _wrap.From) * _length / Rows));
            if (rows > 0)
            {
                Beside(Math.Max, 0, rows);
                Beside(Math.Min, 0, rows);
            }

            // What lies on other cloth is drawn tight, and spans its folds.
            for (var time = 0; time < (_wrap.IsOnTop ? 24 : 6); time++)
            {
                var old = (float[])_skin.Clone();
                for (var row = 0; row <= Rows; row++)
                {
                    for (var a = 0; a < Around; a++)
                    {
                        // Along the body only a little, or the width of the shoulders would creep up to the neck.
                        var (up, down) = (Math.Max(row - 1, 0), Math.Min(row + 1, Rows));
                        var round = (old[(row * Around) + ((a + 1) % Around)] + old[(row * Around) + ((a + Around - 1) % Around)]) / 2;
                        var mean = time < 3 ? (round + ((old[(up * Around) + a] + old[(down * Around) + a]) / 2)) / 2 : round;
                        _skin[(row * Around) + a] = (old[(row * Around) + a] + mean) / 2;
                    }
                }
            }
        }

        // For each place the most or the least of what lies beside it, so many columns to either side and so many rows up and down.
        private void Beside(Func<float, float, float> choose, int columns, int rows)
        {
            var old = (float[])_skin.Clone();
            for (var row = 0; row <= Rows; row++)
            {
                for (var a = 0; a < Around; a++)
                {
                    for (var turn = -columns; turn <= columns; turn++)
                    {
                        _skin[(row * Around) + a] = choose(_skin[(row * Around) + a], old[(row * Around) + ((a + turn + Around) % Around)]);
                    }

                    for (var other = Math.Max(row - rows, 0); other <= Math.Min(row + rows, Rows); other++)
                    {
                        _skin[(row * Around) + a] = choose(_skin[(row * Around) + a], old[(other * Around) + a]);
                    }
                }
            }
        }

        private float Skin(float along, float around)
        {
            var row = Math.Clamp((along - _wrap.From) / (_wrap.To - _wrap.From), 0, 1) * Rows;
            var column = around / MathF.Tau * Around;
            var (r, c) = (Math.Min((int)row, Rows - 1), (int)MathF.Floor(column));
            return Cubic(Line(r - 1), Line(r), Line(r + 1), Line(r + 2), row - r);

            float Line(int at)
            {
                at = Math.Clamp(at, 0, Rows) * Around;
                return Cubic(_skin[at + Wrapped(c - 1)], _skin[at + Wrapped(c)], _skin[at + Wrapped(c + 1)], _skin[at + Wrapped(c + 2)], column - c);
            }

            static int Wrapped(int a) => ((a % Around) + Around) % Around;
        }

        // How far folds of all kinds stand out here, and how much darker it is in their depths.
        private (float Height, float Shade) Relief(float along, float around, in GarmentStop stop)
        {
            var (height, shade) = (0f, 0f);
            Add(stop.Folds, 0.012f, 0.45f, stop.Folds > 0 ? Fold(along, around) : 0);
            Add(stop.Gathers, 0.008f, 0.4f, stop.Gathers > 0 ? Gather(along, around) : 0);
            var side = MathF.Abs(MathF.IEEERemainder(around - _wrap.Creased.Around, MathF.Tau)) / _wrap.Creased.Reach;
            Add(stop.Rings * (1 - Smooth(side)), 0.005f, 0.3f, stop.Rings > 0 ? Ring(along, around) : 0);
            foreach (var pull in _wrap.Pulls)
            {
                // As if the cloth lay flat: down it and round it from the place that holds it.
                var (down, round) = ((along - pull.Along) * _length, MathF.IEEERemainder(around - pull.Around, MathF.Tau) * Skin(pull.Along, pull.Around));
                var far = MathF.Sqrt((down * down) + (round * round)) / pull.Reach;
                if (far < 1)
                {
                    var ray = 0.5f + (0.5f * MathF.Sin((5 * MathF.Atan2(round, down)) + _rings.W + (2 * far)));
                    Add(pull.Height * Smooth((far - 0.12f) * 3) * (1 - Smooth(far)), 0.006f, 0.35f, ray);
                }
            }

            return (height, shade);

            void Add(float high, float full, float dark, float part)
            {
                height += high * part;
                shade += dark * (1 - part) * Math.Min(high / full, 1);
            }
        }

        // Folds come in groups with smooth cloth between them: 1 in one, 0 between.
        private float Group(float around, float along) =>
            Smooth((0.75f * MathF.Sin((5 * around) + (1.6f * MathF.Sin((2 * around) + _rings.Z)) + (along * 0.8f) + _rings.X)) + 0.55f);

        // Gathers, from 0 to 1: some wide and some narrow, some high and some low, and each ends somewhere else.
        private float Gather(float along, float around)
        {
            var wander = (1.7f * MathF.Sin((3 * around) + _rings.X)) + (0.9f * MathF.Sin((7 * around) + _rings.Y)) + (1.2f * MathF.Sin((2 * around) + (along * 4) + _rings.Z));
            var ridge = 0.5f + (0.5f * MathF.Sin((_wrap.GatherCount * around) + wander));

            // Deepest at the sides, where the cloth is pushed to, and hardly any in front.
            var ahead = MathF.Cos(around);
            var side = 1 - (ahead > 0 ? 0.85f * ahead : -0.45f * ahead);
            return ridge * MathF.Sqrt(ridge) * Group(around, along) * side;
        }

        // Lengthwise folds, from 0 in a depth to 1 on a ridge.
        private float Fold(float along, float around)
        {
            var sum = 0f;
            foreach (var (count, phase, part, drift) in _folds)
            {
                sum += part * MathF.Sin((count * around) + phase + (drift * along * 3));
            }

            return Smooth(0.5f + (0.4f * sum)) * (0.55f + (0.45f * Group(around + 0.7f, 0)));
        }

        // Creases round it, 4 to 5 cm apart, that begin and end.
        private float Ring(float along, float around)
        {
            var down = along * _length;
            var wave = MathF.Sin((down * 135) + (1.3f * MathF.Sin(around + _rings.X)) + (0.7f * MathF.Sin((2 * around) + _rings.Y)));
            var here = 0.5f + (0.5f * MathF.Sin((2 * around) + (down * 17) + _rings.Z) * MathF.Cos((3 * around) - (down * 23) + _rings.W));
            return 0.5f + (0.5f * wave * here);
        }

        private GarmentStop StopAt(float along)
        {
            var stops = _wrap.Stops;
            var next = 0;
            while (next < stops.Length && stops[next].Along <= along)
            {
                next++;
            }

            if (next == 0 || next == stops.Length)
            {
                return stops[Math.Min(next, stops.Length - 1)];
            }

            var (a, b) = (stops[next - 1], stops[next]);
            var part = Smooth((along - a.Along) / (b.Along - a.Along));
            return new GarmentStop(along, a.Room + ((b.Room - a.Room) * part), a.Folds + ((b.Folds - a.Folds) * part), a.Rings + ((b.Rings - a.Rings) * part), a.Gathers + ((b.Gathers - a.Gathers) * part));
        }

        // Deep enough under it: off its ends, and above a slit.
        private bool IsHidden(Vector3 at)
        {
            var (best, nearest) = (0f, float.MaxValue);
            for (var i = 0; i <= 4 * Rows; i++)
            {
                var along = Along(i / (4f * Rows));
                var far = Vector3.DistanceSquared(at, OnAxis(along));
                (best, nearest) = far < nearest ? (along, far) : (best, nearest);
            }

            // A slit opens in a stride, and what is right behind it shows from further up.
            var to = at - OnAxis(best);
            var behind = to.Z > MathF.Abs(to.X) ? Unseen / _length : 0;
            var end = Math.Min(_wrap.To, _wrap.Slit.Width > 0 ? _wrap.Slit.From - behind : _wrap.To);

            // Where it begins it lies close to the skin, and that would come through.
            var begin = _wrap.From + _wrap.Neckline;
            while (begin < _wrap.To && StopAt(begin).Room < Clear)
            {
                begin += 0.02f;
            }

            // Beside an opening one looks in.
            var (ahead, side) = Frame(best);
            var from = at - Middle(best);
            var around = MathF.Abs(MathF.Atan2(Vector3.Dot(from, side), Vector3.Dot(from, ahead)));
            var margin = Unseen / _length;
            if (_wrap.Opening.Width > 0 && best > _wrap.Opening.From - margin && best < _wrap.Opening.To + margin && around < _wrap.Opening.Width + (Unseen / Math.Max(from.Length(), 0.05f)))
            {
                return false;
            }

            var row = (int)MathF.Round(Math.Clamp((best - _wrap.From) / (_wrap.To - _wrap.From), 0, 1) * MovedRows);
            var column = (int)MathF.Round(MathF.Atan2(Vector3.Dot(from, side), Vector3.Dot(from, ahead)) / MathF.Tau * MovedAround);
            if (_moved[(row * MovedAround) + ((column + MovedAround) % MovedAround)] > 0.05f)
            {
                return false;
            }

            return (best - begin) * _length > Unseen && (end - best) * _length > Unseen;
        }

        public float Along(float part) => _wrap.From + ((_wrap.To - _wrap.From) * part);

        private Vector3 Middle(float along)
        {
            var row = Math.Clamp((along - _wrap.From) / (_wrap.To - _wrap.From), 0, 1) * Rows;
            var r = Math.Min((int)row, Rows - 1);
            var off = new Vector2(
                Cubic(_middles[Math.Max(r - 1, 0)].X, _middles[r].X, _middles[r + 1].X, _middles[Math.Min(r + 2, Rows)].X, row - r),
                Cubic(_middles[Math.Max(r - 1, 0)].Y, _middles[r].Y, _middles[r + 1].Y, _middles[Math.Min(r + 2, Rows)].Y, row - r));
            var (ahead, side) = Frame(along);
            var back = _wrap.Peak * (1 - Smooth((along - _wrap.From) * _length / Drawn));
            return OnAxis(along) + (ahead * off.X) + (side * off.Y) - (Vector3.UnitZ * back);
        }

        private Vector3 OnAxis(float along)
        {
            var i = Math.Clamp((int)MathF.Floor(along), 0, _axis.Length - 2);
            var part = along - i;
            Vector3 Node(int at) => at < 0 ? (2 * _axis[0]) - _axis[1] : at >= _axis.Length ? (2 * _axis[^1]) - _axis[^2] : _axis[at];
            var (a, b, c, d) = (Node(i - 1), Node(i), Node(i + 1), Node(i + 2));
            return new Vector3(Cubic(a.X, b.X, c.X, d.X, part), Cubic(a.Y, b.Y, c.Y, d.Y, part), Cubic(a.Z, b.Z, c.Z, d.Z, part));
        }

        // What is ahead and to the side of the way along, so that it turns round from ahead by the left hand of who looks along it.
        private (Vector3 Ahead, Vector3 Side) Frame(float along)
        {
            // From far enough before to far enough behind that it turns slowly at a joint: rings that tilt fast cross one another in front of a chest.
            var way = Vector3.Normalize(OnAxis(Math.Min(along + 0.4f, _axis.Length - 1)) - OnAxis(Math.Max(along - 0.4f, Math.Min(_wrap.From, 0))));
            way = Vector3.Normalize(Vector3.Lerp(way, way.Y > 0 ? Vector3.UnitY : -Vector3.UnitY, _wrap.Level));
            var ahead = Vector3.Normalize(Vector3.UnitZ - (way * way.Z));
            return (ahead, Vector3.Cross(way, ahead));
        }

        private static float Cubic(float a, float b, float c, float d, float t) =>
            b + (0.5f * t * (c - a + (t * ((2 * a) - (5 * b) + (4 * c) - d + (t * ((3 * (b - c)) + d - a))))));

        private static float Smooth(float x)
        {
            x = Math.Clamp(x, 0, 1);
            return x * x * (3 - (2 * x));
        }
    }
}
