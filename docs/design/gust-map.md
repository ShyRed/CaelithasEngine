# The gusts' map on the GPU

Status: built (M4, B10d, [plan](../plans/m4-weather.md)); nothing drawn reads it yet · Package: `CaelithasEngine.Rendering` (`GustMap`, `GustMaps`, `gust-map.slang`), fed by `IGustSource` of `Procedural`

Grass, trees and particles bend by thousands, and none of them can ask the [air](weather.md#wind-near-the-ground) for itself. So each View keeps a map of the gusts round its camera. It is Visual Output, but its numbers are the very ones that Gameplay asks for: a banner that the processor blows and the grass below it feel one gust.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Who works it out | The processor, from `GustPattern` | One noise in one place. A twin in a shader would need 64-bit products and 80 hashes a texel |
| What is stored | The two patterns, each where it lay before it drifted | It lies still there, so a texel is worked out once and the map only scrolls |
| Size | 64 × 64 texels at 8 m and at 32 m for each pattern, wrapped round | Gusts to 200 m finely and to 830 m coarsely; the smallest eddies are 16 m |
| Where it lies | A mapped buffer for each View, read by its address | No layouts and no copies; one set of texels for all Frames in flight |
| The mean wind | One for a View, in the header | Ranges and forests far off come when somebody sees the lack |

## How it goes

- **`Renderer.Air`** takes the body's frame, the weather or a `SteadyWind`, and the Frame's `WindTime`. Without it nothing is made. `Renderer.Wind` still sways all that is drawn, so no picture changes.
- **A pattern lasts two minutes** and has no strength when it comes in, so its texels are filled while it grows and none is made ahead.
- **After a jump,** as on landing, all is missing at once. 256 texels a Frame are filled for all Views together, nearest first, and the gusts reach out from the camera by half a texel a Frame, so they grow in and never pop.
- **No Frame in flight reads a texel that is being written.** Gusts end 6 texels inside the window's edge, and only what left the window is written over. That holds up to near 2 km/s, or 72 m within the Frames in flight; a faster camera may see a far gust of another place for a Frame. Every write is flushed, as the memory needn't be coherent.
- **Fast days.** From 60 times real time on there are no gusts ([two clocks](weather.md#wind-near-the-ground)), so the map has nothing to fill.
- **The grass's own field** picks new axes as soon as the wind has turned by 2.6 degrees, and its gusts would jump. The map's axes stay with their pattern, so B10e cures that.

## Cost

131 KB for each View, 526 KB for four. The processor pays all of it, as no GPU pass fills or copies the map. A Frame of one View, in a lane shared with other jobs [M]:

| | p50 | p95 | p99 | Texels a Frame, mean |
| --- | --- | --- | --- | --- |
| Riding at 12 m/s, new patterns included | 0.8 µs | 30 µs | 82 µs | 8.5 |
| Flying at 100 m/s | 0.2 µs | 30 µs | 63 µs | 33 |
| The 40 Frames after a jump | 32 µs | 33 µs | 39 µs | 248 |

At most 256 texels a Frame are worked out for all Views together, so four Views fill four times as slowly after a jump, not at four times the cost. Asking the air for its patterns comes on top, once a View and Frame: about 5 µs with a body's weather.

## Tests

- `GustMapTests`, without a GPU: behind a moving camera for four minutes the map gives the air's own gusts, within an eighth near by; nothing is allocated; it fills outwards after a jump, within its budget; nothing on fast days.
- `GustMapGpuTests` (`Gpu`): a shader reads both Views' maps through `gust-map.slang`, for every Frame in flight, against `Air`.
