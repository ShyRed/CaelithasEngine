using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Creatures;

// Lays an animal's hair over its skin: where each strip grows, how it falls, what it hangs on and how it is coloured.
[VisualOutput]
internal sealed class HairLay
{
    // One after another by the golden ratio, places never line up.
    private const float Golden = 0.618034f;

    // How far strips lie off the skin and off each other, in metres, so that none comes through the one above it.
    private const float Off = 0.004f;
    private const float Layer = 0.005f;

    // Half of how much lower one edge lies than the other, and how far down from where the hair parts it is off the skin in full.
    private const float Tile = 0.001f;
    private const float Lifts = 0.06f;

    // How far off the skin a chain hangs: in the middle of the hair about it and a little more, as strips lie on both its sides.
    private const float Thick = 0.022f;

    // How much higher than its own stance another part may lift a strip, in metres.
    private const float Climb = 0.015f;

    // Over how many sections of a part a capsule goes at the most.
    private const float Piece = 1.5f;

    // A strip falls in so many steps for each of its rows, and its rows stand closer at its root, where it bends over.
    private const int Fine = 4;

    // The same for each bone of a chain, which is as long as some rows: it must hang as its strips do.
    private const int Finest = 12;
    private const float Close = 1.5f;
    private const int MostRows = 14;

    // What the texture of hair darkens a colour to on average: a strip that begins in the coat is that much lighter there.
    private const float Grey = 0.68f;

    private readonly AnimalPlan _plan;
    private readonly HairPlan _hair;
    private readonly AnimalLayout _layout;
    private readonly ShapeDraft _body;
    private readonly AnimalMeshGenerator.Paint? _paint;
    private readonly float _height;
    private readonly Seed _seed;
    private readonly ImmutableArray<string> _names;
    private readonly List<Patch> _patches = [];

    // Where each chain begins and how far it reaches.
    private readonly List<(Vector3 At, float Far)> _reach = [];

    public HairLay(in HairRecipe recipe, Animal animal)
    {
        (_plan, _hair, _height, _seed) = (recipe.Animal.Plan, recipe.Hair, animal.Height, recipe.Animal.Seed.Derive("hair"));
        _names = animal.Names.All;
        _layout = new AnimalLayout(_plan);
        _body = AnimalMeshGenerator.ShapeOf(recipe.Animal, _layout, _hair);
        _paint = recipe.Coat is { } coat ? new AnimalMeshGenerator.Paint(coat, recipe.Animal, animal.Height, _layout, 1) : null;
        for (var t = 0; t < _hair.Tufts.Length; t++)
        {
            for (var l = 0; l < _layout.Limbs.Length; l++)
            {
                if (_plan.Parts[_layout.Limbs[l].Part].Name == _hair.Tufts[t].Part)
                {
                    var last = _plan.Parts[_layout.Limbs[l].Part].Sections.Length - 1;
                    _patches.Add(new Patch(_hair.Tufts[t], l, AnimalMeshGenerator.LoftOf(recipe.Animal, _layout.Limbs[l], _hair.CoreOf(_hair.Tufts[t].Part)), Math.Min(_hair.Tufts[t].From, last), Math.Min(_hair.Tufts[t].To, last), _seed.At((ulong)((t * 64) + l))) { Longest = LongestOf(_hair.Tufts[t]) });
                }
            }
        }

        foreach (var part in animal.Loose.Where(IsHairy))
        {
            var joints = JointsOf(animal, part);
            _reach.Add((joints[0], Vector3.Distance(joints[0], joints[^2]) + part.Tip.Length()));
        }
    }

