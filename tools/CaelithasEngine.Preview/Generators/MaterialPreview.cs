using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Preview.Generators;

/// <summary>The kinds of ground <see cref="GroundMaterials"/> makes, as a Recipe file names them.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GroundKind>))]
internal enum GroundKind
{
    Lava,
    BrokenLava,
    Cinder,
    RiverGravel,
    StonyPlain,
    ColdPlain,
    DuneSand,
    BeachSand,
    SaltCrust,
    SaltPlates,
    DriedMud,
    WaterIce,
}

/// <summary>A material Recipe file: a built-in template or a kind of ground, and the maps' size.</summary>
/// <param name="Template">bark, leaf, rock, moss, soil or grass.</param>
/// <param name="Size">Texels along a side, a power of two from 4 to 4096.</param>
/// <param name="Ground">In place of a template: lava, brokenLava, cinder, riverGravel, stonyPlain, coldPlain, duneSand, beachSand, saltCrust, saltPlates, driedMud or waterIce.</param>
internal sealed record MaterialFile(MaterialTemplate? Template = null, int Size = 256, GroundKind? Ground = null)
{
    public MaterialRecipe For(Seed seed) => Ground switch
    {
        null => MaterialRecipe.From(Template!.Value, seed, Size),
        GroundKind.Lava => GroundMaterials.Of(new LavaGround(), seed, Size),
        GroundKind.BrokenLava => GroundMaterials.Of(RubbleGround.BrokenLava, seed, Size),
        GroundKind.Cinder => GroundMaterials.Of(RubbleGround.Cinder, seed, Size),
        GroundKind.StonyPlain => GroundMaterials.Of(RubbleGround.StonyPlain, seed, Size),
        GroundKind.ColdPlain => GroundMaterials.Of(RubbleGround.ColdPlain, seed, Size),
        GroundKind.DuneSand => GroundMaterials.Of(SandGround.Dune, seed, Size),
        GroundKind.BeachSand => GroundMaterials.Of(SandGround.Beach, seed, Size),
        GroundKind.SaltCrust => GroundMaterials.Of(CrustGround.Salt, seed, Size),
        GroundKind.SaltPlates => GroundMaterials.Of(CrustGround.SaltPlates, seed, Size),
        GroundKind.WaterIce => GroundMaterials.Of(CrustGround.WaterIce, seed, Size),
        GroundKind.DriedMud => GroundMaterials.Of(CrustGround.Mud, seed, Size),
        _ => GroundMaterials.Of(RubbleGround.RiverGravel, seed, Size),
    };
}

/// <summary>
/// <see cref="MaterialGenerator"/>: a 2 x 2 picture of the maps, albedo (over grey where a leaf is cut out), normal,
/// height and occlusion-roughness-metallic, each at the Recipe's size.
/// </summary>
internal sealed class MaterialPreview : PreviewGenerator<MaterialFile>
{
    private static readonly MaterialGenerator Generator = new();

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """material maps as albedo, normal, height and ORM: {"template": "bark|leaf|rock|moss|soil|grass", "size": 256}, or a ground: {"ground": "lava|brokenLava|cinder|riverGravel|stonyPlain|coldPlain|duneSand|beachSand|saltCrust|saltPlates|driedMud"}""";

    private static readonly JsonTypeInfo<MaterialFile> File = new MaterialFileJson(PreviewJson.RecipeOptions()).MaterialFile;

    protected override JsonTypeInfo<MaterialFile> FileType => File;

    /// <summary>A material Recipe file's bytes, for a mesh Recipe that embeds one.</summary>
    public static byte[] Bytes(MaterialFile file) => JsonSerializer.SerializeToUtf8Bytes(file, File);

    protected override PreviewRecipe Prepare(MaterialFile file)
    {
        if ((file.Template is null) == (file.Ground is null))
        {
            throw new RecipeException("A material has either a template, such as rock, or a ground, such as cinder.");
        }

        if (file.Template is { } template && !Enum.IsDefined(template))
        {
            throw new RecipeException($"'{file.Template}' is not a material template: use bark, leaf, rock, moss, soil or grass.");
        }

        return file.Size is >= 4 and <= 4096 && (file.Size & (file.Size - 1)) == 0
            ? new Recipe(file)
            : throw new RecipeException($"A material's size is a power of two from 4 to 4096, not {file.Size}.");
    }

