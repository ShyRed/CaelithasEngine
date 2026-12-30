using Brutal.Numerics;
using CaelithasEngine.Cook.Gltf;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Cook.Clips;

/// <summary>The movements of a glTF model: each of its animations, over all of its nodes. How a node stands in the file itself is its rest.</summary>
[Deterministic]
internal static class GltfMovements
{
    private const int Move = 0;
    private const int Rotate = 1;
    private const int Resize = 2;

    // One node's keys along one path. Curve: three values a key, of which the outer two are how it leaves and arrives.
    private sealed record Track(float[] Times, float[] Values, int Size, bool IsStep, bool IsCurve);

    /// <summary>Reads them.</summary>
    /// <exception cref="InvalidDataException">An animation breaks the spec, or a node has a shape no bone can have.</exception>
    public static IReadOnlyList<SourceMovement> Read(GltfDocument document)
    {
        var nodes = document.Root.Nodes ?? [];
        var names = nodes.Select(static (node, i) => node.Name ?? $"node {i}").ToArray();
        var parents = nodes.Select((_, i) => document.Parent(i)).ToArray();
        var order = Order(parents);
        var stand = nodes.Select(Stand).ToArray();
        var rest = new SourceBone[nodes.Length];
        World(stand, rest);
        return [.. (document.Root.Animations ?? []).Select((animation, i) => Movement(animation ?? throw new InvalidDataException($"animations[{i}] is null."), i))];

        SourceMovement Movement(GltfAnimation animation, int index)
        {
            var tracks = new Track?[nodes.Length, 3];
            var (seconds, most) = (0f, 0);
            var channels = animation.Channels ?? [];
            for (var c = 0; c < channels.Length; c++)
            {
                var what = $"animations[{index}].channels[{c}]";
                var target = channels[c]?.Target ?? throw new InvalidDataException($"{what} has no target.");

                // Without a node, or on a path such as a morph's weights, it moves no bone.
                var path = target.Path switch { "translation" => Move, "rotation" => Rotate, "scale" => Resize, _ => -1 };
                if (target.Node is not { } node || path < 0)
                {
                    continue;
                }

                var samplers = animation.Samplers ?? [];
                if ((uint)node >= (uint)nodes.Length || channels[c].Sampler is not { } s || (uint)s >= (uint)samplers.Length || samplers[s] is null)
                {
                    throw new InvalidDataException($"{what} names a node or sampler the file hasn't got.");
                }

                var track = Read(document, samplers[s], path == Rotate ? 4 : 3, what);
                tracks[node, path] = track;
                (seconds, most) = (Math.Max(seconds, track.Times[^1]), Math.Max(most, track.Times.Length));
            }

            return new SourceMovement(animation.Name ?? "", names, parents, rest, seconds, seconds > 0 ? (most - 1) / seconds : 0, (at, bones) =>
            {
                var now = new (double3 Place, Turn Turned, double3 Size)[nodes.Length];
                Span<double> value = stackalloc double[4];
                for (var i = 0; i < now.Length; i++)
                {
                    now[i] = stand[i];
                    for (var path = 0; path < 3; path++)
                    {
                        if (tracks[i, path] is not { } track)
                        {
                            continue;
                        }

                        At(track, at, value);
                        now[i] = path switch
                        {
                            Move => now[i] with { Place = new double3(value[0], value[1], value[2]) },
                            Rotate => now[i] with { Turned = new Turn(value[0], value[1], value[2], value[3]).Unit() },
                            _ => now[i] with { Size = new double3(value[0], value[1], value[2]) },
                        };
                    }
                }

                World(now, bones);
            });
        }

        // Down the tree. A size carries on to what hangs on a bone, as with a model in centimetres under a node that shrinks it.
        void World((double3 Place, Turn Turned, double3 Size)[] own, SourceBone[] bones)
        {
            var sizes = new double3[own.Length];
            foreach (var i in order)
            {
                var (place, turned, size) = own[i];
                var on = parents[i];
                bones[i] = on < 0 ? new SourceBone(place, turned) : bones[on].Carry(Times(place, sizes[on]), turned);
                sizes[i] = on < 0 ? size : Times(size, sizes[on]);
            }
        }
    }

    private static double3 Times(double3 a, double3 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);

    // Parents before their children.
    private static int[] Order(int[] parents)
    {
        var children = new List<int>[parents.Length];
        var order = new List<int>(parents.Length);
        for (var i = 0; i < parents.Length; i++)
        {
            if (parents[i] < 0)
            {
                order.Add(i);
            }
            else
            {
                (children[parents[i]] ??= []).Add(i);
            }
        }

        for (var next = 0; next < order.Count; next++)
        {
            order.AddRange(children[order[next]] ?? []);
        }

        return [.. order];
    }