    // Adds the bones of all chains to the animal's: each hangs as a strip in the middle of its share of the tuft would.
    public ImmutableArray<HairChain> Hang(ImmutableArray<Bone>.Builder bones, ImmutableArray<string>.Builder names)
    {
        var chains = ImmutableArray.CreateBuilder<HairChain>();
        for (var p = 0; p < _patches.Count; p++)
        {
            var patch = _patches[p];
            if (patch.Tuft.Swing is not { } swing)
            {
                continue;
            }

            patch.FirstBone = bones.Count;
            patch.Links = new float[swing.Chains];
            for (var c = 0; c < swing.Chains; c++)
            {
                var way = (c + 0.5f) / swing.Chains;

                // As long as the longest that may hang on it: what reaches past a chain's end goes through what the chain keeps off.
                var length = LengthAt(patch.Tuft with { Thins = 0 }, way) * (1 + (0.8f * patch.Tuft.Uneven));
                var (path, falls) = (new Vector3[swing.Bones + 1], new Vector3[(swing.Bones * Finest) + 1]);
                Fall(patch, way, patch.Tuft.Around, length, new Fallen(Thick, patch.Tuft.Side, default), falls, new Vector3[falls.Length]);
                for (var b = 0; b < path.Length; b++)
                {
                    path[b] = falls[b * Finest];
                }

                patch.Links[c] = length / swing.Bones;
                _reach.Add((path[0], length));
                var (own, on) = (ImmutableArray.CreateBuilder<string>(), Holder(patch, path[0]));
                for (var b = 0; b < swing.Bones; b++)
                {
                    bones.Add(new Bone(b == 0 ? on : bones.Count - 1, path[b]));
                    own.Add($"hair{p}.{c}.{b}");
                }

                names.AddRange(own);
                chains.Add(new HairChain(own.ToImmutable(), path[^1] - path[^2], swing, []));
            }
        }

        return chains.ToImmutable();
    }

    // All strips of a Detail Level: a share of their number, each so much wider and with so much of its rows.
    public (List<(MeshFileVertex Vertex, BoneWeights Weights)> Points, List<(int A, int B, int C)> Triangles) Lay(float share, float wider, float rows)
    {
        var (points, triangles) = (new List<(MeshFileVertex, BoneWeights)>(), new List<(int, int, int)>());
        foreach (var patch in _patches)
        {
            var tuft = patch.Tuft;
            var count = Math.Max(1, (int)MathF.Round(tuft.Strips * share));
            var locks = new (float Long, float Lean)[tuft.Locks];
            for (var l = 0; l < locks.Length; l++)
            {
                var own = patch.Seed.At((ulong)l + 1_000_000);
                locks[l] = (1 + (tuft.Uneven * Even(own, 0)), 0.12f * Even(own, 1));
            }

            for (var i = 0; i < count; i++)
            {
                Strip(patch, i, count, locks, wider, rows, points, triangles);
            }
        }

        return (points, triangles);
    }

    // What hangs loose by the animal's plan and carries hair, such as a tail, and how far nine tenths of its strips reach from its bones.
    public ImmutableArray<LooseHair> Loose(Animal animal, List<(MeshFileVertex Vertex, BoneWeights Weights)> points, ImmutableArray<BodyCapsule> body)
    {
        var loose = ImmutableArray.CreateBuilder<LooseHair>();
        foreach (var part in animal.Loose.Where(IsHairy))
        {
            var (joints, own, far) = (JointsOf(animal, part), part.Bones.Select(animal.Names.IndexOf).ToArray(), new List<float>());
            foreach (var (vertex, weights) in points)
            {
                if (own.Contains(weights[0].Bone))
                {
                    far.Add(Enumerable.Range(1, joints.Length - 1).Min(joint => Vector3.Distance(vertex.Position, Nearest(vertex.Position, joints[joint - 1], joints[joint]))));
                }
            }

            far.Sort();
            loose.Add(new LooseHair(part.Bones[0], Radii(joints, far.Count == 0 ? 0.01f : far[far.Count * 9 / 10], body, name => animal.Skeleton.Bones[animal.Names.IndexOf(name)].Position)));
        }

        return loose.ToImmutable();
    }

    // The same for a chain of the hair's own.
    public ImmutableArray<float> Clear(HairChain chain, ImmutableArray<Bone>.Builder bones, ImmutableArray<string>.Builder names, ImmutableArray<BodyCapsule> body)
    {
        var joints = chain.Bones.Select(name => bones[names.IndexOf(name)].Position).ToArray();
        return Radii([.. joints, joints[^1] + chain.Tip], Thick, body, name => bones[names.IndexOf(name)].Position);
    }

