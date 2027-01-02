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
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// The forest's meshes and materials, each arriving on its own (ADR 0031, docs/design/progressive-content.md): every
// Generator of the ForestRecipe runs on the host's Generation pool, read from the Asset Cache when an earlier run stored
// it. Each material comes at 64², then as named. The coarse rungs and the meshes, each a one-rung Ladder, run in the
// Ground band beside the Surface Chunks and the nearest Nodes, each by its nearest instance's distance over the near
// forest's reach, and no later than NearPriority while its mesh is still to be made, at most CoarseRuns rungs at once
// so the terrain keeps the other threads. The fine maps run in the Placement
// band beside the other Nodes' builds, at most FineRuns at once, nearest first by that distance alone, so neither waits
// for the other. A mesh is made on the main thread, one a Frame, as soon as its own output and a rung of each of its materials exist, and fills its variant
// in the forest's CPU layers, which draw Stand-ins meanwhile. A fine material swaps in once its textures' tails are
// resident, so it shows the same 64² first and sharpens as its levels stream. Owned by the main thread.
internal sealed class ForestAssets : IDisposable
{
    // A material's coarse rung: its Recipe at this size, 1/256 of a 1024² map's texels.
    private const int CoarseSize = 64;

    // Priorities in the Ground band are a distance over the near forest's reach (the grass's), negated, as the near
    // Nodes and the terrain's Surface Chunks take theirs over their own reach (ForestStreamer), so the band orders them on
    // one scale. Every variant is asked for as if 10% of that reach away; a placed Node holding it then ranks it by its
    // nearest instance, and once the near forest is Placed one no placed Node holds runs behind every Surface Chunk, out
    // of view ones included (their priorities reach about -3). Until its mesh exists, the mesh and coarse rungs of a
    // variant a Node holds, or of any before the near forest is Placed, run no later than 10%: they cost tens of
    // milliseconds, and its species draws no Stand-in until one of its variants has a mesh (#219). The fine maps' order
    // takes no such floor.
    private const float NearPriority = -0.1f, FarPriority = -4f;

    // The fine maps, whose coarse rungs show until they come: behind people, animals and forest Nodes that stand near (NearContent), ahead of far Nodes. Which
    // one is asked for goes by what is largest on screen.
    private const float FinePriority = -0.25f;

    // The grass's head atlas: in the Placement band behind the tree meshes, which Placed and Visible wait for, and ahead
    // of the far materials (critique of N6c-2, item 5); the cards draw flat colours until its coarse rung arrives.
    private const float CardPriority = -1f;

    // Texels along a side of the grass's flower head atlas: 4 × 4 cells of 128.
    private const int CardAtlasSize = 512;

    // Coarse rungs asked for at once at most: a tree's bark and leaves rungs take 0.1 to 1 s of a thread warm and up to
    // 4 s cold (#293), and on one scale with the terrain they rank ahead of most of it, so more of them at once delay the
    // terrain's completion, which the near trees stand on (AskCoarse).
    private const int CoarseRuns = 2;

    // Fine maps running at once at most: about 2 s each and never preempted, so the Node builds keep a thread even on a
    // small pool (_fineRuns).
    private const int FineRuns = 3;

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
    private readonly List<Maps> _maps = [];
    private readonly Dictionary<(UInt128 Key, Role Role), Slot> _materials = [];
    private readonly List<Slot> _slots = [];
    private readonly Variant[] _variants;
    private readonly Slot _cards;
    private readonly Dictionary<UInt128, Variant> _meshKeys = [];
    private readonly List<Mesh> _made = [];

    // Every material of the forest's own, coarse rungs that were replaced too.
    private readonly List<Material> _madeMaterials = [];
    private readonly float[] _wanted;
    private readonly double _nearReach;
    private readonly int _fineRuns;
    private readonly int _trees;
    private readonly Material[] _swap = new Material[2];
    private int _frames;
    private bool _nearPlaced;
    private int _built;
    private double3 _eye;

