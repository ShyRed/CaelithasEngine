# Research

Cited research behind the decisions, one write-up per topic. Claims tagged [M] still need checking against their source. Add a new write-up as one row in its milestone's table, in alphabetical order, so parallel changes do not collide.

## Foundations, rendering and M1

| Write-up | Covers |
| --- | --- |
| [asset-cache.md](asset-cache.md) | Asset Cache files and the Assets the engine ships |
| [audio-ai-tools.md](audio-ai-tools.md) | Audio, language models and ComfyUI |
| [brutal-splash.md](brutal-splash.md) | The BRUTAL splash and its notices |
| [ci-cd.md](ci-cd.md) | A fast, cheap, trustworthy CI pipeline |
| [glyphs.md](glyphs.md) | Drawing face-button Glyphs in code: trademark risk, SDL face-button labels |
| [gpu-timing.md](gpu-timing.md) | GPU timing, screenshots and image comparison |
| [hdr-calibration.md](hdr-calibration.md) | HDR calibration screens: step order, ranges, test patterns |
| [hdr-output.md](hdr-output.md) | HDR output and the swapchain |
| [hdr-ui-and-agx.md](hdr-ui-and-agx.md) | The UI composite and AgX for HDR peaks |
| [imgui-backends.md](imgui-backends.md) | Dear ImGui backends: our renderer, an SDL3 platform backend, navigation, colour, tests, fonts |
| [imgui-navigation.md](imgui-navigation.md) | Dear ImGui navigation for the UI kit: scoring, overrides, custom controls, tests, mouse |
| [input-and-actions.md](input-and-actions.md) | Input, Actions, rebinding and Glyphs |
| [large-worlds.md](large-worlds.md) | Large worlds: float precision, origins and frames |
| [networking-and-architecture.md](networking-and-architecture.md) | Networking and engine architecture |
| [render-graph.md](render-graph.md) | Render graphs: phases, barriers, resource lifetimes |
| [rendering-hdr-and-lighting.md](rendering-hdr-and-lighting.md) | HDR, VR, lighting and GI |
| [rendering-materials-and-streaming.md](rendering-materials-and-streaming.md) | Materials, streaming, caching |
| [rendering.md](rendering.md) | Vulkan baseline, GPU-driven rendering, vegetation |
| [roslyn-analyzers.md](roslyn-analyzers.md) | Roslyn analyzers that match calls into a third-party static class |
| [screenshots.md](screenshots.md) | Screenshots, image comparison and PNG encoding |
| [sdl3-platform.md](sdl3-platform.md) | SDL3 as the platform layer |
| [settings-menus.md](settings-menus.md) | Accessible settings: reduced motion, UI scale, confirm swap, rebinding |
| [shader-cache.md](shader-cache.md) | Shader compilation and caching |
| [testing.md](testing.md) | A small, fast, behaviour-focused test strategy for humans and AI agents |
| [third-party-notices.md](third-party-notices.md) | Laying out third-party licence notices in a shipped game |
| [ui-accessibility.md](ui-accessibility.md) | UI accessibility and usability: pad, mouse, keyboard, splash and credits |
| [ui-fonts.md](ui-fonts.md) | The default UI body font and its licence |

## M2

