using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Streaming;

namespace CaelithasEngine.Rendering.Materials;

/// <summary>What a ground read through hexagons shows where two of them meet, each of which has its texture from another place.</summary>
public enum HexJoin
{
    /// <summary>Both, one fading into the other: for what is even or runs on, such as soil, rock or ripples in sand.</summary>
    Mixed,

    /// <summary>The one whose <see cref="Material.HeightTexture"/> is higher there: for single things on a ground, such as stones, which mixed show through each
    /// other. Without a height map as <see cref="Mixed"/>, with a harder edge.</summary>
    Higher,
}

/// <summary>How a material's alpha is used, as glTF 2.0's <c>alphaMode</c> without blending.</summary>
public enum AlphaMode
{
    /// <summary>Alpha is ignored: every pixel the triangles cover is drawn.</summary>
    Opaque = 0,

    /// <summary>
    /// A cut-out, such as a leaf card: a pixel draws where alpha reaches <see cref="Material.AlphaCutoff"/>. The edge
    /// is anti-aliased by a dither one pixel wide (by alpha-to-coverage once a View is multisampled).
    /// </summary>
    Mask = 1,
}

/// <summary>A texture a <see cref="Material"/> samples: a loaded handle, a texture made in code, or none.</summary>
/// <remarks>
/// A slot whose texture is not on the GPU yet draws with the material's factors alone, and with the texture as soon as
/// its lowest levels arrive.
/// </remarks>
public readonly struct MaterialTexture : IEquatable<MaterialTexture>
{
    private readonly Handle<Texture> _handle;
    private readonly Texture? _texture;

    /// <summary>A loaded texture, such as <c>game.Assets.Load&lt;Texture&gt;("rock/albedo.ktx2")</c>.</summary>
    /// <param name="handle">The handle; its fallback is never sampled.</param>
    public MaterialTexture(Handle<Texture> handle) => _handle = handle;

    /// <summary>A texture made in code, such as one from <see cref="Renderer.CreateTexture"/>.</summary>
    /// <param name="texture">The texture.</param>
    public MaterialTexture(Texture texture) => _texture = texture ?? throw new ArgumentNullException(nameof(texture));

    /// <summary>Whether there is a texture in the slot at all.</summary>
    public bool Exists => _texture is not null || _handle != default;

    /// <summary>A loaded handle in a slot.</summary>
    /// <param name="handle">The handle.</param>
    public static implicit operator MaterialTexture(Handle<Texture> handle) => new(handle);

    /// <summary>A texture made in code in a slot.</summary>
    /// <param name="texture">The texture.</param>
    public static implicit operator MaterialTexture(Texture texture) => new(texture);

    /// <inheritdoc/>
    public bool Equals(MaterialTexture other) => _handle == other._handle && ReferenceEquals(_texture, other._texture);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is MaterialTexture other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => _texture?.GetHashCode() ?? _handle.GetHashCode();

    /// <summary>Whether two slots name the same texture.</summary>
    /// <param name="left">One slot.</param>
    /// <param name="right">The other.</param>
    /// <returns>True when both name the same texture or handle, or both are empty.</returns>
    public static bool operator ==(MaterialTexture left, MaterialTexture right) => left.Equals(right);

    /// <summary>Whether two slots name different textures.</summary>
    /// <param name="left">One slot.</param>
    /// <param name="right">The other.</param>
    /// <returns>True when they differ.</returns>
    public static bool operator !=(MaterialTexture left, MaterialTexture right) => !left.Equals(right);

    // The texture to sample now: a made one, or a loaded one once it loaded; null while there is none.
    internal Texture? Current => _texture ?? (_handle.IsReady && !_handle.HasFailed ? _handle.Value : null);

    // A texture made in code, which goes with the last material that names it; null for a loaded one, which the Asset library holds.
    internal Texture? Made => _texture;
}

/// <summary>
/// The surface data of a mesh's triangles, glTF 2.0 metallic-roughness: base colour, metalness, roughness, a normal
/// map, occlusion, emission and alpha, apart from the Shading Preset that lights them (docs/design/rendering.md,
/// "Materials").
/// </summary>
/// <remarks>
/// <para>
/// Immutable but for <see cref="Emissive"/>: make a new one to change a surface. Give it to <see cref="Renderer.CreateMesh(ReadOnlySpan{Views.MeshVertex}, ReadOnlySpan{uint}, ReadOnlySpan{Views.MeshDetailLevel}, Material, Views.VertexKind)"/>;
/// a loaded Cooked Mesh brings its glTF materials. The renderer gives each material in use one 64-byte record on the
/// GPU, which every View reads, and samples its textures through one bindless set. It keeps both until
/// <see cref="Renderer.RemoveMaterial"/>.
/// </para>
/// <para>
/// Textures follow glTF: base colour sRGB with linear alpha; roughness in G and metalness in B of
/// <see cref="MetallicRoughnessTexture"/>; occlusion in R of <see cref="OcclusionTexture"/>, which may be the same
/// texture (an ORM map, as the material Generators make); a tangent-space normal map in two channels, X and Y, +Y up.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var maps = renderer.CreateMaterial(materialTextures);        // slice 5's maps, generated on a worker
/// var rock = new Material { BaseColor = new float4(0.5f, 0.45f, 0.4f, 1), Roughness = 0.8f };
/// var mesh = renderer.CreateMesh(vertices, indices, [], rock);
/// </code>
/// </example>
public sealed class Material
{
    /// <summary>The material of a mesh made without one, and of a Cooked Mesh's Submesh without one: white, fully rough, not metallic.</summary>
    public static Material Default { get; } = new();

