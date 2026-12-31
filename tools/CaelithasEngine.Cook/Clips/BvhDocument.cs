using System.Buffers.Text;
using System.Text;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Cook.Clips;

/// <summary>Reads Biovision Hierarchy files (<c>.bvh</c>), the plain text that motion capture is mostly passed on in.</summary>
/// <remarks>
/// A tree of joints with offsets and channels, then a row of numbers for each Frame. Turns are in degrees and applied in the order the channels are listed. Such files come from strangers: every
/// count is checked against the bytes there are before anything is allocated for it, and damage gives an <see cref="InvalidDataException"/> with the reason and nothing else.
/// </remarks>
[Deterministic]
internal static class BvhDocument
{
    /// <summary>The most joints a file may have.</summary>
    public const int MaxJoints = 1024;

    /// <summary>The most values its Frames may hold together: more than an hour of 100 joints.</summary>
    public const int MaxValues = 1 << 27;

    private const int MaxDepth = 256;

    // The channel letters a joint may have, in the order they are written: position or rotation about X, Y or Z.
    private readonly record struct Channel(int Joint, int Axis, bool Turns);

    /// <summary>Reads a file.</summary>
    /// <exception cref="InvalidDataException">It is damaged; the message says how.</exception>
    public static SourceMovement Read(ReadOnlySpan<byte> file)
    {
        var words = new Words(file);
        words.Expect("HIERARCHY"u8);
        var (names, parents, offsets, channels) = (new List<string>(), new List<int>(), new List<double3>(), new List<Channel>());
        var open = new Stack<int>();
        words.Expect("ROOT"u8);
        Joint(ref words, words.Line());
        while (open.Count > 0)
        {
            var word = words.Next();
            if (word.SequenceEqual("JOINT"u8))
            {
                Joint(ref words, words.Line());
            }
            else if (word.SequenceEqual("End"u8))
            {
                // A tip without a name or channels of its own: it says which way the last joint points.
                words.Expect("Site"u8);
                Joint(ref words, names[open.Peek()] + " end", isTip: true);
            }
            else if (word.SequenceEqual("}"u8))
            {
                open.Pop();
            }
            else
            {
                throw words.Bad("a JOINT, an End Site or a }");
            }
        }

        words.Expect("MOTION"u8);
        words.Expect("Frames:"u8);
        var frames = words.Whole();
        words.Expect("Frame"u8);
        words.Expect("Time:"u8);
        var step = words.Number();
        if (frames < 2 || !(step > 1e-5 && step < 10))
        {
            throw new InvalidDataException($"{frames} Frames of {step} s: a movement has two at least, and each takes some time.");
        }

        // A number and the space behind it are two bytes at least, so a count the file can't hold is seen here.
        if (channels.Count == 0 || (long)frames * channels.Count > Math.Min(MaxValues, (words.Left + 1L) / 2))
        {
            throw new InvalidDataException($"{frames} Frames of {channels.Count} channels are more than the {words.Left} bytes behind them hold, or none.");
        }

        var values = new float[frames * channels.Count];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = (float)words.Number();
        }

        var count = names.Count;
        var rest = new SourceBone[count];
        for (var i = 0; i < count; i++)
        {
            // Where a file begins to count says nothing about how a body stands: at rest its first joint is at 0.
            rest[i] = parents[i] < 0 ? new SourceBone(default, Turn.None) : rest[parents[i]].Carry(offsets[i], Turn.None);
        }

