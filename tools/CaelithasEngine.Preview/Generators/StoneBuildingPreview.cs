using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Structures;

namespace CaelithasEngine.Preview.Generators;

/// <summary>A stone building's Recipe file: one of the Starting Recipes, whole or as a ruin.</summary>
/// <param name="Building"><c>watchtower</c> or <c>cottage</c>.</param>
/// <param name="Ruined">Whether one corner has come down and lichen, moss and sod grow on what is left.</param>
internal sealed record StoneBuildingFile(string Building = "watchtower", bool Ruined = false);

/// <summary><see cref="StoneBuildingGenerator"/> in the tool: all panels as one mesh, its masks painted.</summary>
internal sealed class StoneBuildingPreview : PreviewGenerator<StoneBuildingFile>
{
    private static readonly StoneBuildingGenerator Generator = new();
    private static readonly JsonTypeInfo<StoneBuildingFile> File = new StoneBuildingFileJson(PreviewJson.RecipeOptions()).StoneBuildingFile;

    public override string Id => Generator.Id;

    public override int Version => Generator.Version;

    public override int LookRevision => Generator.LookRevision;

    public override string Summary => """a stone building: {"building": "watchtower" or "cottage", "ruined": false}""";

    protected override JsonTypeInfo<StoneBuildingFile> FileType => File;

    protected override PreviewRecipe Prepare(StoneBuildingFile file) => file.Building is "watchtower" or "cottage"
        ? new Recipe(file)
        : throw new RecipeException($"There is no building \"{file.Building}\"; write \"watchtower\" or \"cottage\".");

    private sealed class Recipe(StoneBuildingFile file) : PreviewRecipe
    {
        public override UInt128 Key(ulong seed) => Generator.Key(For(seed));

        public override PreviewOutput Generate(ulong seed, GenScratch scratch)
        {
            var mesh = Whole(Generator.Generate(For(seed), new GenContext(scratch)));
            return MeshPaint.Output(mesh, () => MeshPaint.Repaint(mesh, (slot, vertex) => MeshPaint.Stonework(slot, vertex.Color), _ => false));
        }

        // Small budgets: a cell of the sheet is 256 pixels wide.
        private StoneBuildingRecipe For(ulong seed)
        {
            var recipe = (file.Building == "cottage" ? StoneBuildings.Cottage(Seed.From(seed)) : StoneBuildings.Watchtower(Seed.From(seed))) with { Details = new DetailBudgets(6_000, 3_000, 1_500, 700) };
            return file.Ruined
                ? recipe with
                {
                    Ruin = new StoneRuin([new StoneBreach(2, 0, file.Building == "cottage" ? 9 : 19, 1)]) { Wear = file.Building == "cottage" ? 0.5f : 1.4f },
                    Growth = new StoneGrowth(0.4f, 0.4f, 0.7f),
                }
                : recipe;
        }

        // The panels as one mesh, level by level.
        private static MeshBundle Whole(StoneBuildingBundle building)
        {
            var most = building.Panels.Sum(p => p.Mesh.Levels[0].Indices.Length);
            var scratch = new GenScratch(most * 200);
            var draft = MeshDraft.Take(scratch, most, most);
            var levels = new DetailLevel[MeshBundle.LevelCount];
            for (var n = 0; n < levels.Length; n++)
            {
                draft.Clear();
                for (var slot = StoneBuildingSlots.Stone; slot <= StoneBuildingSlots.Turf; slot++)
                {
                    draft.StartPart(slot);
                    foreach (var panel in building.Panels)
                    {
                        var level = panel.Mesh.Levels[n];
                        foreach (var submesh in level.Submeshes)
                        {
                            for (var i = 0; submesh.Material == slot && i < submesh.IndexCount; i += 3)
                            {
                                var at = (int)submesh.FirstIndex + i;
                                draft.AddTriangle(Corner(ref draft, at), Corner(ref draft, at + 1), Corner(ref draft, at + 2));
                            }

                            int Corner(ref MeshDraft draft, int at)
                            {
                                var vertex = level.Vertices[(int)level.Indices[at]];
                                return draft.AddVertex(vertex with { Position = vertex.Position + panel.Origin });
                            }
                        }
                    }
                }

                levels[n] = draft.ToDetailLevel(0.01f, 1f / (n + 1));
            }

            return MeshBundle.Create(levels, new DetailBudgets(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue), PhysicsDescription.None);
        }
    }
}

[JsonSerializable(typeof(StoneBuildingFile))]
internal sealed partial class StoneBuildingFileJson : JsonSerializerContext
{
}
