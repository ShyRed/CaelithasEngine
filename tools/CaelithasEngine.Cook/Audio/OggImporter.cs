using System.Globalization;
using CaelithasEngine.Core.Assets;
using NVorbis;

namespace CaelithasEngine.Cook.Audio;

/// <summary>
/// Puts an Ogg Vorbis sound in the Pack unchanged, after checking that it is one plain Vorbis stream that decodes to
/// its end. Its channel layout, sample rate and length go into the Cook Lock.
/// </summary>
/// <remarks>
/// <see cref="OggVorbisFile"/> checks the pages and reads the headers; NVorbis (MIT, Cook only) then decodes every
/// packet, so a damaged setup header or audio packet fails the cook rather than the game. The decoder that plays it at
/// run time comes with M6 and must trim to the granule length: NVorbis decodes past it (slice 1c).
/// </remarks>
public sealed class OggImporter : IImporter
{
    /// <inheritdoc/>
    public string Id => "ogg";

    /// <inheritdoc/>
    public int Version => 1;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".ogg"];

    /// <inheritdoc/>
    public string Settings(AssetName source) => "stored";

    /// <inheritdoc/>
    public void Import(ImportSource source, ImportOutput output)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        var info = Validate(source.Content);
        output.Add(
            source.Name,
            source.Content.Span,
            PackCompression.Stored,
            string.Create(CultureInfo.InvariantCulture, $"Vorbis, {info.ChannelLayout}, {info.SampleRate} Hz, {info.Frames} frames"));
    }

    /// <summary>Checks a whole Ogg Vorbis file and decodes it to its end.</summary>
    /// <exception cref="InvalidDataException">The file is damaged, not one Vorbis stream, or decodes short of its length.</exception>
    public static OggVorbisInfo Validate(ReadOnlyMemory<byte> file)
    {
        if (!OggVorbisFile.TryReadInfo(file.Span, out var info, out var problem))
        {
            throw new InvalidDataException(problem);
        }

        long decoded = 0;
        try
        {
            using var reader = new VorbisReader(new MemoryStream(file.ToArray(), writable: false), closeOnDispose: true);
            if (reader.Channels != info.Channels || reader.SampleRate != info.SampleRate)
            {
                throw new InvalidDataException("The decoder reads other channels or another sample rate than the identification header gives.");
            }

            var buffer = new float[4096 * info.Channels];
            int read;
            while ((read = reader.ReadSamples(buffer, 0, buffer.Length)) > 0)
            {
                decoded += read / info.Channels;
            }
        }
        catch (Exception exception) when (exception is not (InvalidDataException or OutOfMemoryException))
        {
            // NVorbis throws many types at damaged packets; each one means the file does not decode.
            throw new InvalidDataException($"It does not decode: {exception.Message}", exception);
        }

        if (decoded < info.Frames)
        {
            throw new InvalidDataException($"It decodes to {decoded} frames, short of the {info.Frames} its last page gives.");
        }

        return info;
    }
}
