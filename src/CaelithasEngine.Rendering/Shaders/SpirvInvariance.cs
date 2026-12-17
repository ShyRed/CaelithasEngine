using System.Buffers.Binary;

namespace CaelithasEngine.Rendering.Shaders;

// Decorates a SPIR-V module's Position built-in Invariant, for ShaderFloats.Precise: two pipelines that place a vertex
// by the same expressions then give it the same bits, which the Views pass's depth EQUAL shading needs after its
// pre-pass (GLSL 4.60 section 4.8.1, Vulkan's Invariance appendix). The Slang we pin has no way to emit it;
// `[vk::invariant]` came after 2026.24 (docs/research/nature-depth-prepass.md). A Position variable gets OpDecorate, a
// Position member of a block OpMemberDecorate; one already Invariant is left alone. Decorations go at the end of the
// annotation section, as SpirvFloats puts its own; ids and the bound are unchanged.
internal static class SpirvInvariance
{
    private const uint Magic = 0x07230203;
    private const int HeaderWords = 5;
    private const int OpDecorate = 71;
    private const int OpMemberDecorate = 72;
    private const uint BuiltIn = 11;
    private const uint Position = 0;
    private const uint Invariant = 18;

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

        var positions = new List<(uint Id, uint Member)>();
        var invariant = new HashSet<(uint Id, uint Member)>();
        var lastAnnotation = -1;
        for (var at = HeaderWords; at < words.Length;)
        {
            var count = (int)(words[at] >> 16);
            var op = (int)(words[at] & 0xFFFF);
            if (count == 0 || at + count > words.Length)
            {
                throw new ArgumentException($"The SPIR-V module has a malformed instruction at word {at}.", nameof(spirv));
            }

            // A variable's decoration names it and the decoration; a member's names the block, the member and it.
            if (op == OpDecorate && count >= 3)
            {
                lastAnnotation = at + count;
                Note(words, at + 1, uint.MaxValue, at + 2, count - 2, positions, invariant);
            }
            else if (op == OpMemberDecorate && count >= 4)
            {
                lastAnnotation = at + count;
                Note(words, at + 1, words[at + 2], at + 3, count - 3, positions, invariant);
            }

            at += count;
        }

        var added = positions.Where(p => !invariant.Contains(p)).ToList();
        if (added.Count == 0)
        {
            return spirv;
        }

        var bytes = added.Sum(p => p.Member == uint.MaxValue ? 12 : 16);
        var output = new byte[spirv.Length + bytes];
        spirv.AsSpan(0, lastAnnotation * 4).CopyTo(output);
        var write = lastAnnotation * 4;
        foreach (var (id, member) in added)
        {
            var span = output.AsSpan(write);
            if (member == uint.MaxValue)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(span, (3u << 16) | OpDecorate);
                BinaryPrimitives.WriteUInt32LittleEndian(span[4..], id);
                BinaryPrimitives.WriteUInt32LittleEndian(span[8..], Invariant);
                write += 12;
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(span, (4u << 16) | OpMemberDecorate);
                BinaryPrimitives.WriteUInt32LittleEndian(span[4..], id);
                BinaryPrimitives.WriteUInt32LittleEndian(span[8..], member);
                BinaryPrimitives.WriteUInt32LittleEndian(span[12..], Invariant);
                write += 16;
            }
        }

        spirv.AsSpan(lastAnnotation * 4).CopyTo(output.AsSpan(write));
        return output;
    }

    private static void Note(uint[] words, int target, uint member, int decoration, int remaining, List<(uint, uint)> positions, HashSet<(uint, uint)> invariant)
    {
        var id = words[target];
        if (words[decoration] == BuiltIn && remaining >= 2 && words[decoration + 1] == Position)
        {
            positions.Add((id, member));
        }
        else if (words[decoration] == Invariant)
        {
            invariant.Add((id, member));
        }
    }
}
