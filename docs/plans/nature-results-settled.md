# Nature foundation results: the cold start's Settled

What a cold start does between Visible and Settled, and what changed it. The first trees, Visible and the terrain are in [nature-results-startup.md](nature-results-startup.md).

## Why Settled takes longer cold

From 18 cold launches of `81c234b` on 2026-12-23, most with every Generation job traced:

- **NativeAOT misses "no worse":** about 48 s against JIT's 41 s. The same 8 threads do the same jobs, but far Nodes take about 40% more CPU cycles. Building for x86-64-v3 wins back only 0.5 s and would drop older CPUs ([#349](https://github.com/ShyRed/CaelithasEngine/issues/349)).
- **Finishing the Impostors** took about half the CPU from Generation for half a minute: fixed [below](#impostors-yield-to-generation).
- **The two groups are still unexplained.** The 41 s group did not come back. The two quickest launches, 43.8 and 46.1 s, were the only ones with the window in front, but each was also its session's first ([#319](https://github.com/ShyRed/CaelithasEngine/issues/319) has what is ruled out).

## Impostors yield to Generation

**Result:** Built ([#348](https://github.com/ShyRed/CaelithasEngine/issues/348)). Cold, Settled comes 6.4 s sooner, the last Node 9 s sooner, and slow Frames nearly vanish. No atlas byte changes.

Two changes ([impostors.md](../design/impostors.md#decisions)):

- **C, yielding:** the baker finishes atlases on threads of its own at the lowest priority, not on the thread pool at normal priority. **This does nothing on Linux,** where .NET gives threads no priorities ([#381](https://github.com/ShyRed/CaelithasEngine/issues/381)).
- **D, less work:** the dilation finds the same texels with table lookups in place of divisions, and skips covered texels and other frames. It took 2.4 to 3.5 core-seconds an atlas instead of 5.6 to 7.1, of about 20 with the BC7 encode.

**Method:** three NativeAOT builds of the same base (`33262bb`), with C, with C and D, and with neither, each with the same trace. A laptop RTX 3070 (115 W) with 8 cores and 16 threads, 1920 × 1080, High, Render Scale 67%, Photoreal, TAA, SDR, `--measure 0:` from Play, with a new, empty cache folder for every launch. Two rounds on 2026-12-24 in mirrored orders, each round's first launch thrown away, four counted launches a build. The window was never in front. Medians with their ranges:

| Cold, from Play | Before | C | C and D |
| --- | --- | --- | --- |
| Visible (near) | 2.0 s (1.95–2.00) | 2.0 s (1.94–2.03) | 2.0 s (1.97–2.03) |
| **Settled** | 47.6 s (47.4–47.8) | 45.9 s (45.8–47.1) | **41.2 s** (41.1–41.3) |
| Last Node placed | 47.6 s (47.4–47.8) | 37.5 s (37.5–38.0) | 38.5 s (38.2–38.9) |
| Nodes a second, 10 to 30 s | 38 (38–39) | 71 (68–71) | 68 (67–68) |
| Last Impostor finished | 38.6 s (38.4–38.9) | 45.9 s (45.8–47.1) | 41.1 s (41.1–41.2) |
| Frames slower than 60 fps | 152 (133–168) | 13 (8–21) | 11 (8–16) |
| Frame interval from 7 to 40 s, p95 | 15.4 ms (14.8–15.7) | 8.5 ms (8.5–11.4) | 8.5 ms (8.5–8.7) |
| Worst Frame | 41 ms (37–113) | 27 ms (26–29) | 25 ms (24–27) |

- **C alone moves the wait** from the Nodes to the Impostors; D takes most of it back. A tree without its Impostor draws its last mesh level, so the Impostors' later end, 2.5 s, shows no gap. The GPU Frame's median is unchanged.
- **Not as jobs of the Generation pool:** the pool runs on half the cores in play, and the atlases are about as much work as all the Nodes. By that arithmetic Settled would come at about 65 s. Not measured.
- **An odd one:** the thrown-away first launch without the changes had only 15 slow Frames, but the same Settled, 47.5 s. The counted ones had 133 to 168.
- **What is left** is the last Impostors, 2.6 s after the last Node. Many of their BC7 blocks repeat ([#380](https://github.com/ShyRed/CaelithasEngine/issues/380)).

**Exactness:** the 12 atlases of the sample's forest have the same SHA-256 in all 14 launches. Old and new code also give the same bytes for those 12 and for 400 random atlases with other sizes, frame counts and empty frames.