    // As thick as wanted, but no farther than each bone is from the body's capsules at rest.
    private static ImmutableArray<float> Radii(Vector3[] joints, float wanted, ImmutableArray<BodyCapsule> body, Func<string, Vector3> joint)
    {
        var radii = ImmutableArray.CreateBuilder<float>();
        for (var bone = 1; bone < joints.Length; bone++)
        {
            var room = wanted;
            foreach (var part in body)
            {
                var (a, b) = (joint(part.Bone) + part.From, joint(part.Bone) + part.To);
                foreach (var share in (ReadOnlySpan<float>)[0.25f, 0.5f, 0.75f, 1])
                {
                    var at = Vector3.Lerp(joints[bone - 1], joints[bone], share);
                    var way = Vector3.Dot(at - a, b - a) / Math.Max((b - a).LengthSquared(), 1e-12f);
                    room = Math.Min(room, Vector3.Distance(at, Nearest(at, a, b)) - float.Lerp(part.FromRadius, part.ToRadius, Math.Clamp(way, 0, 1)));
                }
            }

            radii.Add(Math.Max(room, 0.004f));
        }

        return radii.ToImmutable();
    }

    private bool IsHairy(LoosePart part) => _patches.Any(patch => patch.Tuft.Swing is null && _names[_layout.Limbs[patch.Limb].FirstBone] == part.Bones[0]);

    // Its joints, and where it ends.
    private static Vector3[] JointsOf(Animal animal, LoosePart part)
    {
        var joints = part.Bones.Select(name => animal.Skeleton.Bones[animal.Names.IndexOf(name)].Position).ToArray();
        return [.. joints, joints[^1] + part.Tip];
    }

    // What the chains bump against, as capsules in the flat sections of all they can reach. How thick those are is measured on the body: where a neck runs into the chest it is wider than by itself.
    public ImmutableArray<BodyCapsule> Body(ImmutableArray<Bone>.Builder bones)
    {
        var body = ImmutableArray.CreateBuilder<BodyCapsule>();
        foreach (var limb in _layout.Limbs)
        {
            var part = _plan.Parts[limb.Part];
            if (_reach.Count == 0 || part.Joints.IsEmpty || part.Loose is not null)
            {
                continue;
            }

            for (var j = 0; j < part.Joints.Length; j++)
            {
                var (from, to) = (j == 0 ? 0 : part.Joints[j].Along, j + 1 < part.Joints.Length ? part.Joints[j + 1].Along : part.Sections.Length - 1);
                var (joint, pieces) = (bones[limb.FirstBone + j].Position, Math.Max((int)MathF.Ceiling((to - from) / Piece), 1));
                for (var p = 0; p < pieces && to > from; p++)
                {
                    // As many over each other as it takes to fill the section: one in a round head, more in a neck or a thigh.
                    var (start, end) = (float.Lerp(from, to, p / (float)pieces), float.Lerp(from, to, (p + 1f) / pieces));
                    var (middle, top) = (Within(limb, part, (start + end) / 2, 0), Within(limb, part, (start + end) / 2, 1));
                    var (tall, thick) = (Vector3.Distance(middle, top), Math.Max(Wide(middle), 0.01f));
                    var highest = Math.Max(1 - (thick / tall), 0);
                    var rows = 1 + (int)MathF.Ceiling(2 * highest * tall / (1.4f * thick));
                    for (var row = 0; row < rows; row++)
                    {
                        var up = rows == 1 ? 0 : highest * ((2f * row / (rows - 1)) - 1);
                        var (a, b) = (Within(limb, part, start, up), Within(limb, part, end, up));
                        var (wideA, wideB) = (Wide(a), Wide(b));

                        // Where the body bends, a straight one would come out of it halfway.
                        var fits = 1f;
                        foreach (var t in (ReadOnlySpan<float>)[0.25f, 0.5f, 0.75f])
                        {
                            fits = Math.Min(fits, Wide(Vector3.Lerp(a, b, t)) / Math.Max(float.Lerp(wideA, wideB, t), 1e-4f));
                        }

                        (wideA, wideB) = (wideA * fits, wideB * fits);
                        if (wideA > 0 && wideB > 0 && _reach.Any(chain => Vector3.Distance(chain.At, Nearest(chain.At, a, b)) < chain.Far + Math.Max(wideA, wideB)))
                        {
                            body.Add(new BodyCapsule(_names[limb.FirstBone + j], a - joint, b - joint, wideA, wideB));
                        }
                    }
                }
            }
        }

        return body.ToImmutable();
    }

