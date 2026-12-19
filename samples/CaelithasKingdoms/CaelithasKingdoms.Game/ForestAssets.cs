using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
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

// The forest's meshes and materials, each arriving on its own (ADR 0031, docs/design/progressive-content.md): every
// Generator of the ForestRecipe runs on the host's Generation pool, read from the Asset Cache when an earlier run stored
// it. Each material is a Ladder, its Recipe at 64² and then as named. The coarse rungs and the meshes, each a one-rung
// Ladder, run in the Ground band beside the Surface Chunks and the nearest Nodes, the Clumps' foremost; the fine maps
// run in the Placement band beside the other Nodes' builds; each by its nearest instance's distance. A mesh is made on
// the main thread, one a Frame, as soon as its own output and a rung of each of its materials exist, and fills its variant
// in the forest's CPU layers, which draw Stand-ins meanwhile. A fine material swaps in once its textures' tails are
// resident, so it shows the same 64² first and sharpens as its levels stream. Owned by the main thread.
internal sealed class ForestAssets : IDisposable
{
    // A material's coarse rung: its Recipe at this size, 1/256 of a 1024² map's texels.
    private const int CoarseSize = 64;

    // Priorities are a distance over the forest's reach, negated, as the forest's Nodes and the terrain's Surface Chunks
    // take theirs (ForestStreamer), so each band orders them on one scale. The Clumps, which the Nodes wait for, run as if
    // 5% of the reach away; a variant no Node holds yet as if 10%, the edge of the forest around the player; one placed
    // by its nearest instance; one no placed Node holds at the reach's edge.
    private const float ClumpPriority = -0.05f, NearPriority = -0.1f, FarPriority = -1f;

    // Frames between priority updates from what the layers want.
    private const int PriorityFrames = 15;

    // Linear RGB of a rock's stone and of the moss on its upward faces (RockGenerator's masks).
    private static readonly Vector3 Granite = new(0.20f, 0.19f, 0.18f);
    private static readonly Vector3 Sandstone = new(0.30f, 0.24f, 0.17f);
    private static readonly Vector3 Moss = new(0.05f, 0.11f, 0.025f);

    // The rocks' one material: their vertex colours over a plain rough surface.
    private static readonly Material Stone = new() { Roughness = 0.85f };

    private readonly Renderer _renderer;
    private readonly TimeProvider _time;
    private readonly CpuScatterLayers _layers;
    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _materialRequests;
    private readonly GeneratorRequests<TreeRecipe, TreeBundle> _treeRequests;
    private readonly GeneratorRequests<BushRecipe, TreeBundle> _shrubRequests;
    private readonly GeneratorRequests<RockRecipe, MeshBundle> _rockRequests;
    private readonly GeneratorRequests<GrassRecipe, MeshBundle> _grassRequests;
    private readonly List<Maps> _maps = [];
    private readonly Dictionary<UInt128, (Maps Maps, bool Fine)> _mapKeys = [];
    private readonly Dictionary<(UInt128 Key, Role Role), Slot> _materials = [];
    private readonly List<Slot> _slots = [];
    private readonly Variant[] _variants;
    private readonly Variant[] _clumps;
    private readonly Dictionary<UInt128, Variant> _meshKeys = [];
    private readonly List<Mesh> _made = [];
    private readonly float[] _wanted;
    private readonly double _reach;
    private readonly Material[] _swap = new Material[2];
    private int _frames;
    private int _built;

