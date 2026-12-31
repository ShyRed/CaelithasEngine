# Effects

Status: being built (E1: dust and sparks draw; flame, flicker and an Effect's light next, then smoke in order) · Packages: `CaelithasEngine.Procedural` (`EffectRecipe` and its parts), `CaelithasEngine.Rendering` (`Rendering/Effects`)

One configurable system for what is seen and never touched: fire, sparks, smoke, dust, spray. Rain, snow and leaves join it with the Weather look ([particles.md](particles.md)). Research: [particle-systems.md](../research/particle-systems.md).

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Shape | An Effect Recipe is a list of Effect Parts with the same fields for all: births, place, life, motion, picture, size, colour, opacity, glow | A candle, an explosion and dust under a foot differ only in numbers. A new field needs two unlike Recipes that use it |
| A look only | No callback, no hit, no answer. `TryBurst` says only whether there was room | Nothing in the simulation may read Visual Output ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)). Burning is an optional Feature of its own ([roadmap](roadmap.md)) that would name Effect Recipes; Effects know nothing of it |
| Where the Recipe lives | The headless `Procedural` package; only `Rendering` draws it | A server, a save or a Gameplay Feature can name one without a GPU |
| Particles | Closed-form: place, size and colour follow from the Seed, the particle's number and its age | No simulation, buffers or readback, and a picture is the same in every launch |
| What a formula can't know | Each part keeps a memory of up to 64 moments: where the Effect was, its strength, and two sums of the wind | See below |
| Fewer particles | Each has a fixed rank; Quality, distance and strength keep those under their share, with a soft edge | Low's particles are a part of High's, and nothing pops |
| Axes | `Up` is against gravity, `Way` is where births go, such as the ground's normal | On a slope sparks leave with the slope and fall straight down |
| Real collisions | None. They wait for the stateful pool ([particles.md](particles.md#the-stateful-pool)) | Nothing planned so far needs one |

## The memory

A particle's motion is `v' = lift + drag · (wind − v)`, which has an exact solution for a steady wind. Winds gust, and an Effect may be carried. If the formula took today's wind and place for a particle's whole life, a gust would shift a column of smoke by metres at once. So a part remembers:

- **Two sums of the wind,** the plain one (Drift) and one that fades with the part's drag (Pull). What they gained between a particle's birth and now is exactly how far the wind took it, however it changed.
- **The path:** a particle is born where the Effect was. `Follow` says how much it goes along instead: 1 for a flame, 0 for smoke.
- **The strength:** a particle keeps the one it was born with. What lasts, such as a candle's flame, eases to the new one.

A moment is kept only where a straight line between its neighbours is off by more than a tenth of the particle's width, at least 1 cm. Where all is steady there are few. A hand that swings a torch about for five seconds needs some 30, twice that in gusts and with a strength that changes all the while, and a full memory gives up the moment that is missed least.

**Lasting particles** have no age. They stay at the Effect and lie along the air that passes them: their own speed and the wind, less the Effect's own. So a candle leans in the wind and a torch's flame trails, without a rule for either.

## Drawing

`Renderer.AddEffect` starts one that goes on, `Renderer.TryBurst` lets one go off. The first of either adds the `effects` pass (`EffectsPass`, `effects.slang`); a game that has none has no pass, image or buffer of it. It runs after the sky and the mist and before TAA.

| Topic | Decision | Why |
| --- | --- | --- |
| Place and light | A compute shader works each particle out once, at its middle; the vertex shader only spreads it to a quad | The formula and the lights cost once a particle, not six times, and the receivers' images are readable by compute already |
| Light | Sun and moon through the first shadow cascade that holds it and the clouds' shadow, the sky's mean under the crowns, every local light of its cell, and the mist before it | Smoke by a fire is lit by it, at Low too. A thick puff shows its lit side, a thin one throws the light onwards, brightest against the sun. What fires light and what glows keeps its colour as the ground beside a fire does ([local-lights.md](local-lights.md)) |
| Blend | One premultiplied blend: an opacity of 0 only adds light | Fire and smoke in one draw, in one order |
| Order | Effects from far to near, an Effect's parts as its Recipe lists them, a part's newest particle first | Order within a part waits for smoke that needs it |
| Edges | No depth is written. Behind the scene a particle is gone, and just before it a puff thins out over half its width; near the eye it fades | The ground doesn't cut a puff, and none fills the picture by itself |
| Thin things | Never drawn under 2.5 pixels wide, half of which shows, but that much fainter; a spark under 3.5 | A far spark stays calm instead of flickering, and a slanted one isn't cut into dots. A spark is bright to its middle and looked square at 2.5 |
| TAA | The pass writes how much of a pixel is an Effect's into the Fleeting Mask ([temporal-aa.md](temporal-aa.md#fleeting-things)) | Particles have no motion of their own, and the ground's would smear them |
| Nothing in view | The pass records nothing, and TAA takes the resolve that knows nothing of Effects | A Frame without them costs what it did |
| Dust's colour | `EffectRecipes.DustOf` the ground's: between the ground and the share of light one grain keeps, by Hapke's reflectance of a thick layer | In the ground's own colour dust was darker than the ground it rose from |
| Anime | Two flat tones and a drawn rim for a puff | As its surfaces |

**The fill limit** is part of the system. The processor reckons how many screens the particles of all Effects in view would cover, laid over one another: 1 at Low, 2 at Medium, 4 at High and Ultra. Over six tenths of that each keeps an even share, and what is left grows denser; the rest is for puffs that happen to crowd. Which few puffs are left is chance: over 40,000 camera places in a model of twelve fires' smoke they covered half the limit on the mean, more than 1.5 times it in 5, and 2.1 times at most. So no game can bring the Frame down by standing in smoke. It errs on the thin side: over random camera places, where it thins, the particles in the View fill only 0.2 to 0.4 of what the Quality allows (`EffectWorldTests`), so thick smoke loses two to three times more than it must. Probably it counts what lies outside the View too; the slice with real smoke mends that. Dust and sparks never come near the limit. **Low** also draws 40% of the particles (Medium 70%) with one layer of noise; Ultra has four, High three.

**Room:** 1,024 Effects and bursts at once, 256 parts in the Recipes in use, and 32,768 particles, 8,192 moments and 1,024 parts drawn a Frame, shared by its Views; past that the farthest are left out. About 5 MB in all.

## The flame

`EffectImage.Flame` is a picture worked out in the pixel shader: a sheet that stands on its foot, sways, climbs with the Effect's own speed and tears, the more the higher. A fire is a few sheets that last and tongues that tear off them. A torch's are born on a ring (`BirthPlace.Ring`), lean in (`EffectMotion.Spread` below 0), so that they meet over it as one flame. It counts from the eye's side (`BirthPlace.FacesEye`), so that one burns before the head even of the few that Low draws. That is the torch's alone: flames that go round with who walks by would show on a fire that stands.

| Topic | Decision | Why |
| --- | --- | --- |
| Shape | Two broad folds at every Quality; High and Ultra add a finer outline, and Low draws two sheets of five | Finer folds cut the sheets into strands, and Low's fire looked better than Ultra's |
| Brightness | A flame shows nearly as bright in every light: by day lifted by three stops at most, by night held, and only where the picture is exposed for the dark does it go up with what it lights | A photograph is exposed for its flame. A real one has some 2,000 to 3,600 cd/m², a hundred times the wall beside it, and is pale in full sun |
| Colour | It goes by how bright a point shows: a wood fire's green is 0.15 of its red up to a middle brightness, 0.3 a stop above, half in the core. White at the foot, orange in the middle and the tips | Measured by putting photographs' flames back through our tone curve. Any other colour of glow, such as a green one, turns the same way |
| What is behind | A sheet hides at most what it outshines. How bright that is, is reckoned from sun, sky and the fire's own light | A flame darker than the wall it lights is wrong in every light. At its foot the fire's own light counts more than twice: lit ground covered by an orange no brighter turns pink. Beside a much stronger lamp of another kind the reckoning is too low |
| Height | Heskestad's for a wood fire of its width, 0.6 m for a campfire half a metre wide | It is measured, and holds from a torch to a bonfire |

A photograph's brightest yellow, (251, 205, 106), is out of AgX's reach; the nearest it shows is (239, 191, 121). Logs and coals are meshes and the game's: [wood.md](wood.md) has the logs.

## Flicker and light

- **An Effect's light is an ordinary [local light](local-lights.md)** that the Effect moves and dims, one for all its flames.
- **`Flicker` is a pure function of a Seed and the clock,** asked by the light and the flames alike, so they waver together and a lamp has it without a flame. An Effect pulses through it alone; a light's strength changes slowly or once. With a `Cone` it shines upwards alone, as coals that lie flat do.
- **At most a tenth of the brightness, for every game.** More than three flashes a second of a tenth of the screen's white, over a quarter of the central view, can cause seizures ([WCAG 2.3.1](https://www.w3.org/WAI/WCAG22/Understanding/three-flashes-or-below-threshold.html)), and a torch flickers faster than that. Worked out through our tone curves, a tenth of the light is at most 2.7% of white in Photoreal and 7.7% in Anime, so there is no room above it. Night vision, local exposure and HDR weren't worked out.
- **At most 2 cm from its place:** a light that moves farther counts as carried and has its shadow maps drawn anew, and receivers allow for 2 cm.

## Starting Recipes

`EffectRecipes`: foot dust, sparks, candle, torch, campfire. Nothing in the engine names them. The fires' numbers come from the Reference Set (reference library, `scenes/night-fire`) and [local-lights.md](../research/local-lights.md): a flame a little higher than its fire is wide (Heskestad), sparks that climb some 5 m, 150 cd for half a metre.

## Tests

`EffectParticlesTests`, without a GPU, on the compute shader's twin (`EffectParticles`): nothing that lives jumps while the wind, the strength and the path change at any moment; the formula is the motion added up in small steps, in a vacuum too; what follows stays at the thing and the rest where it was born; a smaller share only leaves particles out; a flicker keeps its bounds and never jumps; the starting Recipes run without allocating and end. `EffectWorldTests` holds the fill limit from every camera place and the order drawn. A `Gpu` test in `AtmosphereTests` checks the picture: a glow's cd/m², what hides and what is hidden, a torch on a puff, a flame that shows in the dark and never darkens a lit wall, and no trace once it is over.

## Limits

- Particles pass through walls and ground. Walls don't shelter by themselves: `Effect.Wind` is the share of the wind that reaches an Effect, from every side alike.
- A drag under 0.01 a second counts as none: such air takes nothing along within a particle's life.
- An Effect that moves faster than 100 m/s counts as put somewhere else: what lasts doesn't lean for it.
- A part has at most 4,096 particles alive.
- A particle takes one light over its whole width, and no Aerial Perspective: past a few kilometres it would stand out from the haze.
- The first Effect rebuilds the render plan, which may cost a Frame. A game starts one while it loads.
- An Effect casts no shadow yet.
