# Docs

Every design doc, by area. Status lines at the top of each doc say what is designed and what is built.

| Doc | Covers |
| --- | --- |
| [design/overview.md](design/overview.md) | Goals, non-goals, principles, packages, a game in 20 lines |
| [design/architecture.md](design/architecture.md) | Package layers, worlds, memory, time and logging, testing, repo layout, with summaries of the two below |
| [design/app-host.md](design/app-host.md) | The builder, Features, service wiring, `GameContext`, `TickContext` and `FrameContext`, the Authority and Tick Systems, the client and Frame Systems, `TestHost`, process roles, the core split |
| [design/threading.md](design/threading.md) | Owner threads, worker schedulers, the Frame and the Tick |
| [design/api-guidelines.md](design/api-guidelines.md) | Naming, API shape, docs in code, analyzers, errors, versioning |
| [design/universe.md](design/universe.md) | Rails, Galaxies, Star Systems, Orbital Bodies, Surfaces |
| [design/universe-frames.md](design/universe-frames.md) | Universe Positions, Reference Frames, Universe Time, Zones |
| [design/universe-surfaces.md](design/universe-surfaces.md) | The cube-sphere mapping, Nodes, Detail Level selection and balancing |
| [design/universe-rails.md](design/universe-rails.md) | Kepler solver, physical and pinned orbits, rotation, tilt and tidal lock, the home sky, the rise search |
| [design/universe-systems.md](design/universe-systems.md) | The stellar population, the Habitable Zone, Star System generation, Pins and constraint checks |
| [design/procedural.md](design/procedural.md) | Generators, Recipes, Seeds, determinism, building blocks, Detail Levels and Impostors, Scatter |
| [design/terrain.md](design/terrain.md) | Gradient noise and fBm, the terrain Surface, its bounds and Surface Chunks, Generation and Integration, the selection budget |
| [design/assets.md](design/assets.md) | Names, handles, sources, the Asset Cache, Provenance |
| [design/asset-cook.md](design/asset-cook.md) | `Cook`: importers, import keys, `cook.lock.json`, `--check`, source formats |
| [design/gltf-import.md](design/gltf-import.md) | The `gltf` importer: reader, limits, mesh optimisation, `MeshFile`, materials, textures and their kinds |
| [design/asset-streaming.md](design/asset-streaming.md) | Streaming priorities, the `Streaming` scheduler, cancellation, byte budgets, residency |
| [design/rendering.md](design/rendering.md) | Vulkan baseline, render graph, Views, GPU-driven culling, materials, Shading Presets, Surfaces, Atmosphere, Sky Objects, HDR, VR |
| [design/shader-pipeline.md](design/shader-pipeline.md) | Slang compiling on workers, SPIR-V cache keys, the pipeline-cache blob header, permutation tables (split out of rendering.md) |
| [design/device-and-swapchain.md](design/device-and-swapchain.md) | Device check and order, VMA budget, BRUTAL binding coverage, swapchain synchronisation and recreation, validation (split out of rendering.md) |
| [design/hdr-output.md](design/hdr-output.md) | Swapchain format ranking, paper white and peak per OS, the final pass (AgX, UI composite, encodings), SDR fallback (split out of rendering.md) |
| [design/hdr-checklist.md](design/hdr-checklist.md) | The manual check of real HDR output on Windows and Linux: UI at paper white, no clipping below peak, clean SDR fallback, and its results |
| [design/render-graph.md](design/render-graph.md) | Render Phases, Render Plan compilation, barrier rules, the Frame, pooled targets, GPU timings (split out of rendering.md) |
| [design/views-and-depth.md](design/views-and-depth.md) | Camera and View, camera-relative hi/lo transforms, reversed-Z depth, the sky's depth test, the minimal mesh path, what Views share (split out of rendering.md) |
| [design/atmosphere-and-sky.md](design/atmosphere-and-sky.md) | `AtmosphereDesc` and the Atmosphere Generator, the Hillaire tables per body and per View, the CPU reference, units, Sky Objects (split out of rendering.md) |
| [design/physics.md](design/physics.md) | Jolt per Zone, characters, Vehicles, flight model, Mounts and Seats |
| [design/animation.md](design/animation.md) | Skeletons, blending, IK, procedural gaits, animation Detail Levels |
| [design/networking.md](design/networking.md) | Sessions, Transports, Replication, Interest, prediction, Voice Chat transport |
| [design/audio.md](design/audio.md) | Emitters and Playbacks, Room Acoustics, Speech, music, Voice Chat |
| [design/ui-and-input.md](design/ui-and-input.md) | Actions, Glyphs, strings, multi-window, VR input |
| [design/ui-kit.md](design/ui-kit.md) | Screens and controls, Skins, focus and the Active Device, fonts and scale, usability rules, contrast (split out of ui-and-input.md) |
| [design/imgui-renderer.md](design/imgui-renderer.md) | Our Dear ImGui renderer: the UI pass, colour, the 1.92 texture protocol, the platform adapter, headless tests (split out of ui-and-input.md) |
| [design/platform.md](design/platform.md) | Windows, displays, devices, key labels, text input, focus loss, the contract suite (split out of ui-and-input.md) |
| [design/gameplay.md](design/gameplay.md) | Pathfinding, Dialogue, Stats, interaction, inventory, behaviour, saves |
| [design/generative-ai.md](design/generative-ai.md) | Language model and ComfyUI clients, safety, in-game and in-Editor uses |
| [design/editor-and-tools.md](design/editor-and-tools.md) | The Editor, Debug Views, Scripted Runs, testing helpers, Bench and Preview tools |
| [design/testing-and-ci.md](design/testing-and-ci.md) | What to test and never test, test budgets, CI and release pipelines |
| [design/sample-game.md](design/sample-game.md) | CaelithasKingdoms, the showcase |
| [design/roadmap.md](design/roadmap.md) | Milestones, spikes and sample slices |

