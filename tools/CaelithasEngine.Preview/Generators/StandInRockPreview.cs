using System.Globalization;
using System.Numerics;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Preview.Generators;

/// <summary>The stand-in rock's Recipe file.</summary>
/// <param name="Subdivisions">Level 0's icosphere subdivisions, 1 to 6: 4 gives 5,120 triangles; 5 breaks the rock budget.</param>
/// <param name="Roughness">How far the noise moves the surface, as a fraction of the radius, 0 to 0.5.</param>
/// <param name="Material">A material to embed in the GLB, or none.</param>
internal sealed record StandInRockFile(int Subdivisions = 4, double Roughness = 0.25, MaterialFile? Material = null);

/// <summary>The stand-in rock's Recipe: what <see cref="StandInRockGenerator"/> reads.</summary>
internal readonly record struct StandInRockRecipe(Seed Seed, int Subdivisions, double Roughness) : IRecipe
{
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Subdivisions);
        writer.Write(Roughness);
    }
}

/// <summary>
/// A stand-in mesh Generator, until the rock and tree Generators (M3 slices 7 and 9) register theirs: a noise-displaced
/// icosphere whose Detail Levels are one subdivision apart, within <see cref="DetailBudgets.Rock"/>. It exists so the
/// turntable, GLB and sheets have a mesh to show; it is not a rock Generator and is deleted when slice 9 lands.
/// </summary>
internal sealed class StandInRockGenerator : Generator<StandInRockRecipe, MeshBundle>
{
    private static readonly float[] SwitchHeights = [0.5f, 0.25f, 0.12f, 0.06f];

    public override string Id => "stand-in-rock";

    public override int Version => 1;

    public override MeshBundle Generate(in StandInRockRecipe recipe, in GenContext context)
    {
        var (positions, triangles) = Icosahedron();
        var levels = new DetailLevel[MeshBundle.LevelCount];
        var shapes = new (List<double3> Positions, List<int> Triangles)[recipe.Subdivisions + 1];
        shapes[0] = (positions, triangles);
        for (var s = 1; s <= recipe.Subdivisions; s++)
        {
            shapes[s] = Subdivide(shapes[s - 1].Positions, shapes[s - 1].Triangles);
        }

        var shape = NoiseKey.From(recipe.Seed.Derive("shape"));
        var detail = NoiseKey.From(recipe.Seed.Derive("detail"));
        var finest = shapes[recipe.Subdivisions];
        var draft = MeshDraft.Take(context.Scratch, finest.Positions.Count, finest.Triangles.Count);
        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            var (points, indices) = shapes[Math.Max(0, recipe.Subdivisions - level)];
            draft.Clear();
            foreach (var p in points)
            {
                var r = 1 + (recipe.Roughness * (GradientNoise.Sample(shape, p * 1.5) + (0.5 * GradientNoise.Sample(detail, p * 4))));
                var position = new Vector3((float)(p.X * r), (float)(p.Y * r * 0.65), (float)(p.Z * r * 0.85));
                draft.AddVertex(new MeshFileVertex(position, Vector3.Zero, Vector4.Zero, Vector2.Zero, Vector2.Zero, 0, 0));
            }

            for (var t = 0; t < indices.Count; t += 3)
            {
                draft.AddTriangle(indices[t], indices[t + 1], indices[t + 2]);
            }

            draft.Normals();
            draft.ProjectUvs(UvProjection.Box, 1f);
            var vertices = draft.Vertices;
            for (var i = 0; i < vertices.Length; i++)
            {
                // Linear RGBA8: moss on faces that look up, grey-brown stone elsewhere.
                vertices[i] = vertices[i] with { Color = vertices[i].Normal.Y > 0.6f ? 0xFF0A2A10u : 0xFF20262Cu };
            }

            levels[level] = draft.ToDetailLevel(switchScreenHeight: SwitchHeights[level]);
        }

