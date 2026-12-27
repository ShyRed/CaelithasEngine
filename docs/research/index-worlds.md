# Research index: Worlds (proposed, before M4)

Part of the [research index](README.md). Claims tagged [M] still need checking against their source. Add a new write-up as one row, in alphabetical order, so parallel changes do not collide.

Landforms, climate, weather, water and particles on Orbital Bodies. Each note has a `-sources.md` companion with its tables and source list. An Opus review re-checked every number a recommendation rests on (2026-12-18). Decisions: [ADR 0030](../adr/0030-weather-is-a-pure-function-of-time.md), [planet-bake.md](../design/planet-bake.md) and [climate-and-weather.md](../design/climate-and-weather.md).

| Write-up | Covers |
| --- | --- |
| [coarse-ground.md](coarse-ground.md) | What noise continues a coarse map without a smooth or doubled band, its strength from the map's steepness checked against Earth, the bound on a drawn grid's error |
| [erosion-and-hydrology.md](erosion-and-hydrology.md) | Stream power at body-map scale (layout only at 10 km), Priority-Flood with a total order, drainage on the cube-sphere, a vector River Network narrower than a cell, lakes and spill points, waterfalls, bake cost, runtime hydrology |
| [orbit-views.md](orbit-views.md) | The Reference Set of coasts and rivers from orbit: measured reflectances of forest, meadow, desert, snow and sea, haze and glint from 400 km, widths in pixels |
| [particle-systems.md](particle-systems.md) | GPU particle stages (Thomas 2014, Niagara, Frostbite), closed-form weather particles, rain occlusion, the Gameplay and Visual split, fixed modules under NativeAOT, budgets, what the renderer lacks first |
| [planet-authoring.md](planet-authoring.md) | How Elite, No Man's Sky, Star Citizen, Starfield, Far Cry 5, Houdini, Gaea and Unreal PCG expose planets; edits that survive regeneration; weather presets; per-layer seeds; a code-first API |
| [planet-climate.md](planet-climate.md) | Insolation from Rails, zonal energy balance (North and Coakley), ice-albedo bistability, Hadley width against rotation, rain belts and rain shadows, seasons as a harmonic, Whittaker and Köppen, Surface Classes, cost |
| [planet-landforms.md](planet-landforms.md) | Tectonic styles, Voronoi against Cortial plates, craters (transition, depth, saturation), volcanoes, canyons, dunes, glacial forms; Stamps with conservative Bounds and order-independent placement |
| [planet-water-bodies.md](planet-water-bodies.md) | Wind-driven wave spectra per body, swell by dispersion, a Gameplay wave sum against the visual FFT, shorelines and tides, river level profiles and Manning, waterfalls, ice, Liquid Kinds |
| [procedural-weather.md](procedural-weather.md) | Weather in shipped games, closed-form Weather Systems against Markov chains, wind and turbulence (Kaimal), lightning rates (Price and Rind), accumulated state as windowed integrals, Overrides, forecasts, time warp |
| [real-land.md](real-land.md) | Measured on elevation data: slope, relief and heights of Earth's land at 10 and 39 km cells by kind of land, Mars and the Moon, peaks above the coarse map, continents, belts, shelves and coasts from above, ten marks of a real map, targets for W3a, W5b and W5c, 36 photographs |
| [river-shapes.md](river-shapes.md) | Measured on 591,000 half bends of rivers over 90 m: how much rivers wind by width and slope, length of bends, slope and width by discharge; the depth formula and why its exponent is 0.4; 7 photographs, targets for the River Network |
| [sea-drawing.md](sea-drawing.md) | An opaque sea on CDLOD Nodes: three ways to the shoreline, a rough sea's reflectance and mean reflected ray, clouds in the reflection, colour by absorption and back-scatter, foam, ratios from 17 photographs |
| [solar-system-weather.md](solar-system-weather.md) | Measured surface conditions, winds aloft and at the surface, clouds, precipitation, lightning evidence (Mars discharges, Venus disputed), liquids; preset parameters, derived against authored |
| [volcanoes-and-old-ranges.md](volcanoes-and-old-ranges.md) | Measured on elevation data: height, width and shape of 53 large volcanoes on Earth and Mars, spacing, swell and height by age of hotspot chains, height and width of old ranges; small cones and calderas from papers; targets for volcano chains |
| [weather-rendering.md](weather-rendering.md) | Clouds from ground to orbit (Horizon, Frostbite, Unreal), the Weather Map, cloud altitudes per body, rain and its occlusion, wet and snowy surfaces (Lagarde), lightning, fog and dust, budgets per preset |
