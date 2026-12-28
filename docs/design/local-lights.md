# Local lights

Status: being built (L1), brought forward from M7 · Torches, campfires and lamps: lights at a place, beside the sun and the moon. Research: [local-lights.md](../research/local-lights.md). Steps: [local-lights.md](../plans/local-lights.md).

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Where the light is added | `localLight` in `lights.slang`, which every lit draw adds to `lightSurface` | One loop for meshes, Impostors, terrain, grass, flowers and water, in every Shading Preset |
| The grid | 16 × 9 tiles and 24 slices of a View, 0.5 to 200 m deep, each a little deeper than the last; past the end the last slice holds | Clustered forward ([ADR 0003](../adr/0003-vulkan-gpu-driven-renderer.md)) |
| A cell | A bit for each light, two words: 64 lights a View | No lists to allocate or overflow. M7 adds words, up to 256 lights, and changes nothing else |
| Filling it | One dispatch a View in the cull pass, a light's sphere against each cell's box | A cell may name a light that just misses it, and never misses one that reaches it |
| More than 64 | The ones that light the camera's surroundings most (candela over distance squared); one that loses its place goes out at once | A game may add any number |
| Units | Candela and metres, pre-exposed as the sun | One exposure for all light. A torch that lights a dark night shows nothing at noon |
| Far away | A light whose reach ends 200 m off is left out; over the 40 m before that it fades | A campfire is seen from 260 m on a dark night, and would pop in |
| Falloff | The square of the distance, faded to nothing at `Reach`; no stronger than at the source's own radius | The square alone never ends |
| A look's part | `IShadingModel.local`, without a table or a screen derivative | It runs in a loop. Photoreal leaves out the DFG table; Anime keeps its step, at a fixed softness, and gives the far side none of the fire's colour |
| Low | A path of its own (L5) | The forest walk leaves some 3 ms there |

**No addresses in the loop.** The lights and the cells are bound buffers read by an index. AMD's compiler has worked out addresses wrongly where a shader reads a row through a 64-bit address inside a branch ([gpu-workarounds.md](gpu-workarounds.md)), and a loop over lights would do just that.

## What a game does

`Renderer.AddLight` gives a `LocalLight`; the game sets its strength, colour, reach and cone, and moves it by its `Position`, as it moves a `MeshInstance`. `LocalLight.ColorOf` gives a glowing body's colour. So one light serves a torch that is carried, a campfire, a white ceiling lamp and a headlight with a beam; nothing in it knows of fire.

**Real fire looks right as it is.** At the night's lowest exposure (EV100 −4) a surface under 0.21 lux shows as middle grey, about a full moon's light. So a torch of 10 cd does that at 7 m and is lost in the dark at about 20 m; a fire of 150 cd at 27 m and 75 m. The sample uses these two. The exposure goes by the lit part of a night, not by the black around it ([exposure.md](exposure.md)).

## To come

- **Firelight's colour at night:** night vision takes the colour out of anything this dim, by its brightness alone, so firelight turns grey-pink. The eye's rods hardly see red: its part should shrink for warm light. That touches nights without a fire too, so it is a look change of its own.
- **A bright patch keeps its orange:** a fire far off in a dark night lies many stops over middle grey, where the tone curve turns its ground white. Past a start, each further stop of local light will count less, with its hue kept.
- **Shadows (L3):** a cube for each of the nearest lights, drawn once for a light that stands. The ground itself will cast none at first: a fire stands so low over it that it would shade itself, so a fire in a hollow lights the land past its edge.
- **Flicker and the flame** come with the general effect system, whose fire is one starting Recipe. Flicker is a function of the light's Seed and the clock, so it holds no state. The engine holds its depth under 10%, for every game: more than three flashes a second of 10% or more, over a quarter of the central view, can cause seizures (WCAG 2.3.1), and a torch flickers faster than that. Reduced motion stills it.
- **Mist (L4)** takes the same lights.
- **M7:** lamps by the hundred, light from walls (probes), long and flat lights, decals, shadows of fixed lamps made in advance.
