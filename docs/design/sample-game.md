# Sample game: CaelithasKingdoms

Status: the Dedicated Server runs headless (M0); the Game plays the dawn morning (M2), walks into the forest (M3 slice 23), lets the player go on foot and ride (M4) and visits generated planets (the Worlds phase); much of what this page describes is not built yet · Lives in `samples/CaelithasKingdoms/`

CaelithasKingdoms is the engine's showcase and its toughest test. It is a fantasy adventure in a realistic style: kingdoms, forests, rivers, castles and dungeons on a planet in a generated Star System, with a sky full of real, visitable stars. It uses every engine feature, and every engine milestone ends with something new working in it.

Two rules shape it: graphics are **realistic, not voxel**, and **terrain is never deformed** (no digging, no building into the ground). Everything else should feel like a complete small game, not a tech demo.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Role | Feature showcase and integration test for the engine | Every feature is proven in a real game, not only in unit tests |
| Projects | `CaelithasKingdoms` (rules and content), `CaelithasKingdoms.Game` (exe), `CaelithasKingdoms.DedicatedServer` (exe) | Shows the intended split: shared rules, thin hosts |
| Engine use | Only public engine API, through package-style references | If the sample needs internals, the engine API is missing something |
| Content | Generated from Recipes, plus a small set of CC0/CC BY Assets with a provenance manifest | Shows the procedural pipeline and keeps the repository licence-clean |
| Style | Realistic; the Photoreal Shading Preset by default, with Anime selectable in settings | Shows that presets swap the look without touching content |

## Feature map

What the player sees, and the engine feature it shows:

| In the game | Engine features |
| --- | --- |
| The home body: continents, mountains, rivers, coasts, seen from the ground up to orbit without a loading screen | Universe Positions, Reference Frames, terrain Surface with far Detail Levels, streaming ([universe.md](universe.md), [rendering.md](rendering.md)) |
| A large moon close enough to dominate the night sky, and a ringed gas giant on the horizon | Star System art direction, Rails, gas Surface, Atmosphere scattering |
| Every star can be selected in the star map and flown to with an airship-turned-starship (late game) | Galaxy generation, Sky Objects, Zone hand-off between bodies |
| Dense old forests, meadows, reeds by the river | Flora Generators, Scatter, Impostors, GPU-driven culling ([procedural.md](procedural.md)) |
| Villages and castles with townsfolk going about their day | Building Generators, pathfinding, NPC behaviour, time of day from Rails ([gameplay.md](gameplay.md)) |
| Talking to townsfolk; optional AI-written lines when a model endpoint is configured | Dialogue, Speech, `CaelithasEngine.AI` with written fallback ([generative-ai.md](generative-ai.md)) |
| Health, stamina and skills | Stats, replicated owner-full / others-coarse |
| Horses and stranger mounts generated per region | Creature Generators, Mounts, Seats, gaits ([physics.md](physics.md)) |
| Carts, river boats, gliders and airships | Vehicle Generators, buoyancy, flight model |
| Echoing castle halls, muffled sound behind doors, the hush of a cave | Room Acoustics, occlusion ([audio.md](audio.md)) |
| Talking to friends: their voices echo with you in a cave and fade behind walls | Voice Chat through Room Acoustics |
| Music that follows exploration, danger and towns | Music director, procedural stems |
| Splitscreen for up to four Local Players, shared-camera mode, LAN and internet play, Dedicated Server | Sessions, Transports, Replication, Interest ([networking.md](networking.md)) |
| Full gamepad play, Light and Dark menus, rebinding with Glyphs | UI kit, Actions, Glyphs ([ui-and-input.md](ui-and-input.md)) |
| HDR on capable displays; a VR mode for exploring and flying | HDR output, `CaelithasEngine.XR` |
| Press F1: the Editor opens on the running game, with Debug Views and live Recipe tweaking | Editor, Debug Views, Generator previews, ComfyUI texture generation ([editor-and-tools.md](editor-and-tools.md)) |
| Saves that are small because generated content regenerates | Saves, pure Generators |

