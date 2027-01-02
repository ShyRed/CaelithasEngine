using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Helms;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Humans;

// A Human's body with its eyes and what it wears, in full: closed surfaces with colours and Bone Weights, before any triangle is saved.
[VisualOutput]
internal sealed class HumanFigure
{
    // Over how many metres along a bone a cover goes from all to nothing. Its edge is in the middle.
    private const float Soft = 0.06f;

    // How much of the light is left in the corner under a hem.
    private const float UnderHem = 0.45f;

    // From this cover on a Garment is felt in what lies over it.
    private const float Outside = -0.1f;

    // The layers of the body: skin, brows, then what is worn.
    private const int Brows = 1;
    private const int FirstWorn = 2;

    // Of each point: where it lies on the bare body, and whether something loose hides it. Then what it hangs on.
    private const int Hidden = 3;
    private const int OwnNumbers = 4;

    private const float IrisRadius = 0.0062f;
    private const float PupilRadius = 0.0026f;

    private readonly HumanBody _body;
    private readonly HumanLook _look;
    private readonly Vector3[] _points;
    private readonly Vector3[] _joints;
    private readonly float[] _weights;
    private readonly Seed _seed;
    private byte[] _alphas = [];
    private readonly Fbm _creases;
    private readonly Fbm _mottle;
    private readonly HelmForm? _helm;
    private readonly Vector3 _helmAt;

    public HumanFigure(HumanBody body, HumanLook look, Seed seed, in GenContext context)
    {
        ArgumentNullException.ThrowIfNull(look);
        (_body, _look) = (body, look);
        _points = [.. body.Points.Select(Metres)];
        _joints = [.. body.Joints.Select(Metres)];
        _weights = Weights(body.Base);
        var own = seed.Derive("look");
        _seed = own.Derive("cloth");
        _creases = new Fbm(own.Derive("creases"), octaves: 2, frequency: 1, amplitude: 1);
        _mottle = new Fbm(own.Derive("mottle"), octaves: 3, frequency: 18, amplitude: 1);
        if (look.Helm is { } helm)
        {
            helm.Validate();
            (_helm, _helmAt) = (new HelmForm(helm), ((_joints[HumanBones.Index(HumanoidBones.LeftEye)] + _joints[HumanBones.Index(HumanoidBones.RightEye)]) / 2) - new Vector3(0, 0, helm.Eyes));
        }

        AddBody(context);
        FirstEye = Indices.Count;
        AddEye(HumanPart.LeftEye, HumanoidBones.LeftEye);
        AddEye(HumanPart.RightEye, HumanoidBones.RightEye);
    }

    // The colour's alpha is what a vertex is of, far from that of the layers beside it, so that MeshDraft.Simplify keeps the border.
    public List<(Vector3 At, Vector3 Normal, uint Colour, BoneWeights Weights, bool IsHidden)> Vertices { get; } = [];

    public List<int> Indices { get; } = [];

    // What hangs loose round it, to be laid for each Detail Level by itself.
    public List<GarmentTailor> Loose { get; } = [];

    // What each layer of the body is made of, skin and brows first.
    public uint[] Materials { get; private set; } = [];

    // The same by a vertex's colour, whose alpha names its layer.
    public uint MaterialOf(uint colour) => Materials[Array.IndexOf(_alphas, (byte)(colour >> 24))];

    // The colour of the skin, without its unevenness.
    public uint Skin => ColourOf(_look.Skin, layer: 0);

    // Whether a vertex is of a brow.
    public bool IsBrow(uint colour) => (byte)(colour >> 24) == AlphaOf(Brows);

    // Whether a place is inside the helm they wear, where nobody sees it, or so near outside that the helm presses it in, as thick cloth.
    public bool IsUnderHelm(Vector3 at) => _helm is not null && _helm.Hides(at - _helmAt, beyond: 0.03f);

    // Where in the indices the eyes begin.
    public int FirstEye { get; private set; }

    private static int Bones => HumanBones.All.Length;

