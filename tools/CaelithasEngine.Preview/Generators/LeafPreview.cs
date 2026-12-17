using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Leaves;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A leaf atlas's Recipe file: one of the sample's species, the atlas's size and its leaves along a side.</summary>
/// <param name="Species">broadleaf, birch, lobed or needle.</param>
/// <param name="Size">Texels along a side, a power of two from 16 to 4096.</param>
/// <param name="Cells">Leaves along a side: 1, 2 or 4.</param>
internal sealed record LeafFile(string Species = "broadleaf", int Size = 512, int Cells = 1);

/// <summary>
/// <see cref="LeafGenerator"/>: a 2 × 2 picture of the upper face, the lower face (both over grey), the leaf lit from
/// behind (its transmittance, brightened four times, over black) and the upper face's normal. Its metrics are the
/// measured statistics, the means over the leaves, beside the species' targets (<c>target.*</c>).
/// </summary>
internal sealed class LeafPreview : PreviewGenerator<LeafFile>
{
    private static readonly LeafGenerator Generator = new();
    private static readonly JsonTypeInfo<LeafFile> File = new LeafFileJson(PreviewJson.RecipeOptions()).LeafFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """leaf maps as upper face, lower face, light through and normal: {"species": "broadleaf|birch|lobed|needle", "size": 512, "cells": 1}""";

    protected override JsonTypeInfo<LeafFile> FileType => File;

    protected override PreviewRecipe Prepare(LeafFile file)
    {
        if (file.Species is not ("broadleaf" or "birch" or "lobed" or "needle"))
        {
            throw new RecipeException($"'{file.Species}' is not a leaf species: use broadleaf, birch, lobed or needle.");
        }

        if (file.Size is < 16 or > 4096 || (file.Size & (file.Size - 1)) != 0 || file.Cells is not (1 or 2 or 4) || file.Size / file.Cells < 16)
        {
            throw new RecipeException($"A leaf atlas's size is a power of two from 16 to 4096 and its cells 1, 2 or 4 with 16 texels each, not {file.Size} and {file.Cells}.");
        }

        return new Recipe(file);
    }

    /// <summary>The atlas's four pictures, each at its size.</summary>
    public static RgbaImage Picture(LeafBundle leaves)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        var size = leaves.Size;
        var image = new RgbaImage(size * 2, size * 2);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var t = (y * size) + x;
                var alpha = leaves.Albedo[(t * 4) + 3];
                image.Set(x, y, Over(leaves.Albedo[t * 4], leaves.Albedo[(t * 4) + 1], leaves.Albedo[(t * 4) + 2], alpha, 128));
                image.Set(size + x, y, Over(leaves.BackAlbedo[t * 3], leaves.BackAlbedo[(t * 3) + 1], leaves.BackAlbedo[(t * 3) + 2], alpha, 128));
                image.Set(x, size + y, Over(4 * leaves.Transmittance[t * 3], 4 * leaves.Transmittance[(t * 3) + 1], 4 * leaves.Transmittance[(t * 3) + 2], alpha, 0));
                var nx = leaves.Normal[t * 2];
                var ny = leaves.Normal[(t * 2) + 1];
                var nz = MathF.Sqrt(Math.Max(0f, 1f - (nx * nx) - (ny * ny)));
                image.Set(size + x, size + y, new Rgba(Unit((nx * 0.5f) + 0.5f), Unit((ny * 0.5f) + 0.5f), Unit((nz * 0.5f) + 0.5f)));
            }
        }

        return image;
    }

    /// <summary>The leaves' measured statistics and the species' targets.</summary>
    public static IReadOnlyList<Metric> Metrics(LeafBundle leaves, in LeafRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        double length = 0, aspect = 0, pairs = 0, teeth = 0;
        foreach (var leaf in leaves.Leaves)
        {
            length += leaf.Length * 100;
            aspect += leaf.Aspect;
            pairs += leaf.SecondaryPairs;
            teeth += leaf.TeethPerSide;
        }

        var n = leaves.Leaves.Count;
        double covered = 0, front = 0, back = 0, through = 0;
        for (var t = 0; t < leaves.Size * leaves.Size; t++)
        {
            if (leaves.Albedo[(t * 4) + 3] >= 1)
            {
                covered++;
                front += leaves.Albedo[(t * 4) + 1];
                back += leaves.BackAlbedo[(t * 3) + 1];
                through += leaves.Transmittance[(t * 3) + 1];
            }
        }

        var targets = recipe.Targets;
        covered = Math.Max(covered, 1);
        return
        [
            new("length-cm", Math.Round(length / n, 2)),
            new("aspect", Math.Round(aspect / n, 3)),
            new("vein-pairs", pairs / n),
            new("teeth-per-side", teeth / n),
            new("front-green", Math.Round(front / covered, 4)),
            new("back-green", Math.Round(back / covered, 4)),
            new("through-green", Math.Round(through / covered, 4)),
            new("target.length-cm.min", targets.LengthCm.Min),
            new("target.length-cm.max", targets.LengthCm.Max),
            new("target.aspect.min", targets.Aspect.Min),
            new("target.aspect.max", targets.Aspect.Max),
            new("target.vein-pairs.min", targets.SecondaryPairs.Min),
            new("target.vein-pairs.max", targets.SecondaryPairs.Max),
            new("target.teeth-per-side.min", targets.TeethPerSide.Min),
            new("target.teeth-per-side.max", targets.TeethPerSide.Max),
        ];
    }

    private static Rgba Over(float r, float g, float b, float alpha, byte under)
    {
        var a = Unit(alpha);
        return new Rgba(Blend(Srgb.FromLinear(Math.Clamp(r, 0f, 1f)), under, a), Blend(Srgb.FromLinear(Math.Clamp(g, 0f, 1f)), under, a), Blend(Srgb.FromLinear(Math.Clamp(b, 0f, 1f)), under, a));
    }

    private static byte Unit(float value) => (byte)((Math.Clamp(value, 0f, 1f) * 255f) + 0.5f);

    private static byte Blend(byte colour, byte under, byte alpha) => (byte)(((colour * alpha) + (under * (255 - alpha)) + 127) / 255);

    private sealed class Recipe(LeafFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var recipe = For(seed);
            var leaves = Generator.Generate(recipe, new GenContext(scratch));
            using var hash = new ContentHash();
            hash.Add(leaves.Size);
            hash.Add(leaves.Cells);
            foreach (var map in (float[][])[leaves.Albedo, leaves.BackAlbedo, leaves.Normal, leaves.Height, leaves.Thickness, leaves.Transmittance, leaves.Roughness])
            {
                hash.Add<float>(map);
            }

            return new PreviewOutput { Image = Picture(leaves), Hash = hash.Finish(), Metrics = Metrics(leaves, recipe) };
        }

        private LeafRecipe For(ulong seed)
        {
            var species = file.Species switch
            {
                "birch" => LeafSpecies.Birch(Seed.From(seed)),
                "lobed" => LeafSpecies.Lobed(Seed.From(seed)),
                "needle" => LeafSpecies.Needle(Seed.From(seed)),
                _ => LeafSpecies.Broadleaf(Seed.From(seed)),
            };
            return species with { Size = file.Size, Cells = file.Cells };
        }
    }
}

// The adapter's own source-generated context, with the shared Recipe-file options.
[JsonSerializable(typeof(LeafFile))]
internal sealed partial class LeafFileJson : JsonSerializerContext
{
}