        var (tree, moves) = (parents.ToArray(), channels.ToArray());
        var places = offsets.ToArray();
        return new SourceMovement("", [.. names], tree, rest, (frames - 1) * step, 1 / step, (at, bones) =>
        {
            var exact = Math.Clamp(at / step, 0, frames - 1);
            var frame = Math.Min((int)exact, frames - 2);
            var part = exact - frame;
            var next = 0;
            for (var i = 0; i < tree.Length; i++)
            {
                var first = next;
                var (here, turned) = Own(values.AsSpan(frame * moves.Length, moves.Length), i, places[i], ref next);
                next = first;
                var (then, turnedThen) = Own(values.AsSpan((frame + 1) * moves.Length, moves.Length), i, places[i], ref next);
                (here, turned) = (here + ((then - here) * part), Turn.Mix(turned, turnedThen, part));
                bones[i] = tree[i] < 0 ? new SourceBone(here, turned) : bones[tree[i]].Carry(here, turned);
            }

            // Where a joint is on the one it hangs on in one row, by its channels in their order.
            (double3 Place, Turn Turned) Own(ReadOnlySpan<float> row, int joint, double3 place, ref int channel)
            {
                var turned = Turn.None;
                for (; channel < moves.Length && moves[channel].Joint == joint; channel++)
                {
                    var (_, axis, turns) = moves[channel];
                    if (turns)
                    {
                        turned *= Turn.About(new double3(axis == 0 ? 1 : 0, axis == 1 ? 1 : 0, axis == 2 ? 1 : 0), row[channel] * (Math.PI / 180));
                    }
                    else
                    {
                        place = new double3(axis == 0 ? row[channel] : place.X, axis == 1 ? row[channel] : place.Y, axis == 2 ? row[channel] : place.Z);
                    }
                }

                return (place, turned);
            }
        });

        void Joint(ref Words from, string name, bool isTip = false)
        {
            if (names.Count >= MaxJoints || open.Count >= MaxDepth)
            {
                throw new InvalidDataException($"More than {MaxJoints} joints, or {MaxDepth} one inside another.");
            }

            var index = names.Count;
            names.Add(name);
            parents.Add(open.Count > 0 ? open.Peek() : -1);
            from.Expect("{"u8);
            from.Expect("OFFSET"u8);
            offsets.Add(new double3(from.Number(), from.Number(), from.Number()));
            if (isTip)
            {
                from.Expect("}"u8);
                return;
            }

            open.Push(index);
            from.Expect("CHANNELS"u8);
            var count = from.Whole();
            if (count is < 0 or > 6)
            {
                throw new InvalidDataException($"'{name}' has {count} channels; a joint has 0 to 6.");
            }

            for (var i = 0; i < count; i++)
            {
                var word = from.Next();
                var axis = word.IsEmpty ? -1 : "XYZ"u8.IndexOf(word[0]);
                var turns = word.Length > 1 && word[1..].SequenceEqual("rotation"u8);
                if (axis < 0 || !(turns || word[1..].SequenceEqual("position"u8)))
                {
                    throw from.Bad("a channel such as Xposition or Zrotation");
                }

                channels.Add(new Channel(index, axis, turns));
            }
        }
    }

    // The file's words, one after another.
    private ref struct Words(ReadOnlySpan<byte> file)
    {
        private readonly ReadOnlySpan<byte> _file = file;
        private int _at;
        private int _last;

        public readonly int Left => _file.Length - _at;

        public ReadOnlySpan<byte> Next()
        {
            while (_at < _file.Length && _file[_at] <= ' ')
            {
                _at++;
            }

            _last = _at;
            while (_at < _file.Length && _file[_at] > ' ')
            {
                _at++;
            }

            return _file[_last.._at];
        }

        // The rest of the line: some tools put spaces into names.
        public string Line()
        {
            var end = _file[_at..].IndexOfAny((byte)'\n', (byte)'\r', (byte)'{');
            var text = end < 0 ? default : _file.Slice(_at, end).Trim(" \t"u8);
            if (text.IsEmpty || text.Length > 256)
            {
                throw Bad("a joint's name");
            }

            _at += end;
            return Encoding.UTF8.GetString(text);
        }

        public void Expect(ReadOnlySpan<byte> word)
        {
            if (!Next().SequenceEqual(word))
            {
                throw Bad($"'{Encoding.UTF8.GetString(word)}'");
            }
        }

        public int Whole()
        {
            var word = Next();
            return Utf8Parser.TryParse(word, out int value, out var read) && read == word.Length ? value : throw Bad("a whole number");
        }

        public double Number()
        {
            var word = Next();
            return Utf8Parser.TryParse(word, out double value, out var read) && read == word.Length && Math.Abs(value) < 1e9 ? value : throw Bad("a number");
        }

        public readonly InvalidDataException Bad(string expected)
        {
            var word = _file[_last..Math.Min(_at, _last + 24)];
            return new InvalidDataException($"Not a sound BVH file: {expected} is missing at byte {_last}{(word.IsEmpty ? ", where the file ends" : $", where '{Encoding.UTF8.GetString(word)}' stands")}.");
        }
    }
}