    // logger: hears of a Generator that failed, whose mesh or maps then never arrive (#329).
    public ForestAssets(Renderer renderer, AssetCache cache, GenerationPool pool, ForestRecipe recipe, CpuScatterLayers layers, double nearReach, TimeProvider time, ILogger logger)
    {
        _renderer = renderer;
        _layers = layers;
        _nearReach = nearReach;
        _fineRuns = Math.Clamp(pool.Threads - pool.GroundThreads - 1, 1, FineRuns);
        _time = time;
        Started = time.GetTimestamp();
        _scheduler = new GenerationScheduler(
            new GenerationOptions
            {
                // The coarse rungs and meshes, cheap and what every placed tree needs to show, beside the Surface Chunks
                // and the nearest Nodes; the fine maps beside the other Nodes' builds.
                Band = GenerationBand.Placement,
                CoarseBand = GenerationBand.Ground,
                ScratchBytes = 64 << 20,
                IntegrationBudget = TimeSpan.FromMilliseconds(2),
            },
            cache,
            logger: logger,
            pool: pool);
        _materialRequests = _scheduler.Add(new MaterialTextureGenerator(), new Sink<MaterialRecipe, MaterialTextures>(TakeMaps), MaterialTextures.Codec);
        _treeRequests = _scheduler.Add(new TreeGenerator(), new Sink<TreeRecipe, TreeBundle>((key, tree) => _meshKeys[key].Output = tree));
        _shrubRequests = _scheduler.Add(new BushGenerator(), new Sink<BushRecipe, TreeBundle>((key, shrub) => _meshKeys[key].Output = shrub));
        _rockRequests = _scheduler.Add(new RockGenerator(), new Sink<RockRecipe, MeshBundle>((key, rock) => _meshKeys[key].Output = rock));

        // The grass's flower heads and fallen leaves (CardPriority), then the CPU layers' variants layer by layer: trees,
        // shrubs, rocks.
        _cards = Material(FlowerHeadMaterials.Atlas(recipe.FlowerHeads, CardAtlasSize), Role.Blade);

        var variants = new List<Variant>();
        var trees = recipe.Trees;
        _trees = trees.Length;
        // The floor light of the forest's mixed stand under full cover: its species' measured shares of the open sky,
        // closed beech 0.013, young dense Norway spruce 0.04 and closed birch 0.15, weighted by the stand's shares of the
        // trees, not by crown area (docs/research/nature-forest-light.md). Light adds, so the mean is of transmittance,
        // as the canopy map averages it, not of its log.
        var mixedStand = 0f;
        var shares = 0f;
        for (var species = 0; species < recipe.SpeciesShares.Length; species++)
        {
            mixedStand += recipe.SpeciesShares[species] * FloorLight[species];
            shares += recipe.SpeciesShares[species];
        }

        mixedStand /= shares;
        // Every tree's output at once, about 35 ms each: the near forest's reach (MeshReach), which Placed waits for,
        // needs them all, or their failures.
        for (var i = 0; i < trees.Length; i++)
        {
            var tree = trees[i];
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

        // The last two layers have no meshes of their own: young beeches draw an edge beech's and the mantle the shrubs',
        // at other scales.
        var slot = variants.Count;
        variants[recipe.YoungTree].Slots.Add(slot++);
        for (var i = 0; i < recipe.Shrubs.Length; i++)
        {
            variants[trees.Length + i].Slots.Add(slot++);
        }

        _variants = [.. variants];
        _wanted = new float[slot];
        AskCoarse();

        // The canopy's shape from the tree Recipes, so it never waits for a mesh: their crowns' mean radius and height.
        var crown = Vector2.Zero;
        foreach (var tree in trees)
        {
            crown += new Vector2(tree.Height * tree.CrownRadius, tree.Height);
        }

        crown /= trees.Length;
        Canopy = [new CanopyShape(crown.X * 0.8f, crown.Y, mixedStand), default, default, default, default];
    }

    // When generating started, as a TimeProvider timestamp.
    public long Started { get; }

    // How long until every variant had its own mesh, once they have.
    public TimeSpan? MeshTime { get; private set; }

    // How far a tree draws as a mesh before its Impostor takes over (cull.slang's pick), in metres, the largest over the
    // tree species' individuals: its bounding sphere at scale times the focal length and the Detail Level factor over its
    // last mesh level's switch height. Null until every tree's Generator output exists or its Generator failed, so the
    // reach never grows once known: a failed tree never draws a mesh of its own, and waiting for it would hold the near
    // forest back, and its priorities up, for the whole run (#299). focal: 1 / tan of half the vertical field of view;
    // detail: the factor on the last level's switch distance, from the Quality's DetailBias and FarDetailBias as the renderer
    // applies them to a tree up to a FarDetailBias of 2, past which it holds the last level's switch below Level 0's.
    public double? MeshReach(double focal, double detail, double scale)
    {
        var reach = 0.0;
        foreach (var variant in _variants)
        {
            if (variant.Index >= _trees)
            {
                continue;
            }

            if (variant.Output is not TreeBundle tree)
            {
                if (_treeRequests.HasFailed(variant.Key))
                {
                    continue;
                }

                return null;
            }

            var levels = tree.Mesh.Levels;
            var last = levels[^1].SwitchScreenHeight;
            if (last > 0)
            {
                reach = Math.Max(reach, focal * detail * tree.Mesh.Sphere.W * scale / last);
            }
        }

        return reach;
    }

    // The grass's flower head and fallen leaf atlas as a cut-out material, its coarse rung then its fine maps; null until
    // the first arrives, while the grass draws its cards in flat colours.
    public Material? Cards => _cards.Current;

    // Each CPU layer's crown at scale 1: the trees' mean from their Recipes, none for shrubs and rocks.
    public CanopyShape[] Canopy { get; }

    // Whether every variant has its own mesh and every material its fine maps, and what the placed Nodes hold is whole:
    // each held variant resident with its Impostor settled and its textures at level 0, and the grass's cards. The
    // renderer streams textures and starts bakes only for what a placed Node holds, so a variant never held, or left
    // behind half streamed, as by a jump out of the forest, stays so until a Node holds it and must not count (#314). A
    // bake already queued for one still runs. The Assets' part of the forest's Settled.
    public bool IsSettled
    {
        get
        {
            if (MeshTime is null)
            {
                return false;
            }

            foreach (var slot in _slots)
            {
                if (!slot.IsFine)
                {
                    return false;
                }
            }

            if (!Whole(_cards.Textures))
            {
                return false;
            }

            // Asked of the layers now, not taken from the last Prioritise: a Node placed since may hold more variants. Only
            // while a variant is open, so a forest whose variants are all whole never walks its Nodes here.
            var asked = false;
            for (var v = 0; v < _variants.Length; v++)
            {
                if (IsWhole(_variants[v]))
                {
                    continue;
                }

                if (!asked)
                {
                    _layers.Wanted(_eye, _wanted);
                    asked = true;
                }

                if (Wanted(_variants[v]) > 0)
                {
                    return false;
                }
            }

            return true;
        }
    }

    // Once a Frame, eye an offset from the body's centre in its frame's axes: takes in what the Generation threads
    // finished, within the scheduler's budget; now and then sets each request's priority by what the layers want; then
    // swaps in the fine materials whose textures arrived, and makes at most one mesh. nearPlaced: whether every Node
    // within the near forest's reach has been placed (Readiness.Placed), so a variant none of them holds is not wanted
    // soon, as where the forest does not grow. Until then such a variant keeps its NearPriority: a Frame count would
    // demote the near trees' rungs behind every Surface Chunk before their Nodes arrive (#219). It needs every tree's
    // output or failure (MeshReach), which is asked for at once.
    public void Update(double3 eye, bool nearPlaced)
    {
        _scheduler.Integrate();
        _nearPlaced = nearPlaced;
        _eye = eye;
        if (++_frames % PriorityFrames == 0 && (_layers.Nodes > 0 || nearPlaced))
        {
            Prioritise(eye);
        }

        AskCoarse();
        AskFine();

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

        // After the meshes, which hold them: a forest makes its own at every Play.
        foreach (var material in _madeMaterials)
        {
            _renderer.RemoveMaterial(material);
        }

        _madeMaterials.Clear();
    }

    // A closed stand's floor light by species, broadleaf, conifer and birch, as a share of the open sky.
    private static readonly float[] FloorLight = [0.013f, 0.04f, 0.15f];

    // Each variant's and material's priority, from the layers' projected sizes: nearest first. The fine maps follow the
    // same order without the coarse rungs' floor (AskFine).
    private void Prioritise(double3 eye)
    {
        _layers.Wanted(eye, _wanted);
        foreach (var maps in _maps)
        {
            maps.Priority = maps.CoarsePriority = maps.Cards ? CardPriority : FarPriority;
        }

        for (var v = 0; v < _variants.Length; v++)
        {
            var variant = _variants[v];

            // Its nearest instance's distance, about its largest scale (about 1) over its projected size. Its mesh and
            // coarse rungs run no later than NearPriority until its mesh exists, unless the near forest is Placed without it.
            var wanted = Wanted(variant);
            var held = wanted > 0;
            var size = held ? Math.Max(FarPriority, -(float)(1 / (wanted * _nearReach))) : FarPriority;
            var coarse = variant.Mesh is null && (held || !_nearPlaced) ? Math.Max(size, NearPriority) : size;
            if (variant.Output is null)
            {
                variant.SetPriority(variant.Request, coarse);
            }

            foreach (var slot in variant.Materials)
            {
                if (slot is not null)
                {
                    slot.Maps.Priority = Math.Max(slot.Maps.Priority, size);
                    slot.Maps.CoarsePriority = Math.Max(slot.Maps.CoarsePriority, coarse);
                }
            }
        }

        foreach (var maps in _maps)
        {
            if (maps.CoarseAsked && !maps.CoarseLanded)
            {
                _materialRequests.SetPriority(maps.Request, maps.CoarsePriority);
            }
        }
    }

    // Asks for the nearest coarse rungs not asked for yet, while fewer than CoarseRuns are on their way. One read from the
    // Asset Cache counts too, for a Frame or two.
    private void AskCoarse()
    {
        var running = 0;
        foreach (var maps in _maps)
        {
            // A rung whose Generator failed is given up, so it never holds a place: its meshes wait for its fine maps, and
            // draw nothing if those fail too, as the Recipe is broken.
            // So is one whose fine maps arrived first: they swap in as soon as their tails are resident.
            if (maps.CoarseAsked && !maps.CoarseLanded && (maps.FineArrived || _materialRequests.HasFailed(maps.CoarseKey)))
            {
                maps.CoarseLanded = true;
                _materialRequests.Withdraw(maps.Request);
            }

            running += maps.CoarseAsked && !maps.CoarseLanded ? 1 : 0;
        }

        while (running < CoarseRuns)
        {
            Maps? next = null;
            foreach (var maps in _maps)
            {
                if (!maps.CoarseAsked && !maps.CoarseLanded && !maps.FineArrived && (next is null || maps.CoarsePriority > next.CoarsePriority))
                {
                    next = maps;
                }
            }

            if (next is null)
            {
                return;
            }

            next.CoarseAsked = true;
            if (_materialRequests.RequestLadder([next.Coarse], next.CoarsePriority, out next.Request))
            {
                running++;
            }
            else
            {
                next.CoarseLanded = true;
            }
        }
    }

    // Asks for the nearest fine maps not asked for yet, while fewer than FineRuns are on their way.
    private void AskFine()
    {
        var running = 0;
        foreach (var maps in _maps)
        {
            // A fine map whose Generator failed is abandoned, so it never holds a place: its material stays at 64², and
            // Settled never comes, as the Recipe is broken.
            if (maps.FineAsked && !maps.FineLanded && _materialRequests.HasFailed(maps.Key))
            {
                maps.FineLanded = true;
                _materialRequests.Withdraw(maps.FineRequest);
            }

            running += maps.FineAsked && !maps.FineLanded ? 1 : 0;
        }

        while (running < _fineRuns)
        {
            Maps? next = null;
            foreach (var maps in _maps)
            {
                if (maps.Fine is not null && !maps.FineAsked && (next is null || maps.Priority > next.Priority))
                {
                    next = maps;
                }
            }

            if (next is null)
            {
                return;
            }

            next.FineAsked = true;
            if (_materialRequests.Request(next.Fine!.Value, FinePriority, out next.FineRequest))
            {
                running++;
            }
            else
            {
                next.FineLanded = true;
            }
        }
    }

    // Makes the first variant whose output and materials have arrived: one a call, so no Frame uploads them all. Once the
    // last one is made, MeshTime records when.
    private void Build()
    {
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
            foreach (var at in variant.Slots)
            {
                _layers.SetVariant(at, variant.Mesh);
            }

            _built++;
            break;
        }

        if (_built == _variants.Length)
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
    }