    private static (double3 Place, Turn Turned, double3 Size) Stand(GltfNode node, int index)
    {
        if (node.Matrix is { } m)
        {
            // Columns of length and at right angles are a size and a turn; anything else no bone can be.
            var (x, y, z) = (new double3(m[0], m[1], m[2]), new double3(m[4], m[5], m[6]), new double3(m[8], m[9], m[10]));
            var size = new double3(x.Length(), y.Length(), z.Length());
            if (!(size.X > 1e-9 && size.Y > 1e-9 && size.Z > 1e-9))
            {
                throw new InvalidDataException($"nodes[{index}] has a matrix that flattens it.");
            }

            (x, y, z) = (x / size.X, y / size.Y, z / size.Z);
            if (Math.Abs(double3.Dot(x, y)) + Math.Abs(double3.Dot(y, z)) + Math.Abs(double3.Dot(x, z)) > 1e-3 || double3.Dot(double3.Cross(x, y), z) < 0)
            {
                throw new InvalidDataException($"nodes[{index}] has a matrix that skews or mirrors it, which no bone can follow.");
            }

            // From two of its axes: the turn that brings X home, then the one about X that brings Y home.
            var first = Turn.Between(new double3(1, 0, 0), x);
            return (new double3(m[12], m[13], m[14]), (Turn.Between(first.Apply(new double3(0, 1, 0)), y) * first).Unit(), size);
        }

        var (t, r, s) = (node.Translation ?? [0, 0, 0], node.Rotation ?? [0, 0, 0, 1], node.Scale ?? [1, 1, 1]);
        return (new double3(t[0], t[1], t[2]), new Turn(r[0], r[1], r[2], r[3]).Unit(), new double3(s[0], s[1], s[2]));
    }

    private static Track Read(GltfDocument document, GltfAnimationSampler sampler, int size, string what)
    {
        var accessors = document.Root.Accessors ?? [];
        if (sampler.Input is not { } input || sampler.Output is not { } output || (uint)input >= (uint)accessors.Length || (uint)output >= (uint)accessors.Length)
        {
            throw new InvalidDataException($"{what} has a sampler without keys or values.");
        }

        var isCurve = sampler.Interpolation == "CUBICSPLINE";
        if (!isCurve && sampler.Interpolation is not ("LINEAR" or "STEP"))
        {
            throw new InvalidDataException($"{what} goes from key to key by '{sampler.Interpolation}', which glTF doesn't know.");
        }

        var count = document.Count(input);
        if (count < 1 || document.Components(input) != 1 || document.Components(output) != size || document.Count(output) != (long)count * (isCurve ? 3 : 1))
        {
            throw new InvalidDataException($"{what} has {count} keys with {document.Count(output)} values of {document.Components(output)} numbers, not one of {size} for each.");
        }

        var (times, values) = (new float[count], new float[document.Count(output) * size]);
        document.ReadFloats(input, times);
        document.ReadFloats(output, values);
        for (var i = 0; i < count; i++)
        {
            if (!(times[i] >= 0 && times[i] < 1e6f) || (i > 0 && !(times[i] > times[i - 1])))
            {
                throw new InvalidDataException($"{what} has keys that don't come one after another.");
            }
        }

        return values.All(static value => Math.Abs(value) < 1e9f) ? new Track(times, values, size, sampler.Interpolation == "STEP", isCurve) : throw new InvalidDataException($"{what} has a value that is no number.");
    }

    private static void At(Track track, double at, Span<double> value)
    {
        var (times, size) = (track.Times, track.Size);
        var next = 0;
        for (var end = times.Length; next < end;)
        {
            var middle = (next + end) / 2;
            (next, end) = times[middle] <= at ? (middle + 1, end) : (next, middle);
        }

        var from = Math.Max(0, next - 1);
        var to = Math.Min(next, times.Length - 1);
        var length = (double)times[to] - times[from];
        var part = length > 0 && !track.IsStep ? Math.Clamp((at - times[from]) / length, 0, 1) : 0;
        var row = track.IsCurve ? 3 * size : size;
        var middleOf = track.IsCurve ? size : 0;
        double Value(int key, int offset) => track.Values[(key * row) + offset];
        var sign = 1.0;
        if (size == 4 && !track.IsCurve)
        {
            var dot = 0.0;
            for (var i = 0; i < 4; i++)
            {
                dot += Value(from, i) * Value(to, i);
            }

            sign = dot < 0 ? -1 : 1;
        }

        for (var i = 0; i < size; i++)
        {
            var (a, b) = (Value(from, middleOf + i), Value(to, middleOf + i));
            if (track.IsCurve && length > 0)
            {
                var (square, cube) = (part * part, part * part * part);
                value[i] = (((2 * cube) - (3 * square) + 1) * a) + ((cube - (2 * square) + part) * length * Value(from, (2 * size) + i))
                    + (((3 * square) - (2 * cube)) * b) + ((cube - square) * length * Value(to, i));
            }
            else
            {
                value[i] = (a * (1 - part)) + (b * sign * part);
            }
        }
    }
}
