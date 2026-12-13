# The Galaxy and its sky

Status: built in M2 slice 6 · Package: `CaelithasEngine.Universe` (headless; depends on Core only), namespace `CaelithasEngine.Universe.Galaxy`

Split out of [universe.md](universe.md), next to [universe-systems.md](universe-systems.md). This doc holds where a Galaxy's stars are, how a Sector's stars are drawn, and how the night sky is built from any point. Types: `GalaxyShape`, `GalaxyRecipe`, `GalaxyGenerator`, `SectorRecipe`, `GalaxySector`, `GalaxyStar`, `StarTiers`, `Photometry`, `BlackbodyColour`, `GalaxySky`, `SkyParameters`, `SkyObject`, `SkyCounts`.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Shape | Thin and thick exponential discs, a bulge, four log-spiral arms as a ±14% modulation; Milky Way values from Bland-Hawthorn & Gerhard 2016, Reid 2019, Drimmel & Spergel 2001 | Primary surveys; a few numbers a game can change ([research](../research/galaxy-and-sky.md#1-galaxy-structure)) |
| Density | 0.086 stars per pc³ at the Sun: Gaia's 0.081 main-sequence stars plus giants and remnants | The sky count to magnitude 6.5 lands on the Bright Star Catalogue's |
| Star Tiers | The population cut by brightest visual luminosity, a factor 2 per Tier from 0.1 L☉: 28 Tiers | A sky query visits only the Tiers bright enough to show at each distance |
| Sector Blocks | Tier `t` is drawn over cubes of `2^min(t/2, 10)` Sectors: Poisson from the Block's highest density, thinned to the density at each candidate | Each Tier's reach spans 3 to 4 Blocks, so no Tier visits millions of Sectors |
| Star Ids | Index `tier · 2^24 + j`, `j` the candidate in its Block | The Id names the Tier, so `StarId.SeedIn` gives the same star to the sky and its Star System |
| Photometry | IAU 2015 B2 bolometric magnitudes, Torres 2010's `BC_V`, and lux from magnitude by `−2.5 log₁₀ E − 13.99` | Physical lux, so slice 18 applies exposure like any other light |
| Dust | A slab: 1.5 mag/kpc in the plane at the Sun, 100 pc scale height (Gontcharov 2016), 2.2 kpc scale length | Integrates exactly along a line of sight |
| Sky Object | 16 bytes: direction (`float3`), log₁₀ lux after dust (`Half`), colour index, kind | One GPU buffer; [universe.md](universe.md) said absolute magnitude, which made the renderer redo distance and dust |
| Glow | A 16² × 6 cube map of glow tiles, ray-marched through density, the light of stars too faint to draw, and dust | The Milky Way's band and every star below the limit, in 1,536 Sky Objects |
| Colour | 64 blackbody colours, 1,000 to 40,000 K, linear sRGB of unit luminance | Computed offline; a test regenerates it |
| Art direction | `SkyParameters` (magnitude limit, glow strength) on the sky; star density on `GalaxyShape` | [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md): physical by default, a game asks for more |

## The Galaxy

The Galaxy's centre is the centre of Sector (0, 0, 0); its disc is the xy plane and +z is north. `GalaxyShape.MilkyWay` puts the Sun's radius at 8.2 kpc (3,343 Sectors) and scales its densities so the local value is `LocalDensity`; the bulge holds 35% as many stars as the discs. Nothing outside `Radius` (20 kpc) has stars. `GalaxyShape.Validate` names the value out of range.

`StarTiers` cuts the Stellar Population's unit square (mass quantile, age) into rectangles: mass slices at most 2% wide, with breaks at 0.08, 0.5, 8, 20 and 150 M☉, each split where its stars leave the main sequence or die. A rectangle's Tier is its brightest star's: Tier 0 holds everything up to 0.1 L☉ in V (91% of stars), and each Tier above doubles that. Tier 9, up to 51 L☉, holds the red clump giants, so it is the largest above Tier 0. A star's light inside a rectangle is interpolated in log mass and log age, and computed exactly near a stage boundary, so it is within 1% of `StellarPopulation.AtAge` (a static check throws otherwise).

A Sector's stars come from every Tier's Block around it: Poisson with the Block's highest density as mean, each candidate placed uniformly by 21 bits per axis and kept if a draw beats density over that highest density. So the stars in any Sector are a Poisson draw from the density. The giants' share, 15% of the main-sequence life, was calibrated here: 10% gave 7,600 stars to magnitude 6.5, 15% gives 9,100 with 45% of them giants, as the Hipparcos-based count has.

## The sky

`GalaxySky.Query(position, magnitudeLimit, output)` writes the glow tiles first, then every star brighter than the limit, brightest Tier first. A star's flux is its visual luminosity, its distance and the dust's extinction along the line; stars within 1,000 AU are left out, because Rails draw the observer's own Star System. `SkyCounts.Missed` counts stars that did not fit: from the inner Galaxy the physical sky holds far more than 9,100.

The brightest eight Tiers hold 3,800 stars in the whole Galaxy, drawn once when the sky is built. Each fainter Tier keeps the stars that could beat the limit from anywhere within an eighth of its reach, about 23,000 stars at the Sun's place, and draws them again when the observer leaves that sphere or the limit changes. So a query from near the last one only moves the kept stars. The glow is recomputed when the observer has moved 256 light-years or the limit changed.

Each glow tile integrates, along its centre ray in 48 geometric steps from a quarter Sector to across the Galaxy, the density times the light of the stars too faint to be drawn at that distance, dimmed by the dust so far. Its luminance is its flux over `GalaxySky.GlowTileSolidAngle`. The tiles are in Vulkan's face order and texel layout, so slice 18 uploads them as a cube map.

## The colour table

Entry `i` is a blackbody of `1,000 K · 40^(i/63)`: Planck's law against Wyman, Sloan and Shirley 2013's fit of the CIE 1931 2° observer, 360 to 830 nm, to linear sRGB with negative channels clamped, scaled to unit luminance so the flux carries brightness. The fit, not the CIE's tabulated functions (CC BY-SA 4.0), keeps share-alike terms out of the engine; it puts Illuminant A within 1.4e-3 of its CIE chromaticity. The Sun comes out slightly warm (D65 is white), 3,000 K red.

## Measured

From the Sun's place in the physical Milky Way, seed 42: 9,825 stars to magnitude 6.5, and 9,729 to 9,916 for seeds 1 to 5 (Bright Star Catalogue: 9,096). Per magnitude from −2: 0, 2, 7, 32, 117, 375, 1,184, 3,782 and 4,326. The glow's luminance runs from 2.4e-5 cd/m² toward the poles to 3.3e-4 toward the centre, and sums to 8.5e-4 lux against 2.4e-4 from the stars drawn.

Bench (Ryzen 7 9800X3D), allocating nothing:

| Benchmark | Cost | What |
| --- | --- | --- |
| `Universe.GalaxySky` | 0.25 ms | A query 0.01 light-year from the last, each Tier redrawn as the observer leaves its sphere |
| `Universe.GalaxySkyJump` | 9.7 ms | A query 64 Sectors from the last: the glow (3.4 ms) and every Tier drawn afresh |
| `Universe.GalaxySector` | 4.4 µs | One Sector's stars; 0.6 KB allocated |

Building a `GalaxySky` takes 45 to 75 ms, for the Galaxy-wide Tiers. It keeps about 1.3 MB of stars.

**Is 8 light-years the right Sector size?** Yes. Sector Blocks scale with each Tier, so the sky's cost hardly depends on the Sector; only Tiers 0 and 1 use one-Sector Blocks. Halving every Block, about what 4 ly Sectors would give, raised a jump to 13 ms; doubling them raised it to 10.2 ms and a Sector's generation fourfold, to 16 µs; quadrupling, to 12.4 ms and 101 µs. The query between jumps stayed at 0.24 to 0.29 ms. The Sector edge is also a save-format constant (`UniversePosition.SectorEdge`).

## Threads and cost

`GalaxyGenerator` is pure and stateless, safe on any thread; `GalaxySector` is immutable. A `GalaxySky` belongs to one thread, for its caches. A query allocates nothing once those have grown to the sky's size. The first query from a new place costs a jump: a game that teleports can build a second `GalaxySky` on a worker.

## Not yet

- A `StarCatalog` pack overriding a Sector's stars ([ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md)).
- Binary stars, open clusters and the halo; the bar is folded into the bulge.
- Dust clouds: the slab has no Coalsack, and its radial profile is taken at the observer.
- Refilling Tiers on a worker, so a jump does not stall a Frame.

## Sources

[galaxy-and-sky.md](../research/galaxy-and-sky.md) · [orbits-and-star-systems.md](../research/orbits-and-star-systems.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md) · [M2 slice 6 result](../plans/m2-slices-universe.md#6-galaxy-and-sky-query)
