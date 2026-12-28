# Local lights: the first part, torch and campfire

Brought forward from M7 (maintainer, 2026-12-28: "Yes to all three, build torch and campfire as recommended"), beside M4's ruined tower and before its figure. Design: [local-lights.md](../design/local-lights.md). Research: [local-lights.md](../research/local-lights.md).

**Goal:** a torch in the hand and a campfire that light ground, walls, plants, Creatures and the mist at night, with shadows, as bright as real fire.

**Not in it, for M7:** hundreds of lamps, light from walls, long and flat lights, decals, shadows of fixed lamps made in advance.

| # | Slice | Days | Done when |
| --- | --- | --- | --- |
| L1 | The light grid and the light on everything drawn, in both Shading Presets; a torch and a fire as lights in a Scripted Run of the sample (`--light torch`, `--light fire:5`) | 4 | Every light that reaches a point is in its cell, for any View; without lights the picture is the same; the loop's cost with no light near and every lit pipeline's scratch memory are known on an AMD integrated GPU |
| L2 | The flame, embers and flicker | 2 | A sheet beside the photographs; flicker under 10% for every game, still under reduced motion |
| L3 | Shadows: the standing fire's, then the carried torch's. Before L2, and before M4's bending bodies (B4), which then draw into these maps too | 3 | A wall between fire and ground leaves the ground dark; a standing fire with nothing moving near it redraws nothing |
| L4 | The mist takes the light | 0.5 | A glow around the fire at Ultra |
| L5 | Low's own path, costs, sheet | 0.5 | High beside Low, Low within its budget |

**Budget, reckoned, within a factor of two or three:** torch and campfire together 0.4 ms at Ultra (RTX 5090, 1440p), 1.3 ms at High (laptop RTX 3070, 115 W), 0.9 ms at Low (AMD integrated GPU, RDNA 2).

**Risks:** the loop costs too much on the AMD GPU even where no light is near: over 0.2 ms, the shaders get a second build without it. The terrain's shader spills registers there again ([#402](https://github.com/ShyRed/CaelithasEngine/issues/402)): measured on the first day.