    // For each point one after another, how much of it each of our bones carries: together 1.
    private static float[] Weights(HumanBase from)
    {
        var weights = new float[from.Points.Length / 3 * Bones];
        foreach (var bone in from.Bones)
        {
            var ours = HumanBones.Of(bone.Name);
            for (var i = 0; i < bone.Points.Length; i++)
            {
                weights[(bone.Points[i] * Bones) + ours] += bone.Weights[i];
            }
        }

        // An eyeball turns as a whole; the lids over it have bones of their own.
        foreach (var (part, bone) in ((string, string)[])[(HumanPart.LeftEye, HumanoidBones.LeftEye), (HumanPart.RightEye, HumanoidBones.RightEye)])
        {
            foreach (var point in from.Part(part).Quads)
            {
                weights.AsSpan(point * Bones, Bones).Clear();
                weights[(point * Bones) + HumanBones.Index(bone)] = 1;
            }
        }

        for (var point = 0; point < weights.Length; point += Bones)
        {
            var row = weights.AsSpan(point, Bones);
            var sum = 0f;
            foreach (var weight in row)
            {
                sum += weight;
            }

            row[0] = sum > 0 ? row[0] : 1;
            foreach (ref var weight in row)
            {
                weight /= sum > 0 ? sum : 1;
            }
        }

        return weights;
    }

    private BoneWeights HangsOn(int point)
    {
        Span<(int, float)> carried = stackalloc (int, float)[Bones];
        for (var bone = 0; bone < Bones; bone++)
        {
            carried[bone] = (bone, _weights[(point * Bones) + bone]);
        }

        return BoneWeights.Of(carried);
    }

    private int Heaviest(int point)
    {
        var row = _weights.AsSpan(point * Bones, Bones);
        var most = 0;
        for (var bone = 1; bone < row.Length; bone++)
        {
            most = row[bone] > row[most] ? bone : most;
        }

        return most;
    }

    private bool IsUnderLoose(int point)
    {
        foreach (var tailor in Loose)
        {
            if (tailor.Hides(point))
            {
                return true;
            }
        }

        return false;
    }

