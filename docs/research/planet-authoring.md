# Planet authoring: landforms, biomes, climate and weather controls

Note for the climate-and-weather design: how shipped planet engines and terrain tools let designers set landforms, biomes, climate and weather, how they keep hand edits over regenerated results, and what API shape fits a code-first engine. Legend: [V] verified at the source this session, [S] secondary source (search summary or community write-up), [M] memory/unverified, [calc] computed here, [A] our analysis. Many talks (GDC Vault, CitizenCon) could not be opened in full; those claims are [S] or [M] and are marked so.

## 1. Shipped planet-scale systems

Per-system detail and citations: [planet-authoring-sources.md](planet-authoring-sources.md).

| System | What designers or the generator set | Weather | Tag |
| --- | --- | --- | --- |
| Elite Dangerous | Real catalogue stars seed a generated galaxy; simulated planet values (volcanism, heating, tides) set ranges for tectonics and volcanism, packed into a per-planet GPU buffer that modulates noise | Not in the source | [V] |
| No Man's Sky | Seed gives planet style; voxel terrain; biomes from thresholds on derived values; generated and hand-made content share one path | Per-planet, from the seed; controls not seen | [S] |
| Star Citizen | Temperature and humidity maps choose biomes; artists paint climate layers; later rule-based scatter | Weather types from a rotating planet-scale texture | [S] fan wiki |
| Starfield | Per-planet biome list, temperature class, gravity; atmosphere and water types set hazards | A per-planet list of possible weathers | [S] fan wikis |
| KSP | Per-body config, fixed seed, painted biome map | None | [S] |
| Flight Simulator 2024 | Real-world data; weather presets are layered descriptions (cloud layers, wind layers, pressure, temperature, aerosol, precipitation, snow cover, storm cells) | Live or preset, not a simulation | [S] |

Pattern: no shipped system exposes "set the climate". Designers set planet-level numbers (mass, temperature class, biome list) or paint maps, and the rest is derived. Weather in space games is a coarse layer on top (a rotating texture, a per-planet list), not a fluid simulation [S].

## 2. Terrain and biome authoring tools

| Tool | Model | Keeping manual work | Tag |
| --- | --- | --- | --- |
| Far Cry 5 (GDC 2018, Houdini) | 64 × 64 m sectors; freshwater, then cliffs, then biomes, each passing masks on; height maps, splines, painted biome masks | Painted sub-biomes, cleared areas and road splines override; output identical on any build machine; nightly full refresh, on-demand per area in the editor | [S] |
| Houdini heightfields | Node graph; named layers travel with the field; most nodes take a mask | Hand edits live as layers in the graph | [V] |
| Gaea, World Machine | Node graphs exporting height and masks | Final edits engine-side, since re-runs overwrite | [S] weak |
| Unreal PCG Biome Core | Biomes from volumes, splines or textures; layered by priority with blend range, noise, density; local preview | A local graph per biome actor, then a global graph that only updates modified points | [V] |
| Dwarf Fortress | Min, max and weights per quality (elevation, rainfall, temperature, drainage, volcanism, savagery) | A world failing a rejection test is re-rolled; a changed bound gives a different world | [S] |

Two models recur: a graph (re-run everything, masks as the join) and a parameter panel (few knobs, the rest derived). Edits survive regeneration only when stored as separate data keyed by place (splines, painted masks, exclusion volumes), never baked into the output [S] [A].

## 3. Weather control tools

| Tool | Controls | Tag |
| --- | --- | --- |
| Horizon Zero Dawn | A weather texture: red coverage, green precipitation, blue cloud type, moved by a simulation or replaced by hand for cutscenes; precipitation pushes to cumulonimbus at 70 % coverage; clouds about 2 ms | [V] |
| Ultra Dynamic Weather (Unreal) | Presets as data assets; `Change Weather` blends over a transition length; random variation with per-season odds; spline override volumes with priority and transition width; moving radial storms; snow builds on materials over time | [V] |
| Enviro 3 (Unity) | Presets with biome zones; wetness and snow simulation; procedural lightning [V]. One weather at a time, zones swap it, removal zones clear rain indoors [S] | [V]/[S] |
| Flight Simulator | Layered preset files | [S] |

