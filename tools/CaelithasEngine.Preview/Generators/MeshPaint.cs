using System.Globalization;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Structures;

namespace CaelithasEngine.Preview.Generators;

/// <summary>
/// Shared by the mesh adapters: hashes and measures a Generator's Mesh Bundle, and repaints a copy for review when its
/// vertex colours are data (the flora's Wind Word, a rock's masks), with two-sided Submeshes drawn from both sides.
/// </summary>
/// <remarks>Colours are linear RGBA8 with R in the low byte, worked in integers so pictures hash alike on every OS.</remarks>
internal static class MeshPaint
{
    /// <summary>Bark and stems.</summary>
    public const uint Bark = 0xFF07_0F1Eu;

    /// <summary>Tree and bush leaves.</summary>
    public const uint Leaf = 0xFF04_280Fu;

    /// <summary>Grass blades.</summary>
    public const uint Blade = 0xFF06_3A1Au;

    /// <summary>Flower petals.</summary>
    public const uint Petal = 0xFF0A_95D5u;

    /// <summary>
    /// The output of a mesh Generator: the hash and metrics of its own bundle, and a painted copy to draw, with any slot
    /// it cuts out and any metrics of the Generator's own, such as a tree's branching.
    /// </summary>
    public static PreviewOutput Output(MeshBundle mesh, Func<MeshBundle> painted, Cutout? cutout = null, IEnumerable<Metric>? more = null)
    {
        using var hash = new ContentHash();
        var metrics = new List<Metric>();
        var bytes = 0L;
        for (var level = 0; level < mesh.Levels.Length; level++)
        {
            var detail = mesh.Levels[level];
            hash.Add(detail.Vertices);
            hash.Add(detail.Indices);
            hash.Add(detail.Submeshes);
            metrics.Add(new(string.Create(CultureInfo.InvariantCulture, $"triangles.{level}"), detail.Triangles));
            metrics.Add(new(string.Create(CultureInfo.InvariantCulture, $"vertices.{level}"), detail.Vertices.Length));
            bytes += (detail.Vertices.Length * 64L) + (detail.Indices.Length * 4L);
        }

        metrics.Add(new("bytes", bytes));
        metrics.Add(new("capsules", mesh.Physics.Capsules.Length));
        metrics.AddRange(more ?? []);
        return new PreviewOutput { Painted = painted, Hash = hash.Finish(), Metrics = metrics, Cutout = cutout };
    }

    /// <summary>A copy of <paramref name="mesh"/> with every vertex coloured by its Submesh's slot and its own data.</summary>
    /// <param name="mesh">The Generator's bundle.</param>
    /// <param name="colour">The colour of a vertex in a Submesh of the given material slot.</param>
    /// <param name="twoSided">Whether a slot's triangles are drawn from both sides, as leaves and blades are.</param>
    public static MeshBundle Repaint(MeshBundle mesh, Func<uint, MeshFileVertex, uint> colour, Func<uint, bool> twoSided)
    {
        var most = 0;
        foreach (var level in mesh.Levels)
        {
            most = Math.Max(most, Math.Max(level.Vertices.Length, level.Indices.Length));
        }

        var scratch = new GenScratch(Math.Max(4 << 20, most * 2 * 400));
        var draft = MeshDraft.Take(scratch, most, 2 * most, maxParts: 8);
        var levels = new DetailLevel[mesh.Levels.Length];
        var slots = new uint[most];
        for (var l = 0; l < levels.Length; l++)
        {
            var level = mesh.Levels[l];
            var vertices = level.Vertices;
            var indices = level.Indices;
            foreach (var submesh in level.Submeshes)
            {
                for (var i = 0; i < submesh.IndexCount; i++)
                {
                    slots[indices[(int)submesh.FirstIndex + i]] = submesh.Material;
                }
            }

            draft.Clear();
            for (var v = 0; v < vertices.Length; v++)
            {
                draft.AddVertex(vertices[v] with { Color = colour(slots[v], vertices[v]) });
            }

            foreach (var submesh in level.Submeshes)
            {
                draft.StartPart(submesh.Material);
                for (var i = 0; i < submesh.IndexCount; i += 3)
                {
                    var at = (int)submesh.FirstIndex + i;
                    var (a, b, c) = ((int)indices[at], (int)indices[at + 1], (int)indices[at + 2]);
                    draft.AddTriangle(a, b, c);
                    if (twoSided(submesh.Material))
                    {
                        draft.AddTriangle(a, c, b);
                    }
                }
            }

            levels[l] = draft.ToDetailLevel(level.Error, level.SwitchScreenHeight);
        }

        var unlimited = new DetailBudgets(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
        return MeshBundle.Create(levels, unlimited, PhysicsDescription.None, mesh.Impostor);
    }

    /// <summary>
    /// A flora colour shaded by the Wind Word's lever: darker where a limb or blade is held, lighter where it sways.
    /// </summary>
    public static uint Swaying(uint colour, uint word)
    {
        var lever = word & 0xFF;
        var factor = 140 + (lever * 115 / 255);
        return Scale(colour, factor);
    }

    /// <summary>A rock's masks as colour: stone, green where it faces up, darker in cavities, banded by strata.</summary>
    public static uint Rock(uint masks)
    {
        var (up, cavity, layer) = (masks & 0xFF, (masks >> 8) & 0xFF, (masks >> 16) & 0xFF);
        var (r, g, b) = Mix((50u, 48u, 45u), (12u, 30u, 6u), up);
        var shade = 255 - (cavity / 2) - ((layer & 1) * 20);
        return Scale(r | (g << 8) | (b << 16) | 0xFF00_0000u, shade);
    }

    /// <summary>A stone building's slots and masks as colour: stones tinted one by one, lime, sod, moss and lichen.</summary>
    public static uint Stonework(uint slot, uint masks)
    {
        var (moss, cavity, tint, lichen) = (masks & 0xFF, (masks >> 8) & 0xFF, (masks >> 16) & 0xFF, masks >> 24);
        var bare = slot switch { StoneBuildingSlots.Turf => (14u, 34u, 6u), StoneBuildingSlots.Core => (82u, 76u, 62u), _ => (50u, 47u, 42u) };
        var (r, g, b) = Mix(Mix(bare, (96u, 98u, 66u), lichen * 3 / 4), (12u, 30u, 6u), moss);
        return Scale(r | (g << 8) | (b << 16) | 0xFF00_0000u, 255 - (cavity / 2) - (slot == StoneBuildingSlots.Stone ? tint / 3 : 0));
    }

    private static (uint R, uint G, uint B) Mix((uint R, uint G, uint B) a, (uint R, uint G, uint B) b, uint t) =>
        (((a.R * (255 - t)) + (b.R * t)) / 255, ((a.G * (255 - t)) + (b.G * t)) / 255, ((a.B * (255 - t)) + (b.B * t)) / 255);

    // Scales the colour channels by factor / 255, at most 255 each; alpha stays opaque.
    private static uint Scale(uint colour, uint factor)
    {
        var r = Math.Min(255, (colour & 0xFF) * factor / 255);
        var g = Math.Min(255, ((colour >> 8) & 0xFF) * factor / 255);
        var b = Math.Min(255, ((colour >> 16) & 0xFF) * factor / 255);
        return r | (g << 8) | (b << 16) | 0xFF00_0000u;
    }
}
