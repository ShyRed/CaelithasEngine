using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bark;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Trees;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Views;

namespace CaelithasKingdoms.Game;

// The forest's meshes and materials: every Generator of the ForestRecipe run on the Generation Scheduler's threads,
// the material maps read from the Asset Cache when an earlier run stored them, then put on the GPU on the main thread
// once all have arrived, one mesh a Frame. Ready once every mesh exists; the meshes' textures and Impostors then stream in and bake as Views
// draw them. Owned by the main thread.
internal sealed class ForestAssets : IDisposable
{
    // Linear RGB of a rock's stone and of the moss on its upward faces (RockGenerator's masks).
    private static readonly Vector3 Granite = new(0.20f, 0.19f, 0.18f);
    private static readonly Vector3 Sandstone = new(0.30f, 0.24f, 0.17f);
    private static readonly Vector3 Moss = new(0.05f, 0.11f, 0.025f);

    // The rocks' one material: their vertex colours over a plain rough surface.
    private static readonly Material Stone = new() { Roughness = 0.85f };

    private readonly Renderer _renderer;
    private readonly ForestRecipe _recipe;
    private readonly GenerationScheduler _scheduler;
    private readonly Dictionary<UInt128, MaterialTextures> _maps = [];
    private readonly TreeBundle?[] _trees;
    private readonly TreeBundle?[] _shrubs;
    private readonly MeshBundle?[] _rocks;
    private readonly MeshBundle?[] _grass;
    private readonly Dictionary<UInt128, int> _treeKeys = [];
    private readonly Dictionary<UInt128, int> _shrubKeys = [];
    private readonly Dictionary<UInt128, int> _rockKeys = [];
    private readonly Dictionary<UInt128, int> _grassKeys = [];
    private readonly List<Mesh> _made = [];
    private readonly List<Texture> _textures = [];
    private readonly List<Mesh> _variants = [];
    private readonly List<Mesh> _clumps = [];
    private readonly Dictionary<UInt128, Material> _barks = [];
    private readonly Dictionary<UInt128, Material> _leaves = [];
    private Vector2 _crown;
    private int _built;
    private int _waiting;

