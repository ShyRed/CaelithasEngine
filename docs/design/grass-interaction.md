# Grass interaction

Status: built (N6d) · How grass blades and flower heads bend away from what touches them, are pressed flat under it, and rise again. The blades themselves: [grass-blades.md](grass-blades.md). The boundary it keeps: [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md). The mechanics are in `InteractionField`, `InteractionLattice`, `GrassContacts`, `grass-interaction.slang` and `grass.slang`.

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Input | The game adds every Grass Contact each Frame to `Renderer.GrassContacts` (position, velocity, radius, weight), 256 at most; past that `TryAdd` returns false. The renderer empties the list each Frame | The renderer holds no state about characters, and a contact nobody adds again has left the ground |
| State | The Interaction Field: 512 × 512 texels of 0.125 m around the first View's camera (32 m each way), each with its **lay** (the way grass lies, two snorm16) and its **press** (0 standing to 1 flat, float32) | One amount serves both: a rim's small press outwards bends blades away, the middle's full press along the way tramples them |
| Storage | Two buffers of 2 MB, this Frame's and the last's, read by address | No descriptors or format features; a half float sticks or drifts when a Frame's rise is a few ten-thousandths; the last field gives blades their motion |
| Lattice | It rolls: the centre moves by whole texels, its axes are carried to the new up, and it stays at the ground's height. Not the Ground Cover map's, which is anchored | That map can be redrawn on new axes and crossfades; this one is state that nothing can draw again |
| Contact shape | A capsule from where the contact was, by its velocity, at most 0.25 s back: flat to 0.7 of its radius, a lean at 1.1, nothing past 1.9 | A fast wheel leaves no gaps; a contact that was teleported, with no velocity, leaves no streak |
| A contact's height | Tested when the renderer takes it, on the CPU, against the ground the blades stand on (`GrassDraw.Reaches`): farther above or below it than the grass is high there, and than 0.25 m, it presses nothing | Whoever is on a bridge or a roof, or in a cave, isn't in the grass. The renderer keeps a copy of each Node's ground and field anyway, so it costs one look a contact and no shader; on the GPU each blade would have to ask |
| Several contacts | Each texel takes the strongest; a contact only raises the press | The rim of a walker's own next step does not lift the trail behind them |
| Rising | A logistic fall with an offset, exact for any split of the time, which stands again 20 s after it lay flat (`InteractionField.Risen`) | Trodden grass lingers, then rises: a trail still reads faintly at 10 s, which a plainer curve of the same 20 s lost. The Frame rate does not show; the end lets the pass stop |
| Area | The pass writes only the rectangle around the grass that may still be down, and each field carries its rectangle: outside it the grass stands, whatever the buffers hold | A walker's trail is a strip of the 64 m; nothing has to be cleared, and most blades read nothing |
| At rest | Once the last press has risen no pass runs and the blades read no field | Untouched grass costs nothing and draws as it did before |
| Blades | A press pass of its own, over the kept blades and cards and only while grass is down, reads both fields at the root and packs press and lay into the blade record's two spare words; the vertex shader turns the curve towards the lay before it restores its length, fades the wind, and turns the width across the lay | The record stays 48 bytes; a blade pushed sideways keeps its width. The blade pass keeps few of a wave's candidates, so the same reads there would make whole waves wait (N6c-2's lesson) |
| Untidiness | Each blade turns off the lay, escapes part of the press and stays down for longer or shorter by its own seed. Its facing counts only where the field has no way, as at the very middle of a contact that stands | Blades of a clump share their facing: pulled by it, whole clumps lay aside together and left a gap to the next |
| Flower heads | Read the field at their root; the head turns on its stem at the stem's length. Fallen leaves read none | A head and its stem can't part |
| Slopes | The lay climbs with the ground's triangle | A blade laid uphill would sink into the hill |

## Edge states

| State | What happens |
| --- | --- |
| First Frame, or no grass | No field |
| No View | Nothing runs; the grass has risen by the time that passed once a View is back |
| A cut, or a View that does not follow its last Frame | The field stays, as it is the world's; the View takes this Frame's press as its last one's, so no motion |
| A jump of half the field or more, or another body's grass nearest the camera | Forgotten: all grass stands |
| The map scrolls | The last field is read with the last centre, so still grass has no motion |
| A stopped clock | Nothing rises and nothing is pressed further |
| A Frame prepared but never recorded | Its time and move are added to the next one's |
| Several Views | All read the field around the first View's camera |
| The map's edge | The press fades over the last 4 m |

## Cost

On a laptop RTX 3070 (115 W), High at 67% to 1920 × 1080: 0.006 to 0.007 ms p50 for the field, 0.02 to 0.03 ms p50 for the press pass, and 0.04 to 0.06 ms on the grass parts' p95 on a walk, within their gate of 1.56 ms ([results](../plans/nature-results-grass.md#n6d-grass-that-bends-and-is-trampled)). Skipping the Nodes that no trail reaches saved nothing on a walk, so the press pass takes every kept blade.

## Limits

- With two bodies' grass drawn at once and equally near, the field can change from one to the other and forget the trails.
- A point h above or below the last contact's ground drifts across the lattice by h over the body's radius for each metre walked: nothing on an Earth, under a texel for a walk across the field on a body of 200 km.
- Grass casts no sun shadow (#247), so none bends; contact shadows follow the bent depth. A blade's own sun is still taken at 0.6 of its upright height.
- It is Visual Output: games add contacts from replicated state and never read the grass back.
