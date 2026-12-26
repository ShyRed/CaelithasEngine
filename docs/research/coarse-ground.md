# Ground between the cells of a coarse map

Researched 2026-12-25 for W2c. What noise continues a body's coarse map so that neither a smooth nor a doubled band shows, and how far a drawn grid can lie from such ground.

Tags: [E] measured on elevation data in [real-land.md](real-land.md), [M] our model, [C] worked out from these, [B] read in the abstract, [A] our judgement. Lengths are in map cells: 39 km on the 256² map of an Earth-size body.

## Findings

- **The noise starts at lattice cells of two map cells,** where the Bake's stages stop. A quadratic spline reads the map, and it halves what lies near two cells, so half of that octave is missing there.
- **Its strength is 2.5 times the step from a cell to its neighbours.** So it is strong where the map is steep.
- **Each octave has 0.7 of the one before,** down to about 5 km. Below that, 0.5 as elsewhere.

## Where the noise starts

A map of noise with a falloff of 0.7, sampled once a cell and read through the spline, plus noise from different starts, against the same noise without a joint. The power at wavelengths from 0.65 to 9 cells, for maps whose finest lattice cell is 2.0, 2.8 and 3.9 cells, as the stages' layers have [M]:

| Noise from | Same strength | 30% stronger |
| --- | --- | --- |
| **2 cells** | **−2.0 to +1.4 dB** | −1.7 to +3.3 dB |
| 1.4 cells | −3.9 to +0.6 dB | −2.9 to +2.9 dB |
| 1 cell | −7.7 to +0.9 dB | −5.6 to +3.2 dB |

The map alone lies 3 to 8 dB low at 3.7 cells and over 11 dB low at 2.2.

## How strong, and how it falls off

- **On Earth** the mean slope grows 2.3 times from cells of 39 km to cells of 10 km, and by 1.55 from 9 to 4.5 km [E]. Two halvings of a falloff of 0.7 give 2.1 together with the map; 0.6 gives 1.6 and 0.76 gives 2.4 [M]. The target is 1.8 to 3 [E].
- **Strength over step:** 2.3, 2.6 and 3.0 for the three maps above [M]. The step is the root mean square difference to four neighbours, averaged over 3 × 3 cells, so that crests and valley floors, which are level, count as rugged.
- **Two checks that nothing was fitted to:** how far 10 km cells stand above the smoothed coarse map.

| Land | Mean slope at 39 km [E] | Standard deviation it gives [C] | Earth: 99% under [E] |
| --- | --- | --- | --- |
| Young mountains | 1.46% | about 360 m | 1,013 m |
| Plains | 0.07% | about 17 m | 47 m |

- **Land isn't equally rough everywhere:** one falloff with one strength doesn't describe it, and continents, their margins and the sea floor differ ([Gagnon et al. 2006](https://npg.copernicus.org/articles/13/541/2006/) [B]). That speaks for a strength by place.
- **Not below about 5 km:** real-land.md has no numbers there, and one Level Error for the whole body makes rough fine octaves dear: an estimated 1,300 Nodes against 540 on today's ground if 0.7 went on to 150 m, and 590 to 650 this way [C]. Counted later: 700 ([results](../plans/worlds-results-runtime.md#w2c-ground-from-the-coarse-map)).

## Two traps

- **Strength read from the map's slope at each point creases the ground.** The spline's slope is continuous, but its change jumps at every cell's border, and the noise times that jump would show as a line. So the strength is a value of each cell, read through a spline of its own.
- **A coast between land and a trench** steps by a kilometre and more a cell. Counted in full it would put mountains on low land behind the shore. So a cell counts its neighbours past the coast only down, or up, to the sea's level.

## Small bodies

A cell of the coarse map is 5 km wide on a body of 800 km and smaller below. The falloff of 0.7 ends at lattice cells of about 5 km whatever the body's size, or the ground of a small body would turn into needles. Nothing was measured on small bodies.

## How far a drawn grid lies from it

Taylor's bound, as for other ground ([terrain-detail.md](../design/terrain-detail.md#the-bound)), needs the slope and the change of slope of three things:

- **The map and the strength:** at most 1.5 and 10 times the range of the cells around, a cell and a cell squared. The worst for any values are 1.33 and 7.4 ([W2a](../plans/worlds-results-runtime.md#w2a-the-body-map-and-its-tiers)).
- **The noise,** as before. In the product with the strength every mixed term counts.

At a map's own size these terms matter little: the floor of one Node side decides at nearly every level.