    private void AddBody(in GenContext context)
    {
        TightGarment[] worn = [Garment.Underwear, .. _look.Wears.OfType<TightGarment>()];
        Materials = [HumanMeshGenerator.Leather, HumanMeshGenerator.Leather, .. worn.Select(static garment => garment.Material)];
        _alphas = [.. Enumerable.Range(0, Materials.Length).Select(AlphaOf)];
        var quads = _body.Base.Part(HumanPart.Body).Quads;
        var count = quads.Max() + 1;
        var surface = new Surface(quads, _points.AsSpan(0, count));
        var skin = new LayeredSkin(FirstWorn + worn.Length, count, OwnNumbers + Bones, surface.Triangles);
        var brows = _joints[HumanBones.Index(HumanoidBones.LeftEye)];
        for (var point = 0; point < count; point++)
        {
            var at = _points[point];
            skin.Place(point, 0, at);

            // They lie on the skin like something worn, so that they keep their edge: a bow over each eye, thinner and lower outside.
            skin.Place(point, Brows, at + new Vector3(0, 0, 0.0004f));
            var (aside, up) = (Math.Abs(at.X) - brows.X, at.Y - brows.Y);
            skin.Cover(point, Brows) = at.Z < brows.Z ? -1 : Math.Min(0.0024f - (0.03f * aside) - Math.Abs(up - 0.022f + (0.09f * aside) + (6 * (aside - 0.006f) * (aside - 0.006f))), 0.025f - Math.Abs(aside)) / 0.01f;
            at.CopyTo(skin.Extra(point));
            _weights.AsSpan(point * Bones, Bones).CopyTo(skin.Extra(point)[OwnNumbers..]);
        }

        // Each lies on what is under it, the first one on the skin.
        var bones = Enumerable.Range(0, count).Select(Heaviest).ToArray();
        for (var i = 0; i < worn.Length; i++)
        {
            context.PausePoint();
            var (garment, layer) = (worn[i], FirstWorn + i);
            garment.Check();
            var covers = CoversOf(garment, count);
            var normals = surface.Bridge(covers, garment.Bridging, bones, context);
            var places = new Vector3[count];
            for (var point = 0; point < count; point++)
            {
                var under = surface.At[point];
                var crease = garment.Folds == 0 ? 0 : garment.Folds * (float)_creases.Sample(new double3(under.X, under.Y, under.Z) / garment.FoldSize);
                var (up, ahead) = (Math.Max(normals[point].Y, 0), Math.Max(normals[point].Z, 0));
                var filling = garment.Filling * (1 - (up * up * up)) * (1 - ahead) * Smooth((covers[point] - Outside) / (0.5f - Outside));
                places[point] = under + (normals[point] * (garment.Thickness + filling + Math.Max(crease, -garment.Thickness / 2)));
                places[point].Y = Math.Max(places[point].Y, 0);
            }

            surface.Settle(places);
            for (var point = 0; point < count; point++)
            {
                skin.Place(point, layer, places[point]);
                skin.Cover(point, layer) = covers[point];
                surface.At[point] = Vector3.Lerp(surface.At[point], places[point], Fade(covers[point]));
            }
        }

        // Loose ones go over all that lies tight, whatever their order among those.
        if (_look.Wears.Any(static garment => garment is LooseGarment))
        {
            var form = new GarmentForm([.. surface.At], [.. Enumerable.Range(0, count).Select(HangsOn)], new BoneNames([.. HumanBones.All.Select(static bone => bone.Name)]), [.. _joints]);
            foreach (var garment in _look.Wears.OfType<LooseGarment>())
            {
                context.PausePoint();
                Loose.Add(new GarmentTailor(context, garment, form, _seed.At((ulong)Loose.Count), garment.IsOuter ? [.. Loose] : []));
            }

            for (var point = 0; point < count; point++)
            {
                if (point % 256 == 0)
                {
                    context.PausePoint();
                }

                skin.Extra(point)[Hidden] = IsUnderLoose(point) ? 1 : 0;
            }
        }

        for (var point = 0; point < count && _helm is not null; point++)
        {
            skin.Extra(point)[Hidden] = IsUnderHelm(surface.At[point]) ? 1 : skin.Extra(point)[Hidden];
        }

        context.PausePoint();
        skin.Build();
        context.PausePoint();
        Add(skin, vertex => vertex.Layer switch
        {
            0 => _look.Skin * (1 + (0.06f * Mottle(vertex))),
            Brows => _look.Brows,
            var layer => worn[layer - FirstWorn].Colour * (1 + (worn[layer - FirstWorn].Mottle * Mottle(vertex))),
        });

        float Mottle(LayeredSkin.Vertex vertex)
        {
            var at = skin.Extra(vertex.Point);
            return (float)_mottle.Sample(new double3(at[0], at[1], at[2]));
        }
    }

    // White, iris and pupil, each cut round.
    private void AddEye(string part, string bone)
    {
        var quads = _body.Base.Part(part).Quads;
        var first = quads.Min();
        var count = quads.Max() + 1 - first;
        var surface = new Surface([.. quads.Select(point => (ushort)(point - first))], _points.AsSpan(first, count));
        var skin = new LayeredSkin(3, count, OwnNumbers + Bones, surface.Triangles);
        var middle = _joints[HumanBones.Index(bone)];
        for (var point = 0; point < count; point++)
        {
            var at = _points[first + point];
            var out1 = Vector3.Normalize(at - middle);
            var aside = at.Z > middle.Z ? new Vector2(at.X - middle.X, at.Y - middle.Y).Length() : 1;
            for (var layer = 0; layer < 3; layer++)
            {
                skin.Place(point, layer, at + (out1 * (0.0003f * layer)));
            }

            (skin.Cover(point, 1), skin.Cover(point, 2)) = (IrisRadius - aside, PupilRadius - aside);
            at.CopyTo(skin.Extra(point));
            skin.Extra(point)[Hidden] = IsUnderHelm(at) ? 1 : 0;
            _weights.AsSpan((first + point) * Bones, Bones).CopyTo(skin.Extra(point)[OwnNumbers..]);
        }

        skin.Build();
        Add(skin, vertex => vertex.Layer switch { 0 => new Vector3(0.55f, 0.52f, 0.48f), 1 => _look.Eyes, _ => new Vector3(0.008f) });
    }