    /// <summary>Linear base colour and alpha, multiplied with <see cref="BaseColorTexture"/>, the vertex colour and the instance's albedo. White by default.</summary>
    public float4 BaseColor { get; init; } = new(1, 1, 1, 1);

    /// <summary>Metalness from 0, a dielectric, to 1, a metal; multiplied with <see cref="MetallicRoughnessTexture"/>'s B. 0 by default.</summary>
    public float Metallic { get; init; }

    /// <summary>Perceptual roughness from 0, a mirror, to 1; multiplied with <see cref="MetallicRoughnessTexture"/>'s G. 1 by default.</summary>
    /// <remarks>Shading floors it at 0.045 and widens it where the normal varies within a pixel, so highlights never alias.</remarks>
    public float Roughness { get; init; } = 1;

    /// <summary>Emitted luminance per channel in cd/m², multiplied with <see cref="EmissiveTexture"/>. None by default.</summary>
    /// <remarks>
    /// The one value that may change while it is drawn: set it on the main thread, each Frame if need be, and every mesh with this
    /// material shows it from the next Frame on, as coals that cool. What shall glow by itself needs a material, and so a mesh, of its
    /// own. Seen from the dark it keeps its colour, as fire does (<see cref="PostEffects.HoldColorStops"/>), and it lights nothing: give
    /// it a <see cref="CaelithasEngine.Rendering.LocalLight"/> for that.
    /// </remarks>
    public float3 Emissive { get; set; }

    /// <summary>Scales the normal map's X and Y. 1 by default.</summary>
    public float NormalScale { get; init; } = 1;

    /// <summary>How far <see cref="OcclusionTexture"/> darkens ambient light, 0 to 1. 1 by default.</summary>
    public float OcclusionStrength { get; init; } = 1;

    /// <summary>How alpha is used. <see cref="AlphaMode.Opaque"/> by default.</summary>
    public AlphaMode AlphaMode { get; init; }

    /// <summary>Under <see cref="AlphaMode.Mask"/>, the alpha a pixel needs to draw. 0.5 by default.</summary>
    public float AlphaCutoff { get; init; } = 0.5f;

    /// <summary>Whether back faces draw too, lit with their normals flipped. False by default.</summary>
    public bool DoubleSided { get; init; }

    /// <summary>
    /// Whether it is thin foliage, such as leaves and grass blades: light from behind shines through it in its base
    /// colour, as Unreal's Two Sided Foliage does, under every Shading Preset. False by default; leaves are usually
    /// <see cref="DoubleSided"/> too.
    /// </summary>
    public bool Foliage { get; init; }

    /// <summary>Gets whether it is one thin layer close over something, such as hair on a neck or leaves before a trunk. Contact shadows then take it for a few centimetres thick instead of for a solid thing, and darken less.</summary>
    /// <remarks>Not for grass: in a dense meadow the blades one sees stand in for those hidden behind them, and the ground would be too light. Its shadow in the shadow maps is the same.</remarks>
    public bool Thin { get; init; }

    /// <summary>sRGB base colour and linear alpha.</summary>
    public MaterialTexture BaseColorTexture { get; init; }

    /// <summary>Linear roughness in G and metalness in B.</summary>
    public MaterialTexture MetallicRoughnessTexture { get; init; }

    /// <summary>Linear ambient occlusion in R: the same texture as <see cref="MetallicRoughnessTexture"/> for an ORM map.</summary>
    public MaterialTexture OcclusionTexture { get; init; }

    /// <summary>A tangent-space normal map, X and Y in R and G (BC5).</summary>
    public MaterialTexture NormalTexture { get; init; }

    /// <summary>sRGB emitted colour.</summary>
    public MaterialTexture EmissiveTexture { get; init; }

    /// <summary>Height in R, 1 at the surface and 0 at <see cref="HeightScale"/> below it, for parallax occlusion mapping.</summary>
    /// <remarks>
    /// Parallax moves the other textures' coordinates to where the eye ray meets the height map, on meshes of
    /// <see cref="Views.VertexKind.Static"/> within about 15 m while the map is finely sampled; foliage never gets it.
    /// No depth is written: silhouettes, shadows and decals keep the flat surface.
    /// </remarks>
    public MaterialTexture HeightTexture { get; init; }

    /// <summary>How deep <see cref="HeightTexture"/> reaches below the surface, in texture repeats (after <see cref="TextureScale"/>): 0.02 by default, at most 0.25; 0 turns parallax off.</summary>
    public float HeightScale { get; init; } = 0.02f;

    /// <summary>What shows where two hexagons of a hex-tiled ground meet (<see cref="Terrain.TerrainMaterial.HexTiled"/>). <see cref="HexJoin.Mixed"/> by default.</summary>
    public HexJoin HexJoin { get; init; }

    /// <summary>Multiplies the texture coordinates of every texture, so a tileable map repeats this many times per unit. (1, 1) by default.</summary>
    public float2 TextureScale { get; init; } = new(1, 1);

    /// <summary>
    /// Whether its textures are a Ladder's coarse rung, such as a material Generator's maps at 64² before its 1024² ones
    /// (docs/design/progressive-content.md): it draws, but a mesh that uses it bakes only a small, quick Impostor, which is
    /// never cached and gives way to the full one, baked once the fine material is there. Swap the fine material in with <see cref="Views.Mesh.SetMaterials"/>. False by default.
    /// </summary>
    public bool Coarse { get; init; }

    // Whether a slot of it samples the texture.
    internal bool Names(Texture texture) =>
        BaseColorTexture.Current == texture || NormalTexture.Current == texture || MetallicRoughnessTexture.Current == texture
        || OcclusionTexture.Current == texture || EmissiveTexture.Current == texture || HeightTexture.Current == texture;
}
