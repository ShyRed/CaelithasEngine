using System.Buffers;
using System.Buffers.Binary;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>One block-compressed texture: its format, size and full mip chain, level 0 first.</summary>
/// <param name="Format">BC7 (sRGB or unorm) or BC5 unorm.</param>
/// <param name="Width">Texels across level 0.</param>
/// <param name="Height">Texels down level 0.</param>
/// <param name="Levels">Each level's blocks, row by row, down to 1 × 1.</param>
public sealed record CompressedTexture(Ktx2Format Format, int Width, int Height, byte[][] Levels);

/// <summary>A material's maps block-compressed with their mips, ready to upload, as the Asset Cache stores them.</summary>
/// <param name="Size">Texels along each side of level 0.</param>
/// <param name="Albedo">BC7 sRGB: colour and coverage alpha.</param>
/// <param name="Normal">BC5 unorm: the normal's X and Y.</param>
/// <param name="Height">BC5 unorm: height in R, G zero.</param>
/// <param name="OcclusionRoughnessMetallic">BC7 unorm: occlusion, roughness and metalness in R, G and B.</param>
[VisualOutput]
public sealed record MaterialTextures(int Size, CompressedTexture Albedo, CompressedTexture Normal, CompressedTexture Height, CompressedTexture OcclusionRoughnessMetallic)
{
    /// <summary>Stores these in the Asset Cache, for <see cref="GenerationScheduler.Add{TRecipe, TOutput}"/>.</summary>
    public static IOutputCodec<MaterialTextures> Codec { get; } = new MaterialTexturesCodec();

    /// <summary>The colour all of it blends to from far, linear: its smallest mip, for a terrain's far ground or a map.</summary>
    public float3 MeanColour()
    {
        var texel = BlockEncoder.Decode(Albedo.Format, 1, 1, Albedo.Levels[^1]);
        return new float3((float)Srgb.ToLinear(texel[0]), (float)Srgb.ToLinear(texel[1]), (float)Srgb.ToLinear(texel[2]));
    }

    /// <summary>How rough all of it is on average, from 0 to 1, for a material without the map.</summary>
    public float MeanRoughness() =>
        BlockEncoder.Decode(OcclusionRoughnessMetallic.Format, 1, 1, OcclusionRoughnessMetallic.Levels[^1])[1] / 255f;
}

/// <summary>
/// Makes a material's maps with <see cref="MaterialGenerator"/>, then builds their mips and block-compresses them on the
/// calling thread, the Generation worker: a background job of about a second for a 1024 set.
/// </summary>
/// <remarks>
/// <para>
/// Mips follow Cook's rules (<see cref="TextureMips"/>): colour box-filtered premultiplied in linear light, normals
/// renormalised, data as stored. A cut-out keeps its coverage at the 0.5 cut-off in every level (Castaño 2010). Blocks
/// come from <see cref="BlockEncoder"/>, single-threaded, so a request never takes more than its Generation thread.
/// </para>
/// <para>
/// The output depends on the float maps, the mips and the encoder, so <see cref="Version"/> is built from all three and a
/// change in any of them gives new cache keys. The same Recipe gives the same blocks on every OS.
/// Register it with <see cref="MaterialTextures.Codec"/>, so a later run reads the blocks from the Asset Cache.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var materials = scheduler.Add(new MaterialTextureGenerator(), sink, MaterialTextures.Codec);
/// materials.Request(MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(42), 1024), priority: 1, out var request);
/// </code>
/// </example>
[Deterministic]
public sealed class MaterialTextureGenerator : Generator<MaterialRecipe, MaterialTextures>
{
    /// <summary>The coverage cut-off every level of a cut-out keeps.</summary>
    public const float CoverageReference = 0.5f;

    // Bump for a change here or in TextureMips; MaterialGenerator and caelithas_texenc bump their own.
    private const int OwnVersion = 1;

    // Bump for a change in the look of the blocks made here, such as a mip filter.
    private const int OwnLookRevision = 0;

    private readonly MaterialGenerator _maps = new();

    /// <inheritdoc/>
    public override string Id => "material-textures";

    /// <inheritdoc/>
    /// <remarks>
    /// Its own version × 1,000,000 + <see cref="MaterialGenerator"/>'s × 1,000 + caelithas_texenc's, so the Asset Cache
    /// never serves blocks made from older maps or by an older encoder.
    /// </remarks>
    public override int Version => (OwnVersion * 1_000_000) + (MaterialGenerator.CurrentVersion * 1_000) + Texenc.ExpectedVersion;

    /// <inheritdoc/>
    /// <remarks>
    /// Its own Look Revision plus <see cref="MaterialGenerator"/>'s: both only grow, so a bump of either changes the sum,
    /// and the Asset Cache never serves blocks made from maps of an older look.
    /// </remarks>
    public override int LookRevision => OwnLookRevision + MaterialGenerator.CurrentLookRevision;

