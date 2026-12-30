using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Procedural.Humans;

// The body every Human is made from: MakeHuman's mesh, its shapes of grown-ups, its bones and which points hang on them, as Cook packed
// them (HumanBaseImport; docs/design/humans.md, "Data"). Whole numbers throughout, so that it reads the same on every machine.
internal sealed class HumanBase
{
    // How many steps of a place are a metre: a tenth of a millimetre, as fine as the shapes were given.
    public const int StepsPerMetre = 10_000;

    // How many steps of a weight are the whole of a point.
    public const int WholeWeight = 1_000;

    private const string Asset = "engine/humans/body.bin";
    private const int Level = 19;

    private static readonly Lazy<HumanBase> s_shared = new(Load);

    // Read from this assembly the first time somebody makes a Human, and kept: about 3 MB.
    public static HumanBase Shared => s_shared.Value;

    // Three numbers a point, in steps: to the body's left, up and ahead, with the origin in its middle. The body's own points come first.
    public required short[] Points { get; init; }

    public required HumanPart[] Parts { get; init; }

    public required HumanShape[] Shapes { get; init; }

    // A parent comes before its children.
    public required HumanBone[] Bones { get; init; }

    public HumanPart Part(string name) => Array.Find(Parts, part => part.Name == name) ?? throw new ArgumentException($"The base body has no part \"{name}\".", nameof(name));

    public HumanShape Shape(string name) => Array.Find(Shapes, shape => shape.Name == name) ?? throw new ArgumentException($"The base body has no shape \"{name}\".", nameof(name));

    public int Bone(string name) => Array.FindIndex(Bones, bone => bone.Name == name) is >= 0 and var i ? i : throw new ArgumentException($"The base body has no bone \"{name}\".", nameof(name));

    // The same body gives the same bytes. Each row of numbers is stored as the steps from one to the next, low bytes before high ones,
    // which packs to half of what the numbers themselves do.
    public byte[] Write()
    {
        var columns = new Columns([]);
        columns.Column(Points, stride: 3);
        columns.Number(Parts.Length);
        foreach (var part in Parts)
        {
            columns.Text(part.Name);
            columns.Column(part.Quads.AsSpan(), stride: 4);
        }

        columns.Number(Shapes.Length);
        foreach (var shape in Shapes)
        {
            columns.Text(shape.Name);
            columns.Column(shape.Points.AsSpan(), stride: 1);
            columns.Column(shape.Moves, stride: 3);
        }

        columns.Number(Bones.Length);
        foreach (var bone in Bones)
        {
            columns.Text(bone.Name);
            columns.Number(bone.Parent + 1);
            columns.Column(bone.Head.AsSpan(), stride: 1);
            columns.Column(bone.Tail.AsSpan(), stride: 1);
            columns.Column(bone.Points.AsSpan(), stride: 1);
            columns.Column(bone.Weights.AsSpan(), stride: 1);
        }

        var raw = columns.ToArray();
        var packed = new byte[4 + ZstandardEncoder.GetMaxCompressedLength(raw.Length)];
        BinaryPrimitives.WriteInt32LittleEndian(packed, raw.Length);
        return ZstandardEncoder.TryCompress(raw, packed.AsSpan(4), out var written, Level, 0)
            ? packed[..(4 + written)]
            : throw new InvalidOperationException("Zstandard didn't fit its own bound.");
    }

    public static HumanBase Read(ReadOnlySpan<byte> bytes)
    {
        var raw = new byte[BinaryPrimitives.ReadInt32LittleEndian(bytes)];
        if (!ZstandardDecoder.TryDecompress(bytes[4..], raw, out var written) || written != raw.Length)
        {
            throw new InvalidDataException("The base body is damaged: it doesn't unpack.");
        }

        var columns = new Columns(raw);
        return new HumanBase
        {
            Points = columns.Column(3),
            Parts = columns.Many(static c => new HumanPart(c.Text(), c.Indices(4))),
            Shapes = columns.Many(static c => new HumanShape(c.Text(), c.Indices(1), c.Column(3))),
            Bones = columns.Many(static c => new HumanBone(c.Text(), c.Number() - 1, c.Indices(1), c.Indices(1), c.Indices(1), c.Indices(1))),
        };
    }

