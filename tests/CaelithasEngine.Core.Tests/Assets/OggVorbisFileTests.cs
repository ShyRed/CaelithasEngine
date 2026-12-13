using System.Buffers.Binary;
using System.Globalization;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Core.Tests.Assets;

public sealed class OggVorbisFileTests
{
    // Files ffmpeg wrote (Assets/ogg/README.md): channels, rate and length come from the headers and the last page.
    [Theory]
    [InlineData("mono-22050.ogg", 1, 22050, 5513, "mono")]
    [InlineData("stereo-44100.ogg", 2, 44100, 22050, "stereo")]
    public void ReadInfo_FileFromFfmpeg_GivesChannelsRateAndLength(string file, int channels, int rate, long frames, string layout)
    {
        var bytes = Fixture(file);

        Assert.True(OggVorbisFile.TryReadInfo(bytes, out var info, out var problem), problem);

        Assert.Equal(new OggVorbisInfo(channels, rate, frames), info);
        Assert.Equal(layout, info.ChannelLayout);
    }

    // A damaged or unsupported stream is refused with a reason that names what is wrong, never an exception, and no
    // half-read info. Each
    // change is "byte offset=value" (a byte), applied after the page CRCs are fixed up unless the row is about the CRC.
    [Theory]
    [InlineData("0=0", true, "capture pattern")]
    [InlineData("4=1", true, "version")]
    [InlineData("5=0", true, "beginning of stream")] // the first page lost its BOS flag
    [InlineData("5=10", true, "flags")] // an unknown header type bit
    [InlineData("22=0", false, "CRC")]
    [InlineData("28=3", true, "identification header")] // packet type
    [InlineData("29=86", true, "identification header")] // 'V', not 'v'
    [InlineData("35=1", true, "Vorbis version")]
    [InlineData("39=0", true, "channels")]
    [InlineData("40=0 41=0 42=0 43=0", true, "sample rate")]
    [InlineData("56=0x9a", true, "block sizes")] // blocksize_0 2^10 larger than blocksize_1 2^9
    [InlineData("57=0", true, "framing")]
    [InlineData("76=2", true, "sequence")] // the second page's sequence number skips one
    [InlineData("72=9", true, "logical stream")] // the second page has another serial number: two streams
    [InlineData("63=1", true, "continues a packet")] // the second page continues a packet the first ended
    [InlineData("99=5", true, "comment header")] // the second page's first packet is not of type 3
    [InlineData("6=1", true, "granule position 1")] // the identification header's page claims audio
    [InlineData("64=7", true, "granule position 7")] // so does the comment and setup headers' page
    public void ReadInfo_DamagedStream_RefusesNamingTheProblem(string changes, bool fixCrc, string named)
    {
        var bytes = Fixture("mono-22050.ogg");
        foreach (var change in changes.Split(' '))
        {
            var (offset, value) = (change.Split('=')[0], change.Split('=')[1]);
            bytes[int.Parse(offset, CultureInfo.InvariantCulture)] = value.StartsWith("0x", StringComparison.Ordinal)
                ? byte.Parse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : byte.Parse(value, CultureInfo.InvariantCulture);
        }

        if (fixCrc)
        {
            FixCrcs(bytes);
        }

        Assert.False(OggVorbisFile.TryReadInfo(bytes, out var info, out var problem));

        Assert.Contains(named, problem, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(default, info);
    }

    // A stream must end: a cut file, one without its end-of-stream page, one whose last packet goes on past it, or
    // bytes after it are refused.
    [Theory]
    [InlineData(3000, "cut short")]
    [InlineData(-1, "end of stream")] // the last page's EOS flag cleared
    [InlineData(-2, "after the end")] // a byte appended
    [InlineData(-3, "unfinished")] // the last lacing value made 255, with the body grown to match
    public void ReadInfo_StreamWithoutItsEnd_Refuses(int cutOrCase, string named)
    {
        var bytes = Fixture("mono-22050.ogg");
        if (cutOrCase > 0)
        {
            bytes = bytes[..cutOrCase];
        }
        else if (cutOrCase == -1)
        {
            bytes[3404 + 5] = 0;
            FixCrcs(bytes);
        }
        else if (cutOrCase == -2)
        {
            bytes = [.. bytes, 0];
        }
        else
        {
            var grow = 255 - bytes[3443];
            bytes[3443] = 255;
            bytes = [.. bytes, .. new byte[grow]];
            FixCrcs(bytes);
        }

        Assert.False(OggVorbisFile.TryReadInfo(bytes, out _, out var problem));

        Assert.Contains(named, problem, StringComparison.OrdinalIgnoreCase);
    }

    internal static byte[] Fixture(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "ogg", file));

    // Recomputes every page's CRC, so a row damages one field and not the checksum.
    private static void FixCrcs(byte[] bytes)
    {
        var position = 0;
        while (position + 27 <= bytes.Length)
        {
            var segments = bytes[position + 26];
            var length = 27 + segments;
            for (var i = 0; i < segments && position + 27 + i < bytes.Length; i++)
            {
                length += bytes[position + 27 + i];
            }

            length = Math.Min(length, bytes.Length - position);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(position + 22), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(position + 22), Crc(bytes.AsSpan(position, length)));
            position += length;
        }
    }

    private static uint Crc(ReadOnlySpan<byte> page)
    {
        uint crc = 0;
        foreach (var b in page)
        {
            crc ^= (uint)b << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
            }
        }

        return crc;
    }
}
