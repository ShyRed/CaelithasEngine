# Screenshot goldens

The sample's goldens for `DawnRunTests`, one folder per renderer, named by the driver's first word (`llvmpipe`). Rules: [testing-and-ci.md](../../../docs/design/testing-and-ci.md#screenshot-goldens).

| Renderer | Made on | From |
| --- | --- | --- |
| `llvmpipe` | Mesa 26.2.4 lavapipe (LLVM 22.1.2), Ubuntu 26.04 runner, Xvfb | `morning-night`, `morning-moonrise` and `morning-sunrise` from nightly run 49289155690 (Photoreal's Post Effects); `morning-sunrise` from run 49341669203 (Photoreal's BRDF, slice 14); `morning-sunrise` from run 49637477544 (terrain materials and lighting through the Shading Preset, slice 16); `morning-sunrise` from run 49824927481 (sky ambient, slice 21: the ground's shade comes from the sky, and the meter's 60th percentile brightens it about 0.3 EV); all three from run 50026143028 (the forest sample, slice 23: Scatter grass 0.2 m apart on the meadow at the Lavapipe quality; the sky and far terrain above the meadow match the last golden to within 1 level); `forest-edge` and `forest-inside` from run 50032252621 (slice 23's full-density forest, the nightly's `Slow` run) |

What each shows, at 192 × 108:

- The `morning-*` goldens play at the Lavapipe Graphics Quality since slice 23: Minimal shadows (one cascade), no parallax steps, a Detail Level bias of 1 and the forest at 35% density, not only the meadow's sparse grass.
- `morning-night`: stars and the galaxy's glow over black ground, their colour faded to Night Vision's blue, about 30 min before moonrise, with a faint warm glow low in the east.
- `morning-moonrise`: 40 min after moonrise, the 5° moon low on the eastern horizon, its thin lit edge orange from extinction.
- `morning-sunrise`: about 8 min after sunrise and a 4 m walk: the sun just clear of the horizon with its Glare's needles, the textured ground lit warm, meadow grass and flowers, and the glTF model as a dark silhouette ahead.
- `forest-edge`: 30 min after sunrise, facing west-south-west up the hill: the meadow's grass in front and the forest's edge across the slope, at the Lavapipe quality with full density.
- `forest-inside`: 150 m uphill (`--advance`): trunks and crowns around, grass and flowers on the ground under the canopy.

To add or update one: capture it with `gpu-tests.yml -f classes=DawnRunTests -f capture=true` and download the `goldens` artefact into the checkout ([ci-pipeline.md](../../../docs/design/ci-pipeline.md#capturing-goldens)), check it by eye, and commit it here with its run in the table. A Mesa bump updates every `llvmpipe` golden in one commit.
