# Local lights

Status: being built: the light grid, the lights' shadows and their glow in mist are built; brought forward from M7 · Torches, campfires and lamps: lights at a place, beside the sun and the moon. Research: [local-lights.md](../research/local-lights.md). Steps: [local-lights.md](../plans/local-lights.md).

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

**Real fire looks right as it is.** At the night's lowest exposure (EV100 −4) a surface under 0.21 lux shows as middle grey, about a full moon's light. So a torch of 10 cd does that at 7 m and is lost in the dark at about 20 m; a fire of 150 cd at 27 m and 75 m. The sample uses these two. The exposure goes by the lit part of a night, not by the black around it ([exposure-at-night.md](exposure-at-night.md)).

**Firelight stays warm in the dark.** The eye's rods hardly see red, so night vision takes less colour from warm light than from moonlight as dim, by a published fit; and a flame scatters light inside the eye, which keeps colours awake beside it ([hdr-output.md](hdr-output.md#post-passes)). That light goes by where the flame lies in the View, none behind the camera; a trunk in front of it doesn't count. `PostEffects.WarmLightAtNight` says how far that goes: at 1, the published fit, a torch still leaves the wood a pale pink; the default, 3, keeps it orange. That is taste, not measurement: the maintainer chose it from pictures of both (2026-12-28). Light under 0.0005 cd/m², too dim for the eye's cones, keeps no more than at 1, and from 0.003 on the setting applies in full: so a low moon turns orange, as in nature, and the night's horizon doesn't glow red.

**Fire keeps its colour.** The ground beside a fire 50 m off lies many stops over middle grey while the eye is set for the night, and the tone curve turned it white. So past `PostEffects.HoldColorStops` over middle grey, 1.5 by default, each stop of local light counts a quarter, all channels alike (`hold-color.slang`): it stays orange, and near is still brighter than far. What sends back less than 8% of the light, such as coal, wet soil or dark bark, is held from as much darker on. Pressed like the ground, coal beside a fire came 0.5 to 1 stop too near to the ground's brightness, and more the nearer it lay to the light. The sun's and the moon's light don't pass through it. Anime's tone curve keeps the hue by itself, so it starts at 16 there, as good as never.

**What glows by itself is held harder:** a flame, and a mesh whose material has an `Emissive`. Past the same start it gains only a sixteenth of its stops, and a quarter past 4,000 times (`holdGlow`), as a photograph is exposed for a flame. By the ground's rule red coals turned pink: red stays red only up to some one and a half stops over middle grey. It goes by the whole glow and not point by point, so a pattern in it, such as cracks, keeps its contrast. What it adds to the bloom is held with it. The start follows from what the picture is exposed for:

| Exposed for | Held from | A sign of 1,000 cd/m² shows as | One of 100,000 as |
| --- | ---: | ---: | ---: |
| Full sun, EV100 15 | 20,000 cd/m² | 1,000 | 22,000 |
| A lit room, 7 | 78 | 92 | 120 |
| A dark night, −4 | 0.04 | 0.1 | 0.3 |

So by day nothing changes but for what outshines the sunlit ground. In the dark a neon sign or lava keeps its hue where it ran to white, and very bright hardly differs from bright. **What a glowing mesh lights is held with it, by the game.** The mesh is pressed by some ten stops at night and a wall it lights isn't, so at its true strength the light makes the wall outshine what lights it. `EffectRecipes.Embers` therefore gives its light a twelfth of what the bed's glow and area come to (6.6 cd for a metre squared). That twelfth is no physics: it is chosen by eye, from pictures of a tower's walls, so that the coals stay the brightest thing (2026-12-30).

A game that wants glare instead sets `PostEffects.HoldColorStops` to 16, for fires and lit ground too. A glowing mesh lights nothing: it takes a `LocalLight` beside it.

**They glow in mist,** at Ultra, where the mist is: `mist.slang` reads the same cells, lights and shadow maps, with one tap a look, and holds the glow by the ground's rule ([mist.md](mist.md)). In the forest's mist a fire's glow comes near the ground's brightness; over open land it stays some two stops below.

## Shadows

The lights that light the camera's surroundings most cast, each into a cube of six depth maps (`LocalShadows` picks the lights and the faces, `LocalShadowMaps` holds them). A face is one more cull view after the sun's cascades and draws through the same `DrawCasters`: what casts under the sun casts here, and a caster added there is one here too.

| `LocalShadowQuality` | Lights | A face | Taps | Memory |
| --- | --- | --- | --- | ---: |
| Low | 1, only while it stands | 512², Caster Levels, one face a Frame | 1 | 6 MiB |
| Medium | 1 | 512² | 4 | 6 MiB |
| High | 2 | 512² | 4 | 12 MiB |
| Ultra | 4 | 1024² | 8 | 96 MiB |

The maps exist only while the scene has a local light.

- **A light that stands** keeps its faces, drawn with every caster at rest, for casters within 30 m. A face draws again when something in it moves, arrives, leaves or changes its Detail Level. A light that moves less than 5 cm still stands, so a flicker redraws nothing; what it lights has 6 cm of slack for that, and close stills with the light 4.9 cm off show no false edge.
- **A light that moves** draws every face a View sees something of, each Frame, for casters within 15 m. A Frame draws at most 12 faces, those that have waited longest or lag farthest behind their light first: with four carried torches a face comes every second Frame, and none starves.
- **Handing over:** a light takes the weakest one's cube only when it lights half as much again. The old shadow fades out first, then the new one in, 0.3 s each.
- **`LocalLight.CastsShadows`** keeps a light that only fills out of it.

**Limits.** The ground casts no shadow from a local light: a fire stands so low over it that it would shade itself. So a fire in a hollow lights the land past the hollow's edge, and one in a cave would light through the rock; a game that builds there needs this first. Grass and flowers cast none, as under the sun. Leaves sway and their shadows from a fire don't. No shadow on a View whose camera is in another Reference Frame than the first View's.

## To come

- **Flicker and the flame** come with the general effect system, whose fire is one starting Recipe. Flicker is a function of the light's Seed and the clock, so it holds no state. The engine holds its depth under 10%, for every game: more than three flashes a second of 10% or more, over a quarter of the central view, can cause seizures (WCAG 2.3.1), and a torch flickers faster than that. Reduced motion stills it.
- **M7:** lamps by the hundred, light from walls (probes), long and flat lights, decals, shadows of fixed lamps made in advance.
