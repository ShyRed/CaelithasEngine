using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace CaelithasEngine.Core.Assets;

/// <summary>The name an Asset is loaded by, such as <c>props/barrel.glb</c>: stable in saves and Recipes.</summary>
/// <remarks>
/// A name is 1 to 255 characters of lower-case ASCII letters, digits, <c>.</c>, <c>_</c>, <c>-</c> and <c>/</c>
/// between non-empty segments, with no <c>.</c> or <c>..</c> segment. Lower case keeps names the same on case-blind
/// Windows and case-sensitive Linux, and the segment rules keep every name inside its source.
/// </remarks>
public readonly record struct AssetName
{
    internal const int MaxLength = 255;

    private readonly string? _value;

    private AssetName(string value) => _value = value;

    /// <summary>The name's text; empty for a <see langword="default"/> name.</summary>
    public string Value => _value ?? "";

    /// <summary>Reads a name, or throws when it breaks the rules.</summary>
    /// <exception cref="ArgumentException">The name breaks a rule; the message says which.</exception>
    public static AssetName Parse(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return TryParse(name, out var parsed)
            ? parsed
            : throw new ArgumentException(
                $"'{name}' is not an Asset name. Use 1 to {MaxLength} lower-case letters, digits, '.', '_', '-' and '/' between " +
                "folder names, such as 'props/barrel.glb', with no '.' or '..' folders.",
                nameof(name));
    }

    /// <summary>Reads a name, or returns false when it breaks the rules.</summary>
    public static bool TryParse([NotNullWhen(true)] string? name, out AssetName assetName)
    {
        assetName = default;
        if (name is null || !IsValid<char>(name))
        {
            return false;
        }

        assetName = new AssetName(name);
        return true;
    }

    /// <inheritdoc/>
    public override string ToString() => Value;

    /// <summary>Whether ASCII or UTF-8 bytes spell a valid name, without allocating.</summary>
    internal static bool IsValid(ReadOnlySpan<byte> name) => IsValid<byte>(name);

    private static bool IsValid<T>(ReadOnlySpan<T> name)
        where T : unmanaged, IBinaryInteger<T>
    {
        if (name.IsEmpty || name.Length > MaxLength)
        {
            return false;
        }

        var segmentStart = 0;
        for (var i = 0; i <= name.Length; i++)
        {
            var c = i == name.Length ? '/' : (char)int.CreateTruncating(name[i]);
            if (c == '/')
            {
                var length = i - segmentStart;
                if (length == 0 || (length <= 2 && IsDots(name.Slice(segmentStart, length))))
                {
                    return false;
                }

                segmentStart = i + 1;
            }
            else if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDots<T>(ReadOnlySpan<T> segment)
        where T : unmanaged, IBinaryInteger<T>
    {
        foreach (var c in segment)
        {
            if (int.CreateTruncating(c) != '.')
            {
                return false;
            }
        }

        return true;
    }
}
