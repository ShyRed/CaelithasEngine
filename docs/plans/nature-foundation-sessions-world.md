# Nature foundation sessions: trees, terrain, light, sky and exit

Status: **accepted**, none started · Session briefs N7a to N11 of the [nature foundation](nature-foundation.md): the second half of the content lane, the light and sky slices, and the exit run. What each N builds, in full: [nature-foundation-slices.md](nature-foundation-slices.md). Rules every session follows: [nature-foundation-sessions.md](nature-foundation-sessions.md). **GPU:** M measures on the local GPU and never overlaps another M slice; C takes it briefly for captures; – needs none.

## N7. Tree growth and species architecture

The Tree Skeleton and colliders stay Gameplay Output with exact hashes. The skeleton's `Version` bumps in N7a and again in N7b; no other slice in the phase changes it.

### N7a. Self-organising growth

- **Goal:** for broadleaves, buds compete for light through a shadow-propagation grid on `DetMath`, in a fixed order; the extended Borchert–Honda model splits resource with λ and apical control; shaded limbs are shed; gravitropism and phototropism change with age. Pipe radii, Detail Levels, roots and Leaf Clusters stay.
- **Scope:** `Procedural/Trees`: a new `SelfOrganisingGrowth.cs`, `TreeSkeleton.cs`, `TreeGenerator.cs`, `TreeRecipe.cs`. Docs: `flora-generators.md`.
- **Research first:** Palubicki et al. 2009's parameters and their ranges; Weber and Penn's rules we keep; Unreal's Procedural Vegetation Editor for parameter names ([visual-foundation-generators.md](../research/visual-foundation-generators.md#1-branching-from-algorithm-to-species)).
- **Done when:** crowns thin inside (leaf density by crown depth, recorded); tall boles appear in an interior context; M3's start-up bars still hold.
- **Tests:** the skeleton's golden hash on Windows and Linux; across 1,000 Seeds (`Slow`), the budget and the pipe rule hold, and no surviving limb sits below the shedding threshold.
- **Goldens:** Contact Sheets.
- **Depends on:** N3a · **GPU:** – · **Effort:** 4 days. Merges before or after N5b, never together (`TreeRecipe.cs`).

### N7b. Species architecture and light context

- **Goal:** a species is a Recipe of architecture: monopodial or sympodial axes, rhythmic or continuous branching, phyllotaxis, angle by order, λ, tropism weights over age, the shedding threshold and the reiteration age. The Recipe takes a coarse light context (open, edge, interior), never the real neighbours, so trees stay instanced and cached.
- **Scope:** `Procedural/Trees` (`TreeRecipe.cs` and its species), Preview's flora report. Docs: `flora-generators.md`.
- **Research first:** Hallé and Oldeman's models for the sample's three species; branch statistics by order from cited forestry data; whether ICTree's realism score can run offline as a Preview report, and its licence. Nothing of it enters the repository unless its licence allows.
- **Done when:** branch angles, lengths and widths by order meet each species' targets; the maintainer approves the Contact Sheets, which tell the species apart at Level 0 and at Impostor size.
- **Tests:** the skeleton's golden hash again; species statistics as property rows.
- **Depends on:** N7a · **GPU:** – · **Effort:** 4 days.

### N7c. The sample's forest by context

- **Goal:** the sample's CPU Scatter gives each tree a light context from the stand's density around it, at most three contexts per species, and the forest takes N5's leaves and N7's species together.
- **Scope:** `Procedural/Scatter` (the context class), the sample's forest Recipe. Docs: `procedural-content.md`, `sample-game.md`.
- **Done when:** the maintainer approves the Edge and Interior sheets and a walk capture; the forest walk's triangle and command counts (local GPU, `LocalGpu`) hold or are re-budgeted with a reason.
- **Tests:** the CPU Scatter's golden hash; a property that context follows local density.
- **Goldens:** none; sheets at the camera stops.
- **Depends on:** N7b, N5d · **GPU:** C, plus one measuring run · **Effort:** 2 days.

