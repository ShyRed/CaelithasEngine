using System.Text.Json;
using System.Text.Json.Serialization;

namespace CaelithasEngine.Cook.Clips;

/// <summary>A <c>.clips</c> file: which clips to cook out of one file of movements.</summary>
/// <example>
/// <code>
/// {
///   "source": "library.glb",
///   "clips": {
///     "walk": { "movement": "Walk_Loop", "loop": true, "tags": ["ground"] },
///     "wave": { "movement": "Wave", "start": 0.4, "end": 1.9 }
///   }
/// }
/// </code>
/// </example>
internal sealed record ClipList
{
    /// <summary>The <c>.glb</c> or <c>.bvh</c>, by its path from this file.</summary>
    public string? Source { get; init; }

    /// <summary>The bone map by name, such as <c>unreal</c>; without it the one that fits best (<see cref="BoneMap"/>).</summary>
    public string? Bones { get; init; }

    /// <summary>A bone map of its own: for each of our names the file's.</summary>
    public Dictionary<string, string>? BoneMap { get; init; }

    /// <summary>Another file with the same bones in whose first moment the body simply stands, for one whose own rest is no stance.</summary>
    public string? Rest { get; init; }

    /// <summary>How many metres one of the file's units is. Without it 1, or 0.01 where the hips would be more than 10 m up: most recordings are in centimetres.</summary>
    public double? Scale { get; init; }

    /// <summary>The clips, by the names they get.</summary>
    public Dictionary<string, ClipEntry>? Clips { get; init; }

    /// <summary>Reads one.</summary>
    /// <exception cref="InvalidDataException">It is not valid, or names no source or clip.</exception>
    public static ClipList Read(ReadOnlySpan<byte> file)
    {
        ClipList list;
        try
        {
            list = JsonSerializer.Deserialize(file.StartsWith("\uFEFF"u8) ? file[3..] : file, ClipJson.Default.ClipList) ?? throw new InvalidDataException("The file is null, not a list of clips.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Not a valid list of clips: {exception.Message}", exception);
        }

        if (string.IsNullOrEmpty(list.Source) || list.Clips is not { Count: > 0 } clips)
        {
            throw new InvalidDataException("It needs a 'source', the file of movements, and at least one of 'clips'.");
        }

        if (list.Scale is { } scale && !(scale > 1e-6 && scale < 1e6))
        {
            throw new InvalidDataException($"A 'scale' of {scale} metres can't be.");
        }

        foreach (var (name, clip) in clips)
        {
            if (clip is null || clip.Start is < 0 || clip.End <= (clip.Start ?? 0) || clip.Speed is < 0 or > 1000)
            {
                throw new InvalidDataException($"The clip '{name}' has a start, end or speed that can't be: it starts at 0 s or later, ends after that, and goes 0 m/s or faster.");
            }
        }

        return list;
    }
}

/// <summary>One clip of a <see cref="ClipList"/>.</summary>
internal sealed record ClipEntry
{
    /// <summary>What the file calls the movement; may be left out where it has only one.</summary>
    public string? Movement { get; init; }

    /// <summary>Where the clip starts, in seconds; 0 without it.</summary>
    public double? Start { get; init; }

    /// <summary>Where it ends; at the movement's end without it.</summary>
    public double? End { get; init; }

    /// <summary>Whether it begins again at its end. What is left between its end and its start is spread over all of it.</summary>
    public bool Loop { get; init; }

    /// <summary>Whether to look for the best single stride between start and end, a straight one that ends as it began, and to make a loop of it.</summary>
    public bool Stride { get; init; }

    /// <summary>How fast the ground goes by, in metres a second, for a walk on the spot whose own feet don't tell.</summary>
    public double? Speed { get; init; }

    /// <summary>Words a game looks clips up by.</summary>
    public string[]? Tags { get; init; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    MaxDepth = 16)]
[JsonSerializable(typeof(ClipList))]
internal sealed partial class ClipJson : JsonSerializerContext;