    /// <summary>The maps' picture, also what a mesh's GLB embeds.</summary>
    public static RgbaImage Picture(MaterialBundle maps)
    {
        ArgumentNullException.ThrowIfNull(maps);
        var size = maps.Size;
        var image = new RgbaImage(size * 2, size * 2);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var texel = (y * size) + x;
                var albedo = Albedo(maps, texel);
                var grey = (byte)128;
                image.Set(x, y, new Rgba(Over(albedo.R, grey, albedo.A), Over(albedo.G, grey, albedo.A), Over(albedo.B, grey, albedo.A)));
                image.Set(size + x, y, Normal(maps, texel));
                var height = Unit(maps.Height[texel]);
                image.Set(x, size + y, new Rgba(height, height, height));
                image.Set(size + x, size + y, Orm(maps, texel));
            }
        }

        return image;
    }

    /// <summary>The albedo as sRGB with coverage alpha.</summary>
    public static Rgba Albedo(MaterialBundle maps, int texel) => new(
        Srgb.FromLinear(maps.Albedo[(texel * 4) + 0]),
        Srgb.FromLinear(maps.Albedo[(texel * 4) + 1]),
        Srgb.FromLinear(maps.Albedo[(texel * 4) + 2]),
        Unit(maps.Albedo[(texel * 4) + 3]));

    /// <summary>The tangent-space normal as RGB, Z rebuilt.</summary>
    public static Rgba Normal(MaterialBundle maps, int texel)
    {
        var x = maps.Normal[texel * 2];
        var y = maps.Normal[(texel * 2) + 1];
        var z = MathF.Sqrt(Math.Max(0f, 1f - (x * x) - (y * y)));
        return new Rgba(Unit((x * 0.5f) + 0.5f), Unit((y * 0.5f) + 0.5f), Unit((z * 0.5f) + 0.5f));
    }

    /// <summary>Occlusion, roughness and metalness as R, G and B: glTF's packing.</summary>
    public static Rgba Orm(MaterialBundle maps, int texel) => new(
        Unit(maps.OcclusionRoughnessMetallic[texel * 3]),
        Unit(maps.OcclusionRoughnessMetallic[(texel * 3) + 1]),
        Unit(maps.OcclusionRoughnessMetallic[(texel * 3) + 2]));

    /// <summary>The content hash of every float of the maps.</summary>
    public static void Hash(ContentHash hash, MaterialBundle maps)
    {
        ArgumentNullException.ThrowIfNull(hash);
        ArgumentNullException.ThrowIfNull(maps);
        hash.Add(maps.Size);
        hash.Add<float>(maps.Albedo);
        hash.Add<float>(maps.Normal);
        hash.Add<float>(maps.Height);
        hash.Add<float>(maps.OcclusionRoughnessMetallic);
    }

    private static byte Unit(float value) => (byte)((Math.Clamp(value, 0f, 1f) * 255f) + 0.5f);

    private static byte Over(byte colour, byte under, byte alpha) => (byte)(((colour * alpha) + (under * (255 - alpha)) + 127) / 255);

    private sealed class Recipe(MaterialFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var maps = Generator.Generate(For(seed), new GenContext(scratch));
            using var hash = new ContentHash();
            Hash(hash, maps);
            return new PreviewOutput
            {
                Image = Picture(maps),
                Hash = hash.Finish(),
                Metrics = [new("bytes", (maps.Albedo.Length + maps.Normal.Length + maps.Height.Length + maps.OcclusionRoughnessMetallic.Length) * sizeof(float))],
            };
        }

        private MaterialRecipe For(ulong seed) => file.For(Seed.From(seed));
    }
}

// The adapter's own source-generated context, with the shared Recipe-file options: a new Generator adds nothing to PreviewJson.
[JsonSerializable(typeof(MaterialFile))]
internal sealed partial class MaterialFileJson : JsonSerializerContext
{
}
