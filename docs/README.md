# Docs

Every design doc, by area, then the indexes of decisions, analyzer rules, plans and research. Status lines at the top of each doc say what is designed and what is built.

Three areas have an index of their own. A new doc of theirs gets its row there, any other one in the table below.

| Area | Covers |
| --- | --- |
| [Generated bodies](design/index-bodies.md) | The Bake of a planet or moon, its plates, water, rivers, Climate and Surface Classes, its exact and coarse ground, `BodyRecipe` and `BodyScreen` |
| [Terrain](design/index-terrain.md) | The terrain Surface, selection, streaming, culling, materials, and ground that changes while it is drawn |
| [Rendering](design/index-rendering.md) | Vulkan, the render graph, culling, shadows, materials, foliage and grass, water, sky, exposure, HDR, anti-aliasing and upscaling, GPU workarounds |

| Doc | Covers |
| --- | --- |
| [start-here.md](start-here.md) | **The tour of the code for newcomers:** what is built, the packages, a Frame, a Tick and a planet followed through the files, where to look for what |
| [design/overview.md](design/overview.md) | Goals, non-goals, principles, packages, a game in 20 lines |
| [design/architecture.md](design/architecture.md) | Package layers, worlds, memory, time and logging, testing, repo layout, with summaries of the two below |
| [design/app-host.md](design/app-host.md) | The builder, Features, service wiring, `GameContext`, `TickContext` and `FrameContext`, the Authority and Tick Systems, the client and Frame Systems, `TestHost`, process roles, the core split |
| [design/scripted-runs.md](design/scripted-runs.md) | Scripted Runs: steps, exit codes, screenshots (SDR by default, `--hdr` for PQ), timing and goldens |
| [design/run-logs.md](design/run-logs.md) | The log file of every run, Crash Reports, what they hold and leave out, folders and retention, steps and facts, runs that died without a word |
| [design/threading.md](design/threading.md) | Owner threads, worker schedulers, the Frame and the Tick |
| [design/api-guidelines.md](design/api-guidelines.md) | Naming, API shape, docs in code, analyzers, errors, versioning |
| [design/universe.md](design/universe.md) | Rails, Galaxies, Star Systems, Orbital Bodies, Surfaces |
| [design/universe-frames.md](design/universe-frames.md) | Universe Positions, Reference Frames, Universe Time, Zones |
| [design/universe-surfaces.md](design/universe-surfaces.md) | The cube-sphere mapping, Nodes, Detail Level selection and balancing |
| [design/universe-rails.md](design/universe-rails.md) | Kepler solver, physical and pinned orbits, rotation, tilt and tidal lock, the home sky, the rise search |
| [design/universe-systems.md](design/universe-systems.md) | The stellar population, the Habitable Zone, Star System generation, Pins and constraint checks |
| [design/universe-galaxy.md](design/universe-galaxy.md) | The Galaxy's shape, Star Tiers and Sector Blocks, the sky query, glow tiles, star colours |
| [design/procedural.md](design/procedural.md) | Generators: building blocks, Scatter, terrain, sounds, creatures, execution |
| [design/generator-contract.md](design/generator-contract.md) | The Generator contract, Recipes, Seeds, determinism, Golden Tests and Visual Output checks, the Preview tool and its Drift Bound |
| [design/procedural-content.md](design/procedural-content.md) | Scatter, Detail Levels, Mesh Bundles and Impostor requests, rock and material Generators |
| [design/progressive-content.md](design/progressive-content.md) | Generated content arrives coarse first and nearest first, with Ladders, Stand-ins and Readiness, one Generation pool and a throttle |
| [design/progressive-content-kinds.md](design/progressive-content-kinds.md) | Every kind of generated content, from terrain to generative AI: its Ladder, Stand-in, Gameplay stage and Readiness |
| [design/shapes.md](design/shapes.md) | The shape tools: Lofts, Blends, cuts, closed meshes and who made a point, Sheets for what is thin, Profiles for what is flat and sharp, for our Generators and a game's own |
| [design/structures.md](design/structures.md) | What somebody built: the dry stone wall, stone buildings, ruin and growth |
| [design/wood.md](design/wood.md) | Cut wood: logs, posts and sticks, how they burn and are piled, and sawn boards |
| [design/vessels.md](design/vessels.md) | Clay vessels: jugs, bowls and pots, their hollow, dents and worn clay |
| [design/helms.md](design/helms.md) | Helms of beaten metal: closed, open, with a brim; how one sits on a head and what isn't built under it |
| [design/flora-generators.md](design/flora-generators.md) | Tree, bush and grass Generators: skeletons, levels by rule, roots, wind data, colliders |
| [design/flora-surfaces.md](design/flora-surfaces.md) | Leaf, Twig and Bark Generators: leaf outlines and veins, twigs baked into the Leaf Cluster atlas, fracture bark |
| [design/assets.md](design/assets.md) | Names, handles, sources, the Asset Cache, Provenance |
| [design/asset-cook.md](design/asset-cook.md) | `Cook`: importers, import keys, `cook.lock.json`, `--check`, source formats |
| [design/gltf-import.md](design/gltf-import.md) | The `gltf` importer: reader, limits, mesh optimisation, `MeshFile`, materials, textures and their kinds |
| [design/slides-and-swimming.md](design/slides-and-swimming.md) | How a body holds itself while its feet slide, by slope and speed, and while it floats: by strokes, treading water or paddling by its gait |
| [design/body-states.md](design/body-states.md) | What a whole body does, one state at a time: gait, fall, landing, seat, a door; rules, changes that never jump, the way back to a gait |
| [design/clip-import.md](design/clip-import.md) | The `clip` importer: movements out of `.glb` and `.bvh`, bone maps, the shared stance, footfalls, `ClipFile` |
| [design/asset-streaming.md](design/asset-streaming.md) | Streaming priorities, the `Streaming` scheduler, cancellation, byte budgets, residency |
| [design/gpu-upload.md](design/gpu-upload.md) | The Staging Ring, the Upload Budget, transfer-queue ownership, texture and mesh residency, eviction, Packs at runtime |
| [design/physics.md](design/physics.md) | Jolt per Zone, characters, Vehicles, flight model, Mounts and Seats |
| [design/creatures.md](design/creatures.md) | Creatures: the stone walker, how it walks, and how entities get from a Tick to the picture |
| [design/animals.md](design/animals.md) | Animals from a Body Plan: bones, skin and coat of a deer and a horse, and what to keep to in a plan of one's own |
| [design/hair.md](design/hair.md) | Long hair on animals: manes, forelocks, tails, fetlocks; how strips are laid, how they swing, what a game sets |
| [design/tack.md](design/tack.md) | Saddle, bridle, reins, packs and halters on any animal: what a game sets, how they are laid on the skin, where riders go |
| [design/herds.md](design/herds.md) | Steering over open ground, herds of anything that keep together, members that come and go, the reach that brings a muzzle to the grass |
| [design/characters.md](design/characters.md) | Characters and the ground, things and water they meet: what is built, and what stays a game's own rule |
| [design/long-bodies.md](design/long-bodies.md) | Something long that is steered, such as a horse or a hand cart: its shape, bends and slopes, and how much will of its own it has |
| [design/ground-friction.md](design/ground-friction.md) | How slippery each Surface Class is to who walks or rides: mud, scree, a game's own; grip, slopes, a slide that looks like one |
| [design/humans.md](design/humans.md) | Humans: the base data, the Generators, Skeleton and Garments, stage by stage, and the content notice |
| [design/animation.md](design/animation.md) | Skeletons, blending, IK, procedural gaits, animation Detail Levels |
| [design/cloaks.md](design/cloaks.md) | Cloaks: how one is laid over what somebody wears, its strips of bones, its capsules |
| [design/gaits.md](design/gaits.md) | How bodies on two to eight legs walk, trot and run without a clip, and go over from one gait to another |
| [design/seats.md](design/seats.md) | Who sits down, sits and gets up: a bench, a thwart, a horse's back; the way there for any height, feet that stay, exits |
| [design/standing.md](design/standing.md) | Who stays where they are: breathing, shifting the weight, looking round and at who comes |
| [design/staffs.md](design/staffs.md) | Spears, glaives, paddles and sticks from numbers: a shaft and an outline; how a guard holds one that stands on the ground |
| [design/held-chains.md](design/held-chains.md) | Chains held at their other end too: reins, ropes, leashes; slack, taut, taken and let go |
| [design/swinging-chains.md](design/swinging-chains.md) | What hangs and swings: ropes, tails, linked cloth; how a step works, the air at a place, when a far body stops |
| [design/banners.md](design/banners.md) | Banners, flags and pennants: how they are made, their wind, and what they do far away |
| [design/posed-meshes.md](design/posed-meshes.md) | Meshes that bend on bones: the posing pass, their motion, shadows and Detail Levels |
| [design/networking.md](design/networking.md) | Sessions, Transports, Replication, Interest, prediction, Voice Chat transport |
| [design/audio.md](design/audio.md) | Emitters and Playbacks, Room Acoustics, Speech, music, Voice Chat |
| [design/ui-and-input.md](design/ui-and-input.md) | Actions, Glyphs, strings, multi-window, VR input |
| [design/ui-kit.md](design/ui-kit.md) | Screens and controls, Skins, focus and the Active Device, fonts and scale, usability rules, contrast |
| [design/imgui-renderer.md](design/imgui-renderer.md) | Our Dear ImGui renderer: the UI pass, colour, the 1.92 texture protocol, the platform adapter, headless tests |
| [design/platform.md](design/platform.md) | Windows, displays, devices, key labels, text input, focus loss, the contract suite |
| [design/gameplay.md](design/gameplay.md) | Pathfinding, Dialogue, Stats, interaction, inventory, behaviour, saves |
| [design/generative-ai.md](design/generative-ai.md) | Language model and ComfyUI clients, safety, in-game and in-Editor uses |
| [design/editor-and-tools.md](design/editor-and-tools.md) | The Editor, Debug Views, testing helpers, Bench and Preview tools |
| [design/testing-and-ci.md](design/testing-and-ci.md) | What to test and never test, test budgets, rules for every change |
| [design/running-tests.md](design/running-tests.md) | What to run locally and what CI runs, keeping the suite fast |
| [design/ci-pipeline.md](design/ci-pipeline.md) | CI, nightly and release workflows, pipeline rules, answered and open questions |
| [design/gpu-tests.md](design/gpu-tests.md) | `Gpu` tests in CI and their shards, capturing goldens, local runs on a real GPU |
| [design/native-code.md](design/native-code.md) | Our C/C++ shims: thin-shim and pinned-upstream rules, the native quality gates, CodeQL for C/C++, every third-party native library with its commit and licence |
| [design/sample-game.md](design/sample-game.md) | CaelithasKingdoms, the showcase |
| [design/sample-player.md](design/sample-player.md) | The sample's player: what stops them, the mouse, settings, and what a Scripted Run does without |
| [design/sample-worlds.md](design/sample-worlds.md) | Generated bodies and other worlds in the sample: going there and back, landing by day, `--body` |
| [design/sample-measuring.md](design/sample-measuring.md) | The sample's `--measure`: one window, and several settings in one launch |
| [design/roadmap.md](design/roadmap.md) | Milestones, spikes and sample slices |

- [adr/](adr/): decisions that are hard to reverse, one per file.
- [analyzers/](analyzers/): one page per analyzer rule (`CE0002`, `CE0003`, `CE0005`, `CE0007`, `CE0008`, `CE0009`), each with a bad and a good snippet.
- [plans/README.md](plans/README.md): the plan of each milestone and phase, with its slices, session briefs and measured results.
- [research/README.md](research/README.md): cited research behind the decisions, with one index per milestone or phase.
