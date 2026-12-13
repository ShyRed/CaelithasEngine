using System.Diagnostics.CodeAnalysis;

namespace CaelithasEngine.Core.Assets;

/// <summary>A typed reference to a loaded Asset: its <see cref="Value"/> is the type's fallback until the data arrives.</summary>
/// <remarks>
/// Get one from <see cref="AssetLibrary.Load{T}(string)"/>. A handle is a small struct, safe to copy and read from any
/// thread, and the data it names is immutable. The data changes only in <see cref="AssetLibrary.Apply"/>, once per
/// Frame, so a value read in a Frame stays the same for the rest of it.
/// </remarks>
/// <example>
/// <code>
/// var font = game.Assets.Load&lt;Font&gt;("fonts/title.ttf");
/// // each Frame: draws with the default font until the title font is ready
/// DrawText(font.Value, "Kingdom");
/// </code>
/// </example>
/// <typeparam name="T">The Asset's type, such as a font or a mesh.</typeparam>
public readonly struct Handle<T> : IEquatable<Handle<T>>
    where T : class
{
    private readonly AssetSlot<T>? _slot;

    internal Handle(AssetSlot<T> slot) => _slot = slot;

    /// <summary>The Asset's name.</summary>
    public AssetName Name => Slot.Name;

    /// <summary>Whether the data has arrived. Stays false for an Asset that is missing or failed to load.</summary>
    public bool IsReady => _slot is not null && _slot.Version > 0;

    /// <summary>Whether the last load ended without data: the Asset is missing, failed to load or its name is invalid, so the fallback shows. A later reload that succeeds clears it.</summary>
    public bool HasFailed => _slot is not null && _slot.HasFailed;

    /// <summary>The Asset's data, or its type's fallback until <see cref="IsReady"/>.</summary>
    public T Value => Slot.Value;

    /// <summary>Changes each time the data arrives or is replaced: zero while the fallback shows.</summary>
    public int Version => _slot?.Version ?? 0;

    private AssetSlot<T> Slot => _slot ?? throw new InvalidOperationException(
        $"This Handle<{typeof(T).Name}> is default and names no Asset. Get handles from game.Assets.Load<{typeof(T).Name}>(name).");

    /// <inheritdoc/>
    public bool Equals(Handle<T> other) => ReferenceEquals(_slot, other._slot);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Handle<T> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => _slot?.GetHashCode() ?? 0;

    /// <inheritdoc/>
    public override string ToString() => _slot is null ? "(no Asset)" : $"{_slot.Name} ({(IsReady ? "ready" : "fallback")})";

    /// <summary>Whether two handles name the same Asset.</summary>
    public static bool operator ==(Handle<T> left, Handle<T> right) => left.Equals(right);

    /// <summary>Whether two handles name different Assets.</summary>
    public static bool operator !=(Handle<T> left, Handle<T> right) => !left.Equals(right);
}

/// <summary>Turns an Asset's bytes into its data, and gives the fallback shown until then.</summary>
/// <remarks>
/// The package that owns a type provides its loader, such as <c>UI</c> for fonts, and adds it with
/// <see cref="AssetLibrary.AddLoader{T}"/> while it starts. <c>Load</c> runs on Streaming workers, so it must
/// be thread safe and must not touch GPU or window state. It throws <see cref="InvalidDataException"/> for bad bytes.
/// </remarks>
/// <typeparam name="T">The Asset's type.</typeparam>
public interface IAssetLoader<T>
    where T : class
{
    /// <summary>What a handle shows until its data arrives, and for good when it can't load. Built in code, not a file.</summary>
    T Fallback { get; }

    /// <summary>Decodes the Asset called <paramref name="name"/> from <paramref name="bytes"/>.</summary>
    T Load(AssetName name, ReadOnlySpan<byte> bytes);

    /// <summary>Decodes the Asset called <paramref name="name"/> from its source, a range at a time. The library calls this one.</summary>
    /// <remarks>
    /// By default reads the whole Asset and calls <see cref="Load(AssetName, ReadOnlySpan{byte})"/>. A loader that
    /// streams overrides it to read only what the Asset needs now, such as a texture's tail mips, and keeps
    /// <paramref name="reader"/> to read the rest later.
    /// </remarks>
    T Load(AssetName name, AssetReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (reader is MemoryAssetReader memory)
        {
            return Load(name, memory.Bytes.Span);
        }

        var bytes = new byte[reader.Length];
        reader.Read(0, bytes);
        return Load(name, bytes);
    }
}

// One Asset's state. The owner thread writes it in Apply; any thread reads it through a Handle.
internal sealed class AssetSlot<T>(AssetName name, string requested, IAssetLoader<T> loader) : IAssetWork
    where T : class
{
    private volatile T _value = loader.Fallback;
    private volatile int _version;
    private volatile bool _failed;

    // Written by the worker, read by the owner after the slot comes out of the finished queue.
    private T? _loaded;
    private Exception? _failure;
    private string? _source;

    public AssetName Name { get; } = name;

    public string Requested { get; } = requested;

    public T Value => _value;

    public int Version => _version;

    public bool HasFailed => _failed;

    [SuppressMessage("Design", "CA1031", Justification = "Any failure of a source or loader becomes a logged fallback.")]
    public void Run(IReadOnlyList<IAssetSource> sources)
    {
        if (Name.Value.Length == 0)
        {
            return;
        }

        try
        {
            foreach (var source in sources)
            {
                _source = source.Description;
                if (source.TryOpen(Name, out var reader))
                {
                    _loaded = loader.Load(Name, reader);
                    return;
                }
            }
        }
        catch (Exception exception)
        {
            // Content errors never end a game: a loader that chokes on bad bytes, however it throws, means a fallback.
            _failure = exception;
        }
    }

    public AssetLoadResult Publish(out string? reason)
    {
        reason = null;
        if (_loaded is { } loaded)
        {
            _value = loaded;
            _version++;
            _loaded = null;
            _failed = false;
            return AssetLoadResult.Loaded;
        }

        _failed = true;

        if (_failure is { } failure)
        {
            reason = $"{failure.Message} (from {_source})";
            return AssetLoadResult.Failed;
        }

        return Name.Value.Length == 0 ? AssetLoadResult.InvalidName : AssetLoadResult.Missing;
    }
}

internal enum AssetLoadResult
{
    Loaded,
    Missing,
    Failed,
    InvalidName,
}

// A load as the Streaming workers and the owner thread see it, without its type.
internal interface IAssetWork
{
    string Requested { get; }

    void Run(IReadOnlyList<IAssetSource> sources);

    AssetLoadResult Publish(out string? reason);
}
