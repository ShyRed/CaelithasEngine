using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Rendering.Streaming;

/// <summary>A cooked KTX2 texture whose mips stream onto the GPU: the tail always, the rest while something wants them.</summary>
/// <remarks>
/// <para>
/// Load one with <c>game.Assets.Load&lt;Texture&gt;("props/barrel.ktx2")</c>. Loading reads only the header and the
/// tail: the levels from <see cref="TailSize"/> texels across down, which stay resident for the texture's life, so it
/// never samples black. Each Frame, say how large it shows with <see cref="GpuStreaming.Want(Texture, float)"/>; the
/// renderer streams the levels that size needs, best first, through the Streaming scheduler and the Staging Ring, and
/// drops them back to the tail when the texture budget runs short and nothing wanted them for the longest.
/// </para>
/// <para>
/// The handle's fallback is a magenta and black checker. Its members are read on the main thread, which owns the
/// residency; the texture's own data never changes.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var bark = game.Assets.Load&lt;Texture&gt;("materials/bark.ktx2");
/// // each Frame, from the projected size of what it covers:
/// game.Rendering.Streaming.Want(bark.Value, screenTexels: 300);
/// </code>
/// </example>
public sealed class Texture
{
    /// <summary>The tail: levels at most this many texels across stay resident. 64, about 5.4 KiB of BC7 per texture.</summary>
    public const int TailSize = 64;

    private readonly Ktx2Level[] _levels;

    internal Texture(AssetName name, in Ktx2Header header, ReadOnlySpan<Ktx2Level> levels, byte[] tail, AssetReader? reader)
    {
        Name = name;
        Header = header;
        _levels = levels[..header.Levels].ToArray();
        TailLevel = TailOf(header.Width, header.Height, header.Levels);
        TailBytes = tail;
        Reader = reader;
        ResidentLevel = header.Levels;
        Work = new TextureWork(this);
        Upload = new TextureUpload(this);
    }

    /// <summary>The texture's Asset name.</summary>
    public AssetName Name { get; }

    /// <summary>The block format.</summary>
    public Ktx2Format Format => Header.Format;

    /// <summary>Texels across level 0.</summary>
    public int Width => Header.Width;

    /// <summary>Texels down level 0.</summary>
    public int Height => Header.Height;

    /// <summary>Levels in the file, level 0 the largest.</summary>
    public int Levels => Header.Levels;

    /// <summary>The first level of the tail, which stays resident: the largest at most <see cref="TailSize"/> across, or the last level.</summary>
    public int TailLevel { get; }

    /// <summary>The most detailed level on the GPU, ready to sample: <see cref="Levels"/> until the tail has uploaded.</summary>
    public int ResidentLevel { get; internal set; }

    /// <summary>Whether at least the tail is on the GPU.</summary>
    public bool IsResident => ResidentLevel < Levels;

    internal Ktx2Header Header { get; }

    internal ReadOnlySpan<Ktx2Level> LevelIndex => _levels;

    // The tail's decoded levels, TailLevel first, kept to upload the tail and each streamed image's tail.
    internal byte[] TailBytes { get; }

    // Reads the levels above the tail; null for a texture built in code, whose levels are all tail.
    internal AssetReader? Reader { get; }

    internal int ArrayLayers => Header.Layers * Header.Faces;

    // GPU state, owned by the main thread through GpuStreaming.
    internal GpuImage Tail;
    internal GpuImage Streamed;
    internal long WantedFrame = -1;
    internal int WantedLevel;
    internal float WantedTexels;
    internal bool Failed;

    // The streaming it was handed to, before it arrives there.
    internal GpuStreaming? Holder;

    // Whether that one holds it. One given back keeps its bytes here, so it can come back.
    internal TextureStay Stay;

    // Its slot in the material table's bindless sets once a material used it, until no material names it; -1 before and after.
    internal int BindlessSlot = -1;

    internal TextureWork Work { get; }

    // No new read before this Frame: set when the GPU had no memory for the last one.
    internal long RetryFrame;

    internal TextureUpload Upload { get; }

    /// <summary>The level whose size best fits <paramref name="screenTexels"/> texels across on screen: the smallest at least that large.</summary>
    /// <remarks>
    /// Level <c>floor(log2(max(width, height) / screenTexels))</c>, kept between 0 and <see cref="TailLevel"/>: a texture
    /// wanted larger than level 0 wants level 0, and one wanted smaller than the tail wants the tail. Not a number or
    /// not above zero wants the tail.
    /// </remarks>
    /// <param name="screenTexels">How many texels across the texture covers on screen, such as the projected size in pixels of the surface it maps once across.</param>
    [HotPath]
    public int LevelFor(float screenTexels)
    {
        if (!(screenTexels > 0))
        {
            return TailLevel;
        }

        var largest = Math.Max(Width, Height);
        var level = 0;
        while (level < TailLevel && Math.Max(1, largest >> (level + 1)) >= screenTexels)
        {
            level++;
        }

        return level;
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Name} ({Width} x {Height} {Format}, levels {ResidentLevel} to {Levels - 1} resident)";

    // The size of a level in texels.
    internal int2 Size(int level) => new(Math.Max(1, Width >> level), Math.Max(1, Height >> level));

    // The bytes an image holding levels [top, Levels) takes, before the allocator's rounding.
    internal long ImageBytes(int top)
    {
        long bytes = 0;
        for (var level = top; level < Levels; level++)
        {
            bytes += Header.LevelLength(level);
        }

        return bytes;
    }

    internal static int TailOf(int width, int height, int levels)
    {
        var largest = Math.Max(width, height);
        var level = 0;
        while (level < levels - 1 && Math.Max(1, largest >> level) > TailSize)
        {
            level++;
        }

        return level;
    }
}

// Where a texture stands with GpuStreaming: held, held until its read and upload have ended, or no longer.
internal enum TextureStay : byte
{
    Held,
    Leaving,
    Gone,
}

// A device-local image and its view, with the levels it holds from top to the texture's last.
internal readonly record struct GpuImage(VkImage Image, VkImageView View, VmaAllocation Memory, long Bytes, int TopLevel)
{
    public bool Exists => Bytes > 0;
}
