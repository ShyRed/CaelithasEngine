using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace CaelithasEngine.Core.Assets;

/// <summary>What an Ogg Vorbis file's headers and last page say about its sound.</summary>
/// <param name="Channels">Channels per frame, 1 to 255.</param>
/// <param name="SampleRate">Frames per second.</param>
/// <param name="Frames">The sound's length in frames: the last page's granule position. A decoder may return more, which it must trim.</param>
public readonly record struct OggVorbisInfo(int Channels, int SampleRate, long Frames)
{
    /// <summary>
    /// The channel order Vorbis I defines for this count (section 4.3.9): <c>mono</c>, <c>stereo</c>, <c>3.0</c>,
    /// <c>quad</c>, <c>5.0</c>, <c>5.1</c>, <c>6.1</c>, <c>7.1</c>, or <c>9 channels</c> and up, whose order the
    /// application defines.
    /// </summary>
    public string ChannelLayout => Channels switch
    {
        1 => "mono",
        2 => "stereo",
        3 => "3.0",
        4 => "quad",
        5 => "5.0",
        6 => "5.1",
        7 => "6.1",
        8 => "7.1",
        _ => $"{Channels} channels",
    };
}

/// <summary>Reads the Ogg pages and Vorbis identification header of a whole file, without decoding audio.</summary>
/// <remarks>
/// <para>
/// Takes one logical Vorbis stream, as Cook imports it: every page's capture pattern, version, flags, serial number,
/// sequence number and CRC are checked; each page's continued flag agrees with the page before; the first page holds
/// the identification header alone (Vorbis I, section 4.2.2) at granule position 0; the second page starts the comment
/// header; the last page ends the stream with its last packet finished, and nothing follows it. Multiplexed and chained
/// streams are refused. The comment and setup headers and the audio packets are not parsed: <c>Cook</c> decodes the
/// whole stream to check those. It allocates nothing on success; a refusal builds its problem text.
/// </para>
/// <para>Specs: RFC 3533 (Ogg) and the Vorbis I specification.</para>
/// </remarks>
public static class OggVorbisFile
{
    private const int PageHeaderLength = 27;
    private const int IdentificationHeaderLength = 30;
    private const byte Continued = 0x01;
    private const byte BeginningOfStream = 0x02;
    private const byte EndOfStream = 0x04;

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static ReadOnlySpan<byte> CapturePattern => "OggS"u8;

    private static ReadOnlySpan<byte> Vorbis => "vorbis"u8;

    /// <summary>Checks a whole Ogg Vorbis file's pages and reads its channels, sample rate and length.</summary>
    /// <param name="file">The whole file.</param>
    /// <param name="info">What the headers say, when the file is valid.</param>
    /// <param name="problem">Why the file was refused, naming the field.</param>
    /// <returns>False when the file is damaged or not one plain Vorbis stream.</returns>
    public static bool TryReadInfo(ReadOnlySpan<byte> file, out OggVorbisInfo info, [NotNullWhen(false)] out string? problem)
    {
        if (!TryRead(file, out info, out problem))
        {
            info = default;
            return false;
        }

        return true;
    }

    private static bool TryRead(ReadOnlySpan<byte> file, out OggVorbisInfo info, [NotNullWhen(false)] out string? problem)
    {
        info = default;
        var position = 0;
        var index = 0;
        var open = false; // the previous page's last packet goes on
        uint serial = 0;
        uint sequence = 0;
        long granule = -1;
        var ended = false;
        while (position < file.Length)
        {
            if (ended)
            {
                problem = $"{file.Length - position} bytes come after the end of the stream (the page before byte {position}); a cooked sound holds one stream.";
                return false;
            }

            if (!TryReadPage(file, position, out var page, out problem))
            {
                return false;
            }

            var first = position == 0;
            problem = first && (page.Flags & BeginningOfStream) == 0 ? "The first page does not mark the beginning of stream: the file is cut at the front."
                : !first && (page.Flags & BeginningOfStream) != 0 ? $"The page at byte {position} begins a second logical stream: chained streams are not supported."
                : !first && page.Serial != serial ? $"The page at byte {position} belongs to another logical stream (serial {page.Serial}, not {serial}): multiplexed streams are not supported."
                : !first && page.Sequence != sequence + 1 ? $"The page at byte {position} has sequence number {page.Sequence}, not {sequence + 1}: a page is missing or out of order."
                : first && (page.Flags & Continued) != 0 ? "The first page continues a packet: the file is cut at the front."
                : ((page.Flags & Continued) != 0) != open ? $"The page at byte {position} {(open ? "does not continue" : "continues")} a packet, but the page before {(open ? "leaves one open" : "ends its last one")}."
                : first && page.Granule != 0 ? $"The first page has granule position {page.Granule}; a page of headers alone has 0."
                : index == 1 && page.Granule is not (0 or -1) ? $"The second page has granule position {page.Granule}; a page of headers alone has 0."
                : null;
            if (problem is not null)
            {
                return false;
            }

            var body = file.Slice(page.BodyStart, page.BodyLength);
            if (first && !TryReadIdentification(file, page, out info, out problem))
            {
                return false;
            }

            if (index == 1 && ((page.Flags & Continued) != 0 || body.Length < 7 || body[0] != 3 || !body.Slice(1, 6).SequenceEqual(Vorbis)))
            {
                problem = "The second page does not start with the Vorbis comment header.";
                return false;
            }

            if (page.Granule != -1)
            {
                if (page.Granule < granule)
                {
                    problem = $"The page at byte {position} has granule position {page.Granule}, before the previous page's {granule}.";
                    return false;
                }

                granule = page.Granule;
            }

            serial = page.Serial;
            sequence = page.Sequence;
            ended = (page.Flags & EndOfStream) != 0;
            open = page.Segments > 0 ? file[page.BodyStart - 1] == 255 : open;
            position = page.BodyStart + page.BodyLength;
            index++;
        }

        problem = position == 0 ? "The file is empty."
            : !ended ? "The last page does not mark the end of stream: the file is cut short."
            : open ? "The last page leaves its last packet unfinished: the file is cut short."
            : granule < 0 ? "No page gives a granule position, so the sound's length is unknown."
            : null;
        if (problem is not null)
        {
            return false;
        }

        info = info with { Frames = granule };
        return true;
    }

