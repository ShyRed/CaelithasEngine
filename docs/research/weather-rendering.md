# Weather rendering on a true-scale planet

What this note is for: how to draw clouds from the ground to orbit, precipitation, wet and snowy surfaces, lightning, fog and dust on a spherical Orbital Body, and how a weather field should drive them. It feeds a design doc and an ADR on Climate and Weather; the sky tables are in [atmosphere-and-sky.md](../design/atmosphere-and-sky.md). Per-source tables and citations: [weather-rendering-sources.md](weather-rendering-sources.md). Legend: [V] verified at the source this session, [S] secondary source, [M] memory/unverified, [calc] computed here, [A] our analysis.

## 1. Clouds that work from ground and orbit

- **Horizon Zero Dawn (Schneider 2015)** [V]:
  - A ray march through a spherical shell, volumetric low clouds, and 2D scrolling textures for alto and cirro clouds above 4,000 m.
  - The weather texture is red coverage, green precipitation, blue cloud type. Precipitation drives the map to cumulonimbus at 70 % coverage and spawns rain.
  - It cost about 20 ms naive and about 2 ms after updating 1 pixel per 4 × 4 block a frame with reprojection.
  - The 1,500 m base and the 35 km draw radius come from search summaries [S].
- **Frostbite (Hillaire 2016)** [V]: Xbox One, looking at the horizon, main view traced at 640 × 360: 0.835 ms total at 720p (0.72 of it the main view), 1.228 ms at 900p.
- **Unreal** [V]: quarter-res trace for fast play and ground-to-space, half-res for ground views. Cascaded Beer shadow maps are usually enough from the ground; ray-marched shadows suit ground-to-space. No mobile support.
- **Nubis**: under 2 ms on PS4 [V]. Forbidden West: 480 × 270 upscaled in 16-pixel blocks, up to 2.0 ms; storms as local stencils (position, radius, coverage) [S, third-party notes]. Nubis Cubed (2023) moved to voxel clouds, no costs given [V].
- **Planet-wide shells** [V]: Skybolt, one shell from an 8,096² coverage map at 5 km per pixel, one layer; SpaceEngine's 2010 prototype; Outerra 2014. Their faults are Gotchas 3 to 5. No first-party talk found for Flight Simulator, Star Citizen or Elite clouds.

[A] What the evidence says about architecture:

- **Three bands.** Near (volumetric, up to about 4 km on Earth), high (2D textures, as Horizon), and orbital (the shell at a coarse step). Every planet-scale source pays at orbit.
- **The weather map is the shared input.** A cube-sphere texture (coverage, precipitation, type, plus wind) is what near, high and orbital bands all read. Schneider's three channels are a proven minimum.
- **Orbit uses the same density function at a coarser step.** Unreal and Skybolt march the same shell; switching to an unrelated 2D look pops.
- **Cloud shadows** come from a Beer shadow map of the same shell.
- **Lighting:** the Henyey–Greenstein plus Draine phase blend now; a network trained on our own path tracer (Deep Scattering, Wolkenliebe) later.

## 2. Cloud layers by body

| Body | Layers and altitude | Tag |
| --- | --- | --- |
| Earth (WMO) | Low surface–2 km; middle 2–4 (polar) to 2–8 km (tropics); high 3–8 to 6–18 km | [V] |
| Venus | Global sulphuric-acid deck about 48–70 km; tops 72 km at low latitudes, 61–67 km toward the poles | [S] |
| Mars | Water ice about 50 km and CO2 ice 60–80 km in one set of Curiosity images | [V] |
| Titan | Methane convective tops mostly below 30 km; liquid below about 16 km, ice above about 19 km | [S] |
| Jupiter | Ammonia, NH4SH and water decks at about 0.7, 2 and 5–10 bar; zones thick, belts thin | [S] |

[A] Cloud altitudes follow each atmosphere, not fixed metres: Venus has a 22 km thick global deck, Mars thin high clouds, Titan convective towers. Store cloud layers in `AtmosphereDesc` (base, top, optical thickness, colour, particle kind), derived by default with overrides winning ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)). Venus and Jupiter show no surface from above, so orbit sees only the shell. [rendering.md](../design/rendering.md) already plans gas giants as a ray-marched shell with banded and flow noise; Jupiter's bands belong there, not in noise-placed weather.