## Shape of the code

```text
samples/CaelithasKingdoms/
  CaelithasKingdoms/                    library: rules, Recipes, content registration, Dialogue graphs, Stats
  CaelithasKingdoms.Game/               exe: UseGameDefaults(), menus, HUD, settings screens
  CaelithasKingdoms.DedicatedServer/    exe: UseServerDefaults() and the shared rules
  assets/                               the few hand-made or CC0 Assets, with provenance.json
tests/CaelithasKingdoms.Tests/          rules tests and scripted-run checks
```

`CaelithasKingdoms.Game` is the main menu and the M2 morning: `KingdomsGame.Build(args)` uses `UseGameDefaults()` and shows the BRUTAL splash, then Play, Settings (Skin, UI scale, Confirm swap, pad Glyphs, reduced motion, HDR mode, HDR calibration, Camera, Controls with rebinding rows), Credits and Quit. Settings apply at once and are saved to the player's settings folder (`FileSettingsStore.DefaultPath`) when the player leaves Settings and when the game stops. Its Screens are internal and draw through the UI kit only; the engine's analyzers run on the project. `MainMenuRunTests` (Gpu) drive it by pad, keys and mouse alone in Scripted Runs.

Play starts the moonrise before dawn (M2 slice 20). `DawnWorld.Generate(DawnRecipe.Sample)` builds the home body's Star System, sky and ground from the sample's Recipe; it lives in the headless library, so its rules test without a GPU. The Recipe pins the moon at 5° and our moon's period, sets the moonlight multiplier, and asks the Rise Search for a moonrise at least 3 hours before sunrise at 40° north. The player starts half an hour before moonrise, facing it, on terrain textured from the cooked Pack, with one glTF model 10 m ahead. The Ground Camera walks and turns by Actions (WASD and the arrows, or the sticks). Universe Time runs at 20× and Time Warp (T or the right shoulder) eases to 300×, capped at 60× whenever the sun is above 6° below the horizon (twilight and day), so sunrise never flashes past ([research](../research/dawn-sample.md)). Escape or Start opens the pause Screen: Resume, Settings, Main menu. No Tick System reads Universe Time yet, so the Frame thread keeps it; it moves to the Authority with the first one that does. Dev runs read the Pack from `packs/` beside the executable: cook it there, as the nightly's AOT job does. `DawnRunTests` (Gpu, `LocalGpu`) is M2's exit criterion: one Scripted Run plays the whole morning with fake time and keeps its screenshots at night, at moonrise and after sunrise for a person. Since the CI tiers it runs on a real GPU only, as the smoke run a rendering or sample PR reports ([gpu-tests.md](gpu-tests.md#local-real-gpu-runs)); its goldens are retired.

`CaelithasKingdoms.DedicatedServer` is already a real host. Its `Program.cs` is a dozen lines: `UseServerDefaults()`, the library's `UseKingdoms()` Feature (a few Realms and a `TaxSystem` Tick System), a settings file, and signal handlers that call `RequestStop()`. `tests/CaelithasKingdoms.Tests` tests the rules through `TestHost`, the way a game would.

The sample follows the engine's own rules: no allocations in hot paths, everything AOT-ready, and it publishes as NativeAOT for both Windows and Linux.

## The forest (M3)

