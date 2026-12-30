using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Cook.Humans;

/// <summary>Packs MakeHuman's free data into the one Asset the human Generator reads, with the Provenance of every file (docs/design/humans.md, "Data").</summary>
/// <remarks>
/// It takes files by a list of names, each of which has to name CC0 itself, and refuses a folder with any that ADR 0027 leaves out.
/// The same files give the same bytes.
/// </remarks>
internal static class HumanBaseImport
{
    // MakeHuman's units are decimetres, given to a thousandth, or to a ten-thousandth in the base mesh.
    private const double StepsPerUnit = HumanBase.StepsPerMetre / 10.0;

    private const string Mesh = "base.obj";
    private const string Skeleton = "rigs/default.mhskel";
    private const string Weights = "rigs/default_weights.mhw";

    // The mesh every shape and weight has to be made for.
    private const string Topology = "hm08";

    // What no Human of the engine is made of, wherever it lies in the folder (ADR 0027), and bodies that aren't grown up.
    private static readonly string[] s_refused = ["genital", "penis", "vagina", "testic", "bulge", "pregnan", "baby", "child"];

    private static readonly string[] s_origins = ["african", "asian", "caucasian"];
    private static readonly string[] s_amounts = ["min", "average", "max"];

    // What is kept of the mesh, by MakeHuman's name. Its helper for genitals isn't, nor hair, teeth, tongue and lashes, which a covered face doesn't need.
    private static readonly (string Group, string Part)[] s_parts =
    [
        ("body", HumanPart.Body), ("helper-l-eye", HumanPart.LeftEye), ("helper-r-eye", HumanPart.RightEye),
        ("helper-skirt", HumanPart.Skirt), ("helper-tights", HumanPart.Tights),
    ];

    /// <summary>Reads the folder and packs it.</summary>
    /// <param name="folder">Holds base.obj, rigs/ and targets/.</param>
    /// <returns>The Asset, and each file it was made from.</returns>
    /// <exception cref="InvalidDataException">A file is missing, damaged, has no CC0 licence in it, or is one the engine leaves out.</exception>
    public static (byte[] Asset, IReadOnlyList<HumanSource> Sources) Pack(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (Array.Find(s_refused, word => name.Contains(word, StringComparison.OrdinalIgnoreCase)) is { } word)
            {
                throw new InvalidDataException($"{name}: the engine makes no body of files named \"{word}\" (ADR 0027). Take it out of the folder.");
            }
        }

        var sources = new List<HumanSource>();
        var (points, groups) = ReadMesh(ReadText(folder, Mesh, sources));
        var skeleton = ReadJson(folder, Skeleton, HumanJson.Default.MakeHumanSkeleton, sources);
        var weights = ReadJson(folder, Weights, HumanJson.Default.MakeHumanWeights, sources).Weights;

        // The points of the kept parts and those that mark a bone's ends, in their old order: so the body's keep their numbers.
        var kept = new SortedSet<int>(s_parts.SelectMany(part => Group(groups, part.Group)).Concat(skeleton.Joints.Values.SelectMany(static mark => mark)));
        if (kept.Min < 0 || kept.Max * 3 >= points.Count)
        {
            throw new InvalidDataException($"{Mesh}: a face or a mark names a point that isn't there.");
        }