    // The largest projected size of any layer's instance that draws a mesh, 0 when no placed Node holds one.
    private float Wanted(Variant variant)
    {
        var wanted = 0f;
        foreach (var at in variant.Slots)
        {
            wanted = Math.Max(wanted, _wanted[at]);
        }

        return wanted;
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
        // Every material whose fine or coarse Recipe this is: two may share a coarse rung, as Recipes that differ only in
        // size do, and a Recipe of 64² or less is its own coarse rung, which counts as fine.
        foreach (var entry in _maps)
        {
            var fine = key == entry.Key;
            if (!fine && key != entry.CoarseKey)
            {
                continue;
            }

            entry.FineLanded |= fine;
            entry.FineArrived |= fine;
            entry.CoarseLanded |= key == entry.CoarseKey;
            foreach (var slot in _slots)
            {
                if (slot.Maps != entry)
                {
                    continue;
                }

                if (fine)
                {
                    slot.Pending = Made(slot.Make(_renderer, maps, coarse: false, slot.PendingTextures));
                }
                else if (slot.Current is null)
                {
                    slot.Current = Made(slot.Make(_renderer, maps, coarse: true, slot.Textures));
                }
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

    // Whether a variant's mesh is on the GPU with its Impostor settled and its materials' textures whole.
    private static bool IsWhole(Variant variant)
    {
        if (variant.Mesh is not { IsImpostorSettled: true, IsResident: true })
        {
            return false;
        }

        foreach (var slot in variant.Materials)
        {
            if (slot is not null && !Whole(slot.Textures))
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
            // A Recipe of 64² or less is its own coarse rung, which counts as fine once it arrives.
            var fine = recipe.Size > CoarseSize ? recipe : (MaterialRecipe?)null;
            maps = new Maps(key, fine is null ? recipe : recipe with { Size = CoarseSize }, fine) { Cards = role == Role.Blade };
            maps.Priority = maps.CoarsePriority = maps.Cards ? CardPriority : NearPriority;
            _maps.Add(maps);
            maps.CoarseKey = fine is null ? key : _materialRequests.Generator.Key(maps.Coarse);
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

    private Material Made(Material material)
    {
        _madeMaterials.Add(material);
        return material;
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
        variant.Key = requests.Generator.Key(recipe);
        _meshKeys[variant.Key] = variant;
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

    // One material Recipe's maps: its coarse rung, a one-rung Ladder, and its fine maps, asked for in turn (AskFine);
    // none for a Recipe that is its own coarse rung.
    private sealed class Maps(UInt128 key, MaterialRecipe coarse, MaterialRecipe? fine)
    {
        public UInt128 Key { get; } = key;

        public MaterialRecipe Coarse { get; } = coarse;

        public MaterialRecipe? Fine { get; } = fine;

        // Whether these are the grass's head atlas's maps.
        public bool Cards { get; init; }

        // The fine maps' order (AskFine), by the nearest instance alone, and the coarse rung's, which its meshes still to
        // be made raise (Prioritise).
        public float Priority;

        public float CoarsePriority;

        // The coarse rung's key, its request, whether it was asked for (AskCoarse) and whether it arrived or failed.
        public UInt128 CoarseKey;

        public LadderRequest Request;

        public bool CoarseAsked;

        public bool CoarseLanded;

        public GenerationRequest FineRequest;

        public bool FineAsked;

        // The fine maps arrived, or their Generator failed and they were given up.
        public bool FineLanded;

        // The fine maps arrived.
        public bool FineArrived;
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
                        Thin = true,
                        Coarse = coarse,
                    };
                default:
                    return new Material { BaseColorTexture = Made(maps.Albedo), DoubleSided = true, Foliage = true, Coarse = coarse };
            }
        }
    }

    // One mesh to make: its index, the CPU layers' variants that draw it, its materials, its request and its output.
    private sealed class Variant(int index, Slot? first, Slot? second)
    {
        public int Index { get; } = index;

        // Layer by layer, as CpuScatterLayers counts variants: its own first.
        public List<int> Slots { get; } = [index];

        public Slot?[] Materials { get; } = [first, second];

        public bool Slab { get; init; }

        // Its Recipe's key, which its Generator's requests know it by.
        public UInt128 Key;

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
