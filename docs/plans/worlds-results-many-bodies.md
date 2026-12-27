# Worlds results: many bodies

What W2g of the [Worlds phase](worlds.md) built and measured. Brief: [worlds-sessions-runtime.md](worlds-sessions-runtime.md#w2g-many-bodies). Design: [planet-runtime.md](../design/planet-runtime.md#many-bodies).

**Built:** one memory budget over all bodies (`BodyList.MemoryBytes`, `Want`), bodies that rest and come back with the same bits (`BodyBakeState.Resting`), a section of the Asset Cache with a share of its own (`AssetCacheSection.Bodies`, `AssetCacheOptions.BodyBytes`), and packed Body Maps.

Before, every body in `game.Bodies` kept its maps and ground for good, about 39 MB each, so 200 bodies would have taken 8 GB. And the Asset Cache never deleted what a run had used, so a long tour grew without end.

## Sizes

Worked out from the fields and checked against the heap after a full collection, on the main machine:

| | Memory | In the cache, packed |
| --- | --- | --- |
| First shape, 6 × 64² | 1.06 MB; 0.1 MB while a body rests | 0.3 to 0.5 MB [calc] |
| Coarse map, 6 × 256², 43 bytes a cell | 16.9 MB | 4.7 MB (a dry moon) to 7.3 MB |
| What is laid out from it: strength of the noise, rivers, wear, 58 to 62 bytes a cell; 48 without rivers, 225 without a sea in 5 m of rain a year, so rivers are counted by their number | 23 MB, up to 88 MB | – |
| A region's exact ground | 0.11 to 0.15 MB; twice where it is drawn too | – |
| A region's solve, kept for its neighbours or for drawing | 0.2 MB | 0.03 MB, at most 0.15 |

**A body somebody is on takes about 41 MB on a server and 47 MB where it is drawn,** with 9 regions [calc], not the 27 MB estimated before.

## 200 real bodies

Of 200 Seeds and 1,500 to 9,460 km radius, one after the other: each made, one place of it asked for until it had exact ground, then left. On the main machine, 12 threads a Bake, budgets as a client has them, drawn ground included.

| | |
| --- | --- |
| Time | 5.6 minutes, 3.9 s for the slowest body |
| Memory counted, at most | 268 MB, the budget of 256 MiB |
| On the heap once a body was left, at most | 455 MB, with the working memory of 14 threads |
| In the cache, at most | 535 MB, the share of 512 MiB |
| Resting at the end | 195 |
| A body left lately, wanted again | Exact ground after 0.34 s, all from the cache |
| The same in a new launch with one worker thread, 14 other threads busy | Maps read after 35 to 58 ms, laid out after 51 to 74 ms, exact ground after 0.64 to 0.76 s |
| The first body, gone from the cache | After 2.2 s, all made again, with the same bits |
| A second launch that adds 60 of them at once | 8.2 s, at most 265 MB counted, 54 rest; **up to 1.8 GB on the heap with garbage,** as 60 maps are read in a row and most let go at once |

## Which layers a game still needs

After the Bake a ground reads `height`, `goal`, `hardness`, `runoff`, `temperature` with both seasons (once, when it is laid out) and `downstream`, `lake` and `runoff` (rivers). Nothing reads `plate`, `uplift` and `drained` any more, 9 of 43 bytes, and `rain` waits for Biomes. They stay in memory: a game may read any layer of a map, a map that rests frees all of it, and leaving them out would save 9 % of what a body in use takes.

## Packing

Zstandard, by layer, share of the raw size on the body of Seed 47:

| | As it lies | Bytes of a value apart | Differences to the cell before, apart (built) |
| --- | --- | --- | --- |
| `height` | 89 % | 72 % | 69 % |
| `temperature` | 70 % | 37 % | 27 % |
| `season-cosine` | 90 % | 66 % | 59 % |
| `rain` | 87 % | 68 % | 61 % |
| `drained` | 25 % | 28 % | 28 % |
| All layers of the coarse map | 62 % | 48 % | 43 % |

On a dry moon all layers come to 28 %. Quality 9 gains 1 % over quality 3, quality 1 loses as little. Heights hardly pack: their lowest bits are noise.

## Against the brief

| Asked | Result |
| --- | --- |
| 200 bodies in turn, then the first again, inside the memory and cache budgets | Yes, [measured](#200-real-bodies). A test does it with small bodies and budgets, 16 in every pull request and 200 among the `Slow` ones, and checks both budgets after each |
| A server with 32 players on 32 bodies, and 100 on one, inside its own | Yes, with 1.5 GiB instead of the 1 GB first assumed: 32 bodies take 1.3 GB [calc], and what somebody stands on is never let go. One body with 100 players takes at most 100 MB [calc], all its 384 regions |
| An evicted region comes back with the same bits | Yes, from the cache and made again |
| A landing overtakes twenty guesses | Yes: its first stage is the next to begin, and its later ones go ahead of theirs as soon as they are asked for |
| Each tier's size, raw and in the cache | [Above](#sizes) |
| A server and a client make equal regions | Yes: the tour gives the same hashes for both |

**Known limits**

- A budget is for what nobody wants. Bodies in use may take more.
- A body that lost its maps shows its first shape until they are back, and can be stood on 0.3 to 0.7 s after it is wanted, from the cache, or after 2 to 4 s made again.
- Many bodies read at once leave garbage far above the budget until the collector runs. A game that adds hundreds in one go may spread that over some seconds.