        return MeshBundle.Create(levels, DetailBudgets.Rock, PhysicsDescription.None);
    }

    private static (List<double3> Positions, List<int> Triangles) Icosahedron()
    {
        var t = (1 + Math.Sqrt(5)) / 2;
        double3[] corners =
        [
            new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0),
            new(0, -1, t), new(0, 1, t), new(0, -1, -t), new(0, 1, -t),
            new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1),
        ];
        int[] faces =
        [
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
            1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
            4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        ];
        return ([.. corners.Select(Normalise)], [.. faces]);
    }

    // Splits each triangle into four, with the new corners pushed out onto the unit sphere; winding is kept.
    private static (List<double3> Positions, List<int> Triangles) Subdivide(List<double3> positions, List<int> triangles)
    {
        var points = new List<double3>(positions);
        var result = new List<int>(triangles.Count * 4);
        var middles = new Dictionary<long, int>();
        int Middle(int a, int b)
        {
            var key = ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
            if (!middles.TryGetValue(key, out var index))
            {
                index = points.Count;
                points.Add(Normalise((points[a] + points[b]) * 0.5));
                middles.Add(key, index);
            }

            return index;
        }

        for (var i = 0; i < triangles.Count; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            int ab = Middle(a, b), bc = Middle(b, c), ca = Middle(c, a);
            result.AddRange([a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca]);
        }

        return (points, result);
    }

    private static double3 Normalise(double3 p) => p * (1 / Math.Sqrt((p.X * p.X) + (p.Y * p.Y) + (p.Z * p.Z)));
}

/// <summary>The stand-in rock in the tool: turntables, GLB with an optional embedded material, sheets.</summary>
internal sealed class StandInRockPreview : PreviewGenerator<StandInRockFile>
{
    private static readonly StandInRockGenerator Generator = new();
    private static readonly MaterialGenerator Materials = new();

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """a stand-in mesh until the rock and tree Generators land: {"subdivisions": 4, "roughness": 0.25, "material": {"template": "rock", "size": 64}}""";

    private static readonly JsonTypeInfo<StandInRockFile> File = new StandInRockFileJson(PreviewJson.RecipeOptions()).StandInRockFile;

    private static readonly MaterialPreview MaterialFiles = new();

    protected override JsonTypeInfo<StandInRockFile> FileType => File;

    protected override PreviewRecipe Prepare(StandInRockFile file)
    {
        if (file.Subdivisions is < 1 or > 6 || file.Roughness is < 0 or > 0.5 || double.IsNaN(file.Roughness))
        {
            throw new RecipeException(string.Create(CultureInfo.InvariantCulture,
                $"A stand-in rock has 1 to 6 subdivisions and a roughness from 0 to 0.5, not {file.Subdivisions} and {file.Roughness}."));
        }

        if (file.Material is { } material)
        {
            MaterialFiles.Parse(MaterialPreview.Bytes(material));
        }

        return new Recipe(file);
    }

    private sealed class Recipe(StandInRockFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed)
        {
            var mesh = Generator.Key(For(seed));
            if (Material(seed) is not { } material)
            {
                return mesh;
            }

            var writer = new RecipeWriter(stackalloc byte[64]);
            try
            {
                writer.Write(mesh);
                writer.Write(Materials.Key(material));
                return writer.Hash();
            }
            finally
            {
                writer.Dispose();
            }
        }

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Generator.Generate(For(seed), new GenContext(scratch));
            var material = Material(seed) is { } recipe ? Materials.Generate(recipe, new GenContext(scratch)) : null;
            using var hash = new ContentHash();
            var metrics = new List<Metric>();
            var bytes = 0L;
            for (var level = 0; level < mesh.Levels.Length; level++)
            {
                var detail = mesh.Levels[level];
                hash.Add(detail.Vertices);
                hash.Add(detail.Indices);
                metrics.Add(new(string.Create(CultureInfo.InvariantCulture, $"triangles.{level}"), detail.Triangles));
                metrics.Add(new(string.Create(CultureInfo.InvariantCulture, $"vertices.{level}"), detail.Vertices.Length));
                bytes += (detail.Vertices.Length * 64L) + (detail.Indices.Length * 4L);
            }

            if (material is not null)
            {
                MaterialPreview.Hash(hash, material);
            }

            metrics.Add(new("bytes", bytes));
            return new PreviewOutput { Mesh = mesh, Material = material, Hash = hash.Finish(), Metrics = metrics };
        }

        private StandInRockRecipe For(ulong seed) => new(Seed.From(seed), file.Subdivisions, file.Roughness);

        private MaterialRecipe? Material(ulong seed) => file.Material is { } material
            ? MaterialRecipe.From(material.Template, Seed.From(seed).Derive("material"), material.Size)
            : null;
    }
}

// The adapter's own source-generated context, with the shared Recipe-file options: a new Generator adds nothing to PreviewJson.
[JsonSerializable(typeof(StandInRockFile))]
internal sealed partial class StandInRockFileJson : JsonSerializerContext
{
}
