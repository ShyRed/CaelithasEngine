# Research index: M3

Part of the [research index](README.md). Claims tagged [M] still need checking against their source. Add a new write-up as one row, in alphabetical order, so parallel changes do not collide.

| Write-up | Covers |
| --- | --- |
| [bloom-and-night-vision-sources.md](bloom-and-night-vision-sources.md) | Larson's scotopic luminance, Durand and Dorsey's tint, Kirk's and Patry's night models, Jimenez's bloom in his own words, Spencer's PSF, CIE 191's MES2 |
| [bloom-and-night-vision.md](bloom-and-night-vision.md) | Energy-conserving bloom, sun glare, local exposure, scotopic and mesopic vision, flash limits |
| [ci-tiers.md](ci-tiers.md) | How Mesa, Bevy, wgpu, Godot, Chromium and LLVM split pre-merge from post-merge CI and revert first, GitHub required-check and cron mechanics, what synchronization validation costs the lavapipe walks, our PR tier's time |
| [cpu-scatter.md](cpu-scatter.md) | Matérn hard-core processes and their density cap, Horizon Zero Dawn's and Ghost of Tsushima's placement, neighbourhood reach, Scatter across cube-face edges and corners, and slice 10's measurements |
| [flora-generators.md](flora-generators.md) | ProcThreeTree, space colonisation, Weber–Penn and L-systems; frames by double reflection; Detail Levels from one skeleton and the measured leaf-merge silhouette; colliders, cost, grass blades |
| [flora-wind.md](flora-wind.md) | SpeedTree and Pivot Painter 2 wind data, Crysis and Unity vertex wind, whether a 4-byte Wind Word is enough, the word as built |
| [foliage-msaa-and-cards.md](foliage-msaa-and-cards.md) | Alpha-to-coverage in Vulkan, hashed alpha and its patent, `fwidth` sharpening, MSAA sample counts and lavapipe, Karis-weighted HDR resolve, Hi-Z from multisampled depth |
| [foliage-shading-and-wind.md](foliage-shading-and-wind.md) | Unreal's Two Sided Foliage and Crysis translucency, bounded transmission, specular occlusion, Crysis bend and gusts, wind padding of culling spheres, shadows of moving foliage |
| [forest-review-foliage.md](forest-review-foliage.md) | Grass density and shadows in Ghost of Tsushima, Horizon and Unreal; why the trees look sparse; leaf clusters as SpeedTree advises; what makes the foliage pixelated, and TAA |
| [forest-review-terrain.md](forest-review-terrain.md) | Spacing against measured terrain error (clipmaps, CDLOD, chunked LOD, Cesium, Nanite landscape), a CPU probe of each level's real deviation, and keeping objects on ground whose detail changes |
| [forest-review.md](forest-review.md) | Slice 23's forest: five concerns triaged into fix-before-measuring, soon after M3, or later, with effort, gain and briefs |
| [forest-sample.md](forest-sample.md) | Pacing a first walk into a forest (clearings, sight lines, landmarks), the forest edge as a threshold, temperate stand density and species mix, Matern II hard-core spacing numbers, shrub and ground layers, a Recipe for the forest sample |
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