        var number = kept.Select(static (old, i) => (old, i)).ToDictionary(static pair => pair.old, static pair => (ushort)pair.i);
        var body = new HumanBase
        {
            Points = [.. kept.SelectMany(old => Enumerable.Range(3 * old, 3)).Select(i => Steps(points[i]))],
            Parts = [.. s_parts.Select(part => new HumanPart(part.Part, [.. Group(groups, part.Group).Select(old => number[old])]))],
            Shapes = ReadShapes(folder, number, sources),
            Bones = ReadBones(skeleton, weights, number),
        };
        return (body.Write(), sources);
    }

    // The even mix of the three base forms of either sex, then what muscle and weight add to each. The average of both is empty and left out.
    private static HumanShape[] ReadShapes(string folder, Dictionary<int, ushort> number, List<HumanSource> sources)
    {
        var shapes = new List<HumanShape>();
        foreach (var sex in (string[])["female", "male"])
        {
            var sum = new SortedDictionary<ushort, double[]>();
            foreach (var origin in s_origins)
            {
                AddShape(sum, folder, $"targets/{origin}-{sex}-young.target", 1.0 / s_origins.Length, number, sources);
            }

            shapes.Add(ToShape(sex, sum));
            foreach (var muscle in s_amounts)
            {
                foreach (var weight in s_amounts)
                {
                    var own = new SortedDictionary<ushort, double[]>();
                    AddShape(own, folder, $"targets/universal-{sex}-young-{muscle}muscle-{weight}weight.target", 1, number, sources);
                    if (own.Count > 0)
                    {
                        shapes.Add(ToShape($"{sex}-{muscle}-{weight}", own));
                    }
                }
            }
        }

        return [.. shapes];
    }

    private static void AddShape(SortedDictionary<ushort, double[]> sum, string folder, string name, double share, Dictionary<int, ushort> number, List<HumanSource> sources)
    {
        var text = ReadText(folder, name, sources);
        if (!text.Contains($"# basemesh {Topology}", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"{name}: isn't made for the base mesh {Topology}.");
        }

        foreach (var line in Lines(text))
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length != 4 || !int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out var point))
            {
                throw new InvalidDataException($"{name}: \"{line}\" isn't a point and its move.");
            }

            if (number.TryGetValue(point, out var kept))
            {
                if (!sum.TryGetValue(kept, out var move))
                {
                    sum.Add(kept, move = new double[3]);
                }

                for (var axis = 0; axis < 3; axis++)
                {
                    move[axis] += share * Number(words[axis + 1], name);
                }
            }
        }
    }

    private static HumanShape ToShape(string name, SortedDictionary<ushort, double[]> moves)
    {
        var moving = moves.Select(static move => (move.Key, Steps: move.Value.Select(Steps).ToArray())).Where(static move => move.Steps.Any(static step => step != 0)).ToArray();
        return new HumanShape(name, [.. moving.Select(static move => move.Key)], [.. moving.SelectMany(static move => move.Steps)]);
    }

    private static HumanBone[] ReadBones(MakeHumanSkeleton skeleton, IReadOnlyDictionary<string, double[][]> weights, Dictionary<int, ushort> number)
    {
        // Parents first; beside each other by name, so that the file's own order doesn't matter.
        var order = new List<string>();
        Add(null);
        if (order.Count != skeleton.Bones.Count)
        {
            throw new InvalidDataException($"{Skeleton}: {skeleton.Bones.Count - order.Count} bones hang on none of the others.");
        }

        return
        [
            .. order.Select(name =>
            {
                var bone = skeleton.Bones[name];
                var carried = weights.TryGetValue(name, out var of) ? of.Where(pair => number.ContainsKey((int)pair[0])).OrderBy(static pair => pair[0]).ToArray() : [];
                return new HumanBone(
                    name, bone.Parent is null ? -1 : order.IndexOf(bone.Parent), Mark(bone.Head), Mark(bone.Tail),
                    [.. carried.Select(pair => number[(int)pair[0]])], [.. carried.Select(static pair => (ushort)Math.Round(pair[1] * HumanBase.WholeWeight))]);
            }),
        ];

        void Add(string? parent)
        {
            foreach (var child in skeleton.Bones.Where(bone => bone.Value.Parent == parent).Select(static bone => bone.Key).Order(StringComparer.Ordinal))
            {
                order.Add(child);
                Add(child);
            }
        }

        ushort[] Mark(string joint) => skeleton.Joints.TryGetValue(joint, out var points)
            ? [.. points.Select(point => number[point])]
            : throw new InvalidDataException($"{Skeleton}: has no joint \"{joint}\".");
    }

    // The points' three numbers one after another, and each group's faces, four points each.
    private static (List<double> Points, Dictionary<string, List<int>> Groups) ReadMesh(string text)
    {
        var points = new List<double>();
        var groups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        List<int>? group = null;
        foreach (var line in Lines(text))
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            switch (words[0])
            {
                case "v" when words.Length >= 4:
                    points.AddRange([Number(words[1], Mesh), Number(words[2], Mesh), Number(words[3], Mesh)]);
                    break;
                case "g" when words.Length >= 2:
                    if (!groups.TryGetValue(words[1], out group))
                    {
                        groups.Add(words[1], group = []);
                    }

                    break;
                case "f" when words.Length == 5 && group is not null:
                    group.AddRange(words[1..].Select(static word => (int)Number(word.Split('/')[0], Mesh) - 1));
                    break;
                case "f":
                    throw new InvalidDataException($"{Mesh}: \"{line}\" isn't a face of four points in a group.");
            }
        }

        return (points, groups);
    }

    private static List<int> Group(Dictionary<string, List<int>> groups, string name) =>
        groups.TryGetValue(name, out var group) ? group : throw new InvalidDataException($"{Mesh}: has no group \"{name}\".");

    private static short Steps(double units) => checked((short)Math.Round(units * StepsPerUnit));

    private static double Number(string word, string file) =>
        double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : throw new InvalidDataException($"{file}: \"{word}\" isn't a number.");

    private static IEnumerable<string> Lines(string text) => text.Split('\n').Select(static line => line.Trim()).Where(static line => line.Length > 0 && line[0] != '#');

    // The licence stands in the comment a file begins with.
    private static string ReadText(string folder, string name, List<HumanSource> sources)
    {
        var bytes = ReadBytes(folder, name);
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        var comment = text.Split('\n').TakeWhile(static line => line.Trim() is "" or ['#', ..]).ToArray();
        if (!comment.Any(static line => line.Contains("released as CC0", StringComparison.Ordinal)))
        {
            throw new InvalidDataException($"{name}: doesn't say in its first lines that it was released as CC0, so nothing may be made from it.");
        }

        var owners = comment.Select(static line => line.Trim('#', ' ', '\r')).Where(static line => line.Contains("opyright (C)", StringComparison.Ordinal));
        sources.Add(HumanSource.Of(name, bytes, string.Join("; ", owners)));
        return text;
    }

    private static T ReadJson<T>(string folder, string name, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, List<HumanSource> sources)
        where T : class, ILicensed
    {
        var bytes = ReadBytes(folder, name);
        T? file;
        try
        {
            file = JsonSerializer.Deserialize(bytes, type);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{name}: {exception.Message}", exception);
        }

        if (file?.License != "CC0")
        {
            throw new InvalidDataException($"{name}: its \"license\" is \"{file?.License}\", not \"CC0\", so nothing may be made from it.");
        }

        sources.Add(HumanSource.Of(name, bytes, file.Copyright ?? ""));
        return file;
    }

    private static byte[] ReadBytes(string folder, string name) =>
        File.Exists(Path.Combine(folder, name)) ? File.ReadAllBytes(Path.Combine(folder, name)) : throw new InvalidDataException($"{name}: isn't in {folder}.");
}