    private static HumanBase Load() => new EmbeddedAssetSource(typeof(HumanBase).Assembly).TryRead(AssetName.Parse(Asset), out var bytes)
        ? Read(bytes)
        : throw new InvalidOperationException($"{Asset} isn't in {typeof(HumanBase).Assembly.GetName().Name}: the package was built without its Assets.");

    // Rows of 16-bit numbers in one run of bytes, written or read from front to back.
    private sealed class Columns(byte[] bytes)
    {
        private readonly MemoryStream _stream = bytes.Length > 0 ? new MemoryStream(bytes, writable: false) : new MemoryStream();

        public byte[] ToArray() => _stream.ToArray();

        public void Number(int value)
        {
            Span<byte> four = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(four, value);
            _stream.Write(four);
        }

        public int Number()
        {
            Span<byte> four = stackalloc byte[4];
            _stream.ReadExactly(four);
            return BinaryPrimitives.ReadInt32LittleEndian(four);
        }

        public void Text(string text)
        {
            var utf8 = Encoding.UTF8.GetBytes(text);
            Number(utf8.Length);
            _stream.Write(utf8);
        }

        public string Text()
        {
            var utf8 = new byte[Number()];
            _stream.ReadExactly(utf8);
            return Encoding.UTF8.GetString(utf8);
        }

        public void Column(ReadOnlySpan<ushort> values, int stride) => Column(System.Runtime.InteropServices.MemoryMarshal.Cast<ushort, short>(values), stride);

        public void Column(ReadOnlySpan<short> values, int stride)
        {
            Number(values.Length);
            var (low, high) = (new byte[values.Length], new byte[values.Length]);
            var (rows, at) = (values.Length / stride, 0);
            for (var column = 0; column < stride; column++)
            {
                for (var row = 0; row < rows; row++)
                {
                    var i = (row * stride) + column;
                    var step = unchecked((short)(values[i] - (row == 0 ? 0 : values[i - stride])));
                    var folded = unchecked((ushort)((step << 1) ^ (step >> 15)));
                    (low[at], high[at++]) = ((byte)folded, (byte)(folded >> 8));
                }
            }

            _stream.Write(low);
            _stream.Write(high);
        }

        public short[] Column(int stride)
        {
            var values = new short[Number()];
            var (low, high) = (new byte[values.Length], new byte[values.Length]);
            _stream.ReadExactly(low);
            _stream.ReadExactly(high);
            var (rows, at) = (values.Length / stride, 0);
            for (var column = 0; column < stride; column++)
            {
                for (var row = 0; row < rows; row++)
                {
                    var folded = low[at] | (high[at++] << 8);
                    var step = (folded >> 1) ^ -(folded & 1);
                    var i = (row * stride) + column;
                    values[i] = unchecked((short)(step + (row == 0 ? 0 : values[i - stride])));
                }
            }

            return values;
        }

        public ushort[] Indices(int stride) => [.. Column(stride).Select(static value => unchecked((ushort)value))];

        public T[] Many<T>(Func<Columns, T> read)
        {
            var many = new T[Number()];
            for (var i = 0; i < many.Length; i++)
            {
                many[i] = read(this);
            }

            return many;
        }
    }
}

// A closed or open piece of the base mesh: the body, an eye, the skirt and the tights that follow every shape. Four points a face,
// counter-clockwise from outside.
internal sealed record HumanPart(string Name, ushort[] Quads)
{
    public const string Body = "body";
    public const string LeftEye = "left-eye";
    public const string RightEye = "right-eye";
    public const string Skirt = "skirt";
    public const string Tights = "tights";
}

// Where some points go if a Human is wholly of this shape: three numbers for each of the points, in steps.
internal sealed record HumanShape(string Name, ushort[] Points, short[] Moves);

// Head and Tail: the points in whose middle it begins and ends. Points and Weights: what hangs on it, and how much of each it carries.
internal sealed record HumanBone(string Name, int Parent, ushort[] Head, ushort[] Tail, ushort[] Points, ushort[] Weights);
