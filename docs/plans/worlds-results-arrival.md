# Worlds results: a smooth arrival

What dropped Frames when a player reaches a forest with an empty cache ([#395](https://github.com/ShyRed/CaelithasEngine/issues/395)), what fixed it, and what it costs. The design is in [impostors.md](../design/impostors.md#quick).

**Measured** on a laptop RTX 3070 (115 W): NativeAOT, High, Photoreal, 67% to 1920 x 1080, uncapped. An arrival is the first 20 s after the jump to `edge`, running forward, with an empty Asset Cache.

## The cause

Until a mesh's Impostor was baked, its far instances drew as Level 3. At about 12 s that was 53,000 trees with 16.0 million triangles, and 7,800 shrubs with 5.6 million. The atlases came 10 to 42 s after Play, as each waited for its 1024² materials and then for its turn. Leaving out or adding one thing at a time:

| Arrival | p95 Frame interval | Frames over 16.7 ms | Launches |
| --- | --- | --- | --- |
| Empty cache | 25.7 to 26.7 ms | 494 to 502 | 4 |
| Far trees without an Impostor not drawn | 10.7 ms | 39 to 40 | 2 |
| Only the 12 finished atlases cached | 18.4 to 19.2 ms | 173 to 190 | 2 |
| Everything cached | 11.4 ms | 28 | 1 |

The shadows took about 1.9 ms in the median throughout, so they were not the cause.

## The fix

**Built:** a mesh whose full bake has to wait first bakes a quick Impostor, 512² instead of 2048², from its coarse materials. It draws until the full one replaces it. A 1024² one was dropped: it looked no closer in the prototype's stills and took 0.6 to 1.1 s to encode instead of 0.2 to 0.3 s.

Before and after, three launches each, alternating:

| Arrival | Before | After |
| --- | --- | --- |
| p50 Frame interval | 14.6 to 14.8 ms | 8.6 ms |
| p95 Frame interval | 25.0 to 25.5 ms | 10.7 to 10.8 ms |
| Frames over 16.7 ms | 573 to 578 of about 1,280 | 12 to 13 of about 2,260 |
| Longest Frame | 38 to 52 ms | 30 to 32 ms |

After the change the forest is slightly less far along at the end of the 20 s: 179,000 to 181,000 instances against 191,000 to 192,000. With a warm cache, which holds 334,000 instances, the p95 is 11.3 ms, so the missing ones don't explain the gain.

## What it costs

Standing at the start with an empty cache, three launches each, alternating:

| | Before | After |
| --- | --- | --- |
| Visible | 2.00 to 2.04 s | 2.06 to 2.12 s |
| Visible, in the arrivals above | 1.83 to 1.94 s | 2.04 to 2.11 s |
| Settled | 41.0 to 41.3 s | 41.6 s |
| Frames over 16.7 ms until the end | 8 to 13 | 15 to 17 |

- **Visible comes 0.1 to 0.2 s later,** because encoding the quick atlases takes processor time from the Generators. Four threads encode them. In an earlier comparison, two launches each, Visible came at 2.0 s without quick atlases, 2.1 to 2.2 s with four threads, 2.1 s with two, which finished the atlases later, and 2.2 to 2.5 s with every thread.
- **Settled comes about 0.5 s later.**
- **Memory:** the quick textures stay loaded, as streaming can't release a texture yet ([#396](https://github.com/ShyRed/CaelithasEngine/issues/396)).
- **The settled picture doesn't change:** only full atlases are cached, and only they draw once Settled.
- **The look while loading:** the colours and the shrubs are closer to the settled picture than before, and the far hill no longer brightens when the full atlases arrive. With trees just past the switch, about 100 pixels tall at 1080p, the quick Impostors are softer than the full ones, most visibly at 4K: firs lose their tiers, birch crowns look blotchy, and a few thin trunks are missing under their crowns.