    // One strip: where it grows, how long it is and how it falls, as quads that lie on what is beneath them.
    private void Strip(
        Patch patch, int index, int count, (float Long, float Lean)[] locks, float wider, float rows, List<(MeshFileVertex, BoneWeights)> points, List<(int, int, int)> triangles)
    {
        var (tuft, own) = (patch.Tuft, patch.Seed.At((ulong)index));
        var way = Math.Clamp((index + 0.5f + (0.45f * Even(own, 0))) / count, 0, 1);
        var length = LengthAt(tuft, way) * (1 + (0.6f * tuft.Uneven * Even(own, 1)));
        var sway = new Vector3(Even(own, 2), 0, Even(own, 3)) * 0.05f;
        if (locks.Length > 0)
        {
            // The strips of a lock share its length and close up towards its middle.
            var one = Math.Min((int)(way * locks.Length), locks.Length - 1);
            length *= locks[one].Long;
            sway += patch.Ahead * (locks[one].Lean + (0.75f * ((((one + 0.5f) / locks.Length) - way) * patch.Long / length)));
        }

        var isAstray = own.At(4).ToUnitSingle() < tuft.Astray;
        var side = isAstray ? -tuft.Side : tuft.Side;

        // What falls to one side grows on that side, or it would climb over the crest. Around counts to the right.
        var beside = Fraction(index * Golden);
        var around = tuft.Around + (tuft.Width * (side == 0 ? (2 * beside) - 1 : -side * beside));

        // As tiles on a roof: what grows higher up lies over what begins below it, so no root shows on top of other hair.
        var gap = Off + (Layer * tuft.Layers * (1 - (side == 0 ? way : beside)));
        var all = Math.Max((int)MathF.Round(Math.Clamp(3 + (14 * patch.Longest), 3, MostRows) * rows), 2);
        var (path, outs) = (new Vector3[(all * Fine) + 1], new Vector3[(all * Fine) + 1]);
        if (!Fall(patch, way, around, length, new Fallen(gap, side, sway), path, outs))
        {
            return;
        }

        // All strips of a tuft have their rows as far from where it parts, or straight pieces of one would cut through its neighbour's.
        var parts = side == 0 ? 0 : Vector3.Distance(path[0], patch.Loft.Skin(float.Lerp(patch.From, patch.To, way), tuft.Around * MathF.PI));
        Span<float> downs = stackalloc float[MostRows + 1];
        var (most, least) = (0, 0.3f * patch.Longest / all);
        downs[0] = 0;
        for (var r = 1; r < all; r++)
        {
            var down = (patch.Longest * MathF.Pow(r / (float)all, Close)) - parts;
            if (down > downs[most] + Math.Min(least, 0.01f) && down < length - least)
            {
                downs[++most] = down;
            }
        }

        downs[++most] = length;
        var (half, tone) = (0.5f * tuft.StripWidth * _height * wider, 1 + (0.1f * Even(own, 5)));
        var (left, wide) = (own.At(6).ToUnitSingle(), 2 * half * HairGenerator.TilesPerMetre / wider);
        // A lock waves as one, each of its strips a little before or after the others.
        var beat = locks.Length > 0 ? patch.Seed.At((ulong)Math.Min((int)(way * locks.Length), locks.Length - 1) + 2_000_000).ToUnitSingle() + (0.12f * Even(own, 7)) : own.At(7).ToUnitSingle();
        var (wave, phase) = (tuft.Wave * length, MathF.Tau * beat);
        var coat = _paint is null || tuft.FromCoat <= 0 ? tuft.Root : _paint.ColourAt(_layout, [ShareOf(patch, path[0])], path[0]) / Grey;
        var first = points.Count;
        for (var r = 0; r <= most; r++)
        {
            var v = downs[r] / length;
            var (step, part) = (Math.Min((int)(v * (path.Length - 1)), path.Length - 2), 0f);
            part = (v * (path.Length - 1)) - step;
            var (here, outHere) = (Vector3.Lerp(path[step], path[step + 1], part), Vector3.Normalize(Vector3.Lerp(outs[step], outs[step + 1], part)));
            var going = Vector3.Normalize(path[Math.Min(step + 2, path.Length - 1)] - path[Math.Max(step - 1, 0)]);
            var across = Vector3.Cross(going, outHere);
            across = across.LengthSquared() > 1e-8f ? Vector3.Normalize(across) : patch.Ahead;
            var at = here + (across * (wave * Smooth(1.3f * v) * MathF.Sin(phase + (11 * v))));

            // Hair is lit as the shape it lies on and not as so many cards.
            var normal = Vector3.Normalize(Vector3.Cross(across, going) + (0.8f * outHere));
            var colour = Vector3.Lerp(tuft.Root, tuft.Tip, Smooth(1.25f * v)) * tone;
            colour = tuft.FromCoat > 0 ? Vector3.Lerp(coat, colour, Smooth(v / tuft.FromCoat)) : colour;
            var weights = Weights(patch, here, way, v * length, isAstray);
            // A lock is narrower at both of its ends.
            var wideHere = (0.65f + (0.35f * Smooth(4 * v))) * (1 - (0.4f * v));
            foreach (var edge in (ReadOnlySpan<float>)[-1, 1])
            {
                // One edge lies a little lower, under the next strip, as a tile does.
                var place = Clear(at + (edge * half * wideHere * across), (gap - (Tile * (1 - edge))) * Math.Min(1, (downs[r] + parts) / Lifts), out _);
                points.Add((new MeshFileVertex(place, Vector3.Normalize(normal + (0.35f * edge * across)), default, new Vector2(left + (0.5f * edge * wide * wideHere), 0.004f + (0.49f * v)), default, AnimalMeshGenerator.Paint.Rgba(colour), 0), weights));
            }

            if (r > 0)
            {
                var o = first + (2 * r);
                triangles.Add((o - 2, o - 1, o));
                triangles.Add((o - 1, o + 1, o));
            }
        }
    }

