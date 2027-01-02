# Contact shadows

Status: **built** (N9b) · The sun's screen-space contact shadows: the creases where grass, leaves and rocks meet what they stand on. A part of [sun shadows](sun-shadows.md). Research: [nature-contact-shadows.md](../research/nature-contact-shadows.md).

## Why

Grass casts no shadow-map shadow: the cascades leave the GPU Scatter out ([gpu-culling.md](gpu-culling.md)). Cascade 0's 2 cm texels, PCF and normal offset also lift a rock's base off the ground by a few centimetres. A short march over this Frame's depth puts back both kinds of shade at a small, fixed cost per pixel.

## Decisions

- **A jittered march, not Bend's scan.** Each pixel steps towards the casting light over the pre-pass depth. Its start is interleaved gradient noise, stepped by the golden ratio each TAA jitter phase, so TAA's history averages it. This is Unreal's default method ("Stochastic Jittering"). Bend Studio's wavefront scan needs no TAA, but its dispatches follow the sun's projection and read far outside the View. It stays the upgrade path ([research](../research/nature-contact-shadows.md#5-decision-for-n9b)).
- **Its own pass,** a compute dispatch per View between the depth pre-pass and the shading. It shares GTAO's window, where the depth target is read-only and the normals sampled, so the two take one barrier pair. It also samples the material target, and reads it only where a ray hits something. `--measure` times it apart as the View part `ContactShadows`.
- **Output:** one R32_SFLOAT image the size of the Scene Target, outside the graph, as GTAO's are. It is a base storage format, whereas R8 would need `shaderStorageImageExtendedFormats`. The receivers' set names it at binding 5, and the shading Loads it at its own pixel (`SV_Position`).
- **What it darkens:** the casting light's visibility only, after the shadow maps, through the Shading Preset's `shadow` hook (Anime steps it) and the twilight strength.
  - A surface facing away from the light reads 1, so a backlit blade's transmission keeps its glow.
  - The second light and the ambient are untouched: GTAO darkens the sky's light.
- **Reach and thickness:** the ray reaches 96 pixels on screen, held to 0.25–2.5 m, in 12 steps at Medium and High and 8 below.
  - A sample hides the ray where the ray lies behind it by more than 0.1% of its distance and by less than a thickness. The thickness is 30 cm plus 2% of the distance, and at least 1.5 of the ray's depth steps.
  - Why 30 cm: in dense grass the blades that shade a patch of ground hide behind nearer blades in the depth, so a ray passes behind those near blades. The first cut's 4 cm let it pass them, and its shade was too subtle at the Meadow Camera Stop. At 30 cm a near blade stands in for the hidden ones.
  - The maintainer chose these numbers as one set from a sheet of variants: 96 px held to 2.5 m, 30 cm + 2% a metre, later hits to 0.8. Reach and fade alone, at twice and three times the reach, changed nothing at the Meadow Camera Stop. A metre's thickness darkened it a little more, at the risk of near things shading far ground.
  - **Where nothing sways, the shade is only as sure as the thing is thick** (`SolidBase`, `ReachFade`): in full up to 10 cm behind what hides the ray, fading to nothing at the thickness above, and fading over the last 30% of the march. Taken for 30 cm, a horse's leg of 12 threw dark patches with edges as cut from paper on bare ground beside its real shadow: in a model only 28% of what the march darkened lay in the leg's true shadow. Where either the shaded surface or what hides the ray sways (the pre-pass's bit 5), the full thickness holds as it did, so grass, the ground between its blades and the forest keep their shade. By the shaded surface alone that ground got lighter, and the meadow with it. The shaded pixel's own material is read only where something hides a ray.
  - **Thin things** (`Material.Thin`, bit 7 of the pre-pass's material byte), such as hair on a neck, count for 3 cm plus 2% of the distance, at least a step, and leave a third of the shade (0.35). Taken for 30 cm of solid, each strand shaded the neck behind it in full, one pixel at a time, and a moving mane had a black, grainy edge. The ray goes on past it, as something solid may follow.
    - Less thickness alone kept most of the edge: hair hangs 0.5 to 2.5 cm off a neck, less than a step of the ray. No shade at all lost the soft contact of a lock.
    - **Leaves are thin too,** by their material's own word (`ForestAssets`, trees and shrubs; maintainer, 2027-01-01). Taken for solid, a leaf a hand's breadth before a trunk bit a grainy piece out of the sun spot on it. A forest gets about 0.2% lighter.
    - Grass and its flowers stay solid, for the reason above.
    - **Impostors stay solid:** their atlas doesn't tell leaf from bark. Trees become one far past the 50 m where contact shadows end, and a shrub only where they begin to fade.
  - Halos: none at the Edge Camera Stop's trunks over far ground. Past 35 m the thickness passes a metre, where the fade has begun.
  - Grass that casts into the cascades would give the rest of the meadow's shade ([#247](https://github.com/ShyRed/CaelithasEngine/issues/247)).
  - The ray starts 1.5 pixel footprints off its surface along the normal, so open ground never meets itself.
  - Later hits fade to 0.8, and the whole fades out from 35 to 50 m, where a crease is a few pixels and the grass thins.
- **Swaying foliage** needs no special case: caster and receiver come from the same Frame's depth.
- **Settings:** on wherever the sun casts (`RenderingSettings.Shadows` above Off), with `RenderingSettings.ContactShadows` to switch it off. A software renderer draws them at Minimal's 8 steps. A View skips the pass while its casting light shows no shadow (the twilight cross-fade at 0).
- **Timing:** with contact shadows on, the barrier back to drawing counts in their View part; with them off, in GTAO's.

## Edge cases

- **Without TAA** the noise holds still at phase 0: a fixed dither, not bands. A View whose history restarts does the same for that Frame.
- **Inset and split Views:** one dispatch per View over its own area. A ray leaving the area ends lit. A later View rewrites the image only after the earlier View's shading has read it.
- **MSAA:** the march reads the resolved depth, sample 0, so an edge pixel may take the other surface's contact.
- **The sun behind the camera:** the march runs in view axes. A ray that crosses the near plane ends lit.
- **Leaves seen from behind:** the pre-pass normal is flipped to face the camera, so looking towards the sun a leaf's back reads as facing away and gets no contact shade between leaves; its transmission stays. Grass's shade on the ground is unaffected.

## Budget and tests

- **Budget:** 0.05 ms p50 on the RTX 5090 ([nature-tripwires.md](../research/nature-tripwires.md)), provisional until that GPU measures it ([#221](https://github.com/ShyRed/CaelithasEngine/issues/221)). On the laptop RTX 3070 the bar is about 0.24 ms. Measured in [nature-results-shadows.md](../plans/nature-results-shadows.md#n9b-contact-shadows).
- **`ContactShadowsTests`:** properties on the CPU mirror `ContactShadows.March`, over depth ray-cast from analytic scenes:
  - open ground never shadows itself, at any eye height, pitch, jitter and sun above 3°, and at the walk's resolution;
  - a box's foot away from the sun is shaded, and its sunward foot and the ground past the march are not;
  - a blade shades its foot and the ground just behind it in depth, but not ground past the reach or farther behind than the thickness;
  - a surface facing away from the sun reads lit;
  - a thin strip before a neck leaves a soft shade where a solid one leaves a dark one, and hides nothing solid behind it.
- **`ViewTests`:** on a GPU, the pass matches the mirror on the same Frame's depth and normals, over the whole target without TAA and in an inset View under a held TAA jitter, and the Frames allocate nothing.
- The llvmpipe goldens show Minimal's contact shadows.
