# Progressive generation: content that arrives while the game runs

Date: 2026-12-18. How shipped engines avoid waiting on generated or compiled content, and what that means for our Generators. Tags: [V] read in the primary source this session, [S] secondary source or search summary (named), [M] memory, [calc] our arithmetic, [A] analysis or assumption of ours. The proposal is [progressive-content.md](../design/progressive-content.md) and [ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md). It builds on [generation-scheduler.md](generation-scheduler.md).

## 1. Where the sample's wait goes

- [V] A tree costs 30 to 36 ms of worker time, 12 to 16 ms of it growth ([nature-results-trees.md](../plans/nature-results-trees.md)). A 1024² twig material costs 1.3 to 1.7 s to bake and 2.1 to 2.2 s with BC7 and mips ([nature-twig-generator.md](nature-twig-generator.md#5-cost-and-start-up)).
- [calc] One material costs about 60 trees. The sample's 18 CPU-layer variants (9 trees, 3 shrubs, 6 rocks) take about 0.5 s of worker time together. Materials fill the rest of the 10.3 s cold wait ([nature-results-content.md](../plans/nature-results-content.md)).
- [V] Tree meshes have no codec, so they regenerate on every start. Warm, the materials come from the Asset Cache and the Assets take about 1 s. Settled then waits on Impostor bakes and texture residency: 41.3 s cold and 14.1 s warm on a laptop RTX 3070 (115 W) machine ([nature-results-baseline.md](../plans/nature-results-baseline.md#start-up)).
- [V] Three below-normal pools run at once: `ForestAssets`' Generation threads (half the cores, 2 to 8), the forest streamer's planner and builders (cores less 4, 2 to 12) and the terrain's 2. [calc] On 16 logical cores that is 23 threads beside 15 Frame workers.

## 2. Stand-ins while content compiles

- [V] Unreal's editor compiles textures, static and skinned meshes asynchronously by default. Each is "replaced by placeholders until they are ready" (`Editor.AsyncTextureCompilation`, `AsyncStaticMeshCompilation`; https://dev.epicgames.com/documentation/unreal-engine/unreal-engine-console-variables-reference). `UTexture::IsDefaultTexture()` says whether the texture is still a placeholder. `FAssetCompilingManager::ProcessAsyncTasks(bLimitExecutionTime)` applies finished results once a frame, under an optional time limit (https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Runtime/Engine/FAssetCompilingManager).
- [V] Unreal's PSO precaching gives a proxy whose pipelines are still compiling three options. It can skip the draw (the default, `r.PSOPrecache.ProxyCreationDelayStrategy` 0), draw the default material (1, static and skinned meshes only), or hitch. All passes of a component, depth, shadow and velocity included, must be ready together, so it never shows in one pass and not another (https://dev.epicgames.com/documentation/unreal-engine/pso-precaching-for-unreal-engine).
- [V] Epic's 2025 blog: streamed objects wait "a few frames" or use the default material. For a material change on a mesh already visible, Epic plans to keep drawing the old material until the new one is ready (https://www.unrealengine.com/en-US/tech-blog/game-engines-and-shader-stuttering-unreal-engines-solution-to-the-problem).
- [V] Unity's editor draws a "plain cyan" placeholder while a shader variant compiles on a job thread. `DrawProcedural` skips the draw instead. Unity warns that a tool which generates data once can bake the placeholder into it (https://docs.unity.com/en-us/engine/6000.0/manual/materials-and-shaders/shaders/shader-troubleshooting/shader-reduce-stalling/asynchronous-shader-compilation/introduction).
- [V] Godot 4.4 precompiles ubershaders at load and draws with them while specialised pipelines compile in the background (https://godotengine.org/releases/4.4/, https://docs.godotengine.org/en/stable/tutorials/performance/pipeline_compilations.html). Dolphin's 2017 hybrid ubershaders did it first, after skipping the draw was rejected for its pop-in (https://dolphin-emu.org/blog/2017/07/30/ubershaders/, read through the Internet Archive).

**For us** [A]: every engine draws something rather than nothing, and the stand-in is the content's own cheap form where one exists. Two rules carry over directly. A result made from a stand-in is never cached, which our Impostor bake already follows ([impostors.md](../design/impostors.md#decisions)). A swap keeps the old look until the new one is whole, in every pass, shadows included.

## 3. Streaming worlds: coarse first, nearest first

- [V] Unreal PCG's runtime generation sets a radius per partition grid size, and cleans up past the radius times a multiplier. Larger grids run first, and smaller grids read their cached output, so tree nodes run before rock and grass nodes. Scheduling weights distance and view direction. Bounds modifiers start generation before a cell enters the frustum, so nothing appears suddenly. Budgets: `pcg.FrameTime` 16.667 ms in play, 16 components generating at once (https://dev.epicgames.com/documentation/unreal-engine/using-pcg-generation-modes-in-unreal-engine).
- [V] Horizon Zero Dawn places 500+ asset types and about 100,000 meshes around the player on the GPU as it moves, at about 250 µs average a frame. Trees use 128 m blocks and grass 32 m blocks. It is deterministic and "locally stable", and it caps itself at 4 emits to prevent GPU spikes (https://www.guerrilla-games.com/read/gpu-based-procedural-placement-in-horizon-zero-dawn).
- [V] No Man's Sky generates "continuously in real-time", from voxels through polygons and texturing to population (https://gdcvault.com/play/1024265/Continuous-World-Generation-in-No). [S] Its regions are 32³ voxels of 1 m with 6 LODs plus a coarser one. Coarse LODs are built first, then refined nearest and in front of the camera first. Coarse terrain carries only large objects, which switch from imposter to mesh. From study notes of the talk (https://www.jianshu.com/p/ea0fbd7abd6d); no slides were reachable.
- [V] Nanite's root page is "always resident, so we always have something to render". Pages stream by LOD-error priority, at most 128 installs a frame (Karis, SIGGRAPH 2021, https://advances.realtimerendering.com/s2021/Karis_Nanite_SIGGRAPH_Advances_2021_final.pdf; CVar reference). Unreal's virtual textures are "reactive" and admit "some visible popping" (https://dev.epicgames.com/documentation/en-us/unreal-engine/streaming-virtual-texturing-in-unreal-engine).

**For us** [A]: coarse-first is a priority band above distance, as our texture Tail already is ([gpu-upload.md](../design/gpu-upload.md)). PCG's tree-before-grass order matches projected size, our existing priority. A material's 64² rung is to its 1024² Recipe what Nanite's root page is to its clusters.

## 4. Trees at run time

- [V] SpeedTree's Compiler bakes billboards, atlases, LOD and wind offline into SRT files. The runtime SDK only picks LOD and animates wind; it grows nothing (https://docs.speedtree.com/doku.php?id=overview_compiler_application, `overview_core_library`). [M] Older SpeedTreeRT built geometry at load time.
- [V] Unreal's Procedural Vegetation Editor (experimental) is offline authoring: "only exported assets should be added" to a world (https://dev.epicgames.com/documentation/unreal-engine/procedural-vegetation-editor-in-unreal-engine).

**For us** [A]: we found no shipped engine that grows trees on the player's machine, so there is no recipe to copy. Our own numbers (section 1) say the mesh is cheap and its materials are not. A coarse rung therefore belongs on the material: `MaterialRecipe` at Size 64 is the same graph at 1/256 of the texels [calc], so it has its own key and no purity cost. The rung must come from the material's Recipe, not the tree's. A `TreeRecipe` nests its material Recipes, so changing them would change the mesh's key. A generic Impostor per species would be an authored stand-in that looks unlike the result. The last mesh level, already drawn until the bake ([impostors.md](../design/impostors.md)), is a better one.

## 5. Gameplay before visuals

- [V] Unreal's `Editor.AsyncStaticMeshPlayInEditorMode` 2 lets play start once the meshes that affect navigation and physics near the player exist, so the player cannot fall through the floor; visuals may arrive late (CVar reference).
- [V] Minecraft's chunks pass through statuses from `empty` to `full`. Only a `full` chunk is "ready and accessible to players", and only entity-ticking chunks run all of the game (https://minecraft.wiki/w/World_generation, https://minecraft.wiki/w/Chunk; a community wiki, not Mojang).
- [V] Unreal's World Partition blocks the game when streaming falls too far behind the player (`wp.Runtime.BlockOnSlowStreaming`, ratio 0.25; CVar reference).

**For us** [A]: gameplay may wait, per region, for what it needs to be exact. Visuals never block it. Under [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) the exact part is small and cheap: a skeleton's growth is 12 to 16 ms of a tree's 30 to 36 ms. Splitting it into its own stage lets the Authority have it without the mesh.

## 6. Budgets and throttles

- [V] Unreal's per-frame caps: async loading 5 ms (15 more for priority loads), level-streaming registration 5 ms, unregistration 1 ms, one landscape grass component created a frame with 4 async tasks, guard bands of 1.3 and 1.4 for hysteresis (CVar reference). Its fade on a Detail Level change is `r.LODFadeTime` 0.25 s, dithered for foliage.
- [V] Unreal's PSO pool takes 75% of hardware threads, at least 2. The docs warn this can contend with foreground threads in gameplay, and suggest more threads while loading and fewer while playing (PSO precaching page).

**For us** [A]: our caps already match in kind (1 to 2 ms integration, 8 MiB and 2 ms upload, one Impostor row and one mesh a Frame). What we lack is one pool sized against the Frame and Tick workers, more threads when nothing is played, and a stop while the Authority is behind. No source we read throttles on the simulation's lag. Unreal throttles by time slice and blocks only when the player outruns content, so our Tick-lag throttle is our own design.

## 7. Ahead of time

- [V] Unreal ships a read-only DDC Pak (`.ddp`) with Epic Games Store installs, so users start without compiling. Epic advises shipping a DDC Pak over copying a whole DDC (https://dev.epicgames.com/documentation/en-us/unreal-engine/using-derived-data-cache-in-unreal-engine). It treats DDC content as disposable, always regenerable from source, as our Asset Cache is.
- [V] Valve's Fossilize records pipelines so they can be replayed "on N devices" without running the game. Steam processes Vulkan shaders in the background since May 2020 (https://github.com/ValveSoftware/Fossilize, https://www.khronos.org/news/permalink/steam-beta-adds-vulkan-shader-processing). [S] Unfinished processing runs before launch.
- [V] Unity 6 warms PSOs while loading (`GraphicsStateCollection.WarmUpProgressively`); Unreal's loading screens wait on `NumPrecompilesRemaining()` (Unity docs; PSO precaching page).

**For us** [A]: three layers, cheapest first. A Pack carries generated entries for Recipes fixed at Cook time, read as a cache tier under the same keys. The menu warms the world's Recipes into the Asset Cache. Generation on the fly behind Ladders stays the base, because a world's Recipes follow its Seed. Impostors may ship too, since a bake from one GPU is already reused on another ([impostors.md](../design/impostors.md)). [calc] A 2048² Impostor is about 10.6 MiB, 2 × 5.3 MiB, so the sample's 18 variants would add about 190 MiB. Materials are cheaper to ship and cost more to make: at most about 5.3 MiB per 1024² material, four maps at 1 byte a texel with mips [calc]. Ship them first.

## Still open

- Does a 64² twig material cost 1/256 of the 1024² one? The bake's raster runs per leaf triangle as well as per texel. Measure it with Bench `Material.*` at Size 64.
- No Man's Sky's budgets and order are secondary only. Horizon does not say how placement hides pop-in.
- Whether the Authority's lag, the Frame's, or both should throttle Generation. Measure on the laptop, where risk 12's contention shows.
