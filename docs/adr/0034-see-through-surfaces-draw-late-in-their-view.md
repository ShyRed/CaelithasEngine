---
status: accepted
---

# See-through surfaces draw late in their View and still own its depth

Refines the order of the Views pass ([depth-prepass.md](../design/depth-prepass.md)). Design: [clear-water.md](../design/clear-water.md).

A surface one sees through draws after everything solid in its View is shaded, inside the same pass, and then writes depth, normal, material and motion as solid surfaces do. It reads what lies behind either by blending over it or from a copy of colour and depth. Passes after the Views pass therefore know one surface a pixel, the nearest, and need no change.

## Considered options

- **Solid as before, with a second layer under it** that has a pre-pass and shading of its own. Everything beside a shore would be culled and drawn twice, and GTAO would need two depths.
- **A transparent pass after the sky and the mist, without depth.** TAA would take the bed's motion for the water's, and mist and effects would lie behind the surface. Engines that did so went back to writing depth and motion (Wronski 2014).
- **Always late.** Simpler, but Views without anything to see into would pay, and lose the liquid as an occluder.

## Consequences

- One layer: a clear surface behind a clear one isn't seen.
- What lies behind has no sky and no mist on it yet, as those come after the pass. That is right for liquid over a near bed and wrong for a window. Clear Meshes, such as glass and ice, will need a pass after the mist that shares the copy and the shader.
- GTAO, contact shadows and Hi-Z see what lies behind.
