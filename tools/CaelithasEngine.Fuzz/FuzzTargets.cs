using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Fuzz;

/// <summary>A parser fed bytes AFL++ chose. Any exception it lets escape is a crash AFL records.</summary>
internal delegate void FuzzTarget(ReadOnlySpan<byte> input);

/// <summary>
/// The fuzz targets, by the name the nightly job passes. Each runs a parser exactly as the engine does on bytes from
/// disk: a parser reports damage as a result (false, a problem string), so every exception is a bug.
/// </summary>
internal static class FuzzTargets
{
    // Decoding a level allocates its uncompressed length; bigger claims are checked but not decoded.
    private const long MaxDecodedLevel = 4 << 20;

    public static IEnumerable<string> Names => ["pack", "ktx2", "ogg"];

    public static bool TryGet(string name, [NotNullWhen(true)] out FuzzTarget? target)
    {
        target = name switch
        {
            "pack" => PackTableOfContents,
            "ktx2" => Ktx2Header,
            "ogg" => OggPages,
            _ => null,
        };
        return target is not null;
    }

    /// <summary>A whole Pack file: the header, then the Zstandard table of contents it points at.</summary>
    public static void PackTableOfContents(ReadOnlySpan<byte> input)
    {
        if (input.Length < PackFormat.HeaderLength
            || !PackFormat.TryReadHeader(input[..PackFormat.HeaderLength], input.Length, out var layout, out _))
        {
            return;
        }

        PackFormat.TryReadIndex(layout, input.Slice((int)layout.TocOffset, layout.TocStoredLength), out _, out _, out _);
    }

    /// <summary>A whole KTX2 file: the header and level index, then every level decoded on its own.</summary>
    public static void Ktx2Header(ReadOnlySpan<byte> input)
    {
        Span<Ktx2Level> levels = stackalloc Ktx2Level[Ktx2File.MaxLevels];
        if (!Ktx2File.TryReadHeader(input[..Math.Min(input.Length, Ktx2File.MaxIndexLength)], input.Length, out var header, levels, out _))
        {
            return;
        }

        for (var i = 0; i < header.Levels; i++)
        {
            var level = levels[i];
            if (level.UncompressedLength <= MaxDecodedLevel)
            {
                Ktx2File.TryDecodeLevel(header, level, input.Slice((int)level.Offset, (int)level.Length), new byte[level.UncompressedLength], out _);
            }
        }
    }

    /// <summary>A whole Ogg Vorbis file: every page and the identification header, as Cook checks a sound.</summary>
    public static void OggPages(ReadOnlySpan<byte> input) => OggVorbisFile.TryReadInfo(input, out _, out _);
}