## 3. Rain and snow

- **Hybrid rain** (Tatarchuk 2006) [V]: falling rain is a full-screen composite of several layers; billboard particles only for drips (10 to 15 thousand) and splashes (5 to 8 thousand); puddle ripples on a 256² GPU height lattice. GPU particle rain: [particle-systems.md](particle-systems.md).
- **Rain under roofs.** Tatarchuk switched rain off by engine state (camera inside) or a precomputed sky-visibility overhead map [V]. Remember Me rendered a 256² depth map from above over 20 × 20 m to place splashes, and proposed the same map to stop drops under cover ([fxguide 2013](https://www.fxguide.com/fxfeatured/game-environments-partb/), [V]). [A] Ours: a dedicated 256² to 512² top-down depth map around the camera, re-rendered when the camera moves a quarter of its extent.
- **Fall speed** (Gunn and Kinzer 1949) [S]: 1 mm about 4.0 m/s, 5.8 mm 9.17 m/s. Atlas's fit gives 2 mm 6.5 and 3 mm 7.9 m/s [calc]. Larger drops break up, so speed tops out near 9 m/s. Snow falls at about 0.5 to 1.5 m/s [M]. On other bodies speed scales with air density and gravity.
- **Snow** has no single standard paper. Use flake sprites with slow, wind-sheared fall and a strong depth fade [A].

[A] Rain is a volume around the camera, not the planet: one camera-attached box in the local gravity frame (not world Y), advected by local wind, density from the precipitation channel. "Down" rotates as the camera walks a sphere; take it from `GravityField`.

## 4. Wet and snowy surfaces

- **Lagarde 2013** [V]. Water fills pores, so porous diffuse gives way to water specular; smooth and metal surfaces barely change. Porosity: tile 35 %, concrete 25 %, sand 25 %, clay 40–50 %. His game model multiplies albedo at full wetness by 1 (no pores) down to 0.2 (fully porous), blended in by WetLevel; glossiness moves toward 1 at half strength; puddles come from a separate accumulated-water value that flattens the normal. The full two-layer model was too costly on PS3 and Xbox 360.
- **Snow cover**: a world-up mask broken by noise and height (Frostbite 2007) [S]. Deformable snow comes from an orthographic height pass (GDC 2014) [S].

[A] Fit to our materials ([materials.md](../design/materials.md), [terrain-materials.md](../design/terrain-materials.md)):

- **WetLevel** and **SnowLevel** (0 to 1 per pixel) are two more inputs to the shading step, not new materials. Darken albedo by Lagarde's porosity rule (down to 0.2 × at full wetness on porous ground), raise glossiness, and add a puddle term where ground is flat and low. Porosity is one more per-`Material` scalar, defaulted from physics (soil and sand high, polished rock low).
- Terrain keeps **stand-in colours** for snow above 2,200 to 2,600 m. Climate should replace that fixed line with a snow level from the body map's temperature.
- Levels need **history**: rain wets, sun and wind dry, snow builds (Gotcha 1).
- Sand and dust deposition use the SnowLevel path with a different colour and a wind-facing mask.

## 5. Lightning

- **Shape.** The dielectric breakdown model needs a Laplace solve [S]. [A] A seeded midpoint-displacement bolt with a small branch probability costs microseconds on the CPU; bake a few dozen per body into a strip atlas, seeded by `hash(cell, strike index)`.
- **Light.** ToyShop mixed two pre-rendered lightning lightmaps per object [V]; Nubis lights clouds from a strike position [S]. [A] Ours: a short point or line light at cloud base plus a boost of the cloud's own light, in real HDR values; clamp the flash's share of auto-exposure metering ([auto-exposure.md](auto-exposure.md)), not the flash.
- **Thunder** delay is distance over the body's speed of sound (about 343 m/s on Earth, 240 on Mars) [M]; a strike that is a pure function of cell and time lets audio compute it [A]. Lightning is a per-body flag derived from convection, with an override [A].

## 6. Fog, mist, haze and dust

- **Froxels** (Frostbite 2015) [V]: 8 × 8 pixel tiles × 64 slices, 2.95 ms on PS4 at 900p (0.83 ms with 16 × 16 tiles).
- [A] Our aerial-perspective froxels are 32³ to 128 km, squared slices, first slice centre at 31 m ([atmosphere-and-sky.md](../design/atmosphere-and-sky.md)). Weather haze, rain mist and dust are extra extinction in that grid, not a second system. That grid cannot resolve a fog bank under 100 m; a thin height-fog term in the composite is the cheap answer.
- **Mars dust** [S]: Opportunity's optical depth reached about 10.8 in June 2018 against about 0.5 normally. [A] Dust is a column optical depth over the lowest scale heights: change the body's `AtmosphereDesc` slowly (its tables rebuild only when the description changes) and keep per-pixel variation in the froxels.

## 7. Wind made visible [A]

- Today: one global `Renderer.Wind` per Zone; `wind.slang` and its CPU mirror `FoliageWind` are pure functions of time ([foliage.md](../design/foliage.md)).
- Wind reaches the GPU as per-Zone constants (as today), a body-wide wind map in the weather map, and a scrolling gust texture (as Ghost of Tsushima's grass [S]).
- One wind definition drives rain slant, snow shear, cloud advection, wave parameters ([water.md](../design/water.md)), dust and foliage. A position-dependent field must still give the foliage cull its per-Frame maximum displacement (`windMargin`).
- Advect noise by `position − wind × time` with `double` time modulo the noise period.

## 8. Temporal stability

- Clouds trade latency (1 pixel in 16) against blur (quarter-res plus TAA) [V]. Nubis 2022 names fast-moving clouds as a temporal problem it had to solve [V]. Frostbite's froxels trail with animated media and moving lights [V].
- [A] **Cloud history must be its own.** Our TAA reprojects pixels with no surface by the camera's turn alone ([temporal-aa.md](../design/temporal-aa.md)). Wind-advected clouds then ghost. Horizon reprojects its own cloud buffer [V]. N10a's goal says "reprojected through TAA's history" (Question 13).
- [A] Rain streaks and flakes are thin, bright and fast: draw them after the TAA resolve, or write no history for those pixels.

## 9. Gotchas

1. **Pure function of time has no memory.** Wetness, puddles and snow depth accumulate: sample the precipitation function over a trailing window (6 to 48 hours at 1-hour steps), or keep decaying client state rebuilt on join. [A]
2. **Large-time precision.** Wind × time after days loses float bits. [A]
3. **Mountains must poke through cloud decks.** Horizon keeps the horizon interesting by hand [V]; SpaceEngine's static shell inverted colours against the surface [V].
4. **Pop at the orbital switch.** Outerra's clouds vanished far out [V].
5. **Coverage under erosion.** Detail erosion shifts mean coverage unless the mapping preserves it (Skybolt) [V].
6. **Flat cloud ambient** (Frostbite's single colour) looks wrong from orbit; Unreal offers per-sample atmospheric transmittance [V].
7. **Integrated GPUs.** Unreal has no volumetric clouds on mobile [V]. Our iGPU has about 0.56 TFLOPS ([nature-calibration.md](nature-calibration.md)), under half an Xbox One, so Low gets no march.
8. **Rain direction on a sphere** follows local gravity. [A]
9. **Camera-attached rain and TAA jitter** double up; draw after the resolve. [A]
10. **Lightning behind mountains** must keep light and sound in step. [A]

## 10. What this means for CaelithasEngine [A]

**Visual versus Gameplay.** Nearly all of this is Visual Output: cloud density and shadows, rain, splashes, puddles, wet and snow shading, bolt shape, fog, dust. Gameplay Output needs a few coarse fields, evaluated with `DetMath` on a grid near the body map's (about 10 km per cell at Earth size): precipitation kind and rate; temperature (climate plus weather); wind vector; lightning strike events (cell, time, seed); optionally storm centres. Visual may read them; nothing flows back ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)).

**Layers.** The four-layer hypothesis holds, with two corrections. (a) The **weather map** is a derived texture, rebuilt on the GPU every few seconds from the Weather function and Climate fields; clouds, rain, fog and wind all read it. (b) The **wetness history** behind puddles is Gameplay-adjacent (friction, fire): give it a Gameplay definition and keep the pixels Visual.

**Mapping to N10.** N10a plans quarter-res Horizon-style cumulus with Recipe coverage; N10b a shadow map and a flat layer for Low and Medium. Add: read coverage, type and precipitation from the weather map from the start; make the shell spherical with bounds from `AtmosphereDesc`; give clouds their own history (section 8). Orbit is the same march at a larger step, plus the limb march planned for M9.

**Presets and budgets.** Align with [visual-foundation-budget.md](visual-foundation-budget.md): Low and Medium have flat clouds, High has volumetric cumulus with shadows. The laptop RTX 3070 is the measured point for High.

| Piece | Low (iGPU) | Medium | High (laptop) |
| --- | --- | --- | --- |
| Clouds | flat layer from the weather map | flat layers, low and high | one volumetric layer at quarter res, 1 pixel in 16, plus a 2D high layer |
| Cloud shadows | the flat layer as a mask | same | Beer shadow map |
| Orbit | textured shell | textured shell | same march, larger step |
| Rain and snow | image-space layers, no splashes | streak particles, rain depth map | plus splashes and ripples |
| Wet and snow shading | one global value | per-pixel levels | plus puddle reflections |
| Lightning | flash light | plus bolt strip | plus cloud flash |
| Fog and dust | extinction in the froxels | same | plus a thin height fog |

Ultra may add a half-res trace, a second volumetric layer and lens drops. These costs come out of each preset's existing share. At High the World share is 11.5 ms on the laptop and 2.3 ms on the RTX 5090, clouds included. Proposal to test in N10a: clouds and their shadows at most 1.0 ms on the laptop at High, all other weather at most 0.7 ms, and the whole of Low's weather at most 0.5 ms on the iGPU (evidence in section 1).

## 11. Open questions for the maintainer

1. **Wetness and snow memory.** (a) window sampling of the precipitation function (stateless, CPU per query); (b) per-client decaying state (cheap, can differ between players); (c) a replicated coarse grid. Recommend (a) for Gameplay values, (b) for pixel detail.
2. **Orbit cloud look.** Textured shell; same march at a coarse step; a voxel shell as Nubis Cubed. Recommend the coarse march at High, the textured shell below.
3. **Cloud layers at launch.** One; one volumetric plus one 2D; a per-body list. Recommend volumetric low plus 2D high, as a per-body list in `AtmosphereDesc`.
4. **Weather map resolution and format.** 6 × 256² to 6 × 1024²; RGBA8 or RGBA16F. Recommend 6 × 512² RGBA16F, rebuilt on the GPU, matched to the body map's cell size.
5. **Is rain gameplay-visible?** If it changes friction, fire or visibility, wetness is Gameplay; if not, the history problem is only visual. Recommend friction only.
6. **Lightning authority.** Server-sent strikes or a pure function of cell and time. Recommend the pure function; a Weather Override can force a storm.
7. **Other bodies at launch.** Recommend Mars dust and ice clouds and the Venus deck; Jupiter (with the gas-giant shell) and Titan later.
8. **One wind.** A single `IAtmosphere.Wind(position, time)` for gameplay and rendering, plus a GPU wind map. Recommend yes.
9. **Rain depth map.** Its own small top-down pass, or the sun cascades. Recommend its own: the sun is rarely overhead.
10. **Rain after TAA or inside it.** Recommend after; accept no motion blur on streaks.
11. **Weather budget.** Accept the shares in section 10, or set them after N10a measures? Recommend as caps now, revised by N10a.
12. **Reference Sets.** Which photo sets (cumulus, stratus, cirrus, cumulonimbus, rain on surfaces, snow cover, dust haze) before the Looks work starts?
13. **Cloud history.** Own reprojected buffer, or TAA's history as N10a now says. Recommend its own buffer, advected by the cloud wind.

Not verified: the original Gunn and Kinzer table, Horizon's 1,500 m base and 35 km radius, the Forbidden West storm numbers, Bauer 2019, lightning on Venus, sound speeds on other bodies, snow fall speed.
