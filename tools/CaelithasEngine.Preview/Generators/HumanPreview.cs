using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A person's Recipe file: the numbers of <see cref="HumanRecipe"/>, in the clothes of <see cref="HumanLook.Traveller"/>.</summary>
/// <param name="Height">In metres, 1.4 to 2.2.</param>
/// <param name="Male">From a woman's body, 0, to a man's, 1.</param>
/// <param name="Muscle">0 to 1.</param>
/// <param name="Weight">0 to 1.</param>
/// <param name="Legs">Their length, as a factor from 0.85 to 1.15.</param>
/// <param name="Arms">Their length, as a factor from 0.85 to 1.15.</param>
/// <param name="Shoulders">Their width, as a factor from 0.85 to 1.15.</param>
/// <param name="Hips">Their width, as a factor from 0.85 to 1.15.</param>
/// <param name="Head">Its size, as a factor from 0.9 to 1.1.</param>
internal sealed record HumanFile(
    double Height = 1.74, double Male = 0.5, double Muscle = 0.5, double Weight = 0.5, double Legs = 1, double Arms = 1, double Shoulders = 1, double Hips = 1, double Head = 1);

/// <summary><see cref="HumanMeshGenerator"/> in the tool.</summary>
internal sealed class HumanPreview : PreviewGenerator<HumanFile>
{
    private static readonly HumanMeshGenerator Generator = new();
    private static readonly JsonTypeInfo<HumanFile> File = new HumanFileJson(PreviewJson.RecipeOptions()).HumanFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary =>
        """a person in tight clothes: {"height": 1.74, "male": 0.5, "muscle": 0.5, "weight": 0.5, "legs": 1, "arms": 1, "shoulders": 1, "hips": 1, "head": 1}""";

    protected override JsonTypeInfo<HumanFile> FileType => File;

    protected override PreviewRecipe Prepare(HumanFile file)
    {
        try
        {
            Recipe.For(file, 0).Human.Check();
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new RecipeException(exception.Message, exception);
        }

        return new Recipe(file);
    }

    private sealed class Recipe(HumanFile file) : PreviewRecipe
    {
        public static HumanMeshRecipe For(HumanFile file, ulong seed) => new(
            HumanRecipe.From((float)file.Height, Seed.From(seed)) with
            {
                Male = (float)file.Male, Muscle = (float)file.Muscle, Weight = (float)file.Weight, Legs = (float)file.Legs, Arms = (float)file.Arms,
                Shoulders = (float)file.Shoulders, Hips = (float)file.Hips, Head = (float)file.Head,
            },
            HumanLook.Traveller);

        public override UInt128 Key(ulong seed) => Generator.Key(For(file, seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Generator.Generate(For(file, seed), new GenContext(scratch));
            return MeshPaint.Output(mesh, () => mesh);
        }
    }
}

[JsonSerializable(typeof(HumanFile))]
internal sealed partial class HumanFileJson : JsonSerializerContext
{
}