| Write-up | Covers |
| --- | --- |
| [asset-import-streaming.md](asset-import-streaming.md) | Streaming, testability, consequences for M2, the toolchain spike |
| [asset-import-toolchain.md](asset-import-toolchain.md) | BC7 and BC5 encoders measured, NVorbis and zstd under NativeAOT, CC0 sources |
| [asset-import.md](asset-import.md) | GlTF, KTX2, PNG and Ogg import, licences |
| [atmosphere.md](atmosphere.md) | Hillaire tables, absolute units, exposure, the moon and stars |
| [auto-exposure.md](auto-exposure.md) | Unreal's histogram eye adaptation, MiniEngine's histogram, FidelityFX SPD, Filament's EV100, dark and light adaptation of the eye, EV100 for day, twilight and night |
| [cook-keys.md](cook-keys.md) | How Unreal's DDC, Godot's `.import` files, Unity and Bevy key and invalidate imports; content hashes and Git LFS oids |
| [cube-sphere-lod.md](cube-sphere-lod.md) | CDLOD's ranges, morph and safe condition at the source; S2's faces, projection, cell numbering and neighbours |
| [cube-sphere-terrain.md](cube-sphere-terrain.md) | Cube-sphere mappings, CDLOD, chunk budgets |
| [dawn-sample.md](dawn-sample.md) | Day length and time warp in shipped games, where a morning should start, walking speed, turning, head bob and field of view for motion comfort |
| [deterministic-maths.md](deterministic-maths.md) | Fdlibm's Cody–Waite and Payne–Hanek reduction, what the .NET JIT may fuse or reorder, DetMath's accuracy |
| [galaxy-and-sky.md](galaxy-and-sky.md) | Milky Way discs, bulge and arms, local star density, dust, bolometric corrections, magnitude to lux, CIE colour data licences, bright-star counts |
| [gltf-import.md](gltf-import.md) | GLB layout, accessor and alignment rules, the extensions, CC0 and CC BY sample models, glTF-Validator checks worth porting |
| [gpu-upload.md](gpu-upload.md) | `minImageTransferGranularity`, queue family ownership transfers, mip choice in Unreal and id Tech, `VK_EXT_memory_budget` on lavapipe, the Asset Cache budget |
| [jolt-rebasing.md](jolt-rebasing.md) | Rebasing a single-precision Jolt scene: options, broadphase, BRUTAL's build |
| [orbits-and-star-systems.md](orbits-and-star-systems.md) | Kepler solving, exact maths, Star System and Galaxy generation, star colours |
| [packs-and-ktx2.md](packs-and-ktx2.md) | Memory-mapped files under NativeAOT, KTX2 level layout, zip against `.cpack` measured, SharpFuzz under .NET 11 |
| [precision-and-rebasing.md](precision-and-rebasing.md) | Float, double and fixed-point error to 100 kly, reversed-Z |
| [rails.md](rails.md) | Danby's solver and starters, refraction and semi-diameter at the horizon, JPL's approximate elements as golden data |
| [reference-frames.md](reference-frames.md) | How Kerbal Space Program and Kitten Space Agency chain frames, ICRF, the IAU pole and prime meridian convention |
| [sky-objects.md](sky-objects.md) | The Moon's albedo, phase law and earthshine, twinkling and reduced motion, solar limb darkening, star splats and the eye's contrast threshold |
| [sky-rendering.md](sky-rendering.md) | Froxel depths for ground views, pre-exposure and FP16 overflow, storage images on lavapipe |
| [star-systems.md](star-systems.md) | Kopparapu's erratum coefficients, Gladman's despin time, Eker, Kroupa, moon stability, planet spacing, and how SpaceEngine and Universe Sandbox let authors set derived values |
| [terrain-noise.md](terrain-noise.md) | OpenSimplex2 against gradient noise with derivatives, the simplex patent's expiry, `pcg3d` and counter-based hashing |
| [terrain-rendering.md](terrain-rendering.md) | The Tile Pool as a storage buffer against an array texture or bindless, hiding CDLOD's far morph, float precision of Node-relative vertices on a planet |
| [texture-import.md](texture-import.md) | SRGB-correct mips, box against Kaiser, normal-map mips that keep length, BC6H encoders and licences, building a native encoder for CI |
| [views-and-depth.md](views-and-depth.md) | What Views share in Unreal and Godot, push constants against a ring for per-draw data, the reversed-Z infinite projection |
| [watertight-terrain-edges.md](watertight-terrain-edges.md) | Why per-Node float offsets crack, GPU RTE's hi/lo encoding in Cesium and Unreal, snapped origins, SPIR-V contraction and identical results |

## M3

