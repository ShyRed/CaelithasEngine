# Mist with light shafts

Status: **built**, on by default at Ultra in the sample (maintainer, 2026-12-28; with the glow of fires, 2026-12-31) · A layer of mist over an Atmosphere's ground, lit by the sun or moon and by fires and lamps through their shadow maps, so crowns, walls and trunks throw shafts. A part of [the sky](atmosphere-and-sky.md).

## Why

The Atmosphere's haze is kilometres of clean air: it gives distance, not the air of a place. Damp air under trees gives a forest its depth and shows the light that falls through the crowns. Of what Ultra could still gain, this is what later work uses too: torches and halls with the light grid (M7), and weather.

## Decisions

- **A grid of Froxels per View,** as Wronski 2014 and Hillaire 2015 have it: 160 × 90, and 128 slices (`MistQuality.High`) or 64 (`Medium`), out to 200 m, finer near the eye. One dispatch lights them, one adds them up from the eye outwards, and a full-screen triangle lays the sum over the finished picture, after the sky and before TAA. So ground, plants and sky get it once, and no other shader knows of it.
- **One shadow tap a Froxel,** in the first cascade that holds it. The grid is coarser than any filter, and the blend below softens it. The clouds' shadow map dims the light as it does the ground's.
- **The sky's light by its mean,** dimmed under crowns by the canopy map, so a forest's mist is not brighter than its shade. Crowns let in the sky overhead and not the horizon's glow, and the ground under them is dark, so its light counts little: with the mean of all around, a forest's shade at dawn turned brown.
- **Many Frames make one:** while TAA runs, each Frame samples other depths of its Froxels and keeps 94% of the last Frame's grid, moved with the camera. A cut starts anew. Without TAA every Froxel samples its middle, so a still is always the same.
- **Past 200 m a closed form** gives the rest of the way through the layer, lit without shafts. The two meet within 0.1%, so no step shows where the grid ends.
- **Torches, fires and lamps glow in it.** Every [local light](local-lights.md) does, by its strength, reach, cone and shadow map, so a trunk before a fire cuts a dark shaft into its glow. Only where a View has such a light a third dispatch (`mistGlow`) fills a grid of its own, and `mistSum` adds it. Four things are unlike the sun's part, each for a reason:
  - **No blend with the last Frames.** A carried torch would leave a trail and a fire that is put out would glow on. The noise that the blend is for doesn't arise: along a Froxel's depth the fall with the square of the distance is added up in closed form, and shadow and angle are looked up at four points at even angles seen from the light (Kulla and Fajardo 2012), closest together where it is near.
  - **Held as what the fire lights** (`holdColor`), as a sum and not Froxel by Froxel. At EV100 −4 a fire of 150 cd in the forest's mist, 3 m beside it, is as bright as the ground there. The ground is pressed by a stop or more; a glow that isn't would outshine it by one to two and a half stops and turn white.
  - **It comes in over the first 4 m before the eye** (`MistLayer.LocalLightsNear`). A torch in the player's own hand lights the air right before the eye most, and straight into it: in the forest that raised the exposure by 2.2 EV and hid the trees it should light. The fade takes 2 to 3 stops off it and 0.2 to 0.3 off a fire 7 to 14 m away, and a torch that somebody else carries keeps its glow.
  - **A game sets how much of it the mist takes:** `MistLayer.LocalLights`, 1 as in nature, 0 for none, more for a halo in thin mist.
- **The layer** (`AtmosphereInstance.Mist`, `MistLayer`): what it scatters over open ground, the height over which that thins, the altitude of its base, and what it scatters more under closed crowns, up to their tops. It costs nothing to change, so weather can move it. Null, the default, is none, so any world can have it and none has it unasked.
- **Off means off:** with `RenderingSettings.Mist` Off there is no pass, image or pipeline (they are freed when it goes Off), and no shader that Low or High use has changed.

## In the sample

Ultra alone sets `MistQuality.High`, on the home planet in Photoreal. The base follows the ground around the player over some seconds. Open land has no mist while the sun is over 45°, and a light one as it sinks to 10°; under crowns there is always some, three times as much at dawn. Over open ground it thins to a third in 12 m: at 30 m it dulled the blue of the sky. Anime has none: soft mist works against its flat tones.

## Cost

RTX 5090, Ultra, 2560 × 1440, off and on in turn within one launch: 0.08 ms in the forest, 0.10 ms at its edge, 0.09 ms in the open meadow, against a limit of 0.4 ms. With local lights, medians of its two passes in the wood, two launches each: 0.09 ms without one, 0.14 ms with a campfire, 0.16 ms with the campfire and a torch in the hand. Memory: 14 MiB for each of the four grids of a View at High.

## Limits

- It lies over the finished picture by depth, so where a leaf's edge covers part of a pixel, the whole pixel takes one distance.
- A shaft moves over a few Frames when a crown sways, as the blend follows late.
- A flame, a particle or a glowing mesh lights it only through the `LocalLight` beside it.
- Past 200 m no local light glows, as none lights anything there.
- What casts no shadow from a local light cuts no shaft: grass, flowers and the ground, and any light beyond those that cast.

## Later

A row in the planet menu for any world's mist, and weather that sets it ([clouds-and-weather-look.md](clouds-and-weather-look.md)).
