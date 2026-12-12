namespace CaelithasEngine.Universe;

/// <summary>Names one Reference Frame in a <see cref="ReferenceFrames"/> chain. The default names none.</summary>
/// <remarks>An id is never reused for another frame: a removed frame's id stays invalid.</remarks>
public readonly record struct FrameId
{
    internal FrameId(int index, int generation)
    {
        Index = index;
        Generation = generation;
    }

    /// <summary>No frame.</summary>
    public static FrameId None => default;

    /// <summary>Whether this names no frame.</summary>
    public bool IsNone => Generation == 0;

    internal int Index { get; }

    internal int Generation { get; }

    /// <inheritdoc/>
    public override string ToString() => IsNone ? "Frame none" : $"Frame {Index}.{Generation}";
}