| Write-up | Covers |
| --- | --- |
| [bloom-and-night-vision-sources.md](bloom-and-night-vision-sources.md) | Larson's scotopic luminance, Durand and Dorsey's tint, Kirk's and Patry's night models, Jimenez's bloom in his own words, Spencer's PSF, CIE 191's MES2 |
| [bloom-and-night-vision.md](bloom-and-night-vision.md) | Energy-conserving bloom, sun glare, local exposure, scotopic and mesopic vision, flash limits |
| [cpu-scatter.md](cpu-scatter.md) | Matérn hard-core processes and their density cap, Horizon Zero Dawn's and Ghost of Tsushima's placement, neighbourhood reach, Scatter across cube-face edges and corners, and slice 10's measurements |
| [flora-generators.md](flora-generators.md) | ProcThreeTree, space colonisation, Weber–Penn and L-systems; frames by double reflection; Detail Levels from one skeleton and the measured leaf-merge silhouette; colliders, cost, grass blades |
| [flora-wind.md](flora-wind.md) | SpeedTree and Pivot Painter 2 wind data, Crysis and Unity vertex wind, whether a 4-byte Wind Word is enough, the word as built |
| [foliage-msaa-and-cards.md](foliage-msaa-and-cards.md) | Alpha-to-coverage in Vulkan, hashed alpha and its patent, `fwidth` sharpening, MSAA sample counts and lavapipe, Karis-weighted HDR resolve, Hi-Z from multisampled depth |
| [foliage-shading-and-wind.md](foliage-shading-and-wind.md) | Unreal's Two Sided Foliage and Crysis translucency, bounded transmission, specular occlusion, Crysis bend and gusts, wind padding of culling spheres, shadows of moving foliage |
| [forest-review-foliage.md](forest-review-foliage.md) | Grass density and shadows in Ghost of Tsushima, Horizon and Unreal; why the trees look sparse; leaf clusters as SpeedTree advises; what makes the foliage pixelated, and TAA |
| [forest-review-terrain.md](forest-review-terrain.md) | Spacing against measured terrain error (clipmaps, CDLOD, chunked LOD, Cesium, Nanite landscape), a CPU probe of each level's real deviation, and keeping objects on ground whose detail changes |
| [forest-review.md](forest-review.md) | Slice 23's forest: five concerns triaged into fix-before-measuring, soon after M3, or later, with effort, gain and briefs |
| [forest-shadows-sources.md](forest-shadows-sources.md) | Slice 20's sources: Valient's sphere fit and texel snapping, Castaño's PCF taps, depth bias with D32_SFLOAT, Horizon Zero Dawn's casters, cached far cascades in Unreal and Unity, Impostor casters |
| [forest-shadows.md](forest-shadows.md) | Stable cascades, PCF and bias, foliage casters, cached far cascades, far forest shadows |
| [generation-scheduler.md](generation-scheduler.md) | How Unreal's DDC, Houdini and PDG, Godot and Unity merge duplicate requests, cancel them and avoid partial cache entries; one scheduler or two |
| [gpu-driven-culling.md](gpu-driven-culling.md) | Two-pass Hi-Z as shipped, MIN reduction under reversed Z, indirect draw layout, Detail Level fades, culling terrain Nodes |
| [gpu-noise.md](gpu-noise.md) | Integer hashes on both sides, float parity on GPUs, `NoContraction` in Slang, the parity probe and its tolerance |
| [gpu-scatter.md](gpu-scatter.md) | GPU placement in shipped games, GPU-driven culling and compaction, indirect count draws, and the slice 1b spike's measurements |
| [grass-rendering.md](grass-rendering.md) | GPU grass parity (int64, 128-bit limbs, `NoContraction`), density and fade by distance, vertex wind, a triangle cost estimate for 133,000 Clumps, and slice 19's design and measurements |
| [impostor-baking.md](impostor-baking.md) | Run-time Impostor bake scheduling, per-cell dilation and mips, BC7 encoders and licences, blend and parallax details, PBR on the card, fade depth, far proxies |
| [impostors.md](impostors.md) | Octahedral Impostors in Fortnite, SpeedTree and ProcThreeTree, Castaño's alpha mips, and the slice 1a spike's quality, ghosting, fade and cost measurements |
| [leaf-clusters.md](leaf-clusters.md) | Twig and needle cluster atlases as SpeedTree and artists build them, cards sized by leaf area, the silhouette match with cut-outs, the forest's cost before and after |
| [material-generators.md](material-generators.md) | Texture graph ops, exact tiling, CPU against GPU graphs, run-time BC7 encoders and their licences, alpha coverage in mips |
| [mesh-ops.md](mesh-ops.md) | Meshoptimizer across OSes, its tangents against MikkTSpace |
| [pbr-pom-and-presets.md](pbr-pom-and-presets.md) | Filament's BRDF, bindless material records, foliage shading, POM, body-fixed triplanar terrain, Slang Shading Presets, an Anime preset |
| [pom-and-terrain-texturing.md](pom-and-terrain-texturing.md) | POM step counts, mip fade, refinement, depth-write cost, and terrain layer blending as shipped: height blend, biplanar and triplanar costs, whiteout normals, hex-tiling |
| [preview-tool.md](preview-tool.md) | How SpeedTree, Houdini, Substance and Blender batch-run, a bit-exact CPU rasteriser, contact sheets, GLB export, the report schema |
| [reference-image-ci.md](reference-image-ci.md) | Where the 30-minute Gpu job went, sharding and expectation updates in Mesa, Gold triage, Bevy, wgpu and Filament references, llvmpipe determinism and its disk cache, capturing goldens from CI |
| [rock-generators.md](rock-generators.md) | SDF rocks, surface nets against marching cubes and dual contouring, simplification, convex hulls |
| [shading-presets.md](shading-presets.md) | Toon shading on PBR inputs, the Anime tone curve, outlines, per-View Slang link-time shading models, costs |
| [sky-ambient-sources.md](sky-ambient-sources.md) | Slice 21's sources: Hillaire's Sky-View mapping and aerial-perspective depths, Karis's split sum and EnvBRDFApprox, Lagarde's specular occlusion roughness, Ramamoorthi's SH constants and bounds, GTAO multi-bounce and XeGTAO's presets, constants, packing and denoiser, measured moonlight, Epic's exposure ranges |
| [sky-ambient.md](sky-ambient.md) | Skylight as SH from the Sky-View Table, moonlight, GTAO and canopy occlusion, the meter's band, testing Aerial Perspective on terrain |
| [small-flora.md](small-flora.md) | Ghost of Tsushima and Horizon grass LODs, cards against blades and the quad-overshading catch, blades per clump and a density budget for 1M instances, bush triangle budgets, flowers and ground cover as grass variants |
| [terrain-culling.md](terrain-culling.md) | Cesium's horizon point with relief and below the ellipsoid, Proland's horizon plane, CDLOD's culling, forced splits against error saturation, eviction order in Cesium, cesium-native, id Tech and Unreal |
| [tree-roots.md](tree-roots.md) | Root flare, surface roots and buttresses: real trees and procedural tools |
| [two-pass-hi-z.md](two-pass-hi-z.md) | Two-phase occlusion in the RedLynx deck, niagara and Nanite, pyramid builds for odd sizes, Vulkan's MIN reduction, projected sphere bounds, dither fades and the band width |
| [visual-foundation-assets.md](visual-foundation-assets.md) | Vegetation asset licences (Megascans on Fab, Poly Haven, ambientCG, SpeedTree, The Grove, Blender's output) and perceptual goldens for art (FLIP, Unity, Unreal, Filament, Bevy) |
| [visual-foundation-budget.md](visual-foundation-budget.md) | What photoreal nature costs on a 3060-class GPU, why the 2.5 ms bar misleads, a visual target and budget per preset |
| [visual-foundation-content.md](visual-foundation-content.md) | Grass system against scattered clumps, procedural against authored tree surfaces, terrain look and far field, art iteration |
| [visual-foundation-determinism.md](visual-foundation-determinism.md) | Where exact determinism pays, and today's Generators and tests sorted into Gameplay and Visual Output |
| [visual-foundation-features.md](visual-foundation-features.md) | Modern rendering features and their prerequisites: TAA, SSR, fog, decals, OIT, particles, GI, ray tracing and denoiser licences, meshlets, async compute, VRS, descriptor heaps, low latency |
| [visual-foundation-generators.md](visual-foundation-generators.md) | Pushing generated vegetation toward realism: self-organising growth and species architecture, leaf venation and translucency, twig clusters baked from geometry, fracture bark, grass blades and meadow ecology |
| [visual-foundation-look.md](visual-foundation-look.md) | A photoreal meadow and forest broken down: Ghost of Tsushima, Horizon, Far Cry 5, Frostbite, Book of the Dead, Unreal 5, SpeedTree, clouds |
| [visual-foundation-pipeline.md](visual-foundation-pipeline.md) | Frame architectures of Doom, Unreal 5, Horizon, Call of Duty, AC Shadows, Godot, Unity and Bevy; forward+, deferred and visibility buffer compared; clustered forward with a thin G-buffer for us |
| [visual-foundation-realism.md](visual-foundation-realism.md) | What SpeedTree, Unreal's PVE and Houdini reach, where generation plateaus against scans, tuning Recipes against measurements |
| [visual-foundation-rendering.md](visual-foundation-rendering.md) | TAA and upscaling (Karis, Salvi, hashed alpha, FSR, XeSS, DLSS, TSR), a depth and motion pre-pass, shadows, lighting, why not a visibility buffer yet |
| [visual-foundation.md](visual-foundation.md) | What to strengthen before M4: recommendations, F/P/R classification, target and budget, the determinism boundary |

## Humans (M4 to M7)

| Write-up | Covers |
| --- | --- |
| [character-data-versioning.md](character-data-versioning.md) | Keeping saved and shared characters valid across versions: MakeHuman's loader, Mii records, field-number rules, share-code encoding, Authority validation |
| [hitboxes-and-body-shape.md](hitboxes-and-body-shape.md) | Shared versus per-body hit volumes in shipped games, lag-compensation history, Jolt `CharacterVirtual` sizing, a policy per game |
| [human-variation-and-content.md](human-variation-and-content.md) | How far MakeHuman's sliders reach (ages 1 to 90, elves, dwarves), skeleton extensions, the content policy options |
| [humanoid-rig-standards.md](humanoid-rig-standards.md) | VRM 1.0, ARKit and FACS names, visemes, a minimal retargeter, facial rig budget, licences of rigs and clip libraries |
| [plausible-populations.md](plausible-populations.md) | Anthropometric datasets and their licences, correlated sampling under ADR 0006, face factors, families and inheritance |
| [procedural-humans.md](procedural-humans.md) | Aion 2 class character editors, bones against morph targets, licences of human base meshes and body models, build against integrate |