`ForestRecipe` holds the forest's Recipes: three tree species, each with two individuals grown inside a stand and one grown at an edge (N7c), one shrub, a boulder and a slab, the Grass Field and the flower heads' atlas. Trees grow from 292 m, 14 m above the dawn start, so the morning starts on a meadow and the forest stands on the hill to the west-south-west; at full density it holds about 500 trees a hectare. The Scatter gives each tree its Light Context from the trees within 15 m ([procedural-content.md](procedural-content.md#cpu-scatter)), and the context picks the individual: shares of broadleaf, conifer and birch are 45, 30 and 25 inside and 35, 25 and 40 at an edge, where birch is commoner. Edge trees face the gap, and an Open tree draws an edge individual. Fifteen individuals cost cold Settled 20% (#273), so there are nine, as before. A mantle of tall shrubs and young beeches closes the edge down to the meadow ([nature-forest-edge.md](../research/nature-forest-edge.md)), drawn with the shrubs' and an edge beech's meshes at other scales, so it adds none; Low goes without it. `Forest` generates the Assets through a Generation Scheduler and the Asset Cache, then streams the Scatter's Nodes around the player on worker threads and hands each placed Node to the renderer on the main thread, six a Frame. Shrubs and rocks sit a little below their ground points so their downhill side never floats; trees sink their own roots. The trees wear their species' generated parts (N5d): baked Leaf Cluster atlases of generated leaves, fully rough as before, and bark tiles square on the trunk. A tree is a Foliage mesh, which takes no parallax, so the bark's relief shows through its normals and occlusion. The shrub keeps the splatted leaf and bark templates.

The Settings Screen picks the Shading Preset (Photoreal or Anime) and the Graphics Quality:

| Graphics Quality | Render Scale | Sharpness (the scale's rule) | Shadows | Grass | GTAO | MSAA | Parallax steps | Detail Level bias | Density | Reach | Terrain Grid | Edge mantle | Clear water |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Lavapipe (CI) | 100% (TAA off) | – | Minimal | Low, 40 m | Low | Off | 0 | 1 | 35% | 400 m | Full | – | – |
| Low | 50% | 0.5 | Low, 3 cascades | Low, 40 m | Off | Off | 8 | 1 | 60% | 1 km | Half | – | Blended |
| Medium | 67% | 0.5 | Medium, 4 cascades | Medium, 60 m | Medium | Off | 16 | 0.5 | 80% | 1.5 km | Full | Yes | Bent |
| High | 67% | 0.5 | High, 4 cascades | High, 100 m | High | Off | 32 | 0 | 100% | 2 km | Full | Yes | Bent |
| Ultra | 100% | 0.25 | High, 4 cascades | Ultra, 130 m | High | 4× | 32 | −0.5 | 100% | 3 km | Full | Yes | Bent |

**The first start** (#400): while the player has chosen no Quality, `AutomaticQuality` picks one from the GPU the renderer runs on. The setting is then null and is never saved, so the rule runs again at every start and follows a new GPU or `RenderingSettings.Device`. A Quality the player picks in Settings is saved and wins for good; "Automatic" there, which names the Quality it picked, goes back.

| GPU | Quality |
| --- | --- |
| Integrated, whatever memory it reports (the AMD integrated GPU reports 51 GiB, the system's) | Low |
| Discrete under 8 GB | Medium |
| Discrete, 8 GB or more (a laptop RTX 3070) | High |
| Discrete, 24 GB or more (the RTX 5090) | Ultra |
| Virtual, or of no known kind | Low |
| Software renderer | Lavapipe |

Any GPU falls in a row, so none has to be known by name. The limits ([research](../research/nature-first-start-quality.md)): memory is size and not speed, so a slow card with much memory starts too high; a strong integrated GPU starts lower than it could; and the output's size doesn't count, though 4K costs far more than 1080p. High was the default before and left nothing in the file, so a player who had picked it starts with the automatic one until they pick it again. A Scripted Run with no Quality draws at High on every GPU, so it depends on its command line alone. The rule is the sample's: the engine only reports the GPU (`DeviceInfo`).

At Low alone, near trees cast still shadows ([sun-shadows.md](sun-shadows.md#casters)). Trees and bushes there also draw plain Impostors ([impostors.md](impostors.md#plain)), and they and the rocks switch at half the distance past Detail Level 0 (`FarDetailBias` 1, [gpu-culling.md](gpu-culling.md#pass-order)), for the AMD integrated GPU: "Take B, keep the near trees" (the maintainer, 2026-12-24). A bias of 2 for every switch was a little cheaper, but thinned the trees beside the camera ([results](../plans/nature-results-igpu-slices.md#trees-at-low)).

N4a took the budget's Quality table ([visual-foundation-budget.md](../research/visual-foundation-budget.md#proposed-visual-target-and-budget-per-preset)): every Quality but Lavapipe draws under TAA at its Render Scale, which TAA upscales to the output, sharpened as the Render Scale's own rule asks. The upscaler is the player's choice (`RenderingSettings.Upscaler`, FSR 3.1 by `"fsr"`), not the Quality's. `KingdomsGraphics.RenderScale` and `Sharpness` override the Quality's, and changing them leaves the forest placed. One column differs from the budget's, with reasons in [nature-results-baseline.md](../plans/nature-results-baseline.md): cascades stay the Shadow Quality's, since fewer at Medium would move more casters into the cascade drawn every Frame. Clouds are volumetric at High and Ultra, the flat layer at Low and Medium ([#266](https://github.com/ShyRed/CaelithasEngine/issues/266), [clouds-and-weather-look.md](clouds-and-weather-look.md#clouds)), and off on lavapipe.

MSAA is off while TAA is on, so Ultra's 4× is the budget's optional MSAA, waiting for MSAA under TAA. Before TAA, on the forest walk MSAA cost about 1.1 ms of a 4.4 ms Frame on the local GPU and did nothing for cut-out leaves' shimmer in motion. The grass is blades and Grass Cards from each Node's Grass Field ([grass-blades.md](grass-blades.md)); M3's Clumps are gone (N6c-2).

**Wind:** the home's weather over a small map of its own ([wind.md](wind.md#a-body-without-a-body-map)), after a first morning of 7 m/s towards azimuth 75° (`DawnRecipe.Weather`, `FirstMorningHolds`). A `--body` run has its body's own, other worlds none yet. Still under reduced motion. `--wind <m/s>` replaces it all for a run, `0` for still air.

`--settings Quality=Low` starts a run at chosen settings and saves none ([sample-measuring.md](sample-measuring.md#settings-for-a-whole-run)). `--stop <meadow|edge|interior|close|coast|orbit>` (the camera stops, `CameraStop`; `orbit` looks straight down from 400 km above `coast`; `meadow:360` is there 360 minutes after sunrise; `way:54,70,54,1.7,0,60` is 70 m from the start at 54 degrees, looking that way from 1.7 m, level, an hour after sunrise), `--descend <seconds>` (starts the way from `orbit` down to `coast`, Universe Time held, for a `--record` or `--measure` after it), `--face <azimuth>[:<pitch>]`, `--advance <metres>[:<up>]` (with `:12` the eye rises 12 m, until the next stop) and `--measure <seconds>:<path>` are the Scripted Run steps that measure and check it: [m3-results-sample.md](../plans/m3-results-sample.md). `--measure` writes p50 and p95 of the GPU Frame, each pass and the first View's parts, and flags each pass group over its **tripwire**, its share of the Quality's GPU Frame on the RTX 5090 at 1080p output ([nature-tripwires.md](../research/nature-tripwires.md)). `--body <seed>` puts the morning on a generated body, `--structures` adds the field wall and the ruined tower ([structures.md](structures.md)), `--guard` beside it the guard before the tower and an iron hat on its bench ([helms.md](helms.md)), and `--world`, `--go` and `--home` take the player to another world and back: [sample-worlds.md](sample-worlds.md). `--measure 0:` right after Play measures start-up: the forest's Assets and the terrain's first complete view.

## How it grows

Each roadmap milestone ([roadmap.md](roadmap.md)) ends with a **sample slice**: the smallest playable addition that proves the milestone's features together. For example, Milestone 2 ends with standing on the home body before dawn: the moon rises in the east as a thin crescent, the stars fade, and then the sun rises. The moon is a Pin, about 5° across with our moon's 27.3-day sidereal month over a 24-hour day, so it crosses the sky at the pace of ours ([universe-systems.md](universe-systems.md#the-physical-moon-and-the-samples)); the Rise Search picks the place and time.

## Non-goals

- No voxel terrain and no terrain deformation.
- No content copied from any other game: names, lore, art and sounds are made for this sample or are CC0/CC BY with credit.
- No platform-store integration (achievements, store overlays). It can be added by games, not by the sample.
