using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Streaming;

namespace CaelithasEngine.Rendering.Terrain;

/// <summary>One ground texture of a <see cref="TerrainMaterial"/>: its colour and normal map, or a whole <see cref="Rendering.Materials.Material"/>.</summary>
/// <param name="Colour">The base colour: a 2D colour texture, such as BC7 sRGB from Cook.</param>
/// <param name="Normal">The normal map, OpenGL style (+Y up in the image): a 2D BC5 texture from Cook.</param>
/// <remarks>
/// A layer made from a <see cref="Rendering.Materials.Material"/>, such as one from <see cref="Renderer.CreateMaterial"/>, also
/// brings roughness, occlusion and a height map: the height blends layers where they meet and drives parallax occlusion
/// mapping near the eye. Its <see cref="Material.TextureScale"/> multiplies the terrain's repeats and must be whole
/// numbers: the ground's texture origin moves by whole repeats as the eye travels, and only a whole scale keeps those
/// moves invisible. A layer made from two textures is fully rough, with no height.
/// </remarks>
public readonly record struct TerrainLayer(Handle<Texture> Colour, Handle<Texture> Normal)
{
    /// <summary>A layer drawn with a material's textures and factors: base colour, normal, roughness, occlusion and height.</summary>
    /// <param name="material">The material; its alpha mode, emission and metalness are not used.</param>
    public TerrainLayer(Material material)
        : this(default, default) => Material = material ?? throw new ArgumentNullException(nameof(material));

    /// <summary>The material the layer draws with, or null when it was made from <see cref="Colour"/> and <see cref="Normal"/>.</summary>
    public Material? Material { get; }

    // The Material it draws with: its own, or the one made from the two textures, made once per terrain and pair so the
    // material table keeps one row for it however often the terrain's material is set.
    internal Material ToMaterial(Dictionary<(Handle<Texture> Colour, Handle<Texture> Normal), Material> made)
    {
        if (Material is { } material)
        {
            return material;
        }

        ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(made, (Colour, Normal), out _);
        return entry ??= new Material { BaseColorTexture = Colour, NormalTexture = Normal };
    }

    internal void Validate(string name)
    {
        if (Material is null && (Colour == default || Normal == default))
        {
            throw new InvalidOperationException($"The terrain material's {name} layer has a default texture handle: load both textures, or give it a Material.");
        }

        if (Material is { TextureScale: var scale } && !(Whole(scale.X) && Whole(scale.Y)))
        {
            throw new InvalidOperationException($"The terrain material's {name} layer has a texture scale of {scale}: on terrain it must be whole numbers, such as 1 or 2.");
        }

        static bool Whole(float value) => value >= 1 && value == MathF.Round(value);
    }
}

/// <summary>Ground textures for a terrain: for the shore, flat ground, gentle slopes and steep ground.</summary>
/// <remarks>
/// <para>
/// Set it as <see cref="TerrainInstance.Material"/>. The layers are chosen by the ground's height and slope, as the
/// terrain's stand-in colours are: <see cref="Shore"/> up to about 40 m above the Surface's radius, <see cref="Steep"/>
/// where the ground leans more than about 30 degrees, <see cref="Slope"/> on gentle slopes of about 10 to 18 degrees,
/// <see cref="Flat"/> elsewhere; snow and the sea floor keep their colours. Where two layers meet they blend by their
/// height maps, so stones of one show through the other. The textures are projected along the body's own axes
/// (triplanar) and repeat every <see cref="TileSize"/> metres, so they show no seam anywhere on the sphere.
/// </para>
/// <para>
/// The layers' textures stream like any other: the terrain wants them at full detail while it is drawn. Until every one
/// has at least its tail on the GPU, the ground keeps its stand-in colours. Every View lights the ground with its own
/// Shading Preset.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// TerrainLayer Layer(string name) => new(
///     game.Assets.Load&lt;Texture&gt;($"terrain/{name}_diff_1k.jpg.ktx2"), game.Assets.Load&lt;Texture&gt;($"terrain/{name}_nor_gl_1k.jpg.ktx2"));
/// terrain.Material = new TerrainMaterial { Shore = Layer("mud"), Flat = Layer("grass"), Steep = Layer("rock") };
///
/// // Or generated on a worker with slice 5's templates:
/// TerrainLayer Generated(MaterialTemplate template) =>
///     new(renderer.CreateMaterial(new MaterialTextureGenerator().Generate(MaterialRecipe.From(template, Seed.From(1), 512), context)));
/// terrain.Material = new TerrainMaterial
/// {
///     Shore = Generated(MaterialTemplate.Soil), Flat = Generated(MaterialTemplate.Grass),
///     Slope = Generated(MaterialTemplate.Moss), Steep = Generated(MaterialTemplate.Rock),
/// };
/// </code>
/// </example>
public sealed record TerrainMaterial
{
    // How many layers the shader blends from: Shore, Flat, Slope and Steep.
    internal const int Layers = 4;

    /// <summary>The ground by the sea, up to about 40 m.</summary>
    public required TerrainLayer Shore { get; init; }

