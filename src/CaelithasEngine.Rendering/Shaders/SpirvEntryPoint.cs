using System.Buffers.Binary;
using System.Text;

namespace CaelithasEngine.Rendering.Shaders;

// Cuts a SPIR-V module down to one entry point: every other OpEntryPoint and its execution modes go, and every other word stays as it is, so the
// shader's body, its ids and with them its results are the same on every GPU. AMD's compiler for RDNA 1 and 2 is reported to lose device addresses
// where another entry point stands in the module (docs/research/amd-shader-compiler.md). What only the others used stays in the module, unused.
internal static class SpirvEntryPoint
{
    private const uint Magic = 0x07230203;
    private const int HeaderWords = 5;
    private const int OpExtension = 10;
    private const int OpExtInstImport = 11;
    private const int OpMemoryModel = 14;
    private const int OpEntryPoint = 15;
    private const int OpExecutionMode = 16;
    private const int OpCapability = 17;
    private const int OpExecutionModeId = 331;

    // The module with entryPoint alone; the same memory where it has no other. The name is UTF-8 without its end.
    public static ReadOnlyMemory<byte> Only(ReadOnlyMemory<byte> spirv, ReadOnlySpan<byte> entryPoint)
    {
        var bytes = spirv.Span;
        if (bytes.Length < HeaderWords * 4 || bytes.Length % 4 != 0 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != Magic)
        {
            throw new ArgumentException("Expected a little-endian SPIR-V module.", nameof(spirv));
        }

        // The entry points and execution modes stand in front, after what the module needs and before everything it defines.
        var (count, kept, end) = (0, -1, HeaderWords * 4);
        for (; end < bytes.Length && IsInFront(Op(bytes, end)); end += Length(bytes, end))
        {
            if (Op(bytes, end) == OpEntryPoint)
            {
                count++;
                kept = NameOf(bytes, end).SequenceEqual(entryPoint) ? end : kept;
            }
        }

        if (kept < 0)
        {
            throw new ArgumentException($"The SPIR-V module has no entry point '{Encoding.UTF8.GetString(entryPoint)}'.", nameof(entryPoint));
        }

        if (count == 1)
        {
            return spirv;
        }

        // An entry point names its function in its third word, an execution mode in its second.
        var function = Word(bytes, kept + 8);
        var cut = new byte[bytes.Length];
        bytes[..(HeaderWords * 4)].CopyTo(cut);
        var written = HeaderWords * 4;
        for (var at = HeaderWords * 4; at < end; at += Length(bytes, at))
        {
            var op = Op(bytes, at);
            if (op == OpEntryPoint ? at == kept : op is not (OpExecutionMode or OpExecutionModeId) || Word(bytes, at + 4) == function)
            {
                var length = Length(bytes, at);
                bytes.Slice(at, length).CopyTo(cut.AsSpan(written));
                written += length;
            }
        }

        bytes[end..].CopyTo(cut.AsSpan(written));
        return cut.AsMemory(0, written + bytes.Length - end);
    }

    private static bool IsInFront(int op) =>
        op is OpCapability or OpExtension or OpExtInstImport or OpMemoryModel or OpEntryPoint or OpExecutionMode or OpExecutionModeId;

    private static uint Word(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);

    private static int Op(ReadOnlySpan<byte> bytes, int at) => (int)(Word(bytes, at) & 0xFFFF);

    // In bytes. A length of 0 would never end.
    private static int Length(ReadOnlySpan<byte> bytes, int at) =>
        (int)(Word(bytes, at) >> 16) * 4 is var length && length > 0 && at + length <= bytes.Length
            ? length
            : throw new ArgumentException($"The SPIR-V module has a malformed instruction at byte {at}.", nameof(bytes));

    private static ReadOnlySpan<byte> NameOf(ReadOnlySpan<byte> bytes, int at)
    {
        var name = bytes.Slice(at + 12, Length(bytes, at) - 12);
        return name.IndexOf((byte)0) is var end && end >= 0 ? name[..end] : name;
    }
}
