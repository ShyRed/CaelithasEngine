using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CaelithasEngine.Core.Assets;

/// <summary>The part of the <see cref="AssetCache"/> an entry lives in. Each section is its own folder.</summary>
public enum AssetCacheSection
{
    /// <summary>Compiled shaders: SPIR-V and its reflection.</summary>
    Shaders,

    /// <summary>Generator output worth keeping, such as impostor atlases and meshlet data.</summary>
    Generated,

    /// <summary>Source files imported into the renderer's layout.</summary>
    Imported,

    /// <summary>Data only one GPU and driver can use, such as pipeline-cache blobs. Key it on the GPU's identity.</summary>
    Gpu,

    /// <summary>Generated Orbital Bodies: the maps of whole bodies and the ground of their regions. A game may make hundreds, so this
    /// section has a share of the budget of its own (<see cref="AssetCacheOptions.BodyBytes"/>).</summary>
    Bodies,
}

/// <summary>Names one <see cref="AssetCache"/> entry: its section, its producer and a hash of everything that produced it.</summary>
/// <remarks>Build one with <see cref="AssetCacheKeyBuilder"/>. Equal keys mean equal bytes, so an entry never changes once written.</remarks>
public readonly record struct AssetCacheKey
{
    internal AssetCacheKey(AssetCacheSection section, string producer, int producerVersion, UInt128 hash)
    {
        Section = section;
        Producer = producer;
        ProducerVersion = producerVersion;
        Hash = hash;
    }

    /// <summary>The section the entry lives in.</summary>
    public AssetCacheSection Section { get; }

    /// <summary>What made the entry, such as <c>slang-spirv</c>.</summary>
    public string Producer { get; }

    /// <summary>The producer's version: bump it whenever the producer's output changes.</summary>
    public int ProducerVersion { get; }

    /// <summary>The first 128 bits of the SHA-256 of the section, producer, version and every input.</summary>
    public UInt128 Hash { get; }

    /// <summary>The hash as 32 lower-case hex digits: the entry's file name.</summary>
    public string HashText => Hash.ToString("x32", CultureInfo.InvariantCulture);

    /// <summary>Reads as <c>section/producer@version/hash</c>, for log messages.</summary>
    public override string ToString() =>
        $"{SectionFolder(Section)}/{Producer}@{ProducerVersion.ToString(CultureInfo.InvariantCulture)}/{HashText}";

    internal static string SectionFolder(AssetCacheSection section) => section switch
    {
        AssetCacheSection.Shaders => "shaders",
        AssetCacheSection.Generated => "generated",
        AssetCacheSection.Imported => "imported",
        AssetCacheSection.Bodies => "bodies",
        AssetCacheSection.Gpu => "gpu",
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, "Not an AssetCacheSection."),
    };
}

/// <summary>Hashes everything that produces an <see cref="AssetCache"/> entry into its <see cref="AssetCacheKey"/>.</summary>
/// <remarks>
/// Add every input that changes the output, in a fixed order: tool versions, options, the content of each source file.
/// Never add a timestamp, an absolute path or a pointer, or keys differ between runs and machines. Each input is hashed
/// with its kind and length, so <c>Add("ab").Add("c")</c> and <c>Add("a").Add("bc")</c> give different keys.
/// </remarks>
/// <example>
/// <code>
/// using var builder = new AssetCacheKeyBuilder(AssetCacheSection.Shaders, "slang-spirv", producerVersion: 1);
/// var key = builder.Add(compilerVersion).Add(entryPoint).AddBytes(sourceBytes).Build();
/// </code>
/// </example>
public sealed class AssetCacheKeyBuilder : IDisposable
{
    // Bump when the way keys are hashed changes: every existing entry then misses once and is rebuilt.
    private const int FormatVersion = 1;

    private const byte TextInput = 1;
    private const byte BytesInput = 2;
    private const byte NumberInput = 3;

    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly AssetCacheSection _section;
    private readonly string _producer;
    private readonly int _producerVersion;

    /// <summary>Starts a key for an entry that <paramref name="producer"/> at <paramref name="producerVersion"/> makes.</summary>
    /// <param name="section">The section the entry belongs in.</param>
    /// <param name="producer">A short, stable name: lower-case letters, digits and <c>-</c>, such as <c>slang-spirv</c>.</param>
    /// <param name="producerVersion">Bump it whenever the producer's output changes for the same inputs.</param>
    /// <exception cref="ArgumentException">The producer name is empty, too long or has other characters.</exception>
    public AssetCacheKeyBuilder(AssetCacheSection section, string producer, int producerVersion)
    {
        ArgumentException.ThrowIfNullOrEmpty(producer);
        if (producer.Length > 64 || !producer.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
        {
            throw new ArgumentException(
                $"The producer name '{producer}' must be 1 to 64 lower-case letters, digits or '-', such as 'slang-spirv'.", nameof(producer));
        }

        _ = AssetCacheKey.SectionFolder(section);
        _section = section;
        _producer = producer;
        _producerVersion = producerVersion;
        Add(FormatVersion).Add((long)section).Add(producer).Add(producerVersion);
    }

    /// <summary>Adds a text input, as UTF-8.</summary>
    public AssetCacheKeyBuilder Add(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = Encoding.UTF8.GetBytes(text);
        AppendTagged(TextInput, bytes.Length);
        _hash.AppendData(bytes);
        return this;
    }

    /// <summary>Adds a byte input, such as a source file's content.</summary>
    public AssetCacheKeyBuilder AddBytes(ReadOnlySpan<byte> bytes)
    {
        AppendTagged(BytesInput, bytes.Length);
        _hash.AppendData(bytes);
        return this;
    }

    /// <summary>Adds a number input, such as an option or a flag set.</summary>
    public AssetCacheKeyBuilder Add(long number)
    {
        AppendTagged(NumberInput, number);
        return this;
    }

    /// <summary>Hashes the inputs added so far into the key.</summary>
    public AssetCacheKey Build()
    {
        Span<byte> digest = stackalloc byte[32];
        _hash.GetCurrentHash(digest);
        return new AssetCacheKey(_section, _producer, _producerVersion, BinaryPrimitives.ReadUInt128BigEndian(digest));
    }

    /// <inheritdoc/>
    public void Dispose() => _hash.Dispose();

    private void AppendTagged(byte tag, long value)
    {
        Span<byte> prefix = stackalloc byte[9];
        prefix[0] = tag;
        BinaryPrimitives.WriteInt64LittleEndian(prefix[1..], value);
        _hash.AppendData(prefix);
    }
}
