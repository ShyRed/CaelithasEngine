using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bark;

/// <summary>
/// A bark tile's float maps, tileable, linear, row by row from v = 0, and what it measures. The tree mesher's v runs up
/// the trunk, so row 0 is the bottom of the tile and later rows are higher up.
/// </summary>
/// <param name="Size">Texels along each side.</param>
/// <param name="TileMetres">The tile's side on the trunk, in metres.</param>
/// <param name="DepthMetres">The relief from height 0 to height 1, in metres: a parallax depth of
/// <c>DepthMetres / TileMetres</c> tile widths.</param>
/// <param name="Albedo">Linear RGB, 3 floats per texel.</param>
/// <param name="Normal">The tangent-space normal's X and Y, 2 floats per texel, +Y towards row 0 (against v), as glTF's
/// normal maps and the material Generator's.</param>
/// <param name="Height">Relief for parallax, 0 to 1, 1 float per texel: the plates' tops near 1, the deepest furrow near 0.</param>
/// <param name="Roughness">Roughness, 0 to 1, 1 float per texel.</param>
/// <param name="Moss">Moss cover, 0 to 1, 1 float per texel: for a shader or a later pass that varies it by height and aspect.</param>
/// <param name="Lichen">Lichen cover, 0 to 1, 1 float per texel.</param>
/// <param name="Statistics">What the maps measure.</param>
[VisualOutput]
public sealed record BarkBundle(
    int Size, double TileMetres, double DepthMetres, float[] Albedo, float[] Normal, float[] Height, float[] Roughness, float[] Moss, float[] Lichen,
    BarkStatistics Statistics);

/// <summary>
/// A bark tile's measurements, from the maps drawn, not from the Recipe: what Preview prints beside the species' targets.
/// </summary>
/// <remarks>
/// A furrow is a run of texels cut by the fracture along the trunk at least a fifth of its depth at this age below the
/// plates (the Recipe's furrow depth times how far the bark has fractured, and at least 0.5 mm); a cross break is the
/// same, cut across it. Spacing and length count the runs each row or column crosses, so a tile with no furrows
/// measures 0. A lenticel counts where it still shows at its centre, not hidden by aged bark, a flake or a furrow.
/// </remarks>
/// <param name="FurrowSpacing">The tile's width over the mean number of furrows a row crosses, in metres; 0 for none.</param>
/// <param name="PlateLength">The tile's height over the mean number of furrows and cross breaks a column crosses, in metres; 0 for none.</param>
/// <param name="FurrowDepth">The mean of each furrow run's deepest point below the plates, in metres; 0 for none.</param>
/// <param name="Lenticels">Lenticels that show on the tile.</param>
/// <param name="LenticelLength">Their mean length around the trunk as drawn, in metres; 0 for none.</param>
/// <param name="MeanAlbedo">The mean linear albedo.</param>
/// <param name="FurrowShare">The share of texels in a furrow or cross break.</param>
[VisualOutput]
public sealed record BarkStatistics(
    double FurrowSpacing, double PlateLength, double FurrowDepth, int Lenticels, double LenticelLength, double3 MeanAlbedo, double FurrowShare);