    public ForestAssets(Renderer renderer, AssetCache cache, GenerationPool pool, ForestRecipe recipe, CpuScatterLayers layers, double reach, TimeProvider time)
    {
        _renderer = renderer;
        _layers = layers;
        _reach = reach;
        _time = time;
        Started = time.GetTimestamp();
        _scheduler = new GenerationScheduler(
            new GenerationOptions
            {
                // The coarse rungs and meshes, cheap and what every placed tree needs to show, beside the Surface Chunks
                // and the nearest Nodes; the fine maps beside the other Nodes' builds, so neither waits for the other.
                Band = GenerationBand.Placement,
                CoarseBand = GenerationBand.Ground,
                ScratchBytes = 64 << 20,
                IntegrationBudget = TimeSpan.FromMilliseconds(2),
            },
            cache,
            pool: pool);
        _materialRequests = _scheduler.Add(new MaterialTextureGenerator(), new Sink<MaterialRecipe, MaterialTextures>(TakeMaps), MaterialTextures.Codec);
        _treeRequests = _scheduler.Add(new TreeGenerator(), new Sink<TreeRecipe, TreeBundle>((key, tree) => _meshKeys[key].Output = tree));
        _shrubRequests = _scheduler.Add(new BushGenerator(), new Sink<BushRecipe, TreeBundle>((key, shrub) => _meshKeys[key].Output = shrub));
        _rockRequests = _scheduler.Add(new RockGenerator(), new Sink<RockRecipe, MeshBundle>((key, rock) => _meshKeys[key].Output = rock));
        _grassRequests = _scheduler.Add(new GrassGenerator(), new Sink<GrassRecipe, MeshBundle>((key, clump) => _meshKeys[key].Output = clump));

        // The Clumps first, then the CPU layers' variants layer by layer: trees, shrubs, rocks.
        var grass = recipe.Grass;
        _clumps = new Variant[grass.Length];
        for (var i = 0; i < grass.Length; i++)
        {
            var clump = new Variant(-1, Material(grass[i].BladeMaterial, Role.Blade), Material(grass[i].HeadMaterial, Role.Blade));
            _clumps[i] = clump;
            Ask(_grassRequests, grass[i], clump, ClumpPriority);
        }

        var variants = new List<Variant>();
        var trees = recipe.Trees;
        foreach (var tree in trees)
        {
            var variant = new Variant(variants.Count, Material(tree.Bark, Role.TreeBark), Material(tree.Leaves, Role.Leaves));
            variants.Add(variant);
            Ask(_treeRequests, tree, variant, NearPriority);
        }

        foreach (var shrub in recipe.Shrubs)
        {
            var variant = new Variant(variants.Count, Material(shrub.Bark, Role.ShrubBark), Material(shrub.Leaves, Role.Leaves));
            variants.Add(variant);
            Ask(_shrubRequests, shrub, variant, NearPriority);
        }

        foreach (var rock in recipe.Rocks)
        {
            var variant = new Variant(variants.Count, null, null) { Slab = rock.Shape == RockShape.Slab };
            variants.Add(variant);
            Ask(_rockRequests, rock, variant, NearPriority);
        }

        _variants = [.. variants];
        _wanted = new float[_variants.Length];
        foreach (var maps in _maps)
        {
            _materialRequests.RequestLadder(maps.Rungs, maps.Priority, out maps.Request);
        }

        // The canopy's shape from the tree Recipes, so it never waits for a mesh: their crowns' mean radius and height.
        var crown = Vector2.Zero;
        foreach (var tree in trees)
        {
            crown += new Vector2(tree.Height * tree.CrownRadius, tree.Height);
        }

        crown /= trees.Length;
        Canopy = [new CanopyShape(crown.X * 0.8f, crown.Y, MixedStand), default, default];
    }

    // When generating started, as a TimeProvider timestamp.
    public long Started { get; }

    // How long until every variant and Clump had its own mesh, once they have.
    public TimeSpan? MeshTime { get; private set; }

    // The grass layer's Clumps, meadow then flowering, once both exist; null until then.
    public Mesh[]? Clumps { get; private set; }

    // Each CPU layer's crown at scale 1: the trees' mean from their Recipes, none for shrubs and rocks.
    public CanopyShape[] Canopy { get; }