- [adr/](adr/): decisions that are hard to reverse, one per file.
- [analyzers/](analyzers/): one page per analyzer rule (`CE0002`, `CE0003`, `CE0005`, `CE0007`, `CE0008`), each with a bad and a good snippet.
- [plans/m0-foundations.md](plans/m0-foundations.md): the plan for milestone M0, its exit criterion and the slice table.
- [plans/m0-slices.md](plans/m0-slices.md): each M0 slice in detail, with what it measured.
- [plans/m1-first-light.md](plans/m1-first-light.md): the plan for milestone M1, its exit criterion and the slice table, and what research changed.
- [plans/m1-slices.md](plans/m1-slices.md), [plans/m1-slices-rendering-and-ui.md](plans/m1-slices-rendering-and-ui.md), [plans/m1-slices-ui-kit.md](plans/m1-slices-ui-kit.md) and [plans/m1-slices-ui-and-sample.md](plans/m1-slices-ui-and-sample.md): each M1 slice in detail, with what it must research first.
- [plans/m2-a-world-to-stand-on.md](plans/m2-a-world-to-stand-on.md): the plan for milestone M2, its exit criterion and the slice table, and what research changed.
- [plans/m2-slices.md](plans/m2-slices.md), [plans/m2-slices-universe.md](plans/m2-slices-universe.md), [plans/m2-slices-assets.md](plans/m2-slices-assets.md), [plans/m2-slices-import.md](plans/m2-slices-import.md), [plans/m2-slices-rendering.md](plans/m2-slices-rendering.md) and [plans/m2-slices-sky.md](plans/m2-slices-sky.md): each M2 slice in detail, with what it must research first.
- [research/](research/): cited research behind the decisions. Claims tagged [M] still need checking against their source. Among them, [research/hdr-calibration.md](research/hdr-calibration.md) (HDR calibration screens: step order, ranges, test patterns) and [research/settings-menus.md](research/settings-menus.md) (accessible settings: reduced motion, UI scale, confirm swap, rebinding) shaped the M1 sample's Settings. For M2: [research/precision-and-rebasing.md](research/precision-and-rebasing.md) (float, double and fixed-point error to 100 kly, reversed-Z), [research/jolt-rebasing.md](research/jolt-rebasing.md) (rebasing a single-precision Jolt scene: options, broadphase, BRUTAL's build), [research/reference-frames.md](research/reference-frames.md) (how Kerbal Space Program and Kitten Space Agency chain frames, ICRF, the IAU pole and prime meridian convention), [research/orbits-and-star-systems.md](research/orbits-and-star-systems.md) (Kepler solving, exact maths, Star System and Galaxy generation, star colours), [research/rails.md](research/rails.md) (Danby's solver and starters, refraction and semi-diameter at the horizon, JPL's approximate elements as golden data), [research/star-systems.md](research/star-systems.md) (Kopparapu's erratum coefficients, Gladman's despin time, Eker, Kroupa, moon stability, planet spacing, and how SpaceEngine and Universe Sandbox let authors set derived values), [research/deterministic-maths.md](research/deterministic-maths.md) (fdlibm's Cody–Waite and Payne–Hanek reduction, what the .NET JIT may fuse or reorder, DetMath's accuracy), [research/cube-sphere-terrain.md](research/cube-sphere-terrain.md) (cube-sphere mappings, CDLOD, chunk budgets), [research/cube-sphere-lod.md](research/cube-sphere-lod.md) (CDLOD's ranges, morph and safe condition at the source; S2's faces, projection, cell numbering and neighbours), [research/atmosphere.md](research/atmosphere.md) (Hillaire tables, absolute units, exposure, the moon and stars), [research/sky-rendering.md](research/sky-rendering.md) (froxel depths for ground views, pre-exposure and FP16 overflow, storage images on lavapipe), [research/asset-import.md](research/asset-import.md) (glTF, KTX2, PNG and Ogg import, licences, streaming) with [research/asset-import-toolchain.md](research/asset-import-toolchain.md) (BC7 and BC5 encoders measured, NVorbis and zstd under NativeAOT, CC0 sources), [research/packs-and-ktx2.md](research/packs-and-ktx2.md) (memory-mapped files under NativeAOT, KTX2 level layout, zip against `.cpack` measured, SharpFuzz under .NET 11), [research/cook-keys.md](research/cook-keys.md) (how Unreal's DDC, Godot's `.import` files, Unity and Bevy key and invalidate imports; content hashes and Git LFS oids), [research/texture-import.md](research/texture-import.md) (sRGB-correct mips, box against Kaiser, normal-map mips that keep length, BC6H encoders and licences, building a native encoder for CI), [research/gltf-import.md](research/gltf-import.md) (GLB layout, accessor and alignment rules, the extensions, CC0 and CC BY sample models, glTF-Validator checks worth porting), [research/views-and-depth.md](research/views-and-depth.md) (what Views share in Unreal and Godot, push constants against a ring for per-draw data, the reversed-Z infinite projection), and [research/terrain-noise.md](research/terrain-noise.md) (OpenSimplex2 against gradient noise with derivatives, the simplex patent's expiry, `pcg3d` and counter-based hashing).
