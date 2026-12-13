# Screenshot goldens

The sample's goldens for `DawnRunTests`, one folder per renderer, named by the driver's first word (`llvmpipe`). Rules: [testing-and-ci.md](../../../docs/design/testing-and-ci.md#screenshot-goldens).

| Renderer | Made on | From |
| --- | --- | --- |
| `llvmpipe` | Mesa 26.2.4 lavapipe (LLVM 22.1.2), Ubuntu 26.04 runner, Xvfb | `morning-night`, `morning-moonrise` and `morning-sunrise` from nightly run 49176245751 |

What each shows, at 192 × 108:

- `morning-night`: stars and the galaxy's glow over black ground, about 30 min before moonrise, with a faint warm glow low in the east.
- `morning-moonrise`: 40 min after moonrise, the 5° moon low on the eastern horizon, its thin lit edge orange from extinction.
- `morning-sunrise`: about 8 min after sunrise and a 4 m walk: the sun just clear of the horizon, the textured ground lit warm, and the glTF model as a dark silhouette ahead.

To add or update one: run the nightly, take the PNG from the `gpu-tests` artefact's `screenshots/kingdoms/`, check it by eye, and commit it here. A Mesa bump updates every `llvmpipe` golden in one commit.
