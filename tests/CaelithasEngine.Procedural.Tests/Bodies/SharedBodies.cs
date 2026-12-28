using System.Collections.Concurrent;
using System.Text;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>Body Maps that several tests read, each stage of each body made once a process: a bake is most of such a test's
/// time.</summary>
/// <remarks>A map never changes once made, so any number of tests read one at once. A test asks for no more stages than it reads: rain
/// and drainage are a third of a bake and leave the ground as it is.</remarks>
internal static class SharedBodies
{
    private static readonly BodyStage[] Stages = BodyBakes.DefaultStages();
    private static readonly ConcurrentDictionary<(BodyRecipe Recipe, int Size, int Stages), Lazy<BodyMap>> Made = new();

    /// <summary>The whole map of <paramref name="recipe"/>'s body with <paramref name="size"/> cells along a face, as
    /// <see cref="BodyBakes.BakeNow"/> gives it.</summary>
    public static BodyMap Bake(in BodyRecipe recipe, int size = 64) => Of(recipe, size, Stages.Length);

    /// <summary>The same as far as its ground is finished: worn, without the rain and the drainage that come after.</summary>
    public static BodyMap Ground(in BodyRecipe recipe, int size = 64) => Through<ErosionStage>(recipe, size);

    /// <summary>The same up to one of its stages.</summary>
    public static BodyMap Through<TStage>(in BodyRecipe recipe, int size = 64)
        where TStage : BodyStage => Of(recipe, size, Array.FindIndex(Stages, stage => stage is TStage) + 1);

    /// <summary>The same ground, made anew and not kept: for a test of many bodies that no other test reads.</summary>
    public static BodyMap GroundOnce(in BodyRecipe recipe, int size, GenScratch scratch)
    {
        BodyMap? map = null;
        for (var stage = 0; stage <= Array.FindIndex(Stages, stage => stage is ErosionStage); stage++)
        {
            map = Add(recipe, size, stage, map, scratch);
        }

        return map!;
    }

    private static BodyMap Of(BodyRecipe recipe, int size, int stages) => stages == 0 ? new BodyMap(BodyGrid.Whole(size)) : Made.GetOrAdd(
        (recipe, size, stages),
        static asked => new Lazy<BodyMap>(() =>
        {
            var before = asked.Stages == 1 ? null : Of(asked.Recipe, asked.Size, asked.Stages - 1);
            return Add(asked.Recipe, asked.Size, asked.Stages - 1, before, new GenScratch(1 << 20));
        })).Value;

    private static BodyMap Add(in BodyRecipe recipe, int size, int stage, BodyMap? before, GenScratch scratch)
    {
        var work = new BodyStageRecipe { Work = Stages[stage].For(new BodyInput(recipe.Nearest(nameof(recipe)))), Size = size, BeforeKey = 0, CoarserKey = 0, Before = before };
        var made = new BodyStageGenerator(Stages[stage]).Generate(work, new GenContext(scratch));
        return before is null ? made : before.Overlay(made);
    }

    /// <summary>A map's cells, names and plain values in the order that golden hashes were taken in. Not the bytes of the Asset Cache:
    /// those are packed, and may change with the packer.</summary>
    public static byte[] Plain(BodyMap map)
    {
        var grid = map.Grid;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        foreach (var value in (int[])[1, grid.Size, grid.Side, grid.Rows, grid.Face, grid.Left, grid.Bottom, map.Layers.Count])
        {
            writer.Write(value);
        }

        foreach (var layer in map.Layers)
        {
            var name = Encoding.UTF8.GetBytes(layer.Name);
            writer.Write(name.Length);
            writer.Write(name);
            writer.Write((int)layer.TypeCode);
            writer.Write(layer.Raw);
        }

        return stream.ToArray();
    }
}
