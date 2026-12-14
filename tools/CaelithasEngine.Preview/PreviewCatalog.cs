using CaelithasEngine.Preview.Generators;

namespace CaelithasEngine.Preview;

/// <summary>Every Generator the tool can run, by <see cref="PreviewGenerator.Id"/>.</summary>
/// <remarks>
/// A Generator slice registers its Generator here with one line and one adapter file in <c>Generators/</c>, such as
/// <c>MaterialPreview</c>. Keep one entry per line, so slices that land side by side do not conflict.
/// </remarks>
internal static class PreviewCatalog
{
    public static IReadOnlyList<PreviewGenerator> Create() =>
    [
        new MaterialPreview(),
        new TerrainPreview(),
        new StandInRockPreview(),
    ];
}
