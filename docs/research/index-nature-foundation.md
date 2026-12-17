# Research index: the nature foundation (proposed, between M3 and M4)

Part of the [research index](README.md). Claims tagged [M] still need checking against their source. Add a new write-up as one row, in alphabetical order, so parallel changes do not collide.

| Write-up | Covers |
| --- | --- |
| [nature-bark-generator.md](nature-bark-generator.md) | N5c: fracture bark after Lefebvre and Neyret 2002; the bark Reference Set (beech, birch, spruce, oak): thickness, albedo, photo-measured plate and lenticel sizes, and the targets the tests check |
| [nature-calibration.md](nature-calibration.md) | N0b: the walk on a laptop RTX 3070 (115 W) against the RTX 5090, per pass (a factor of 5.2 to 5.3, not under 5.0), start-up, and the AMD integrated GPU blocked (#144) with a provisional Low target |
| [nature-depth-prepass.md](nature-depth-prepass.md) | N1a's depth pre-pass: what Horizon, Godot, Bevy and HDRP put in it, `EQUAL` shading with cut-outs and MSAA, position invariance (SPIR-V, Slang `[vk::invariant]`, DXC), early-Z and Hi-Z, XeGTAO's normals, resolving a multisampled G-buffer |
| [nature-flip-drift.md](nature-flip-drift.md) | N3b: LDR-FLIP and its port, Preview's sheets bit-identical on Intel and AMD runners, FLIP under float-sized drift, rounding flips and small look changes, and the Drift Bound (mean 0.003, 99th percentile 0.02, 99.9th 0.05) |
| [nature-gtao-prepass.md](nature-gtao-prepass.md) | N1b's GTAO on the pre-pass: how XeGTAO takes a G-buffer normal against in-place generation, the cost of each, URP, Bevy and Godot feeding AO from a pre-pass, half-resolution upsampling, and an MSAA normal and depth mismatch |
| [nature-grass-field.md](nature-grass-field.md) | N6a: where grass grows and how much: Deussen 1998's niches, grass against light, bare ground at trunks and rocks, forest-edge depth, wet and dry patches, flower drifts, meadow numbers, placement textures in Ghost, Horizon and Far Cry 5; the meadow Reference Set and the Grass Field's design |
| [nature-leaf-generator.md](nature-leaf-generator.md) | N5a: what a Leaf Generator draws: Runions venation (open and closed, Murray exponent), Bilsborough serration, beech and birch margin, vein and optics ranges (front and back albedo, transmittance, roughness), colour variation, and a per-species parameter table |
| [nature-leaf-reference.md](nature-leaf-reference.md) | N0a: the close-range leaves are content, not renderer (16 spp changes ~2% of pixels); beech, spruce and birch leaf, needle and bark statistics against the Generators' |
| [nature-motion-vectors.md](nature-motion-vectors.md) | N1c's motion vectors: sign, units and format in Unreal, Godot, Bevy, FSR and DLSS; previous-frame wind and placement; cards and Impostors; dithered fades; CDLOD morph; sky; RG16F precision |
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