Common API shape: named preset, blend time, optional zone or override volume. None is a pure function of time; all are stateful directors [A].

## 4. Applying "physics derives, overrides win" to climate

Evidence from section 2 (Dwarf Fortress rejection, Star Citizen climate layers, Starfield class names) suggests exposing few inputs and checking combinations.

| Expose as Recipe inputs (pin-able) | Derive by default |
| --- | --- |
| Star flux (or inherit from Rails), tilt, spin period, surface pressure, ocean fraction, mean temperature offset | Equator-to-pole temperature curve, Hadley-style wind belts, rain by wind-ward coast and mountain barrier, snow line, biome from a Whittaker-type table |
| Small biases: `Aridity`, `Storminess`, `Seasonality`, each a signed multiplier on a derived field | Weather statistics (storm frequency from humidity and temperature gradient) |

Checks as results, in the style of Pins and Unmet in the Star System constraints: for example "ocean fraction 0.9 with Aridity +1", "pressure 0 with rain", "tilt 0 with strong seasons", "temperature class below water freezing with a liquid ocean". Each reports met or broken-by-pin, never a clamp. Dwarf Fortress shows the failure of the opposite approach: hard rejection plus re-roll gives endless loops and surprising results [S]. Prefer reporting.

## 5. Recipe design

- **Versioning.** ADR 0028's Format and stable parameter ids fit a planet Recipe only if the Recipe persists. Planet Recipes are authored, so Format upgrade steps matter when a field changes meaning; a planet bake needs a fingerprint so a Generator version bump is reported [A].
- **Preset inheritance.** Recipe = base preset plus a sparse overlay of pinned values. Ultra Dynamic Weather saves its live manual state as a preset [V], so presets and live state share one shape [A]. "Mars, but wetter" is a base with one pin. Store the overlay, not the merged result [A].
- **Stable seeds.** Dwarf Fortress shows the trap: changing one bound re-rolls the world [S]. Fix with one seed per layer (plates, craters, noise detail, rivers, flora, weather) derived by hashing seed plus a layer name, and keep layer inputs independent where possible so changing ocean fraction does not move plates. Dependent layers still change by design (rivers follow height); say so in the UI [A].
- **Preview time.** The only hard number found: Far Cry 5 generates per 64 m sector in editor and runs a full refresh nightly [S]. No source gives a whole-planet regeneration time. [A] Use two tiers: a coarse body map regenerated on parameter change (the 6 x 1024² body map is about 6.3 M cells [calc]), and a local detail tier regenerated only for sectors in view.
- **Caching.** Key cache entries by (Recipe hash, Generator version); the Asset Cache already planned for the body map fits. Unreal Biome Core runs a local graph per biome actor and a global graph that only updates modified points [V], the same idea.

## 6. Code-first API sketch [A]

```csharp
var mars = BodyRecipe.From(Presets.Mars) with
{
    Climate = Climate.Derived with { Aridity = -0.4f, OceanFraction = 0.15f },
    Weather = WeatherRecipe.Derived with { Storminess = 0.5f },
};
var report = mars.Check();        // Pins, Unmet, like Star System checks
```

Runtime: `Weather.At(body, position, time)` returns a struct (temperature, wetness, precipitation kind and rate, wind, cloud cover, lightning chance). `Weather.Override(area, preset, blend)` posts a small replicated Weather Override; an area is a centre and radius on the body, not a simulation Zone. `Weather.Forecast(body, position, from, hours)` samples the same function. Presets are named values, not files.

## 7. Debug Views designers need [A]

Biome map; temperature (annual mean, min, max); precipitation by season; wind vectors at surface and aloft; drainage and flow accumulation; plate boundaries and plate id; crater age; cloud cover and precipitation channels (the Horizon weather map is the model [V]); Pins and Unmet list next to the Recipe; a "what changed" diff between two bakes.

