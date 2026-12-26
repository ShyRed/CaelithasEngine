namespace CaelithasEngine.UI;

/// <summary>A number the player may set or leave open, for <see cref="Ui.Slider(ReadOnlySpan{char}, ref OpenValue, in SliderRange, ReadOnlySpan{char})"/>.
/// Open, something else decides it.</summary>
/// <param name="Own">What it is while it is open, as far as that is known.</param>
public readonly record struct OpenValue(float Own)
{
    /// <summary>The player's value; null while it is open.</summary>
    public float? Set { get; init; }

    /// <summary>The value the player let go of last, which Confirm brings back; null if there was none.</summary>
    public float? Last { get; init; }

    /// <summary>Whether the player has set it.</summary>
    public bool IsSet => Set.HasValue;

    /// <summary>What counts: the player's value, or its own.</summary>
    public float Value => Set ?? Own;

    /// <summary>The same number, set to <paramref name="value"/>.</summary>
    public OpenValue SetTo(float value) => this with { Set = value };

    /// <summary>The same number, open; <see cref="Last"/> keeps what it was set to.</summary>
    public OpenValue Open() => this with { Set = null, Last = Set ?? Last };
}

/// <summary>How far a slider goes.</summary>
/// <param name="Min">The smallest value.</param>
/// <param name="Max">The largest value, above <paramref name="Min"/>.</param>
/// <param name="Step">How far one press of left or right moves it; 0 for a twentieth of the range.</param>
public readonly record struct SliderRange(float Min, float Max, float Step = 0f);
