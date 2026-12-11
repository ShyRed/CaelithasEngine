using System.Diagnostics.CodeAnalysis;

namespace CaelithasEngine.Core.Assets;

/// <summary>The name an Asset is loaded by, such as <c>props/barrel.glb</c>: stable in saves and Recipes.</summary>
/// <remarks>
/// A name is 1 to 255 characters of lower-case ASCII letters, digits, <c>.</c>, <c>_</c>, <c>-</c> and <c>/</c>
/// between non-empty segments, with no <c>.</c> or <c>..</c> segment. Lower case keeps names the same on case-blind
/// Windows and case-sensitive Linux, and the segment rules keep every name inside its source.
/// </remarks>
public readonly record struct AssetName
{
    private const int MaxLength = 255;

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
        if (string.IsNullOrEmpty(name) || name.Length > MaxLength)
        {
            return false;
        }

        var segmentStart = 0;
        for (var i = 0; i <= name.Length; i++)
        {
            if (i == name.Length || name[i] == '/')
            {
                var segment = name.AsSpan(segmentStart, i - segmentStart);
                if (segment.IsEmpty || segment is "." or "..")
                {
                    return false;
                }

                segmentStart = i + 1;
            }
            else if (name[i] is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '_' or '-'))
            {
                return false;
            }
        }

        assetName = new AssetName(name);
        return true;
    }

    /// <inheritdoc/>
    public override string ToString() => Value;
}
