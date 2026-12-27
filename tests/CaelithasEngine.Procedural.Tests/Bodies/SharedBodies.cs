using System.Collections.Concurrent;
using System.Text;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>Body Maps that several tests read, each baked once a process: a bake is most of such a test's time.</summary>
/// <remarks>A map never changes once made, so any number of tests read one at once. Tests of the Bake itself make their own.</remarks>
internal static class SharedBodies
{
    private static readonly ConcurrentDictionary<(BodyRecipe Recipe, int Size), Lazy<BodyMap>> Baked = new();

    /// <summary>The map of <paramref name="recipe"/>'s body with <paramref name="size"/> cells along a face.</summary>
    public static BodyMap Bake(in BodyRecipe recipe, int size = 64) => Baked.GetOrAdd(
        (recipe, size), static asked => new Lazy<BodyMap>(() => BodyBakes.BakeNow(asked.Recipe, asked.Size, new GenScratch(1 << 20)))).Value;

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