## 8. Gotchas

- Changing one parameter reshuffles the planet when layers share a seed or random stream [S, Dwarf Fortress].
- Strict combined limits cause endless rejection [S].
- Hand edits stored in the output are lost on regeneration; store masks, splines and volumes keyed by place [S].
- Weather in presets has no spatial coherence unless it is a map or areas; Enviro plays one weather at a time and swaps it by zone [S].
- Blends need a defined length: Ultra Dynamic Weather blends presets over a transition length and override volumes over a transition width [V].
- Tool comparisons online are low quality; do not cite them for design [A].

## 9. What this means for CaelithasEngine [A]

- **The four layers hold**, with one push-back: do not make Weather an unrelated noise field. Evidence shows weather as a map plus preset director (Horizon, Star Citizen rotating texture). A pure function of Seed and Universe Time can still be a map: precompute a coarse weather statistics map in the body map (Climate), then evaluate fronts as a pure function of time over it.
- **Gameplay Output** (needs exact hashes): heights, rivers, lakes, biome ids, `Liquid`, and anything gameplay reads, such as wind for physics and temperature. Weather values read by simulation use `DetMath`; clouds and rain are Visual Output.
- **Bake and Climate in one body-map pass** with per-layer seeds. Seasonal climate is a function of Calendar time over cached annual curves, so no re-bake.
- **`IAtmosphere.Wind(position, time)`** is the one hook for foliage, water waves and clouds; replace the global `Renderer.Wind`.
- **Weather Overrides** are small replicated records (area, preset id, blend, start Universe Time), the shape of Ultra Dynamic Weather's override volumes and radial storms [V]. N10 reads coverage and precipitation from the same function, like Horizon's weather map.
- **Validation** reuses the Pins/Unmet mechanism, with the checks in section 4.
- **Debug Views** in the Editor as listed in section 7; a weather-map view costs little because it reads the same function.

## 10. Open questions for the maintainer

1. **Is weather Gameplay Output?** Options: all Visual; wind, temperature and precipitation kind Gameplay (via `DetMath`) with cloud and rain visual; everything Gameplay. Recommend the middle one, so buoyancy, survival and sailing agree on both machines.
2. **Weather source.** Options: pure noise fronts; map-driven fronts over the body map; a stateful director with presets. Recommend map-driven fronts plus a small override list, because it keeps zero bandwidth and gives designers a map to read.
3. **Exposed climate inputs.** Recommend flux, tilt, spin, pressure, ocean fraction plus `Aridity` and `Storminess` biases; derive everything else.
4. **Incoherent pins.** Options: report only; report and refuse to bake; report and clamp. Recommend report only, as ADR 0023 does for orbits. Out-of-range single values are still rejected by `Validate` if ADR 0028 applies.
5. **Seed layering.** Options: one seed; hashed per-layer seeds; per-layer seeds plus explicit "lock this layer" pins. Recommend per-layer hashed seeds, with a lock only if designers ask.
6. **Artist edits over regeneration.** Options: none (Recipe only); painted masks and splines stored in the Recipe; hand-edited bake deltas. Recommend masks and splines in the Recipe, because they stay valid when the bake changes.
7. **Presets as Recipes or assets.** Recommend C# values (`Presets.Mars`) with `with` overlays.
8. **Preview tiering.** Is 6 x 1024² regeneration fast enough for live editing, or do we need a low-res preview tier? Measure first; recommend a 6 x 256² preview.
9. **Weather Forecast API.** Required for gameplay (sailing, farming), or a later extra? Recommend later, but keep `Weather.At` pure so it is free.
10. **Which planets get weather?** Rocky with atmosphere only, or gas giants too (Star Citizen reused clouds for a gas giant [M]; [rendering.md](../design/rendering.md) already plans gas giants as a ray-marched shell)? Recommend rocky first.
11. **Format versioning for planet Recipes.** ADR 0028 (proposed) covers any Recipe that outlives a release. Do planet Recipes persist (player-made or shared planets)? Recommend yes, so they carry a Format from the first saved one.