/// <summary>A file the base body was made from, as its Provenance records it.</summary>
internal sealed record HumanSource(string Path, long Bytes, string Sha256, string Licence, string Copyright)
{
    public static HumanSource Of(string path, byte[] bytes, string copyright) =>
        new(path, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)), "CC0-1.0", copyright);
}

/// <summary>The Provenance that lies beside the packed body: where its files came from, and each one's hash, licence and owners.</summary>
internal sealed record HumanProvenance(string Asset, string Sha256, string Source, IReadOnlyList<HumanSource> Files)
{
    public byte[] ToJson() => [.. JsonSerializer.SerializeToUtf8Bytes(this, HumanJson.Default.HumanProvenance), (byte)'\n'];
}

internal interface ILicensed
{
    string? License { get; }

    string? Copyright { get; }
}

internal sealed record MakeHumanSkeleton(string? License, string? Copyright, IReadOnlyDictionary<string, MakeHumanBone> Bones, IReadOnlyDictionary<string, int[]> Joints) : ILicensed;

internal sealed record MakeHumanBone(string? Parent, string Head, string Tail);

internal sealed record MakeHumanWeights(string? License, string? Copyright, IReadOnlyDictionary<string, double[][]> Weights) : ILicensed;

[JsonSourceGenerationOptions(
    RespectRequiredConstructorParameters = false,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    NewLine = "\n")]
[JsonSerializable(typeof(HumanProvenance))]
[JsonSerializable(typeof(MakeHumanSkeleton))]
[JsonSerializable(typeof(MakeHumanWeights))]
internal sealed partial class HumanJson : JsonSerializerContext;