    private void Add(LayeredSkin skin, Func<LayeredSkin.Vertex, Vector3> colour)
    {
        var first = Vertices.Count;
        Span<(int, float)> carried = stackalloc (int, float)[Bones];
        var normals = skin.Normals();
        for (var vertex = 0; vertex < skin.Vertices.Count; vertex++)
        {
            var own = skin.Vertices[vertex];
            var weights = skin.Extra(own.Point)[OwnNumbers..];
            for (var bone = 0; bone < Bones; bone++)
            {
                carried[bone] = (bone, weights[bone]);
            }

            var c = Vector3.Clamp(colour(own) * (own.LipOver >= 0 ? UnderHem : 1), Vector3.Zero, Vector3.One) * 255;
            Vertices.Add((skin.Place(own), normals[vertex], ColourOf(c / 255, own.Layer), BoneWeights.Of(carried), skin.Extra(own.Point)[Hidden] > 0.99f));
        }

        Indices.AddRange(skin.Indices.Select(index => first + index));
    }

    private static byte AlphaOf(int layer) => (byte)(layer * 97);

    private static uint ColourOf(Vector3 colour, int layer)
    {
        var c = colour * 255;
        return (uint)(c.X + 0.5f) | ((uint)(c.Y + 0.5f) << 8) | ((uint)(c.Z + 0.5f) << 16) | ((uint)AlphaOf(layer) << 24);
    }

    // For each point how surely a Garment covers it: 0 is its edge.
    private float[] CoversOf(TightGarment garment, int count)
    {
        var covers = new float[count];
        Array.Fill(covers, -0.5f);
        var bone = new float[count];
        foreach (var stretches in garment.Covers.GroupBy(static cover => cover.Bone))
        {
            var index = HumanBones.Index(stretches.Key);
            if (index < 0)
            {
                throw new ArgumentException($"The {garment.Name} covers \"{stretches.Key}\", and nobody has such a bone. Take the names of HumanoidBones.", nameof(garment));
            }

            Array.Clear(bone);
            foreach (var (_, from, to, lean) in stretches)
            {
                var joint = _joints[index];
                var along = Metres(_body.Ends[index]) - joint;
                var length = along.Length();
                along /= length;
                var ahead = Vector3.Normalize(Vector3.UnitZ - (along * along.Z));
                var way = (along * MathF.Cos(lean)) + (ahead * MathF.Sin(lean));
                for (var point = 0; point < count; point++)
                {
                    var at = Vector3.Dot(_points[point] - joint, way) / length;
                    bone[point] = Math.Max(bone[point], Math.Clamp(0.5f + (Math.Min(at - from, to - at) * length / Soft), 0, 1));
                }
            }

            for (var point = 0; point < count; point++)
            {
                covers[point] += _weights[(point * Bones) + index] * bone[point];
            }
        }

        return covers;
    }

    // How much of a Garment there is at a cover: it begins a little outside its edge.
    private static float Fade(float cover) => Smooth((cover - Outside) / 0.3f);

    private static float Smooth(float x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }

