# Mist with light shafts

Status: **built**, on by default at Ultra in the sample (maintainer, 2026-12-28) · A layer of mist over an Atmosphere's ground, lit by the sun or moon through the shadow maps, so crowns and walls throw shafts. A part of [the sky](atmosphere-and-sky.md).

## Why

The Atmosphere's haze is kilometres of clean air: it gives distance, not the air of a place. Damp air under trees gives a forest its depth and shows the light that falls through the crowns. Of what Ultra could still gain, this is what later work uses too: torches and halls with the light grid (M7), and weather.

## Decisions

- **A grid of Froxels per View,** as Wronski 2014 and Hillaire 2015 have it: 160 × 90, and 128 slices (`MistQuality.High`) or 64 (`Medium`), out to 200 m, finer near the eye. One dispatch lights them, one adds them up from the eye outwards, and a full-screen triangle lays the sum over the finished picture, after the sky and before TAA. So ground, plants and sky get it once, and no other shader knows of it.
- **One shadow tap a Froxel,** in the first cascade that holds it. The grid is coarser than any filter, and the blend below softens it. The clouds' shadow map dims the light as it does the ground's.
- **The sky's light by its mean,** dimmed under crowns by the canopy map, so a forest's mist is not brighter than its shade. Crowns let in the sky overhead and not the horizon's glow, and the ground under them is dark, so its light counts little: with the mean of all around, a forest's shade at dawn turned brown.
- **Many Frames make one:** while TAA runs, each Frame samples other depths of its Froxels and keeps 94% of the last Frame's grid, moved with the camera. A cut starts anew. Without TAA every Froxel samples its middle, so a still is always the same.
- **Past 200 m a closed form** gives the rest of the way through the layer, lit without shafts. The two meet within 0.1%, so no step shows where the grid ends.
- **The layer** (`AtmosphereInstance.Mist`, `MistLayer`): what it scatters over open ground, the height over which that thins, the altitude of its base, and what it scatters more under closed crowns, up to their tops. It costs nothing to change, so weather can move it. Null, the default, is none, so any world can have it and none has it unasked.
- **Off means off:** with `RenderingSettings.Mist` Off there is no pass, image or pipeline (they are freed when it goes Off), and no shader that Low or High use has changed.

## In the sample

Ultra alone sets `MistQuality.High`, on the home planet in Photoreal. The base follows the ground around the player over some seconds. Open land has no mist while the sun is over 45°, and a light one as it sinks to 10°; under crowns there is always some, three times as much at dawn. Over open ground it thins to a third in 12 m: at 30 m it dulled the blue of the sky. Anime has none: soft mist works against its flat tones.

## Cost

RTX 5090, Ultra, 2560 × 1440, off and on in turn within one launch: 0.08 ms in the forest, 0.10 ms at its edge, 0.09 ms in the open meadow, against a limit of 0.4 ms. Memory: 14 MiB for each of the three grids of a View at High.

## Limits

- It lies over the finished picture by depth, so where a leaf's edge covers part of a pixel, the whole pixel takes one distance.
- A shaft moves over a few Frames when a crown sways, as the blend follows late.
- Local lights and particles don't light it yet: both wait for M7's light grid ([particles.md](particles.md)).

## Later

A row in the planet menu for any world's mist, and weather that sets it ([clouds-and-weather-look.md](clouds-and-weather-look.md)).