    // The way of a strip from its root: it gives way to its weight step by step and slides along the skin. False where another part has grown over its root or lifts it.
    private bool Fall(Patch patch, float way, float around, float length, in Fallen fallen, Span<Vector3> path, Span<Vector3> outs)
    {
        var (tuft, steps) = (patch.Tuft, path.Length - 1);
        var root = patch.Loft.Skin(float.Lerp(patch.From, patch.To, way), around * MathF.PI);
        if (_body.Distance(root.X, root.Y, root.Z) < -0.02)
        {
            return false;
        }

        var outward = Out(root);
        var leaves = new Vector3(fallen.Side, 0, tuft.Ahead);
        leaves = leaves == default ? -Vector3.UnitY : leaves;
        leaves -= outward * Vector3.Dot(leaves, outward);
        leaves = leaves.LengthSquared() > 1e-6f ? Vector3.Normalize(leaves) : default;
        var going = Vector3.Normalize((leaves * (1 - tuft.Rise)) + (outward * (tuft.Rise + 1e-3f)));
        var (at, step) = (root - (0.003f * outward), length / steps);

        // As much over the whole length, however many steps it has.
        var (falls, highest) = (1 - MathF.Pow(1 - tuft.Falls, 9f / steps), root.Y);
        for (var r = 0; r <= steps; r++)
        {
            outs[r] = outward;
            if (r > 0)
            {
                at = Clear(at, fallen.Gap * Math.Min(1, 0.2f + (r * step / Lifts)), out outs[r]);
            }

            highest = Math.Max(highest, at.Y);
            path[r] = at;
            going = Vector3.Normalize((going * (1 - falls)) + ((fallen.Sway - Vector3.UnitY) * falls));
            at += going * step;
        }

        // Hair that an ear or a horn lifts had better not grow.
        return highest <= root.Y + (tuft.Rise * length) + Climb;
    }

