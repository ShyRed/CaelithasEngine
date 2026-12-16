# Character data versioning research (CaelithasEngine)

Legend: [V] checked against the linked page or search summary this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

Follows [human-variation-and-content.md](human-variation-and-content.md) and [ADR 0026](../adr/0026-human-generator.md); the decision drawn from this note is [ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md). Constraint from [ADR 0006](../adr/0006-pure-deterministic-generators.md): any output change bumps the **Generator** version and its golden tests. Question: how does a player's saved, shared or replicated character keep its face across patches?

## 1. How shipped games and tools handle it
**Findings**
- MakeHuman `.mhm` is a plain text file: a `version` line, then `modifier <group>/<name> <value>` lines, then proxy, skeleton and material lines that reference assets by name or UUID [V, secondary example file]: https://github.com/Grasia/Massis/blob/master/massis3-assets/makehuman/female-casual2/female-casual2.mhm
- The loader splits each line on whitespace. An unknown modifier name logs a warning and is skipped, even in strict mode; an unknown keyword is an error only in strict mode [V]: https://raw.githubusercontent.com/makehumancommunity/makehuman/master/makehuman/apps/human.py
- It compares only major.minor of the version line. On a mismatch it hands every line to a compat module, one loader per old version. The 1.0 loader renames modifiers through a CSV mapping, inverts some values and swaps some asset UUIDs; 1.1 renames one key; 1.2 passes lines through. A file with no version line crashes the comparison [V]: https://raw.githubusercontent.com/makehumancommunity/makehuman/master/makehuman/apps/compat.py
- Within a version there is no alias mechanism: a renamed modifier is silently dropped [V]: https://raw.githubusercontent.com/makehumancommunity/makehuman/master/makehuman/apps/humanmodifier.py . MakeTarget docs warn that target files from older versions do not fit a newer base mesh [V, search summary]: https://static.makehumancommunity.org/oldsite/documentation/big_dump_from_drupal.html . Lesson: values survive by name, meaning and base mesh must be pinned (inferred).
- Nintendo Mii: a fixed 0x5C-byte bit-packed record, version byte always 3, enumerated styles (hair 0x00-0x84, eyes 0x00-0x3C) and 7-bit height and weight. QR and NFC wrap it with a CRC-16 [V]. The Wii record is a different, smaller layout, so "frozen since Wii" is wrong; how far the 3DS layout carried to Switch is [M]: https://www.3dbrew.org/wiki/Mii , https://www.3dbrew.org/wiki/Mii_Maker . Stable because it is tiny, discrete and frozen (inferred).
- MetaHuman DNA: a layered file (Descriptor, Definition, Behavior, Geometry) that readers can load up to a chosen layer. The page gives no version or migration rules [V]: https://github.com/EpicGames/MetaHuman-DNA-Calibration/blob/main/docs/dna.md . It stores the rig and mesh deltas, not a slider recipe (storing the result, option (c) below).
- VRM 1.0 declares `specVersion` in an extension, and the page states no migration rules; 0.x names such as BlendShape became Expression [V]: https://github.com/vrm-c/vrm-specification/blob/master/specification/VRMC_vrm-1.0/README.md . It carries the avatar's own mesh (inferred).
- Sims 4: Sim Info and CAS part resources carry format versions that tools must follow across patches [V, secondary]: https://sims4studio.com/thread/29786/sims-studio-windows-star-open?page=1 . FFXIV saved appearances are local `.dat` files, and the Dawntrail model update reportedly changed models slightly [V, secondary, unofficial]: https://forum.square-enix.com/ffxiv/threads/521636 . Neither vendor states a drift policy.
- Aion 2 (Global): no face or body import. Sharing is a Style Shop image that embeds customisation info, which the game reads back; the 3D web tool aion2.gg encodes a look in the URL fragment [V, secondary]: https://showgamer.com/en/guides/6397-kak-podelitsya-personazhem-v-aion-2-presety-i-vneshnost-drugih-igrokov , https://aion2.gg/tools/character-creator . HUD presets have "copy as code" [V, secondary]: https://mobalytics.gg/gamebase/guides/aion-2-hud-presets
- Black Desert: one third-party guide says "Share" produces a code [V, single secondary]: https://theblackdesertonline.net/life-skill-guide/black-desert-online-character-customization/ . Dragon's Dogma 2: the free pre-release creator's saves carry into the full game on the same platform account [V, secondary]: https://www.capcom-support.com/hc/en-us/articles/13194547904540-Dragon-s-Dogma-2-Frequently-Asked-Questions-All-Platforms . No vendor format document found for either. Lost Ark and Monster Hunter vouchers: nothing found [M].

