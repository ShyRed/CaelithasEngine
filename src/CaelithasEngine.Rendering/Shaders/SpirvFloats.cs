using System.Buffers.Binary;

namespace CaelithasEngine.Rendering.Shaders;

// Decorates every float arithmetic result of a SPIR-V module with NoContraction, for ShaderFloats.Precise. The Slang we
// pin (2026.7) emits no NoContraction even under -fp-mode precise, measured by the noise SPIR-V audit; Slang's fix for
// per-value `precise` came in 2026.18.3 (docs/research/gpu-noise.md). Decorating after the compile works whatever
// Slang emits: a result already decorated is left alone. Decorations go at the end of the annotation section, where
// SPIR-V's logical layout puts them; ids and the bound are unchanged.
internal static class SpirvFloats
{
    private const uint Magic = 0x07230203;
    private const int HeaderWords = 5;
    private const int OpTypeFloat = 22;
    private const int OpTypeVector = 23;
    private const int OpTypeMatrix = 24;
    private const int OpDecorate = 71;
    private const int NoContraction = 42;

    public static byte[] Decorate(byte[] spirv)
    {
        if (spirv.Length < HeaderWords * 4 || spirv.Length % 4 != 0 || BinaryPrimitives.ReadUInt32LittleEndian(spirv) != Magic)
        {
            throw new ArgumentException("Expected a little-endian SPIR-V module.", nameof(spirv));
        }

        var words = new uint[spirv.Length / 4];
        for (var i = 0; i < words.Length; i++)
        {
            words[i] = BinaryPrimitives.ReadUInt32LittleEndian(spirv.AsSpan(i * 4));
        }

        var floats = new HashSet<uint>();
        var decorated = new HashSet<uint>();
        var results = new List<uint>();
        var insertAt = -1;
        for (var at = HeaderWords; at < words.Length;)
        {
            var count = (int)(words[at] >> 16);
            var op = (int)(words[at] & 0xFFFF);
            // Every instruction read below has at least three words: opcode, then the two operands it reads.
            var read = op is OpTypeFloat or OpTypeVector or OpTypeMatrix or OpDecorate || Arithmetic(op);
            if (count == 0 || at + count > words.Length || (read && count < 3))
            {
                throw new ArgumentException($"The SPIR-V module has a malformed instruction at word {at}.", nameof(spirv));
            }

            if (insertAt < 0 && !Preamble(op))
            {
                insertAt = at;
            }

            switch (op)
            {
                case OpTypeFloat:
                    floats.Add(words[at + 1]);
                    break;
                case OpTypeVector or OpTypeMatrix when floats.Contains(words[at + 2]):
                    floats.Add(words[at + 1]);
                    break;
                case OpDecorate when words[at + 2] == NoContraction:
                    decorated.Add(words[at + 1]);
                    break;
                default:
                    if (Arithmetic(op) && floats.Contains(words[at + 1]))
                    {
                        results.Add(words[at + 2]);
                    }

                    break;
            }

            at += count;
        }

        var added = results.Where(decorated.Add).ToList();
        if (added.Count == 0)
        {
            return spirv;
        }

        insertAt = insertAt < 0 ? words.Length : insertAt;
        var output = new byte[spirv.Length + (added.Count * 12)];
        spirv.AsSpan(0, insertAt * 4).CopyTo(output);
        var write = insertAt * 4;
        foreach (var id in added)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(write), (3u << 16) | OpDecorate);
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(write + 4), id);
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(write + 8), NoContraction);
            write += 12;
        }

        spirv.AsSpan(insertAt * 4).CopyTo(output.AsSpan(write));
        return output;
    }

    // What comes before the types in SPIR-V's logical layout (specification 2.4): capabilities, extensions, imports,
    // the memory model, entry points, execution modes, debug instructions and annotations.
    private static bool Preamble(int op) => op is 17 or 10 or 11 or 14 or 15 or 16 or 331
        or 2 or 3 or 4 or 5 or 6 or 7 or 330
        or OpDecorate or 72 or 73 or 74 or 75 or 332 or 5632 or 5633;

    // Float arithmetic that rounds: OpFNegate, OpFAdd, OpFSub, OpFMul, OpFDiv, OpFRem, OpFMod, the vector and matrix
    // products, OpOuterProduct and OpDot.
    private static bool Arithmetic(int op) => op is 127 or 129 or 131 or 133 or 136 or 140 or 141 or (>= 142 and <= 148);
}
