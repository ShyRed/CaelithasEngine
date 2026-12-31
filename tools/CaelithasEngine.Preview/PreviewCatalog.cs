using CaelithasEngine.Preview.Generators;

namespace CaelithasEngine.Preview;

/// <summary>Every Generator the tool can run, by <see cref="PreviewGenerator.Id"/>.</summary>
/// <remarks>
/// A Generator slice registers its Generator here with one line and one adapter file in <c>Generators/</c>, such as
/// <c>MaterialPreview</c>, which also holds its Recipe file's JSON context. Keep one entry per line, sorted by name, so
/// slices that land side by side insert at different places.
/// </remarks>
internal static class PreviewCatalog
{
    public static IReadOnlyList<PreviewGenerator> Create() =>
    [
        new AnimalPreview(),
        new BarkPreview(),
        new BodyPreview(),
        new BushPreview(),
        new GrassPreview(),
        new GrassFieldPreview(),
        new HumanPreview(),
        new LeafPreview(),
        new MaterialPreview(),
        new RockPreview(),
        new StandInRockPreview(),
        new StoneBuildingPreview(),
        new TerrainPreview(),
        new TreePreview(),
        new TwigPreview(),
        new WallPreview(),
        new WoodPreview(),
        new BannerPreview(),
        new EmberBedPreview(),
    ];
}
