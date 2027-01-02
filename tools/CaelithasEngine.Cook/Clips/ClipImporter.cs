using System.Globalization;
using CaelithasEngine.Cook.Gltf;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Clips;

/// <summary>Imports movements: cooks the clips that a <c>.clips</c> file lists out of a <c>.glb</c> or a <c>.bvh</c>, each into a <see cref="ClipFile"/>.</summary>
/// <remarks>
/// <para>
/// For a clip <c>walk</c> in <c>people/moves.clips</c> it adds <c>people/moves.walk.clip</c>. The file of movements beside it is a dependency: its content enters the key. It cooks into nothing by itself, a
/// <c>.glb</c> because the list gives it the option <see cref="GltfImporter.Movements"/>, so the figure such files bring along for show never reaches a Pack.
/// </para>
/// <para>What a list says is in <c>ClipList</c>, how a clip is made in <c>ClipCooker</c>; docs/design/clip-import.md has both for whoever writes one.</para>
/// </remarks>
public sealed class ClipImporter : IImporter
{
    /// <inheritdoc/>
    public string Id => "clip";

    /// <inheritdoc/>
    public int Version => 3;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".clips", ".bvh"];

    /// <inheritdoc/>
    public string Settings(AssetName source) => IsList(source) ? "clips" : GltfImporter.Movements;

    /// <inheritdoc/>
    public IReadOnlyList<AssetName> FindDependencies(ImportSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!IsList(source.Name))
        {
            return [];
        }

        var list = ClipList.Read(source.Content.Span);
        AssetName[] files = list.Rest is { Length: > 0 } rest ? [File(source.Name, list.Source!), File(source.Name, rest)] : [File(source.Name, list.Source!)];
        return [.. files.Distinct()];
    }

    /// <inheritdoc/>
    public IReadOnlyDictionary<AssetName, string> FindOptions(ImportSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return FindDependencies(source).Where(static name => IsModel(name)).ToDictionary(static name => name, static _ => GltfImporter.Movements);
    }

    /// <inheritdoc/>
    public void Import(ImportSource source, ImportOutput output)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        if (!IsList(source.Name))
        {
            return;
        }

        var list = ClipList.Read(source.Content.Span);
        var movements = Read(list.Source!);
        var rest = list.Rest is { Length: > 0 } other ? Read(other)[0] : null;
        var stem = source.Name.Value[..source.Name.Value.LastIndexOf('.')];
        foreach (var (name, entry) in list.Clips!.OrderBy(static clip => clip.Key, StringComparer.Ordinal))
        {
            if (!AssetName.TryParse($"{stem}.{name}.clip", out var asset))
            {
                throw new InvalidDataException($"'{name}' can't name a clip: use lower-case letters, digits, '_' and '-'.");
            }

            var movement = movements.Count == 1 && entry.Movement is null ? movements[0]
                : movements.SingleOrDefault(m => m.Name == entry.Movement)
                    ?? throw new InvalidDataException($"The clip '{name}' is '{entry.Movement}' in {list.Source}, which has no such movement, or two: {string.Join(", ", movements.Select(static m => $"'{m.Name}'"))}.");
            ClipFile clip;
            try
            {
                clip = ClipCooker.Cook(movement, BoneMap.Find(movement.Bones, list.Bones, list.BoneMap, list.Body ?? ClipBody.Person), Stance(movement, rest), entry, list.Scale, list.Body);
            }
            catch (InvalidDataException exception)
            {
                throw new InvalidDataException($"The clip '{name}' can't be cooked: {exception.Message}", exception);
            }

            output.Add(asset, clip.ToBytes(), PackCompression.Zstandard, Describe(clip));
        }

        IReadOnlyList<SourceMovement> Read(string path)
        {
            var file = File(source.Name, path);
            if (!source.Dependencies.TryGetValue(file, out var bytes))
            {
                throw new InvalidDataException($"'{path}' ({file}) is not in the source folder.");
            }

            var read = IsModel(file)
                ? GltfMovements.Read(GltfDocument.Read(bytes, static uri => throw new InvalidDataException($"It keeps its data in '{uri}': export it as one .glb.")))
                : [BvhDocument.Read(bytes.Span)];
            return read.Count > 0 ? read : throw new InvalidDataException($"{file} has no movements.");
        }
    }

    // How the bones are at rest: the movement's own, or how another file with the same bones begins.
    private static SourceBone[] Stance(SourceMovement movement, SourceMovement? rest)
    {
        if (rest is null)
        {
            return movement.Rest;
        }

        if (!rest.Bones.SequenceEqual(movement.Bones))
        {
            throw new InvalidDataException("The file for 'rest' has other bones.");
        }

        var bones = new SourceBone[rest.Bones.Length];
        rest.Sample(0, bones);
        return bones;
    }

    // One line for the Cook Lock: what a reviewer looks for first.
    private static string Describe(ClipFile clip) => string.Create(
        CultureInfo.InvariantCulture,
        $"{clip.Bones.Length} bones, {clip.Seconds:F2} s{(clip.IsLoop ? " loop" : "")}, {clip.Speed:F2} m/s, {clip.Contacts.Length} footfalls");

    private static AssetName File(AssetName list, string path)
    {
        var file = GltfImporter.Resolve(list, path);
        return IsModel(file) || file.Value.EndsWith(".bvh", StringComparison.Ordinal) ? file : throw new InvalidDataException($"'{path}' is neither a .glb nor a .bvh.");
    }

    private static bool IsList(AssetName name) => name.Value.EndsWith(".clips", StringComparison.Ordinal);

    private static bool IsModel(AssetName name) => name.Value.EndsWith(".glb", StringComparison.Ordinal);
}
