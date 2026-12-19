# Weather rendering: sources and detail tables

Companion to [weather-rendering.md](weather-rendering.md). It holds the per-source detail the main note summarises. Legend as there: [V] read at the source this session, [S] secondary source or search summary, [M] memory or unverified, [calc] computed here.

## Clouds: shipped and published systems

| Source | What it gives | Tag |
| --- | --- | --- |
| [Schneider 2015, Horizon Zero Dawn](https://advances.realtimerendering.com/s2015/The%20Real-time%20Volumetric%20Cloudscapes%20of%20Horizon%20-%20Zero%20Dawn%20-%20ARTR.pdf) (speaker notes read from the PDF text) | Ray march through a spherical shell. Low-altitude volumetric strato-class clouds; 2D scrolling alto and cirro textures above 4,000 m, because thin high clouds are not worth march samples. Weather texture: red is coverage, green precipitation, blue cloud type; a simulation moves the channels during play, or custom textures for cutscenes. Precipitation moves the map to cumulonimbus at 70 % coverage and also spawns rain. Near the horizon the clouds blend toward cumulus at about 50 % coverage so the horizon stays interesting. First version cost about 20 ms; updating 1 pixel of each 4 × 4 block a frame and reprojecting the last brought it to a target of about 2 ms, 20 MB of memory | [V] |
| Same talk, via search summaries of the slides | Volumetric layer from 1,500 to 4,000 m; cloudscape drawn within 35 km of the player, blending toward cumulus from 15 km out | [S] |
| [Hillaire 2016, Frostbite](https://www.slideshare.net/slideshow/physically-based-sky-atmosphere-and-cloud-rendering-in-frostbite/78314147), slide 44 | Measured on Xbox One, looking toward the horizon. Main view traced at 640 × 360 (720p/2) with temporal reprojection; optional planar reflection at 128 × 72. 720p: hemisphere sampling 0.090, main view 0.720, reflection 0.035, total 0.835 ms (the rows add to 0.845). 900p: 0.090 + 1.090 + 0.048 = 1.228 ms | [V] |
| [Hillaire 2020](https://blog.selfshadow.com/publications/s2020-shading-course/hillaire/s2020_pbs_hillaire_slides.pdf) (speaker notes) | Unreal clouds are a volume material graph; Schneider's 1-in-16 update (16 frames' latency, looks full-res) against Bauer 2019's quarter-res trace with TAA upsampling (instant, blurrier). Ground-to-space flight and cloud shadows on small planets. Beer shadow map for occlusion | [V] (Bauer read only through these notes) |
| [Unreal volumetric cloud docs](https://dev.epicgames.com/documentation/en-us/unreal-engine/volumetric-cloud-component-in-unreal-engine) | Mode 0: quarter-res trace, half-res reconstruction; recommended for fast play, ground-to-space and flying through clouds. Mode 1: half-res trace, ground views. Ray-marched shadows (sharp, coloured, range limited by samples; recommended for ground-to-space) or cascaded Beer shadow maps (cheap, grey, usually enough from the ground). Sky Light real-time capture time-sliced over 9 frames. Per-sample atmospheric transmittance is an option. No ray tracing, not on mobile | [V] |
| [Schneider 2022, Nubis Evolved](https://www.guerrilla-games.com/read/nubis-evolved) | Skies, flyable cloudscapes and storm VFX in one system; a near-zero-cost way to light clouds from inside; a fix for temporal artefacts in fast-moving clouds (method not on the page). Horizon Zero Dawn's Nubis ran under 2 ms on PS4 | [V] |
| [Notes on "Volumetric Superstorms of Horizon Forbidden West"](https://github.com/spiderlili/Game-Conference-Notes/blob/main/DevelopBrighton2022/The%20Real-Time%20Volumetric%20Superstorms%20of%20Horizon%20Forbidden%20West.md) (third-party notes, filed under Develop:Brighton 2022) | 480 × 270 buffer upscaled to 1080p in 16-pixel blocks. Cost chain 60+ ms, 22 ms (parallel), 3.34 ms (march work), up to 2.0 ms (skipping hidden pixels); PS4 and PS5. Storms are local stencils (position, radius, coverage) with nested rings that set rotation speed. Lightning gives a position; the renderer builds a stable flash mask | [S] |
| [Schneider 2023, Nubis Cubed](https://www.guerrilla-games.com/read/nubis-cubed) | Voxel clouds replace the 2.5D method; ray march accelerated by compressed signed distance fields; light sampling acceleration; built for a flying mount in under six months. No ms or resolution on the page | [V] |
| [Skybolt (Prograda, 2021)](https://prograda.com/2021/07/28/rendering-planetwide-volumetric-clouds-in-skybolt/) | One planet-wide shell, no stored volume. Global coverage map 8,096 × 8,096 at 5 km per pixel; tiling Worley coverage-modulation and Perlin cloud-type textures; 128³ Worley density. Erosion filter keeps the mean coverage across scales. One layer (more is future work); shadows and occlusion per vertex; no timings | [V] |
| [SpaceEngine dev blog, 27 March 2010](https://spaceengine.org/news/blog100327/) | Early development post: static 43,200 × 21,600 Earth cloud texture on a sphere 5 km up. Author suggests bump mapping from space and volumetric clouds close up. Faults seen: clouds blend wrongly with the surface ("some kind of color inversion"), and transparent sorting fails at some angles | [V] (a 2010 prototype, not the shipped renderer) |
| [Outerra blog, 9 February 2014](https://outerra.blogspot.com/2014/02/) | Volumetric clouds from noise with a variable threshold setting cover; a single layer; far out they "vanish" and pixelate | [V] |
| [MSFS forum thread](https://forums.flightsimulator.com/t/investigating-how-msfs-draws-clouds-for-weather/482387) | A user (not Asobo) infers that model cloud data is mapped to coverage, density and scatter | [S] |

Not found: first-party technical talks for Microsoft Flight Simulator, Star Citizen or Elite clouds; any precomputed Bruneton-style cloud method.

## Cloud lighting and ray placement

| Source | What it gives | Tag |
| --- | --- | --- |
| [Jendersie and d'Eon 2023](https://research.nvidia.com/labs/rtr/approximate-mie/), [DOI](https://doi.org/10.1145/3587421.3595409) | A Henyey–Greenstein plus Draine blend matches 95 % of the Mie phase function over a wide range of droplet sizes (range not stated) | [V] |
| [Kallweit et al. 2017, Deep Scattering](https://arxiv.org/abs/1709.05418) | A network fed a hierarchical density descriptor predicts multiply scattered radiance per shading point, trained on path-traced clouds; interactive, not real time | [V] abstract |
| [Wolkenliebe](https://github.com/Lokimorty/Wolkenliebe) (2026 game mod) | Small networks trained on path-traced lighting, exported as GLSL constants. Inputs: mostly optical depths in several directions from a 3D shadow volume. One network per layer kind (low water, upper decks) and for smoke and exhaust, which share that volume. Draine lobe for 20 µm drops, a fitted second-order lobe; reversible highlight roll-off around history. Claims unverified. Ideas only: most files are that game's shaders | [V] code read |
| [Bauer 2019, RDR2](https://advances.realtimerendering.com/s2019/index.htm) | Abstract: voxelised ray marching for the view, reflections and sky probes. Depth-aware ray placement per block seen only in Wolkenliebe's `PlaceRays.comp`, which cites the talk | [V] abstract, [S] placement |

## Cloud layers by body

| Body | Clouds | Altitude | Source | Tag |
| --- | --- | --- | --- | --- |
| Earth | Low: stratus, stratocumulus, cumulus, cumulonimbus. Middle: altocumulus, altostratus, nimbostratus. High: cirrus, cirrocumulus, cirrostratus | Low: surface to 2 km everywhere. Middle: polar 2–4, temperate 2–7, tropical 2–8 km. High: polar 3–8, temperate 5–13, tropical 6–18 km | [WMO Cloud Atlas](https://cloudatlas.wmo.int/en/clouds-definitions.html) | [V] |
| Venus | Sulphuric-acid deck, global | About 48–70 km (lower 48–50, middle 50–56, upper 56.5–70); haze 33–48 km below. Tops 72 ± 1 km at low and middle latitudes, 61–67 km poleward of 50° | Titov et al. 2018, [DOI 10.1007/s11214-018-0552-z](https://doi.org/10.1007/s11214-018-0552-z), [Oxford copy](https://ora.ox.ac.uk/objects/uuid:8b6555b8-41b1-4d29-a949-7a805020fcc4); layer split as cited by [Space Sci. Rev. 2025](https://link.springer.com/article/10.1007/s11214-025-01176-4) | [S] |
| Mars | Water ice; CO2 ice (iridescent) | In one set of Curiosity images water-ice clouds about 50 km, CO2-ice clouds 60–80 km, falling CO2 plumes down to 50 km. Typical water-ice cloud heights at other seasons not checked | [NASA/JPL](https://www.jpl.nasa.gov/news/nasas-curiosity-rover-captures-colorful-clouds-drifting-over-mars/) | [V] |
| Titan | Methane, convective | Convective tops mostly below 30 km, near the 40 km tropopause when surface humidity is above about 65 % (Barth and Rafkin 2010, [PDF](https://www2.boulder.swri.edu/~rafkin/barth_rafkin_2009_Icarus.pdf)). Liquid methane-nitrogen below about 16 km, solid above about 19 km (Icarus 206, 787, [abstract](https://www.sciencedirect.com/science/article/abs/pii/S0019103509004680)) | as listed | [S] |
| Jupiter | Ammonia-ice, NH4SH and water decks; zones thick, belts thin | Ammonia about 0.7 bar, NH4SH about 2 bar, water about 5–10 bar | [Wikipedia summary](https://en.wikipedia.org/wiki/Atmosphere_of_Jupiter), [VIMS study](https://arxiv.org/pdf/1506.01608) | [S] |

## Rain

- **Tatarchuk 2006, ATI ToyShop.** Canonical sources: SIGGRAPH 2006 course 26, chapter 3, [course notes chapter](https://advances.realtimerendering.com/s2006/Chapter3-Artist-Directable_Real-Time_Rain_Rendering_in_City_Environments.pdf), [slides](https://advances.realtimerendering.com/s2006/Tatarchuk-Rain.pdf), [ACM DOI 10.1145/1185657.1185828](https://dl.acm.org/doi/10.1145/1185657.1185828); a paper version with Isidoro at Eurographics NPH 2006 ([PDF](https://diglib.eg.org/bitstream/handle/10.2312/NPH.NPH06.061-073/061-073.pdf)). Read from the course chapter this session [V]:
  - Falling rain is a full-screen composite pass of several layers, drawn before post-processing.
  - Billboard particles for drips off objects (on the order of 10,000 to 15,000) and splashes (5,000 to 8,000 a frame), colliding with proxy objects.
  - Splashes use one filmed milk-drop sequence with random size, opacity and a horizontal flip.
  - An overhead lightmap lights splashes from lamps and sky.
  - Drop opacity is raised during a lightning flash.
  - Puddle ripples are a 256 × 256 lattice of heights simulated on the GPU. Drops are seeded as points and normals come from a Sobel filter.
  - Rain indoors is turned off by an engine state, the camera being inside the store. An alternative is a precomputed Boolean sky-visibility overhead map read in the rain shader.
- **NVIDIA 2007** [Rain SDK white paper](https://developer.download.nvidia.com/whitepapers/2007/SDK10/RainSDKWhitePaper.pdf): GPU animation (stream-out, geometry shader expansion) and a pre-rendered streak texture library [V for method].
- **Remember Me (Dontnod), [fxguide 2013](https://www.fxguide.com/fxfeatured/game-environments-partb/)**, with technical text from Lagarde's team [V]:
  - A 256² depth map rendered from above over a 20 × 20 m orthographic frustum (about 7.8 cm cells) places splashes on the CPU.
  - Meshes can be tagged to render only into it, such as glass that should stop rain.
  - The same map is proposed for occluding falling drops under cover, applied to the first two rain layers.
- **Fall speed.** Gunn and Kinzer 1949, [DOI 10.1175/1520-0469(1949)006<0243:TTVOFF>2.0.CO;2](https://doi.org/10.1175/1520-0469(1949)006%3C0243:TTVOFF%3E2.0.CO;2), measured drops of 0.08 to 5.8 mm at 20 °C and 1013 hPa: 0.5 mm 2.06, 1 mm 4.03, 5.8 mm 9.17 m/s [S] (table quoted by later papers, original not opened). Atlas et al. 1973 fit, speed = 9.65 − 10.3·e^(−0.6·D) m/s with D in mm [S]: 2 mm 6.5, 3 mm 7.9, 5 mm 9.1 m/s [calc]. Snow 0.5 to 1.5 m/s [M]. On other bodies the speed scales with air density and gravity ([arXiv 2102.09570](https://arxiv.org/pdf/2102.09570), not read in full).

## Wet and snowy surfaces

| Effect | Method | Source | Tag |
| --- | --- | --- | --- |
| Wet porous surface, physics | Water fills pores, so porous diffuse is replaced by mirror-like water specular; the non-porous part is unchanged; smooth, polished and painted surfaces change little. Porosity: ceramic tile 35 %, concrete 25 %, limestone 30–45 %, sand 25 %, clay 40–50 %, chalk 30–40 % (ranges vary by source) | [Lagarde 3a](https://seblagarde.wordpress.com/2013/03/19/water-drop-3a-physically-based-wet-surfaces/) | [V] |
| Cost of the full model | The double-layer model is too costly for PS3 and Xbox 360, a dry–wet lerp is costly, and it needs IORs that artists do not author | Lagarde 3a | [V] |
| Game wet model | Diffuse albedo × lerp(1, 0.2, porosity) at full wetness, blended in by WetLevel (0.2 is empirical). Glossiness moves toward 1 at half strength (0.5 × WetLevel). Porosity from a texture, a spare channel, or derived from glossiness; metals excluded by (1 − metalness). Water IOR 1.33; the specular change it causes is ignored. Thin film and puddles are driven by a separate accumulated-water value that flattens the normal; puddles become water | [Lagarde 3b](https://seblagarde.wordpress.com/2013/04/14/water-drop-3b-physically-based-wet-surfaces/) | [V] |
| Ripples | GPU height lattice, 256 × 256, seeded by drops | Tatarchuk 2006 | [V] |
| Snow cover | Mask from the world-up normal broken by noise and height; albedo and normal blend; optional displacement | [Frostbite GDC 2007](https://www.slideshare.net/slideshow/frostbite-rendering-architecture-and-realtime-procedural-shading-texturing-techniques-presentation/916077) | [S] |
| Deformable snow | Orthographic height pass from below, filtered and accumulated | [Barré-Brisebois, GDC 2014](https://media.gdcvault.com/GDC2014/Presentations/Barre-Brisebois_Colin_Deformable_Snow_Rendering.pdf) | [S] |
| Exposure-aware snow | Exposure from occlusion and slope, aware of wind direction | [Ohlsson and Seipel](https://ep.liu.se/ecp/013/007/ecp01307.pdf) | [S] |

## Lightning, fog and dust

- **Bolt shape.** Dielectric breakdown model, [Niemeyer, Pietronero and Wiesmann 1984](https://ui.adsabs.harvard.edu/abs/1984PhRvL..52.1033N/abstract), DOI 10.1103/PhysRevLett.52.1033: each step chosen in proportion to the local field, which needs a Laplace solve. [Kim and Lin](http://gamma-web.iacs.umd.edu/LIGHTNING/lightning.pdf) use adaptive grids and a convolution kernel for glow [S]. Fractal dimension about 1.34 ([DBM overview](https://gauss.math.yale.edu/fractals/Panorama/Physics/DLA/DBM/DBM.html)) [S].
- **ToyShop lightning** (course chapter, [V]): two pre-rendered lightning lightmaps (one far and angled, one overhead) in one 8-bit two-channel texture, mixed per object by script; one fetch plus a few ALU operations.
- **Frostbite 2015 volumetrics**, [slides](https://www.slideshare.net/slideshow/physically-based-and-unified-volumetric-rendering-in-frostbite/51840934) [V]:
  - Froxels of 8 × 8 pixel tiles and 64 depth slices, aligned to the 16 × 16 light tiles.
  - Halton jitter and a 5 % exponential history blend; history is skipped outside the frustum.
  - PS4 at 900p: 2.95 ms with 8 × 8 tiles, 0.83 ms with 16 × 16.
  - Animated media and moving lights leave trails; reprojection by velocity and neighbour clamping are listed as open.
  - Particles are voxelised into the extinction volume.
- **Mars dust.** Opportunity measured an optical depth of about 10.8 on 10 June 2018, against 0.6 on 30 May and about 0.5 on a typical day ([JPL](https://www.jpl.nasa.gov/edu/resources/teachable-moment/mars-rover-mission-comes-to-an-end-but-science-legacy-live-on/), [Planetary Society](https://www.planetary.org/articles/06-mer-update-opportunity-dust-storm-sleep), [Guzewich 2020](https://agupubs.onlinelibrary.wiley.com/doi/full/10.1029/2020JE006700)); Curiosity's 880 nm peak was 8.5 [S].
- **Speed of sound** for thunder delay: about 343 m/s in 20 °C Earth air, about 240 m/s on Mars, about 410 m/s at Venus's surface [M].
- **Wind on grass.** Ghost of Tsushima scrolls a wind texture over grass ([GDC 2021](https://gdcvault.com/play/1027033/Advanced-Graphics-Summit-Procedural-Grass), detail from a [third-party write-up](https://jairsantana.com/posts/grass/)) [S].
- **Unreal space-view cloud lighting**: users told to turn on per-sample atmospheric transmittance ([forum](https://forums.unrealengine.com/t/volumetric-clouds-lighting-from-space-view/623045); the option itself is in the docs above) [S].