    private static bool TryReadPage(ReadOnlySpan<byte> file, int position, out Page page, [NotNullWhen(false)] out string? problem)
    {
        page = default;
        var rest = file[position..];
        if (rest.Length < PageHeaderLength || !rest[..4].SequenceEqual(CapturePattern))
        {
            problem = rest.Length < 4 || rest[..4].SequenceEqual(CapturePattern)
                ? $"The page at byte {position} is cut short."
                : $"No Ogg capture pattern ('OggS') at byte {position}: the file is not Ogg, or is damaged.";
            return false;
        }

        var segments = rest[26];
        if (rest.Length < PageHeaderLength + segments)
        {
            problem = $"The page at byte {position} is cut short in its segment table.";
            return false;
        }

        var bodyLength = 0;
        foreach (var lacing in rest.Slice(PageHeaderLength, segments))
        {
            bodyLength += lacing;
        }

        var length = PageHeaderLength + segments + bodyLength;
        if (rest.Length < length)
        {
            problem = $"The page at byte {position} is cut short: it needs {length} bytes, {rest.Length} remain.";
            return false;
        }

        var flags = rest[5];
        problem = rest[4] != 0 ? $"The page at byte {position} has stream structure version {rest[4]}; Ogg defines only 0."
            : (flags & ~(Continued | BeginningOfStream | EndOfStream)) != 0 ? $"The page at byte {position} has unknown header type flags 0x{flags:x2}."
            : BinaryPrimitives.ReadUInt32LittleEndian(rest[22..]) != Crc(rest[..length]) ? $"The page at byte {position} fails its CRC check: the file is damaged."
            : null;
        if (problem is not null)
        {
            return false;
        }

        page = new Page(
            flags,
            BinaryPrimitives.ReadInt64LittleEndian(rest[6..]),
            BinaryPrimitives.ReadUInt32LittleEndian(rest[14..]),
            BinaryPrimitives.ReadUInt32LittleEndian(rest[18..]),
            position + PageHeaderLength + segments,
            bodyLength,
            segments);
        return true;
    }

    // Vorbis I, section 4.2.2: the identification header is the first packet and the only one on the first page.
    private static bool TryReadIdentification(ReadOnlySpan<byte> file, in Page page, out OggVorbisInfo info, [NotNullWhen(false)] out string? problem)
    {
        info = default;
        var packet = file.Slice(page.BodyStart, page.BodyLength);
        if (page.Segments != 1 || packet.Length != IdentificationHeaderLength || packet[0] != 1 || !packet.Slice(1, 6).SequenceEqual(Vorbis))
        {
            problem = "The first page does not hold the Vorbis identification header alone: the stream is not Vorbis.";
            return false;
        }

        var version = BinaryPrimitives.ReadUInt32LittleEndian(packet[7..]);
        var channels = packet[11];
        var rate = BinaryPrimitives.ReadUInt32LittleEndian(packet[12..]);
        var small = packet[28] & 0x0F;
        var large = packet[28] >> 4;
        problem = version != 0 ? $"The Vorbis version is {version}; only 0 exists."
            : channels == 0 ? "The identification header gives 0 audio channels."
            : rate is 0 or > int.MaxValue ? $"The sample rate is {rate} Hz."
            : small is < 6 or > 13 || large is < 6 or > 13 || small > large ? $"The block sizes 2^{small} and 2^{large} break Vorbis I: each is 2^6 to 2^13, the first no larger."
            : (packet[29] & 1) == 0 ? "The identification header's framing bit is not set."
            : null;
        if (problem is not null)
        {
            return false;
        }

        info = new OggVorbisInfo(channels, (int)rate, 0);
        return true;
    }

    // RFC 3533's CRC-32: polynomial 0x04C11DB7, initial value 0, not reflected, taken with the CRC field as zeros.
    private static uint Crc(ReadOnlySpan<byte> page)
    {
        uint crc = 0;
        for (var i = 0; i < page.Length; i++)
        {
            var b = i is >= 22 and < 26 ? (byte)0 : page[i];
            crc = (crc << 8) ^ CrcTable[(int)((crc >> 24) ^ b)];
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var crc = i << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
            }

            table[i] = crc;
        }

        return table;
    }

    private readonly record struct Page(byte Flags, long Granule, uint Serial, uint Sequence, int BodyStart, int BodyLength, int Segments);
}
