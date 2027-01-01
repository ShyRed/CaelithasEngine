# The gusts' map on the GPU

Status: built (M4, B10d, [plan](../plans/m4-weather.md)); the grass reads it (B10e) · Package: `CaelithasEngine.Rendering` (`GustMap`, `GustMaps`, `gust-map.slang`), fed by `IGustSource` of `Procedural`

Grass, trees and particles bend by thousands, and none of them can ask the [air](wind.md) for itself. So each View keeps a map of the gusts round its camera. It is Visual Output, but its numbers are the very ones that Gameplay asks for: a banner that the processor blows and the grass below it feel one gust.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Who works it out | The processor, from `GustPattern` | One noise in one place. A twin in a shader would need 64-bit products and 80 hashes a texel |
| What is stored | The two patterns, each where it lay before it drifted | It lies still there, so a texel is worked out once and the map only scrolls |
| Size | 64 × 64 texels at 8 m and at 32 m for each pattern, wrapped round | Gusts to 200 m finely and to 830 m coarsely; the smallest eddies are 16 m |
| Where it lies | A mapped buffer for each View, read by its address. The address comes from a push constant or a binding, never out of another buffer's row | No layouts and no copies; one set of texels for all Frames in flight. AMD's compiler gets addresses out of rows wrong ([gpu-workarounds.md](gpu-workarounds.md)) |
| The mean wind | One for a View, in the header | Ranges and forests far off come when somebody sees the lack |

## How it goes

- **`Renderer.Air`** takes the body's frame, the weather or a `SteadyWind`, and the Frame's `WindTime`. Without it nothing is made. With it the grass bends by the map, and `Renderer.WindAt` answers what hangs with the same air at its own place. Trees, clouds and Effects still go by `Renderer.Wind` until they move over, so a game sets both to one wind; `Wind.Towards` eases that one, so that no tree jerks.
- **Another source,** such as a weather with one more `WeatherOverride`, starts nothing anew: a pattern's numbers hang on its Seed and the place alone. A `SteadyWind` with `BodyWeather.GustSeedOf` goes over into a body's weather without a trace.
- **A pattern lasts two minutes** and has no strength when it comes in, so its texels are filled while it grows and none is made ahead.
- **After a jump,** as on landing, all is missing at once. 256 texels a Frame are filled for all Views together, nearest first, and the gusts reach out from the camera by half a texel a Frame, so they grow in and never pop.
- **No Frame in flight reads a texel that is being written.** Gusts end 6 texels inside the window's edge, and only what left the window is written over. That holds up to near 2 km/s, or 72 m within the Frames in flight; a faster camera may see a far gust of another place for a Frame. Every write is flushed, as the memory needn't be coherent.
- **Fast days.** From 60 times real time on there are no gusts ([two clocks](wind.md)), so the map has nothing to fill.
- **Grass** ([grass-blades.md](grass-blades.md)) takes the mean wind of the header and the map's gust at its root. The smallest eddies are 16 m, but a meadow shows waves of some metres, so the shader adds a noise of 6.4 and 3.2 m cells: up to 36% of the wind at that place either way, so waves are high where a gust passes. It lies still in the lattices of the two patterns and comes and goes with them. So neither gusts nor waves jump when the wind turns, where the old field chose new axes after 2.6 degrees.
- **The last Frame's header** lies beside this one's in the same slot, for the motion of what bends. In its own slot the next Frame could write over it while this one is drawn.

## Cost

131 KB for each View, 526 KB for four. The processor pays all of it, as no GPU pass fills or copies the map. A Frame of one View, in a lane shared with other jobs [M]:

| | p50 | p95 | p99 | Texels a Frame, mean |
| --- | --- | --- | --- | --- |
| Riding at 12 m/s, new patterns included | 0.8 µs | 30 µs | 82 µs | 8.5 |
| Flying at 100 m/s | 0.2 µs | 30 µs | 63 µs | 33 |
| The 40 Frames after a jump | 32 µs | 33 µs | 39 µs | 248 |

At most 256 texels a Frame are worked out for all Views together, so four Views fill four times as slowly after a jump, not at four times the cost. Asking the air for its patterns comes on top, once a View and Frame: about 5 µs with a body's weather.

## Tests

- `GustMapTests`, without a GPU: behind a moving camera for two minutes the map gives the air's own gusts, within an eighth near by; no Frame allocates; it fills outwards after a jump, within its budget; nothing on fast days.
- `GustMapGpuTests` (`Gpu`): a shader reads both Views' maps through `gust-map.slang`, for every Frame in flight, against `Air`.