    /// <summary>Flat and gently sloping ground.</summary>
    public required TerrainLayer Flat { get; init; }

    /// <summary>Ground on gentle slopes, between <see cref="Flat"/> and <see cref="Steep"/>, such as moss; null leaves it to <see cref="Flat"/>.</summary>
    public TerrainLayer? Slope { get; init; }

    /// <summary>Steep ground, such as cliffs.</summary>
    public required TerrainLayer Steep { get; init; }

    /// <summary>About how many metres one repeat of the textures covers: 4 by default.</summary>
    public double TileSize { get; init; } = 4;

    /// <summary>
    /// The colour of a meadow's grass seen from far, linear, each part from 0 to 1, which the ground takes where
    /// <see cref="Flat"/> and <see cref="Slope"/> lie, so it reads as grass under the blades and past them; null leaves
    /// the ground its layers' colours.
    /// </summary>
    /// <remarks>
    /// Within about 128 m of the first View's camera, the drawn grass's Grass Fields set the sward's kinds, cover and
    /// litter instead (<see cref="Renderer.AddGrass"/>); past that, and where no field has arrived, this colour stands in.
    /// </remarks>
    public float3? Sward { get; init; }

    /// <summary>One colour for all of the ground but its snow and the sea floor, linear, each part from 0 to 1, in place of
    /// <see cref="Sward"/> and the layers' own; their fine detail stays, but fades out from 200 to 800 m away. Null, the default, for
    /// none.</summary>
    /// <remarks>A stand-in for bodies whose ground isn't what the layers show, such as bare rock or sand, until the layers go by
    /// Surface Class (W7b of the Worlds phase), which takes this away again. The forest of a <see cref="FarField"/> still covers it.</remarks>
    public float3? Tint { get; init; }

    /// <summary>Where snow lies on ground that isn't steep: high up by default. A stand-in as <see cref="Tint"/> is, for bodies too hot
    /// or too dry for snow, or cold all over.</summary>
    public TerrainSnow Snow { get; init; }

    /// <summary>How the ground looks past the drawn grass and trees: patches in the meadow's colour and forest where the
    /// trees no longer draw; null, the default, for neither.</summary>
    public TerrainFarField? FarField { get; init; }

    /// <summary>Whether its layers' textures are read through a lattice of hexagons, each from another place, so that no repeat shows
    /// (<c>docs/design/texture-repeat.md</c>): for rock, soil and sand, not for textures with an order, such as paving. False by default;
    /// without <see cref="RenderingSettings.HexTiling"/> it has no effect.</summary>
    public bool HexTiled { get; init; }

    // Throws if the tile size or a layer is invalid.
    internal void Validate()
    {
        if (!(TileSize > 0 && double.IsFinite(TileSize)))
        {
            throw new ArgumentOutOfRangeException(nameof(TileSize), TileSize, "The tile size is a positive number of metres, such as 4.");
        }

        Shore.Validate(nameof(Shore));
        Flat.Validate(nameof(Flat));
        Slope?.Validate(nameof(Slope));
        Steep.Validate(nameof(Steep));
        if (Sward is { } sward && !(sward.X >= 0 && sward.X <= 1 && sward.Y >= 0 && sward.Y <= 1 && sward.Z >= 0 && sward.Z <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(Sward), sward, "The sward's colour is linear, each part from 0 to 1.");
        }

        if (Tint is { } tint && !(tint.X >= 0 && tint.X <= 1 && tint.Y >= 0 && tint.Y <= 1 && tint.Z >= 0 && tint.Z <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(Tint), tint, "The tint's colour is linear, each part from 0 to 1.");
        }

        if (Snow is < TerrainSnow.High or > TerrainSnow.Everywhere)
        {
            throw new ArgumentOutOfRangeException(nameof(Snow), Snow, "Expected High, None or Everywhere.");
        }

        FarField?.Validate();
    }

    // terrain-nodes.slang's NodeRecord.sward: the ground's one colour, and what it is.
    internal float4 Overall()
    {
        var snow = 4f * (int)Snow;
        return Tint is { } tint ? new float4(tint, 2 + snow) : Sward is { } sward ? new float4(sward, 1 + snow) : new float4(0, 0, 0, snow);
    }

    // The layers' Materials in the shader's order, Shore, Flat, Slope, Steep. made: the terrain's Materials for layers
    // made from two textures, reused.
    internal Material[] ToMaterials(Dictionary<(Handle<Texture> Colour, Handle<Texture> Normal), Material> made)
    {
        var flat = Flat.ToMaterial(made);
        return [Shore.ToMaterial(made), flat, Slope?.ToMaterial(made) ?? flat, Steep.ToMaterial(made)];
    }
}

/// <summary>Where snow lies on a terrain's ground, as <see cref="TerrainMaterial.Snow"/> says.</summary>
public enum TerrainSnow
{
    /// <summary>From about 2,200 m up, and all over from 2,600 m.</summary>
    High,

    /// <summary>Nowhere.</summary>
    None,

    /// <summary>At every height above the sea floor.</summary>
    Everywhere,
}