## N8. Terrain look and far field

Per-Node terrain error is not here: it waits for N4's numbers, as a measured follow-up.

### N8a. Macro colour and the far field

- **Goal:** a macro colour, worked out per pixel from body-fixed noise and the trees' own height and slope limits, blended in past the grass and Impostor ranges, with low-frequency tint and roughness. Not per Surface Chunk, as first planned: far Chunks' vertices lie 20 to 170 m apart, too coarse for the patches ([terrain-materials.md](../design/terrain-materials.md#the-far-field)). A distant canopy shell past 1 to 2 km only if the Impostors' cost at range calls for it.
- **From N6c:** past the Ground Cover map's 128 m the sward is `TerrainMaterial.Sward`, varied only by the layers' macro tint, so a far slope reads as one even, pale green. Large-scale variation of kind and brightness, features 100 to 300 m across, comes here (the maintainer, 2026-12-21).
- **Scope:** `Terrain/TerrainMaterial.cs`, `terrain.slang`, `Procedural/Terrain`. Docs: `terrain-materials.md`, `terrain-rendering.md`.
- **Research first:** Frostbite's and Far Cry 5's terrain colour at range; Horizon's distant vegetation ([visual-foundation-look.md](../research/visual-foundation-look.md)).
- **Done when:** the land to the horizon reads as continuous meadow and forest at the drift view (180°), the sunlit view and a landward pan (about 165 to 345°); at the Meadow stop only the green hill and the far coast are judged, as its horizon is sea floor: "Leave the sea floor until water exists" (the maintainer, 2026-12-22). The Impostors' cost at range and the shell decision are recorded.
- **Tests:** a property that macro colour is continuous across Surface Chunk edges.
- **Goldens:** `terrain-*`.
- **Approval:** Meadow sheet and a capture panning over the landward horizon.
- **Depends on:** N6c, N4a · **GPU:** M · **Effort:** 4 days.

### N8b. Ground texturing and slope-aware sinks

- **Goal:** stochastic tiling for the grass, soil and moss layers; biplanar mapping measured against today's triplanar and adopted only if it wins; rocks and shrubs sink by `constant + footprint radius × tan(slope)`.
- **Scope:** `terrain.slang`, `Terrain/TerrainMaterial.cs`, `Procedural/Scatter` (sinks: Gameplay Output, so the CPU Scatter's hash and `Version` change). Docs: `terrain-materials.md`, `procedural-content.md`.
- **Research first:** Heitz and Neyret 2018, Mikkelsen's hex tiling, biplanar mapping; [forest-review-terrain.md](../research/forest-review-terrain.md) for the sink.
- **Done when:** no visible tiling at the Meadow stop; the biplanar choice has numbers; no rock or shrub floats on any slope the Scatter allows.
- **Tests:** a property over slopes that every footprint's lowest point is below ground; the CPU Scatter's golden hash.
- **Goldens:** `terrain-*`, `materials-*` if touched.
- **Depends on:** N4a; shares `terrain.slang` with N6c and N8a, one at a time · **GPU:** C, plus one measuring run · **Effort:** 3 days.

## N9. Shadows and forest light

### N9a. Caster Levels and the shadow cache

- **Goal:** cascade 1 draws opaque, still caster Levels, a coarser leaf mass with no alpha test and no wind; the static part of cascade 1 is cached and scrolled with the cascade's snapping; only moving casters redraw.
- **Scope:** `Views/SunShadows.cs`, `Views/ShadowMaps.cs`, `Views/ViewPass.Shadows.cs`, `shadows.slang`, a cull mode in `cull.slang`; a caster Level in `Procedural/Trees`. Docs: `sun-shadows.md`.
- **Research first:** Horizon's caster meshes, Doom Eternal's cached shadow maps, how Unreal's virtual shadow maps invalidate under wind ([visual-foundation-rendering.md](../research/visual-foundation-rendering.md#3-shadows-p)).
- **Done when:** shadows' p95 falls from slice 23's 1.4 ms, recorded; no visible caster mismatch at the stops.
- **Tests:** the cull mode's counts; the cache invalidates when the sun moves past its threshold.
- **Goldens:** shadow-bearing goldens, both presets.
- **Approval:** an Edge capture with wind.
- **Depends on:** N4a; merges after N7b (`Procedural/Trees`) · **GPU:** M · **Effort:** 4 days.

### N9b. Contact shadows

- **Goal:** screen-space sun contact shadows on this Frame's depth, stabilised by TAA, for grass, leaves and rocks.
- **Scope:** a new pass and shader beside `Views/ViewPass.Ambient.cs`; `shading.slang`. Docs: `sun-shadows.md`.
- **Research first:** Bend Studio's screen-space shadows and their licence; Unreal's contact shadows.
- **Done when:** grass and rocks show contact at the Meadow stop; the cost fits its share.
- **Goldens:** shadow-bearing goldens, both presets.
- **Approval:** Meadow and Close sheets.
- **Depends on:** N2b, N4a · **GPU:** M · **Effort:** 3 days.

### N9c. Forest-interior light and exposure calibration

- **Why:** the maintainer, 2026-12-18: the forest interior looks pale and flat, its shade far too bright and its sunflecks barely standing out. Under full cover the canopy let `exp(−1.6)` of the sky through, and GTAO's multi-bounce at the ground's albedo lifted that to 0.35 of the open sky; auto exposure then metered the dark interior up to Middle Grey.
- **Goal:** the forest interior reads as shade with bright flecks: the canopy's sky light matches measured understory light, and the meter keeps a dark scene darker than Middle Grey while a meadow meters as before.
- **Scope:** `CanopyShape` and `ScatterCanopy`, `Views/Canopy.cs`, `canopy.slang`, `ambient.slang`, `shading.slang`, `brdf.slang`, `anime.slang`, `ExposureMeter`, `AutoExposure`, the sample's canopy and exposure. Docs: `sky-ambient.md`, `exposure.md`; research `nature-forest-light.md`.
- **Research first:** measured relative diffuse light and gap fraction under closed beech, birch and Norway spruce, and the sunfleck-to-shade contrast; how shipped games and camera practice expose forest interiors (key, compensation, limits, local exposure); whether aerial perspective is right at 10 to 100 m. A Reference Set of forest interiors in sun and overcast, and edges seen from inside.
- **Done when:** the canopy's transmittance under full cover matches the measured value it cites; the Interior stop meters darker than Middle Grey and the meadow within 0.1 EV of before; the maintainer approves the sheets.
- **Tests:** `AtmosphereTests`' canopy assertion tightened to the new transmittance; `ExposureMeterTests` for the new metering. Never loosened.
- **Goldens:** goldens with a canopy or auto exposure, both presets, recaptured through CI.
- **Approval:** before and after sheets at the Edge, Interior and Close stops beside the Reference Set.
- **Depends on:** N2b; lands before N5d · **GPU:** C · **Effort:** 2 to 3 days.

## N10. Clouds

### N10a. Cumulus

- **Goal:** volumetric cumulus at quarter resolution, updating one pixel in 16 a Frame and reprojected through the clouds' own history (not TAA's, which ghosts wind-moved clouds), lit by the sun and the sky ambient and inside the Aerial Perspective. Coverage and type come from a Recipe now, and from the Weather Map once weather exists ([clouds-and-weather-look.md](../design/clouds-and-weather-look.md)); noise volumes are Visual Output from the GPU noise. The cost stays inside the budget caps: clouds 1.0 ms on the laptop at High, all weather 0.5 ms on the integrated GPU at Low.
- **Scope:** `Atmospheres` (a cloud pass), a new `clouds.slang`, `atmosphere.slang`. Docs: `atmosphere-and-sky.md` and `clouds-and-weather-look.md` (replacing "Clouds come later").
- **Research first:** Schneider 2015 and 2017, Hillaire 2016 and the cost of each at 720p ([visual-foundation-look.md](../research/visual-foundation-look.md#clouds)).
- **Done when:** the cost fits its share; the maintainer approves cumulus at the Meadow stop and a camera pan without ghosting.
- **Tests:** a Gpu test of coverage against the Recipe; allocation-free.
- **Goldens:** `sky-*`, `dawn-*`.
- **Depends on:** N2c, N4a · **GPU:** M · **Effort:** 4 days.

### N10b. Cloud shadows and the flat layer

- **Goal:** a cloud shadow map dims the sun on terrain and meshes and in the sky ambient; a flat cloud layer for Low and Medium, inside the same budget caps (the flat layer is the integrated GPU's whole cloud cost).
- **Scope:** the cloud pass, `sky-light.slang`, `ambient.slang`, `shading.slang`, `terrain.slang`. Docs: `atmosphere-and-sky.md`, `sky-ambient.md`.
- **Done when:** shadows travel over the hills in a capture; Low and Medium fit their shares.
- **Goldens:** as N10a, both presets.
- **Depends on:** N10a · **GPU:** M · **Effort:** 3 days.

### N10c. Cumulus cauliflower

- **Goal:** the cauliflower look of real cumulus, domed and lobed clouds with crisp outlines, against the Reference Set; no stair-steps on outlines and no grid in the horizon band; Scripted Run stills in true SDR first, so every sheet shows what the maintainer sees ([#251](https://github.com/ShyRed/CaelithasEngine/issues/251), [#249](https://github.com/ShyRed/CaelithasEngine/issues/249)).
- **Scope:** Scripted Runs (`--hdr sdr|hdr|auto`, SDR by default, as its own PR first); `clouds.slang`, `clouds-noise.slang`, `atmosphere-common.slang`, `atmosphere.slang`, `AtmospherePass.Clouds.cs`. Docs: `scripted-runs.md`, `clouds-and-weather-look.md`, `atmosphere-and-sky.md`. Exposure stays as it is ([#248](https://github.com/ShyRed/CaelithasEngine/issues/248)).
- **Research first:** the Reference Set for cauliflower cumulus, measured ratios on its photographs, and published techniques with their cost at our resolution ([nature-cumulus-cauliflower.md](../research/nature-cumulus-cauliflower.md)).
- **Done when:** outlines show no stair-steps and the horizon band no grid, on SDR stills and a turn-and-stop clip; the cost fits the clouds' share (0.72 ms on−off, 1.0 ms cap at High on the laptop, measured relatively); the maintainer approves the look at Meadow, Edge, sun behind and side-lit, and the clip without ghosting.
- **Tests:** a Scripted Run captures SDR whatever the settings say; the coverage test within 0.1 of the Recipe; a LocalGpu test that a still camera's clouds converge to the average over each buffer pixel's footprint; allocation-free.
- **Goldens:** `sky-*`, `dawn-*`, through CI.
- **Depends on:** N10a · **GPU:** M · **Effort:** 3 days.

## N11. The exit run

- **Goal:** the scripted walk meets the exit pair at High, 67% to 1080p: the look half (the camera stops' sheets approved, no visible shimmer) and the cost half (the World share of 11.5 ms p95 on a laptop RTX 3070 (115 W), which alone decides for High; Low's target met on the integrated GPU). The RTX 5090's number is recorded against its 2.3 ms tripwire and decides nothing.
- **Scope:** a new `nature-results-exit.md`; the roadmap's status and Carried over rows; `sample-game.md`.
- **Done when:** the numbers are recorded as measured; a miss on the laptop follows [risk 4](nature-foundation-risks.md), one on the integrated GPU risk 7.
- **Depends on:** all · **GPU:** M on the 5090 and the integrated GPU, L on the laptop, with the HDR checklist · **Effort:** 2 to 3 days.