    private static Vector3 Metres(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    // The body's points as neighbours of one another.
    private sealed class Surface
    {
        // How often a hollow is drawn towards its rim: enough for one twenty points deep.
        private const int Settling = 150;

        // How many of what is near the points a block holds, 512 KB.
        private const int Lent = 1 << 16;

        // A point's look begins this far from the skin.
        private const float Clear = 0.001f;

        private readonly Vector3[] _at;

        // The points beside each, in the order the quads name them: those of a point from its place in _firstBeside on, as many as _countBeside says.
        private readonly int[] _beside;
        private readonly int[] _firstBeside;
        private readonly int[] _countBeside;

        // Lent by the run for what is near each point (Near), and used again for the next Garment.
        private readonly List<Memory<(int Index, float Share)>> _lent = [];

        // The points of the last Garment's hollows.
        private int[] _hollows = [];

        public Surface(ushort[] quads, ReadOnlySpan<Vector3> at)
        {
            _at = at.ToArray();

            // A corner of a quad has two others beside it, so that is the most each point can have.
            (_firstBeside, _countBeside) = (new int[_at.Length + 1], new int[_at.Length]);
            foreach (var point in quads)
            {
                _firstBeside[point + 1] += 2;
            }

            for (var point = 0; point < _at.Length; point++)
            {
                _firstBeside[point + 1] += _firstBeside[point];
            }

            _beside = new int[2 * quads.Length];
            Triangles = new(quads.Length / 2);
            for (var i = 0; i < quads.Length; i += 4)
            {
                var (a, b, c, d) = (quads[i], quads[i + 1], quads[i + 2], quads[i + 3]);
                Join(a, b);
                Join(b, c);
                Join(c, d);
                Join(d, a);

                // Along the shorter way across.
                if (Vector3.DistanceSquared(_at[a], _at[c]) <= Vector3.DistanceSquared(_at[b], _at[d]))
                {
                    Triangles.Add((a, b, c));
                    Triangles.Add((a, c, d));
                }
                else
                {
                    Triangles.Add((a, b, d));
                    Triangles.Add((b, c, d));
                }
            }

            void Join(int from, int to)
            {
                Add(from, to);
                Add(to, from);
            }

            void Add(int point, int other)
            {
                if (!Beside(point).Contains(other))
                {
                    _beside[_firstBeside[point] + _countBeside[point]++] = other;
                }
            }
        }

        public List<(int A, int B, int C)> Triangles { get; }

        public Span<Vector3> At => _at;

        // Evens the surface out where a Garment covers it that spans hollows as wide as this, as if a ball of that size had rolled over it: each
        // hollow in the surface itself, such as the mouth or what lies between two toes, is drawn onto its rim, then all of it into the mean of
        // what is around, and that is let out again as far as anything around stands out of it. So what was there is inside.
        // Returns which way each point faces: evened out alike, as the small faces in a hollow that was drawn together face anywhere.
        // bones: the one that carries most of each point. What lies between two limbs is no hollow, and neither evens out the other.
        public Vector3[] Bridge(float[] covers, float width, int[] bones, in GenContext context)
        {
            _hollows = [];
            if (width == 0)
            {
                return Normals();
            }

            var inside = Enumerable.Range(0, covers.Length).Where(point => covers[point] > Outside && _countBeside[point] > 0).ToArray();
            _hollows = Hollows(inside, width, bones, Areas(), context);
            Settle(_at);

            // Points lie closer at a mouth than on a back, so each counts by how much of the surface is its own.
            var normals = Normals();
            var area = Areas();
            var near = Near(inside, width, bones, context);
            for (var i = 0; i < inside.Length; i++)
            {
                foreach (ref var other in near[i].Span)
                {
                    other.Share *= area[inside[other.Index]];
                }
            }

            var places = Mean(near, inside.Select(point => _at[point]).ToArray());
            var ways = Mean(near, inside.Select(point => normals[point]).ToArray());
            var outward = new float[inside.Length];
            for (var i = 0; i < inside.Length; i++)
            {
                ways[i] = ways[i].LengthSquared() > 0 ? Vector3.Normalize(ways[i]) : normals[inside[i]];
                outward[i] = Math.Max(0, Vector3.Dot(_at[inside[i]] - places[i], ways[i]));
            }

            var farthest = new Vector3[inside.Length];
            for (var i = 0; i < inside.Length; i++)
            {
                foreach (var (other, _) in near[i].Span)
                {
                    farthest[i].X = Math.Max(farthest[i].X, outward[other]);
                }
            }

            var most = Mean(near, farthest);
            for (var i = 0; i < inside.Length; i++)
            {
                _at[inside[i]] = Vector3.Lerp(_at[inside[i]], places[i] + (ways[i] * most[i].X), Fade(covers[inside[i]]));
            }

            normals = Normals();
            for (var i = 0; i < inside.Length; i++)
            {
                normals[inside[i]] = Vector3.Normalize(Vector3.Lerp(normals[inside[i]], ways[i], Fade(covers[inside[i]])));
            }

            return normals;
        }

        // The mean of what is near each point, three times over: once alone leaves what is steep steep. values is overwritten.
        private static Vector3[] Mean(Memory<(int Index, float Share)>[] near, Vector3[] values)
        {
            var means = new Vector3[values.Length];
            for (var time = 0; time < 3; time++)
            {
                for (var i = 0; i < near.Length; i++)
                {
                    var (sum, whole) = (Vector3.Zero, 0f);
                    foreach (var (other, share) in near[i].Span)
                    {
                        (sum, whole) = (sum + (values[other] * share), whole + share);
                    }

                    means[i] = sum / whole;
                }

                (values, means) = (means, values);
            }

            return values;
        }

        // Draws what a hollow's points are over it as a skin, from what they are along its rim.
        public void Settle(Vector3[] values)
        {
            for (var time = 0; time < Settling; time++)
            {
                foreach (var point in _hollows)
                {
                    values[point] += 1.6f * (Middle(values, point) - values[point]);
                }
            }
        }

        // For each of these points those no farther than this on the same bone or the next one, itself among them, and how much each counts: less the farther it is.
        // It holds until the next call: there are hundreds for each of thousands of points, megabytes that would be garbage.
        private Memory<(int Index, float Share)>[] Near(int[] inside, float width, int[] bones, in GenContext context)
        {
            var near = new Memory<(int Index, float Share)>[inside.Length];
            var (block, used) = (-1, 0);
            var parents = HumanBones.All.Select(static bone => HumanBones.Index(bone.Parent)).ToArray();
            for (var i = 0; i < inside.Length; i++)
            {
                if (i % 64 == 0)
                {
                    context.PausePoint();
                }

                // Room for all of them, as how many are near shows only at the end.
                while (block < 0 || used + inside.Length > _lent[block].Length)
                {
                    (block, used) = (block + 1, 0);
                    if (block == _lent.Count)
                    {
                        _lent.Add(context.Rent<(int, float)>(Math.Max(Lent, 2 * inside.Length)));
                    }
                }

                var room = _lent[block].Span.Slice(used, inside.Length);
                var count = 0;
                var (at, bone) = (_at[inside[i]], bones[inside[i]]);
                for (var j = 0; j < inside.Length; j++)
                {
                    var far = Vector3.DistanceSquared(at, _at[inside[j]]) / (width * width);
                    if (far < 1 && (bones[inside[j]] is var other && (other == bone || parents[other] == bone || parents[bone] == other)))
                    {
                        room[count++] = (j, (1 - far) * (1 - far));
                    }
                }

                near[i] = _lent[block].Slice(used, count);
                used += count;
            }

            return near;
        }

        private float[] Areas()
        {
            var area = new float[_at.Length];
            foreach (var (a, b, c) in Triangles)
            {
                var third = Vector3.Cross(_at[b] - _at[a], _at[c] - _at[a]).Length() / 6;
                (area[a], area[b], area[c]) = (area[a] + third, area[b] + third, area[c] + third);
            }

            return area;
        }

        private Vector3 Middle(Vector3[] places, int point)
        {
            var sum = Vector3.Zero;
            foreach (var other in Beside(point))
            {
                sum += places[other];
            }

            return sum / _countBeside[point];
        }

        private ReadOnlySpan<int> Beside(int point) => _beside.AsSpan(_firstBeside[point], _countBeside[point]);

        // Which points look at another part of the skin nearer than this, on the same bone or the next one.
        private int[] Hollows(int[] inside, float width, int[] bones, float[] area, in GenContext context)
        {
            var isHollow = new bool[_at.Length];
            var isInside = new bool[_at.Length];
            foreach (var point in inside)
            {
                isInside[point] = true;
            }

            var parents = HumanBones.All.Select(static bone => HumanBones.Index(bone.Parent)).ToArray();
            var normals = Normals();
            var facing = Triangles.Where(t => isInside[t.A] && isInside[t.B] && isInside[t.C])
                .Select(t => (t, Bone: bones[t.A], Middle: (_at[t.A] + _at[t.B] + _at[t.C]) / 3)).Select(t => (t.t, t.Bone, t.Middle, Reach: Vector3.Distance(t.Middle, _at[t.t.A]) + width + Clear)).ToArray();
            for (var i = 0; i < inside.Length; i++)
            {
                if (i % 64 == 0)
                {
                    context.PausePoint();
                }

                var point = inside[i];
                var way = normals[point];
                var from = _at[point] + (way * Clear);
                foreach (var (t, bone, middle, reach) in facing)
                {
                    if ((bone == bones[point] || parents[bone] == bones[point] || parents[bones[point]] == bone) && Vector3.DistanceSquared(middle, from) < reach * reach && t.A != point && t.B != point && t.C != point && Hits(from, way, _at[t.A], _at[t.B], _at[t.C], width))
                    {
                        isHollow[point] = true;
                        break;
                    }
                }
            }

            // What a hollow surrounds belongs to it, such as the back of a mouth, too far from its lips to see them.
            var isSeen = (bool[])isHollow.Clone();
            var piece = new List<int>();
            foreach (var first in inside)
            {
                if (isSeen[first])
                {
                    continue;
                }

                piece.Clear();
                piece.Add(first);
                isSeen[first] = true;
                for (var i = 0; i < piece.Count; i++)
                {
                    foreach (var other in Beside(piece[i]))
                    {
                        if (isInside[other] && !isSeen[other])
                        {
                            isSeen[other] = true;
                            piece.Add(other);
                        }
                    }
                }

                if (piece.Sum(point => area[point]) < 2 * width * width)
                {
                    piece.ForEach(point => isHollow[point] = true);
                }
            }

            // And its rim, which is half turned into it.
            var isCore = (bool[])isHollow.Clone();
            foreach (var point in inside)
            {
                foreach (var other in Beside(point))
                {
                    isHollow[point] |= isCore[other];
                }
            }

            return [.. inside.Where(point => isHollow[point])];
        }

        // Möller and Trumbore's test of a ray and a triangle, seen from either side.
        private static bool Hits(Vector3 from, Vector3 way, Vector3 a, Vector3 b, Vector3 c, float most)
        {
            var (ab, ac, to) = (b - a, c - a, from - a);
            var across = Vector3.Cross(way, ac);
            var whole = Vector3.Dot(ab, across);
            if (Math.Abs(whole) < 1e-12f)
            {
                return false;
            }

            var over = Vector3.Cross(to, ab);
            var (u, v, t) = (Vector3.Dot(to, across) / whole, Vector3.Dot(way, over) / whole, Vector3.Dot(ac, over) / whole);
            return u >= 0 && v >= 0 && u + v <= 1 && t > 0 && t < most;
        }

        public Vector3[] Normals()
        {
            var normals = new Vector3[_at.Length];
            foreach (var (a, b, c) in Triangles)
            {
                var way = Vector3.Cross(_at[b] - _at[a], _at[c] - _at[a]);
                normals[a] += way;
                normals[b] += way;
                normals[c] += way;
            }

            for (var i = 0; i < normals.Length; i++)
            {
                normals[i] = normals[i].LengthSquared() > 0 ? Vector3.Normalize(normals[i]) : Vector3.UnitY;
            }

            return normals;
        }
    }
}