**Recommendation**: copy MakeHuman's explicit version plus a chain of per-version upgrade loaders, but with stable ids, not names. Copy Mii's compact, checksummed, enumerated record for share codes. No studio publishes a drift policy, so we define ours.

## 2. Techniques
**Findings**
- Field-number rules (prior art for slider ids): numbers are unique, never changed, never reused; a deleted field's number and name are reserved; unknown fields are preserved on binary round trips and lost when going through JSON [V]: https://protobuf.dev/programming-guides/proto3/
- FlatBuffers: append only, deprecate rather than delete, do not change defaults (old data that equals the old default would read as the new one), enums only grow, structs cannot evolve [V]: https://flatbuffers.dev/schema/ . Default changes matter for us: a slider's neutral value is part of its semantics (inferred).
- Wire format: varints use 7 bits per byte (small ids cost 1 byte, ids over 127 cost 2); ZigZag keeps small negatives small; a tag packs field number and wire type, so a parser skips unknown fields without a schema [V]: https://protobuf.dev/programming-guides/encoding/ . base64url swaps `+/` for `-_` and may drop padding [V]: https://www.rfc-editor.org/rfc/rfc4648#section-5
- Semantic vs raw encoding (inferred): store each slider as a quantised value in a fixed meaning, for example 0..255 mapped to the slider's range, plus the slider's stable id. Never store target weights (corner-weighting, see [human-variation-and-content.md](human-variation-and-content.md), can change). Semantic means "this nose is 40% wider"; meaning must survive a retuned target, which is the migration problem itself.
- Output pinning keeps an old bake byte-identical (old code and data stay runnable); meaning pinning keeps ids and ranges and lets output drift. Mix: bytes pinned inside one Format, meaning across Formats (inferred).
- Tolerance golden tests (inferred): beside ADR 0006's exact hash goldens, a drift test bakes a fixed corpus (say 200 Recipes, including extremes and ages) under old and new version and asserts max vertex displacement (head-height-relative) and bone-length difference stay under a stated budget.
- Compact code (inferred): `[format byte][Recipe format, Generator revision varints][seed 8][target-set refs][sparse (id varint, value byte) pairs, only non-neutral][CRC-32 or truncated hash]`, base64url. Sparse pairs cost 2 bytes (ids up to 127) or 3 bytes. A typical player edit touches 40-80 sliders: about 130-250 bytes. A sampled townsperson moves nearly every slider, so sparse would reach about 560 bytes; a dense mode (one byte per slider in id order, chosen by the format byte) is about 250 bytes. The encoder picks the smaller.

**Recommendation**: stable never-reused integer slider ids with reserved lists and a registry file checked in CI; quantised semantic values; sparse encoding; a drift test class next to exact goldens.

## 3. Options against ADR 0006
Costs are our estimates (inferred).

