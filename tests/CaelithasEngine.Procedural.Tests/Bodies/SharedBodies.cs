using System.Collections.Concurrent;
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
}