    public ForestAssets(Renderer renderer, AssetCache cache, ForestRecipe recipe, TimeProvider time)
    {
        _renderer = renderer;
        _recipe = recipe;
        Started = time.GetTimestamp();
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Threads = Math.Clamp(Environment.ProcessorCount / 2, 2, 8), ScratchBytes = 64 << 20, IntegrationBudget = TimeSpan.FromMilliseconds(2) },
            cache);
        var trees = recipe.Trees;
        var shrubs = recipe.Shrubs;
        var rocks = recipe.Rocks;
        var grass = recipe.Grass;
        _trees = new TreeBundle?[trees.Length];
        _shrubs = new TreeBundle?[shrubs.Length];
        _rocks = new MeshBundle?[rocks.Length];
        _grass = new MeshBundle?[grass.Length];

        // The maps first, as they take longest: about a second each at 1024² on one thread.
        var materials = _scheduler.Add(new MaterialTextureGenerator(), new Sink<MaterialRecipe, MaterialTextures>(this, (key, maps) => _maps[key] = maps), MaterialTextures.Codec);
        foreach (var tree in trees)
        {
            Ask(materials, tree.Bark, 2);
            Ask(materials, tree.Leaves, 2);
        }

        foreach (var shrub in shrubs)
        {
            Ask(materials, shrub.Bark, 2);
            Ask(materials, shrub.Leaves, 2);
        }

        foreach (var clump in grass)
        {
            Ask(materials, clump.BladeMaterial, 2);
            Ask(materials, clump.HeadMaterial, 2);
        }

        Ask(_scheduler.Add(new TreeGenerator(), new Sink<TreeRecipe, TreeBundle>(this, (key, tree) => _trees[_treeKeys[key]] = tree)), trees, _treeKeys);
        Ask(_scheduler.Add(new BushGenerator(), new Sink<BushRecipe, TreeBundle>(this, (key, shrub) => _shrubs[_shrubKeys[key]] = shrub)), shrubs, _shrubKeys);
        Ask(_scheduler.Add(new RockGenerator(), new Sink<RockRecipe, MeshBundle>(this, (key, rock) => _rocks[_rockKeys[key]] = rock)), rocks, _rockKeys);
        Ask(_scheduler.Add(new GrassGenerator(), new Sink<GrassRecipe, MeshBundle>(this, (key, clump) => _grass[_grassKeys[key]] = clump)), grass, _grassKeys);
    }

    // When generating started, as a TimeProvider timestamp.
    public long Started { get; }

    // Whether every mesh exists: then Variants, Clumps and Canopy hold them.
    public bool IsReady { get; private set; }

    // One mesh per variant of every CPU layer, layer by layer: trees, shrubs, rocks.
    public Mesh[] Variants { get; private set; } = [];

    // The grass layer's Clumps: meadow, then flowering.
    public Mesh[] Clumps { get; private set; } = [];

    // Every texture the materials use, to wait on until each is whole.
    public IReadOnlyList<Texture> Textures => _textures;

    // Each CPU layer's crown at scale 1: the trees' mean, none for shrubs and rocks.
    public CanopyShape[] Canopy { get; private set; } = [];

    // Takes in what the Generation threads finished, within the scheduler's budget, and makes the meshes once all have.
    public void Update()
    {
        if (IsReady)
        {
            return;
        }

        _scheduler.Integrate();
        if (_waiting > 0)
        {
            return;
        }

        IsReady = Build();
    }

    public void Dispose()
    {
        _scheduler.Dispose();
        foreach (var mesh in _made)
        {
            mesh.Dispose();
        }

        _made.Clear();
    }

    // The floor light of the forest's mixed stand under full cover: its species' measured shares of the open sky, closed
    // beech 0.013, young dense Norway spruce 0.04 and closed birch 0.15, weighted by ForestRecipe's 45, 30 and 25 hundredths
    // of the trees, not by crown area (docs/research/nature-forest-light.md). Light adds, so the mean is of transmittance,
    // as the canopy map averages it, not of its log.
    private const float MixedStand = (0.45f * 0.013f) + (0.30f * 0.04f) + (0.25f * 0.15f);

    // Makes one mesh a call, so that no Frame uploads them all; true once every one is made. Trees, shrubs and rocks
    // become the CPU layers' variants in that order, then the grass layer's Clumps.
    private bool Build()
    {
        var step = _built++;
        var trees = _recipe.Trees;
        if (step < trees.Length)
        {
            var tree = _trees[step]!;
            _variants.Add(Made(_renderer.CreateMesh(tree, [Bark(trees[step].Bark), Leaves(trees[step].Leaves)])));
            var mesh = tree.Mesh;
            _crown += new Vector2(Math.Max(mesh.BoundsMax.X - mesh.BoundsMin.X, mesh.BoundsMax.Z - mesh.BoundsMin.Z) * 0.5f, mesh.BoundsMax.Y);
            return false;
        }

        step -= trees.Length;
        var shrubs = _recipe.Shrubs;
        if (step < shrubs.Length)
        {
            _variants.Add(Made(_renderer.CreateMesh(_shrubs[step]!, [Bark(shrubs[step].Bark), Leaves(shrubs[step].Leaves)])));
            return false;
        }

        // Rocks have no texture coordinates: their masks become colours, which multiply a plain rough material.
        step -= shrubs.Length;
        var rocks = _recipe.Rocks;
        if (step < rocks.Length)
        {
            var colour = rocks[step].Shape == RockShape.Slab ? Sandstone : Granite;
            _variants.Add(Made(_renderer.CreateMesh(_rocks[step]!.Recolour(v => Paint(v.Color, colour)), [Stone])));
            return false;
        }

        step -= rocks.Length;
        var grass = _recipe.Grass;
        if (step < grass.Length)
        {
            var blade = Blade(grass[step].BladeMaterial);
            var head = Blade(grass[step].HeadMaterial);
            _clumps.Add(Made(_renderer.CreateMesh(_grass[step]!, [blade, head], VertexKind.Foliage)));
            return false;
        }

        _crown /= trees.Length;
        Variants = [.. _variants];
        Clumps = [.. _clumps];
        Canopy = [new CanopyShape(_crown.X * 0.8f, _crown.Y, MixedStand), default, default];
        _maps.Clear();
        return true;
    }

    // The species' generated bark tiles by their material's key: each is square on the trunk, as the tree's
    // BarkTileMetres is the tile's, and its parallax reaches the tile's true relief.
    private static readonly Dictionary<UInt128, BarkRecipe> BarkTiles = new()
    {
        [new MaterialTextureGenerator().Key(BarkMaterials.Tile(TreeSpecies.BeechBark))] = TreeSpecies.BeechBark,
        [new MaterialTextureGenerator().Key(BarkMaterials.Tile(TreeSpecies.SpruceBark))] = TreeSpecies.SpruceBark,
        [new MaterialTextureGenerator().Key(BarkMaterials.Tile(TreeSpecies.BirchBark))] = TreeSpecies.BirchBark,
    };

    // The trees' and shrubs' bark: a species' bark tile at its true size and relief, or the shrub's older template
    // repeating four times up the stem.
    private Material Bark(in MaterialRecipe recipe)
    {
        var key = new MaterialTextureGenerator().Key(recipe);
        if (!_barks.TryGetValue(key, out var material))
        {
            var maps = _maps[key];
            var orm = Texture(maps.OcclusionRoughnessMetallic);
            var tiled = BarkTiles.TryGetValue(key, out var tile);
            material = new Material
            {
                BaseColorTexture = Texture(maps.Albedo),
                NormalTexture = Texture(maps.Normal),
                MetallicRoughnessTexture = orm,
                OcclusionTexture = orm,
                HeightTexture = Texture(maps.Height),
                Metallic = 1,
                TextureScale = tiled ? new float2(1, 1) : new float2(1, 4),
                HeightScale = tiled ? (float)(BarkMaterials.DepthMetres(tile) / tile.TileMetres) : Material.Default.HeightScale,
            };
            _barks.Add(key, material);
        }

        return material;
    }

    // Leaves: cut out by their coverage, seen from both sides, lit through as foliage, with the atlas's occlusion where
    // leaves overlap and its roughness.
    private Material Leaves(in MaterialRecipe recipe)
    {
        var key = new MaterialTextureGenerator().Key(recipe);
        if (!_leaves.TryGetValue(key, out var material))
        {
            var maps = _maps[key];
            var orm = Texture(maps.OcclusionRoughnessMetallic);
            material = new Material
            {
                BaseColorTexture = Texture(maps.Albedo),
                NormalTexture = Texture(maps.Normal),
                MetallicRoughnessTexture = orm,
                OcclusionTexture = orm,
                Metallic = 1,
                AlphaMode = AlphaMode.Mask,
                DoubleSided = true,
                Foliage = true,
            };
            _leaves.Add(key, material);
        }

        return material;
    }

    // A grass blade's or a flower's colour, two-sided foliage.
    private Material Blade(in MaterialRecipe recipe) => new()
    {
        BaseColorTexture = Texture(_maps[new MaterialTextureGenerator().Key(recipe)].Albedo),
        DoubleSided = true,
        Foliage = true,
    };

    // As Renderer.CreateMaterial makes them, each texture kept to wait on.
    private Texture Texture(CompressedTexture texture)
    {
        var made = _renderer.CreateTexture(texture);
        _textures.Add(made);
        return made;
    }

    private Mesh Made(Mesh mesh)
    {
        _made.Add(mesh);
        return mesh;
    }

    // A rock vertex's colour from its masks: stone, mossy where it faces up, darker in cavities and on alternate strata.
    private static uint Paint(uint masks, Vector3 stone)
    {
        var up = (masks & 0xFF) / 255f;
        var cavity = ((masks >> 8) & 0xFF) / 255f;
        var layer = (masks >> 16) & 1;
        var moss = Math.Clamp((up - 0.85f) / 0.12f, 0, 1);
        var colour = Vector3.Lerp(stone, Moss, moss) * (1 - (cavity * 0.5f) - (layer * 0.08f));
        return Byte(colour.X) | (Byte(colour.Y) << 8) | (Byte(colour.Z) << 16) | 0xFF00_0000u;

        static uint Byte(float value) => (uint)Math.Clamp(MathF.Round(value * 255), 0, 255);
    }

    private void Ask(GeneratorRequests<MaterialRecipe, MaterialTextures> materials, in MaterialRecipe recipe, float priority)
    {
        var key = materials.Generator.Key(recipe);
        if (!materials.IsRequested(key) && !_maps.ContainsKey(key))
        {
            _waiting++;
            materials.Request(recipe, priority, out _);
        }
    }

    private void Ask<TRecipe, TOutput>(GeneratorRequests<TRecipe, TOutput> requests, IReadOnlyList<TRecipe> recipes, Dictionary<UInt128, int> keys)
        where TRecipe : IRecipe
    {
        for (var i = 0; i < recipes.Count; i++)
        {
            _waiting++;
            keys[requests.Generator.Key(recipes[i])] = i;
            requests.Request(recipes[i], 1, out _);
        }
    }

    // Each output counts down what Build waits for.
    private sealed class Sink<TRecipe, TOutput>(ForestAssets owner, Action<UInt128, TOutput> take) : IGenerationSink<TRecipe, TOutput>
        where TRecipe : IRecipe
    {
        public void Integrate(UInt128 key, in TRecipe recipe, TOutput output)
        {
            take(key, output);
            owner._waiting--;
        }
    }
}