| | Effort | Risk | Storage | Network |
| --- | --- | --- | --- | --- |
| (a) Pin Generator version per character, keep old versions runnable | Low per release, grows forever: every old bake path, base mesh and target set stays in the build and under golden tests | Old versions rot under .NET and AOT changes, cannot take bug fixes, enlarge the NuGet package, and the restricted arithmetic must stay frozen | Recipe only, ~250 B | Peers need every version in the Session; the Authority validates per version |
| (b) Migrations: old vector to new vector, accept measured drift | Medium: a pure upgrade step per version plus a drift test; the chain is cheap to run | Drift may be visible on faces, and some changes (a new base mesh) have no clean mapping; saves must record the version they were last baked with | Recipe only | One version per Session; the Authority migrates incoming Recipes |
| (c) Store baked deltas or the mesh | Low code, high data | Detached from sliders: the editor cannot edit it, and skeleton or animation changes still break it | ~19k vertices of deltas: tens to hundreds of KB per character after quantisation | Too large for the compact blob; one-off Replication of 100 KB x players is a spike |
| (d) Hybrid | Medium: (b) by default, (a) only across a Format break, optional frozen mesh for a flagship character | Policy complexity: two kinds of bump | Recipe plus 4-8 byte fingerprint | As (b) |

Fingerprint in (d) (inferred): a save stores the output hash and a coarse landmark signature from its last bake, so a load can detect drift beyond budget and report it instead of silently changing a face.

**Recommendation**: (d), tilted to (b), with two independent numbers. The Revision is the Generator's existing integer `Version` from ADR 0006, unchanged. The Format is a version field inside the Recipe itself, as MakeHuman's `.mhm` carries one.
- Revision bump: the same slider ids and meanings, output changes by tuning or fixes. A drift test proves the budget. No old code kept; old Recipes load unchanged and re-bake.
- Format bump: base mesh, slider semantics or ancestry weighting changes. Ships a pure upgrade step old to new (target-set reference renames, rescaled sliders, defaults for new ids). Where drift exceeds the budget, the old Format's data set and bake stay runnable behind the same interface for a stated support window, and the editor offers "upgrade" with a before/after view.

## 4. Networking and validation
**Findings**
- The blob is sent once per player (handshake or first Replication snapshot), then referenced by player id; every peer bakes locally under the cache key in [procedural.md](../design/procedural.md) (inferred).
- The Session pins one Generator (Format, Revision) at handshake, like protocol version and registry fingerprint today ([networking.md](../design/networking.md)). The Authority upgrades a joiner's older Recipe with the migration chain, and sends the upgraded Recipe back so the owner saves it (inferred).
- Budget (inferred): about 250 bytes typical in either mode. The hard cap is derived from the worst case of the denser mode: header, seed, every slider at the largest quantisation (some sliders may need 10 bits), plus 8 bytes per target-set reference and at most 8 target sets. That is under 512 bytes for 230 sliders. 64 players x 512 B is 32 KB once per join, small next to snapshots.
- Authority checks (inferred): CRC or hash; known format byte; no duplicate or unknown slider ids (unknown ids are rejected on the Authority and stripped only on a trusted local load); values within the registry range and quantisation; target-set ids exist, are allowed by the game, and are in the Session's target sets; length caps; no trust in length prefixes. Out-of-range is a reject, not a clamp, so forged blobs show up in logs.
- Forward compatibility: a local load keeps unknown ids in an opaque tail for re-saving (as protobuf does) but never bakes them; an older Session rejects newer-Format blobs with a readable reason.
- Content rule ([ADR 0027](../adr/0027-human-content-rule.md)): the check lives inside the bake, so every path reaches it: editor, share-code import, save load, Authority decode, local test code. The bake derives the effective age from the post-migration Recipe and never applies adult-class content below the threshold. The Authority also rejects such a Recipe, so a rejected blob cannot be replicated. Migration steps must not touch age semantics without a regression test at the bake seam, because a Format change that shifts the age mapping could move a character across the threshold (inferred).

**Recommendation**: validation is one function in the Procedural package, `Validate(Recipe, SessionLimits)`, called by the Authority, the importer and the bake; the bake additionally enforces the adult-content rule itself.

