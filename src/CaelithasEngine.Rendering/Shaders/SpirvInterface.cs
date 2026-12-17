using System.Buffers.Binary;
using System.Text;

namespace CaelithasEngine.Rendering.Shaders;

// The vertex attributes an entry point of a SPIR-V module reads, for the pipelines that feed it. Slang drops an input
// its entry point never reads, and the validation layer warns of an attribute the shader does not read and fails one it
// reads that the pipeline does not give, so a pipeline gives exactly these.
internal static class SpirvInterface
{
    private const uint Magic = 0x07230203;
    private const int HeaderWords = 5;
    private const int OpEntryPoint = 15;
    private const int OpVariable = 59;
    private const int OpDecorate = 71;
    private const uint Location = 30;
    private const uint Input = 1;

    // A bit per Location of the Input variables entryPoint's interface lists.
    public static uint InputLocations(ReadOnlySpan<byte> spirv, string entryPoint)
    {
        if (spirv.Length < HeaderWords * 4 || spirv.Length % 4 != 0 || BinaryPrimitives.ReadUInt32LittleEndian(spirv) != Magic)
        {
            throw new ArgumentException("Expected a little-endian SPIR-V module.", nameof(spirv));
        }

        var words = new uint[spirv.Length / 4];
        for (var i = 0; i < words.Length; i++)
        {
            words[i] = BinaryPrimitives.ReadUInt32LittleEndian(spirv[(i * 4)..]);
        }

        var name = Encoding.UTF8.GetBytes(entryPoint);
        HashSet<uint>? used = null;
        var locations = new Dictionary<uint, uint>();
        var inputs = new HashSet<uint>();
        for (var at = HeaderWords; at < words.Length;)
        {
            var count = (int)(words[at] >> 16);
            var op = (int)(words[at] & 0xFFFF);
            if (count == 0 || at + count > words.Length)
            {
                throw new ArgumentException($"The SPIR-V module has a malformed instruction at word {at}.", nameof(spirv));
            }

            switch (op)
            {
                case OpEntryPoint when count > 3:
                    // The execution model, the function, the name as a nul-terminated string in whole words, then the
                    // interface's variables.
                    var nameWords = LiteralWords(words, at + 3, at + count, out var literal);
                    if (literal.SequenceEqual(name))
                    {
                        used = [.. words.AsSpan(at + 3 + nameWords, count - 3 - nameWords).ToArray()];
                    }

                    break;
                case OpDecorate when count >= 4 && words[at + 2] == Location:
                    locations[words[at + 1]] = words[at + 3];
                    break;
                case OpVariable when count >= 4 && words[at + 3] == Input:
                    inputs.Add(words[at + 2]);
                    break;
            }

            at += count;
        }

        if (used is null)
        {
            throw new ArgumentException($"The SPIR-V module has no entry point {entryPoint}.", nameof(entryPoint));
        }

        var mask = 0u;
        foreach (var id in used)
        {
            if (inputs.Contains(id) && locations.TryGetValue(id, out var location) && location < 32)
            {
                mask |= 1u << (int)location;
            }
        }

        return mask;
    }

    // The string literal starting at word from: its bytes before the nul, and how many words it takes.
    private static int LiteralWords(uint[] words, int from, int end, out byte[] literal)
    {
        var bytes = new List<byte>();
        for (var at = from; at < end; at++)
        {
            for (var b = 0; b < 4; b++)
            {
                var value = (byte)(words[at] >> (8 * b));
                if (value == 0)
                {
                    literal = [.. bytes];
                    return at - from + 1;
                }

                bytes.Add(value);
            }
        }

        throw new ArgumentException("The SPIR-V module has an unterminated entry point name.");
    }
}
