using System.Text.Json;
using System.Text.Json.Serialization;
using CaelithasEngine.Procedural.Creatures;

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

    /// <summary>Who moves, if it isn't a person: which bones are its hips and its legs.</summary>
    public ClipBody? Body { get; init; }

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

        if (list.Body is { } body && (string.IsNullOrEmpty(body.Hips) || body.Legs is not { Length: >= 2 } legs || legs.Any(static leg => leg is not { Length: >= 2 } || leg.Any(string.IsNullOrEmpty))))
        {
            throw new InvalidDataException("A 'body' names its 'hips' and at least two 'legs', each by its bones from the hip to the foot.");
        }

        if (list.Body?.Low is { } low && !(low is > 0 and <= 0.2))
        {
            throw new InvalidDataException($"A foot that stands can't be up to {low} hip heights high: 'low' is more than 0 and at most 0.2.");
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

/// <summary>Whose movement it is: a body with other bones or more legs than a person.</summary>
/// <example>
/// <code>
/// "body": { "hips": "trunk", "legs": [["left hind leg", "left hind leg 2", "left hind leg 3", "left hind leg 4"], ["right hind leg", ...], ...] }
/// </code>
/// </example>
internal sealed record ClipBody
{
    /// <summary>A person's, by the names of <see cref="HumanoidBones"/>.</summary>
    public static ClipBody Person { get; } = new()
    {
        Hips = HumanoidBones.Hips,
        Legs = [[HumanoidBones.LeftUpperLeg, HumanoidBones.LeftLowerLeg, HumanoidBones.LeftFoot], [HumanoidBones.RightUpperLeg, HumanoidBones.RightLowerLeg, HumanoidBones.RightFoot]],
    };

    /// <summary>The bone everything else hangs on, by our name.</summary>
    public string? Hips { get; init; }

    /// <summary>Each leg's bones by our names, from the hip to the foot; what hangs on the foot, toes or a hoof, is found by itself. The first two are a pair, left and right.</summary>
    public string[][]? Legs { get; init; }

    /// <summary>How far above where it lies a foot may be and still stand, in hip heights: 0.055 without it, as feet of a recording float. One that was traced or animated stands exactly, and lifts sooner with less.</summary>
    public double? Low { get; init; }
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