## Recommendation for CaelithasEngine
1. Recipe is the stored and shared truth; never store the mesh. Option (d), tilted to (b).
2. Slider registry: stable integer ids, never reused, reserved list, quantised semantic values, sparse or dense encoding (whichever is smaller), CRC; share code is base64url of that.
3. The Generator's integer version (Revision) drifts within a measured budget; the Recipe's Format field carries pure upgrade steps and, if needed, a frozen old data set for a support window.
4. Saves store the fingerprint of the last bake and warn on drift beyond budget.
5. The Session pins one version; the Authority validates, migrates and rejects; the bake enforces ADR 0027.

**ADR 0006**: no amendment needed (revised after review). ADR 0006 already lets a stored Recipe re-bake under a newer Generator version; it only demands the version bump and golden tests, which stay. The `Generator<,>` contract's integer `Version` is unchanged. What is new is a Format field inside persisted Recipes with pure upgrade steps, and a drift budget as test policy. Both belong in their own ADR for persisted Recipes, linked from the human Generator ADR, which also re-checks the age rule after migration.

**Open questions to spike**
- Drift metric and budget: which displacement (millimetres at a 1.8 m height, landmark distance) players notice; run a retuned target through a 200-Recipe corpus.
- Whether corner-weighted macros (age, ancestry) can be re-expressed so a new base mesh keeps old values, or whether Format breaks are unavoidable.
- Size of a frozen old data set and how long a support window is affordable.
- Real encoded sizes from a prototype editor, and whether 8-bit quantisation shows banding on face sliders (a few need 10 bits).
- Verify the [M] claims below.

## Still [M]
Lost Ark and Monster Hunter share data; Black Desert share code (one third-party guide); Aion 2 embedded-info read-back (secondary); FFXIV drift statement (unofficial forum); Sims 4 and FFXIV drift behaviour (no vendor statement); any vendor-published format document for Black Desert, Aion 2 or Dragon's Dogma 2 (none found); MetaHuman DNA version numbers (not on the fetched page). Everything labelled "inferred" is our design, not published fact.

## Sources
- https://raw.githubusercontent.com/makehumancommunity/makehuman/master/makehuman/apps/human.py
- https://raw.githubusercontent.com/makehumancommunity/makehuman/master/makehuman/apps/compat.py
- https://raw.githubusercontent.com/makehumancommunity/makehuman/master/makehuman/apps/humanmodifier.py
- https://github.com/Grasia/Massis/blob/master/massis3-assets/makehuman/female-casual2/female-casual2.mhm
- https://static.makehumancommunity.org/oldsite/documentation/big_dump_from_drupal.html
- https://www.3dbrew.org/wiki/Mii
- https://www.3dbrew.org/wiki/Mii_Maker
- https://github.com/EpicGames/MetaHuman-DNA-Calibration/blob/main/docs/dna.md
- https://github.com/vrm-c/vrm-specification/blob/master/specification/VRMC_vrm-1.0/README.md
- https://sims4studio.com/thread/29786/sims-studio-windows-star-open?page=1
- https://forum.square-enix.com/ffxiv/threads/521636
- https://showgamer.com/en/guides/6397-kak-podelitsya-personazhem-v-aion-2-presety-i-vneshnost-drugih-igrokov
- https://aion2.gg/tools/character-creator
- https://mobalytics.gg/gamebase/guides/aion-2-hud-presets
- https://theblackdesertonline.net/life-skill-guide/black-desert-online-character-customization/
- https://www.capcom-support.com/hc/en-us/articles/13194547904540-Dragon-s-Dogma-2-Frequently-Asked-Questions-All-Platforms
- https://protobuf.dev/programming-guides/proto3/
- https://protobuf.dev/programming-guides/encoding/
- https://flatbuffers.dev/schema/
- https://www.rfc-editor.org/rfc/rfc4648#section-5
