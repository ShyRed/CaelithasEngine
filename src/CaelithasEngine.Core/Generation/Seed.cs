using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Core.Generation;

/// <summary>The number that picks one result out of everything a Generator can produce.</summary>
/// <remarks>
/// Child Seeds come from a parent, never from a shared random source: <see cref="Derive(ReadOnlySpan{char})"/> by
/// name for a Recipe's parts, <see cref="At"/> by index for instances. Both are pure, allocation-free and
/// order-independent, so instance 900 never needs instances 0 to 899. Both algorithms are pinned by a Golden Test:
/// changing them changes every Generator's output.
/// </remarks>
/// <example>
/// <code>
/// var trunk = recipe.Seed.Derive("trunk");          // stable for as long as the name is
/// var tree = forest.Seed.At(index);                  // per instance, in any order
/// double lean = tree.Derive("lean").ToUnitDouble();  // in [0, 1)
/// </code>
/// </example>
/// <param name="Value">The Seed's 64 bits.</param>
[Deterministic]
public readonly record struct Seed(ulong Value)
{
    // SplitMix64's increment, the golden ratio in 64 bits.
    private const ulong Gamma = 0x9E3779B97F4A7C15;

    // Separate derivation paths, so Derive and At never start from the same state.
    private const ulong DeriveSalt = 0x5EED_DE21_7E00_0001;
    private const ulong AtSalt = 0x5EED_A700_0000_0002;

    /// <summary>A Seed from a number, such as one a player typed or a Recipe states.</summary>
    public static Seed From(ulong value) => new(value);

    /// <summary>Converts a number to a Seed.</summary>
    public static implicit operator Seed(ulong value) => new(value);

    /// <summary>The child Seed for a named part, such as <c>"trunk"</c>.</summary>
    /// <remarks>A keyed hash of this Seed and the name's UTF-16 code units: equal names give equal Seeds.</remarks>
    public Seed Derive(ReadOnlySpan<char> key)
    {
        var h = Mix(Value ^ DeriveSalt);
        foreach (var c in key)
        {
            h = Mix(h ^ c);
        }

        return new Seed(Mix(h + ((ulong)key.Length * Gamma)));
    }

    /// <summary>The child Seed for instance <paramref name="index"/>; distinct indices give distinct Seeds.</summary>
    /// <remarks>SplitMix64: the mixed parent plus <c>(index + 1)</c> golden-ratio steps, mixed again.</remarks>
    public Seed At(ulong index) => new(Mix(Mix(Value ^ AtSalt) + ((index + 1) * Gamma)));

    /// <summary>A number in [0, 1) from the top 53 bits: every double in the range is a multiple of 2^-53.</summary>
    public double ToUnitDouble() => (Value >> 11) * (1.0 / (1UL << 53));

    /// <summary>A number in [0, 1) from the top 24 bits: every float in the range is a multiple of 2^-24.</summary>
    public float ToUnitSingle() => (Value >> 40) * (1.0f / (1 << 24));

    /// <summary>Shows the Seed as 16 hex digits.</summary>
    public override string ToString() => Value.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);

    // SplitMix64's finaliser (Stafford's Mix13): a bijection on 64 bits with full avalanche.
    private static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }
}