    // Whether every variant and Clump has its own mesh, every material its fine maps with each texture whole, and every
    // Impostor is settled: the Assets' part of the forest's Settled.
    public bool IsSettled
    {
        get
        {
            if (MeshTime is null)
            {
                return false;
            }

            foreach (var variant in _variants)
            {
                if (variant.Mesh is { IsImpostorSettled: false } or { IsResident: false })
                {
                    return false;
                }
            }

            foreach (var slot in _slots)
            {
                if (!slot.IsFine || !Whole(slot.Textures))
                {
                    return false;
                }
            }

            return true;
        }
    }

    // Once a Frame, eye an offset from the body's centre in its frame's axes: takes in what the Generation threads
    // finished, within the scheduler's budget; now and then sets each request's priority by what the layers want; then
    // swaps in the fine materials whose textures arrived, and makes at most one mesh.
    public void Update(double3 eye)
    {
        _scheduler.Integrate();
        if (++_frames % PriorityFrames == 0 && _layers.Nodes > 0)
        {
            Prioritise(eye);
        }

        foreach (var slot in _slots)
        {
            if (!slot.IsFine && slot.Pending is not null && Resident(slot.PendingTextures))
            {
                Swap(slot);
            }
        }

        if (MeshTime is null)
        {
            Build();
        }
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

    // Each variant's and material's priority, from the layers' projected sizes: nearest and largest first, Clumps ahead
    // of all. The bands keep meshes and coarse rungs ahead of every fine material.
    private void Prioritise(double3 eye)
    {
        _layers.Wanted(eye, _wanted);
        foreach (var maps in _maps)
        {
            maps.Priority = maps.Clump ? ClumpPriority : FarPriority;
        }

        for (var v = 0; v < _variants.Length; v++)
        {
            var variant = _variants[v];

            // Its nearest instance's distance, about its largest scale (about 1) over its projected size.
            var size = _wanted[v] > 0 ? -(float)(1 / (_wanted[v] * _reach)) : FarPriority;
            if (variant.Output is null)
            {
                variant.SetPriority(variant.Request, size);
            }

            foreach (var slot in variant.Materials)
            {
                if (slot is not null)
                {
                    slot.Maps.Priority = Math.Max(slot.Maps.Priority, size);
                }
            }
        }

        foreach (var maps in _maps)
        {
            _materialRequests.SetPriority(maps.Request, maps.Priority);
        }
    }

    // Makes the first variant whose output and materials have arrived, Clumps first: one a call, so no Frame uploads
    // them all. Once the last one is made, MeshTime records when.
    private void Build()
    {
        if (Clumps is null && _clumps[0].Ready && _clumps[1].Ready)
        {
            var clumps = new Mesh[_clumps.Length];
            for (var i = 0; i < clumps.Length; i++)
            {
                var clump = _clumps[i];
                clump.Mesh = Made(_renderer.CreateMesh((MeshBundle)clump.Output!, [clump.Materials[0]!.Current!, clump.Materials[1]!.Current!], VertexKind.Foliage));
                clumps[i] = clump.Mesh;
            }

            Clumps = clumps;
            _built += clumps.Length;
            return;
        }

        foreach (var variant in _variants)
        {
            if (variant.Mesh is not null || !variant.Ready)
            {
                continue;
            }

            variant.Mesh = Made(variant.Output switch
            {
                TreeBundle tree => _renderer.CreateMesh(tree, [variant.Materials[0]!.Current!, variant.Materials[1]!.Current!]),

                // Rocks have no texture coordinates: their masks become colours, which multiply a plain rough material.
                MeshBundle rock => _renderer.CreateMesh(rock.Recolour(v => Paint(v.Color, variant.Slab ? Sandstone : Granite)), [Stone]),
                _ => throw new InvalidOperationException("A forest variant is a tree, a shrub or a rock."),
            });
            _layers.SetVariant(variant.Index, variant.Mesh);
            _built++;
            break;
        }

        if (_built == _variants.Length + _clumps.Length)
        {
            MeshTime = _time.GetElapsedTime(Started);
        }
    }

    // A fine material in place of its coarse rung, on every mesh that uses it.
    private void Swap(Slot slot)
    {
        slot.IsFine = true;
        slot.Current = slot.Pending;
        slot.Pending = null;
        (slot.Textures, slot.PendingTextures) = (slot.PendingTextures, slot.Textures);
        foreach (var variant in _variants)
        {
            Swap(variant, slot);
        }

        foreach (var clump in _clumps)
        {
            Swap(clump, slot);
        }
    }

    private void Swap(Variant variant, Slot slot)
    {
        if (variant.Mesh is null || (variant.Materials[0] != slot && variant.Materials[1] != slot))
        {
            return;
        }

        _swap[0] = variant.Materials[0]!.Current!;
        _swap[1] = variant.Materials[1]!.Current!;
        variant.Mesh.SetMaterials(_swap);
    }

    // A material's maps arrived: the coarse rung becomes the material its meshes start with, and the fine maps a
    // material that waits until its textures' tails are resident. Each makes only the textures its roles sample.
    private void TakeMaps(UInt128 key, MaterialTextures maps)
    {
        var (entry, fine) = _mapKeys[key];
        foreach (var slot in _slots)
        {
            if (slot.Maps != entry)
            {
                continue;
            }

            if (fine)
            {
                slot.Pending = slot.Make(_renderer, maps, coarse: false, slot.PendingTextures);
            }
            else if (slot.Current is null)
            {
                slot.Current = slot.Make(_renderer, maps, coarse: true, slot.Textures);
            }
        }
    }

    // Whether every texture of a material has its tail on the GPU, so a swap to it shows no untextured Frame.
    private static bool Resident(List<Texture> textures)
    {
        foreach (var texture in textures)
        {
            if (!texture.IsResident)
            {
                return false;
            }
        }

        return true;
    }

    // Whether every texture of a material is whole on the GPU, its level 0 too.
    private static bool Whole(List<Texture> textures)
    {
        foreach (var texture in textures)
        {
            if (texture.ResidentLevel != 0)
            {
                return false;
            }
        }

        return true;
    }

    // The material of a Recipe in a role, made once for every mesh that uses it; its maps a Ladder, asked for once.
    private Slot Material(in MaterialRecipe recipe, Role role)
    {
        var key = _materialRequests.Generator.Key(recipe);
        if (_materials.TryGetValue((key, role), out var slot))
        {
            return slot;
        }

        var maps = _maps.Find(m => m.Key == key);
        if (maps is null)
        {
            maps = new Maps(key, recipe.Size > CoarseSize ? [recipe with { Size = CoarseSize }, recipe] : [recipe]) { Clump = role == Role.Blade };
            maps.Priority = maps.Clump ? ClumpPriority : NearPriority;
            _maps.Add(maps);
            _mapKeys[key] = (maps, true);
            if (maps.Rungs.Length > 1)
            {
                _mapKeys[_materialRequests.Generator.Key(maps.Rungs[0])] = (maps, false);
            }
        }

        slot = new Slot(maps, role);
        _materials.Add((key, role), slot);
        _slots.Add(slot);
        return slot;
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

    private void Ask<TRecipe, TOutput>(GeneratorRequests<TRecipe, TOutput> requests, in TRecipe recipe, Variant variant, float priority)
        where TRecipe : IRecipe
    {
        _meshKeys[requests.Generator.Key(recipe)] = variant;
        // A one-rung Ladder: a mesh is its own coarsest form, so it runs ahead of every fine material of the band, with the
        // coarse rungs, as a tree takes about 30 ms and a fine twig material about 2 s.
        requests.RequestLadder([recipe], priority, out var request);
        variant.Request = request;
        variant.SetPriority = requests.SetPriority;
    }

    // What a material is for: the maps are the same, the factors differ.
    private enum Role
    {
        TreeBark,
        ShrubBark,
        Leaves,
        Blade,
    }

    // One material Recipe's maps: its Ladder, the textures of the coarse rung and of the fine maps once each arrived.
    private sealed class Maps(UInt128 key, MaterialRecipe[] rungs)
    {
        public UInt128 Key { get; } = key;

        public MaterialRecipe[] Rungs { get; } = rungs;

        public bool Clump { get; init; }

        public float Priority;

        public LadderRequest Request;
    }

    // One material in one role: the coarse rung's until the fine maps swap in.
    private sealed class Slot(Maps maps, Role role)
    {
        public Maps Maps { get; } = maps;

        public Material? Current;

        // The fine maps' material, until its textures' tails are resident and it swaps in.
        public Material? Pending;

        // The textures Current and Pending sample.
        public List<Texture> Textures = [];

        public List<Texture> PendingTextures = [];

        public bool IsFine;

        // The trees' and shrubs' bark: the species' bark tiles once, square on the trunk, as the tree's BarkTileMetres is
        // the tile's; the shrub's older template repeating four times up the stem. A tree is a Foliage mesh, which takes no
        // parallax, so the tile's relief shows through its normals and occlusion only. Leaves: cut out by their coverage,
        // seen from both sides, lit through as foliage, fully rough: a baked atlas's own roughness and occlusion turned the
        // canopy blue-grey with sky sheen at the Close stop, away from the Reference Set's greens (N5d's sheets). A grass
        // blade's or a flower's colour: two-sided foliage.
        public Material Make(Renderer renderer, MaterialTextures maps, bool coarse, List<Texture> textures)
        {
            textures.Clear();
            Texture Made(CompressedTexture texture)
            {
                var made = renderer.CreateTexture(texture);
                textures.Add(made);
                return made;
            }

            switch (role)
            {
                case Role.TreeBark or Role.ShrubBark:
                    var orm = Made(maps.OcclusionRoughnessMetallic);
                    return new Material
                    {
                        BaseColorTexture = Made(maps.Albedo),
                        NormalTexture = Made(maps.Normal),
                        MetallicRoughnessTexture = orm,
                        OcclusionTexture = orm,
                        HeightTexture = Made(maps.Height),
                        Metallic = 1,
                        TextureScale = role == Role.TreeBark ? new float2(1, 1) : new float2(1, 4),
                        Coarse = coarse,
                    };
                case Role.Leaves:
                    return new Material
                    {
                        BaseColorTexture = Made(maps.Albedo),
                        NormalTexture = Made(maps.Normal),
                        AlphaMode = AlphaMode.Mask,
                        DoubleSided = true,
                        Foliage = true,
                        Coarse = coarse,
                    };
                default:
                    return new Material { BaseColorTexture = Made(maps.Albedo), DoubleSided = true, Foliage = true, Coarse = coarse };
            }
        }
    }

    // One mesh to make: a CPU layer's variant (its index) or a Clump (-1), its materials, its request and its output.
    private sealed class Variant(int index, Slot? first, Slot? second)
    {
        public int Index { get; } = index;

        public Slot?[] Materials { get; } = [first, second];

        public bool Slab { get; init; }

        public LadderRequest Request;

        // Sets its request's priority through its Generator's requests, whatever their types.
        public Func<LadderRequest, float, bool> SetPriority = null!;

        public object? Output;

        public Mesh? Mesh;

        // Its output and a rung of each of its materials exist.
        public bool Ready => Output is not null && Materials[0] is not { Current: null } && Materials[1] is not { Current: null };
    }

    private sealed class Sink<TRecipe, TOutput>(Action<UInt128, TOutput> take) : IGenerationSink<TRecipe, TOutput>
        where TRecipe : IRecipe
    {
        public void Integrate(UInt128 key, in TRecipe recipe, TOutput output) => take(key, output);
    }
}