    // A place moved out of the body until it is so far off, and which way is out there.
    private Vector3 Clear(Vector3 at, float gap, out Vector3 outward)
    {
        outward = Out(at);
        for (var i = 0; i < 3; i++)
        {
            var far = (float)_body.Distance(at.X, at.Y, at.Z);
            if (far >= gap - 1e-4f)
            {
                break;
            }

            at += (gap - far) * outward;
            outward = Out(at);
        }

        return at;
    }

    private Vector3 Out(Vector3 at)
    {
        const double Near = 0.004;
        double D(double x, double y, double z) => _body.Distance(at.X + (x * Near), at.Y + (y * Near), at.Z + (z * Near));
        var (a, b, c, d) = (D(1, -1, -1), D(-1, -1, 1), D(-1, 1, -1), D(1, 1, 1));
        var slope = new Vector3((float)(a - b - c + d), (float)(-a - b + c + d), (float)(-a + b - c + d));
        return slope.LengthSquared() > 1e-16f ? Vector3.Normalize(slope) : Vector3.UnitY;
    }

    // It hangs on the skin at its root, and the farther from there, the more on the chains it is between. What falls to the other side goes with the skin: chains would pull it through the neck.
    private BoneWeights Weights(Patch patch, Vector3 at, float way, float metres, bool isAstray)
    {
        Span<double> skin = stackalloc double[Skeleton.MaxBones];
        skin.Clear();
        AnimalMeshGenerator.Weigh(_plan, _layout, [ShareOf(patch, at)], skin);
        Span<(int Bone, float Weight)> held = stackalloc (int, float)[Skeleton.MaxBones + 8];
        var (count, chained) = (0, 0f);
        if (patch.Links.Length > 0 && !isAstray)
        {
            var (chains, bones) = (patch.Links.Length, patch.Tuft.Swing!.Bones);
            var between = Math.Clamp((way * chains) - 0.5f, 0, chains - 1);
            var left = Math.Min((int)between, Math.Max(chains - 2, 0));
            for (var side = 0; side < Math.Min(2, chains); side++)
            {
                var beside = side == 0 ? 1 - (between - left) : between - left;
                var down = Math.Clamp((metres / patch.Links[left + side]) - 0.5f, -1, bones - 1);
                for (var b = Math.Max((int)MathF.Floor(down), 0); b <= Math.Min((int)MathF.Floor(down) + 1, bones - 1); b++)
                {
                    var weight = beside * (1 - Math.Abs(down - b));
                    if (weight > 0)
                    {
                        held[count++] = (patch.FirstBone + ((left + side) * bones) + b, weight);
                        chained += weight;
                    }
                }
            }
        }

        for (var bone = 0; bone < skin.Length && chained < 1; bone++)
        {
            if (skin[bone] > 0)
            {
                held[count++] = (bone, (float)skin[bone] * (1 - chained));
            }
        }

        return BoneWeights.Of(held[..count]);
    }

    // The part it grows on alone: a strip of a tail that lies on a thigh goes with the tail.
    private PartShare ShareOf(Patch patch, Vector3 at)
    {
        var (along, around) = patch.Loft.Place(at.X, at.Y, at.Z);
        return new PartShare(patch.Limb, 1, (float)along, (float)around);
    }

