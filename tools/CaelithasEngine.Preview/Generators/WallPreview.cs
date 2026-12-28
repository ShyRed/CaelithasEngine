using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Structures;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A wall's Recipe file: one stretch of a dry stone wall on level ground.</summary>
/// <param name="Length">Its length in metres, 2 to 6.</param>
/// <param name="Height">Its height without the cope, in metres.</param>
/// <param name="Fallen">Whether its far end has fallen away.</param>
internal sealed record WallFile(float Length = 4, float Height = 1, bool Fallen = false);

/// <summary><see cref="WallGenerator"/> in the tool: the masks painted as for a rock, over stones tinted one by one.</summary>
internal sealed class WallPreview : PreviewGenerator<WallFile>
{
    private static readonly WallGenerator Generator = new();
    private static readonly JsonTypeInfo<WallFile> File = new WallFileJson(PreviewJson.RecipeOptions()).WallFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """a stretch of dry stone wall: {"length": 4, "height": 1, "fallen": false}""";

    protected override JsonTypeInfo<WallFile> FileType => File;

    protected override PreviewRecipe Prepare(WallFile file) => file is { Length: >= 2 and <= 6, Height: >= 0.4f and <= 2.5f }
        ? new Recipe(file)
        : throw new RecipeException("A wall's preview is 2 to 6 m long and 0.4 to 2.5 m high.");

    private sealed class Recipe(WallFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Generator.Generate(For(seed), new GenContext(scratch)).Stretches[0].Mesh;
            return MeshPaint.Output(mesh, () => MeshPaint.Repaint(mesh, (_, vertex) => MeshPaint.Rock(vertex.Color), _ => false));
        }

        private WallRecipe For(ulong seed)
        {
            var steps = (int)MathF.Ceiling(file.Length * 2);
            var line = ImmutableArray.CreateBuilder<WallPoint>(steps + 1);
            for (var i = 0; i <= steps; i++)
            {
                line.Add(new WallPoint(new Vector3(file.Length * i / steps, 0, 0), Standing: file.Fallen ? Math.Min(1, 1.6f * (steps - i) / steps) : 1));
            }

            return new WallRecipe(Seed.From(seed), line.MoveToImmutable()) { Height = file.Height, Stretch = 8 };
        }
    }
}

[JsonSerializable(typeof(WallFile))]
internal sealed partial class WallFileJson : JsonSerializerContext
{
}