    /// <inheritdoc/>
    public override MaterialTextures Generate(in MaterialRecipe recipe, in GenContext context)
    {
        var maps = _maps.Generate(recipe, context);
        var size = maps.Size;
        var texels = size * size;

        var colour = new float[texels * 4];
        var straight = new float[texels * 4];
        var normal = new float[texels * 4];
        var height = new float[texels * 4];
        var orm = new float[texels * 4];
        for (var t = 0; t < texels; t++)
        {
            var o = t * 4;
            var alpha = maps.Albedo[o + 3];
            for (var c = 0; c < 3; c++)
            {
                straight[o + c] = maps.Albedo[o + c];
                colour[o + c] = maps.Albedo[o + c] * alpha;
                orm[o + c] = maps.OcclusionRoughnessMetallic[(t * 3) + c];
            }

            colour[o + 3] = alpha;
            orm[o + 3] = 1f;
            var x = maps.Normal[t * 2];
            var y = maps.Normal[(t * 2) + 1];
            normal[o] = x;
            normal[o + 1] = y;
            normal[o + 2] = MathF.Sqrt(Math.Max(0f, 1f - (x * x) - (y * y)));
            normal[o + 3] = 1f;
            height[o] = maps.Height[t];
            height[o + 3] = 1f;
        }

        context.ThrowIfCancelled();
        var albedo = Encode(TextureKind.Colour, Ktx2Format.Bc7Srgb, new MipLevel(size, size, colour, straight), maps.HasAlpha ? CoverageReference : null, context);
        var normals = Encode(TextureKind.Normal, Ktx2Format.Bc5Unorm, new MipLevel(size, size, normal), null, context);
        var heights = Encode(TextureKind.Data, Ktx2Format.Bc5Unorm, new MipLevel(size, size, height), null, context);
        var surface = Encode(TextureKind.Data, Ktx2Format.Bc7Unorm, new MipLevel(size, size, orm), null, context);
        return new MaterialTextures(size, albedo, normals, heights, surface);
    }

    // A map with its mips, block-compressed on the calling thread.
    internal static CompressedTexture Encode(TextureKind kind, Ktx2Format format, MipLevel level0, float? coverage, in GenContext context)
    {
        var chain = TextureMips.Chain(kind, level0, coverage);
        var levels = new byte[chain.Count][];
        for (var i = 0; i < chain.Count; i++)
        {
            context.ThrowIfCancelled();
            var level = chain[i];
            levels[i] = BlockEncoder.Encode(format, level.Width, level.Height, TextureMips.ToBytes(kind, level), parallel: false);
        }

        return new CompressedTexture(format, level0.Width, level0.Height, levels);
    }
}

/// <summary>A <see cref="MaterialTextures"/> as bytes: its size, then each texture's format, size, level count and levels.</summary>
internal sealed class MaterialTexturesCodec : IOutputCodec<MaterialTextures>
{
    public void Write(MaterialTextures output, IBufferWriter<byte> writer)
    {
        WriteInt(writer, output.Size);
        foreach (var texture in (ReadOnlySpan<CompressedTexture>)[output.Albedo, output.Normal, output.Height, output.OcclusionRoughnessMetallic])
        {
            WriteTexture(writer, texture);
        }
    }

    public MaterialTextures Read(ReadOnlySpan<byte> bytes)
    {
        var size = ReadInt(ref bytes);
        var textures = new CompressedTexture[4];
        for (var i = 0; i < textures.Length; i++)
        {
            textures[i] = ReadTexture(ref bytes);
        }

        return new MaterialTextures(size, textures[0], textures[1], textures[2], textures[3]);
    }

    internal static void WriteTexture(IBufferWriter<byte> writer, CompressedTexture texture)
    {
        WriteInt(writer, (int)texture.Format);
        WriteInt(writer, texture.Width);
        WriteInt(writer, texture.Height);
        WriteInt(writer, texture.Levels.Length);
        foreach (var level in texture.Levels)
        {
            WriteInt(writer, level.Length);
            writer.Write(level);
        }
    }

    internal static CompressedTexture ReadTexture(ref ReadOnlySpan<byte> bytes)
    {
        var format = (Ktx2Format)ReadInt(ref bytes);
        var width = ReadInt(ref bytes);
        var height = ReadInt(ref bytes);
        var levels = new byte[ReadInt(ref bytes)][];
        for (var l = 0; l < levels.Length; l++)
        {
            var length = ReadInt(ref bytes);
            levels[l] = bytes[..length].ToArray();
            bytes = bytes[length..];
        }

        return new CompressedTexture(format, width, height, levels);
    }

    internal static void WriteInt(IBufferWriter<byte> writer, int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(writer.GetSpan(4), value);
        writer.Advance(4);
    }

    internal static int ReadInt(ref ReadOnlySpan<byte> bytes)
    {
        var value = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        bytes = bytes[4..];
        return value;
    }
}