    // The bone that has most to say where a chain begins.
    private int Holder(Patch patch, Vector3 at)
    {
        Span<double> skin = stackalloc double[Skeleton.MaxBones];
        skin.Clear();
        AnimalMeshGenerator.Weigh(_plan, _layout, [ShareOf(patch, at)], skin);
        var best = 0;
        for (var bone = 1; bone < skin.Length; bone++)
        {
            best = skin[bone] > skin[best] ? bone : best;
        }

        return best;
    }

    // No strip of a tuft is longer.
    private float LongestOf(HairTuft tuft)
    {
        var longest = 0f;
        for (var i = 0; i <= 16; i++)
        {
            longest = Math.Max(longest, LengthAt(tuft, i / 16f));
        }

        return longest * (1 + tuft.Uneven) * (1 + (0.6f * tuft.Uneven));
    }

    private float LengthAt(HairTuft tuft, float way)
    {
        var thin = tuft.Thins > 0 ? 0.3f + (0.7f * Smooth(way / tuft.Thins)) : 1;
        var end = tuft.EndLength > 0 ? tuft.EndLength : tuft.Length;
        var middle = tuft.MiddleLength > 0 ? tuft.MiddleLength : (tuft.Length + end) / 2;

        // Through all three, rounded in the middle.
        var half = way < 0.5f ? float.Lerp(tuft.Length, middle, MathF.Sin(MathF.PI * way)) : float.Lerp(end, middle, MathF.Sin(MathF.PI * way));
        return (tuft.MiddleLength > 0 ? half : float.Lerp(tuft.Length, end, way)) * _height * thin;
    }

    // A place in a flat section of a part, so far up or down from its middle.
    private Vector3 Within(in AnimalLayout.Limb limb, AnimalPart part, float along, float up)
    {
        var s = Math.Clamp((int)along, 0, part.Sections.Length - 2);
        var (a, b, f, side) = (part.Sections[s], part.Sections[s + 1], Math.Clamp(along - s, 0, 1), limb.Side);
        Vector3 Middle(in AnimalSection q) => new(side * q.Side, float.Lerp((q.UpperUp + q.LowerUp) / 2, q.UpperUp, up), float.Lerp((q.UpperAhead + q.LowerAhead) / 2, q.UpperAhead, up));
        return Vector3.Lerp(Middle(a), Middle(b), f) * _height;
    }

    // How thick a capsule may be there: as much as fits inside, so that it never lifts hair that lies on the skin.
    private float Wide(Vector3 at) => -(float)_body.Distance(at.X, at.Y, at.Z);

    private static Vector3 Nearest(Vector3 at, Vector3 a, Vector3 b)
    {
        var way = b - a;
        return a + (way * Math.Clamp(Vector3.Dot(at - a, way) / Math.Max(way.LengthSquared(), 1e-12f), 0, 1));
    }

    private static float Even(Seed seed, ulong index) => (2 * seed.At(index).ToUnitSingle()) - 1;

    private static float Fraction(float value) => value - MathF.Floor(value);

    private static float Smooth(float x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }

    // How a strip falls: how far it keeps off the skin, to which side it leaves its root, and what draws it aside on its way down.
    private readonly record struct Fallen(float Gap, float Side, Vector3 Sway);

    // A tuft on one of the animal's limbs, and the first of its bones and how long each chain's are.
    private sealed class Patch(HairTuft tuft, int limb, Loft loft, float from, float to, Seed seed)
    {
        public HairTuft Tuft => tuft;

        public int Limb => limb;

        public Loft Loft => loft;

        public float From => from;

        public float To => to;

        public Seed Seed => seed;

        // From where it begins to where it ends.
        public Vector3 Ahead { get; } = Vector3.Normalize(loft.Skin(to, tuft.Around * MathF.PI) - loft.Skin(from, tuft.Around * MathF.PI));

        public float Long { get; } = Vector3.Distance(loft.Skin(to, tuft.Around * MathF.PI), loft.Skin(from, tuft.Around * MathF.PI));

        public float Longest { get; init; }

        public int FirstBone { get; set; }

        public float[] Links { get; set; } = [];
    }
}
