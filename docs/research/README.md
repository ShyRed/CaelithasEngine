# Research

Cited research behind the decisions, one write-up per topic. Claims tagged [M] still need checking against their source.

The index is split by milestone or phase. Add a new write-up as one row in its index's table, in alphabetical order, so parallel changes do not collide. Start a new index file when a milestone begins.

| Index | Write-ups |
| --- | --- |
| [Foundations, rendering and M1](index-m1.md) | 27 |
| [M2](index-m2.md) | 27 |
| [M3](index-m3.md) | 35 |
| [M4: bodies and first structures](index-m4.md) | 10 |
| [Nature foundation (proposed, between M3 and M4)](index-nature-foundation.md) | 54 |
| [Humans (M4 to M7)](index-humans.md) | 7 |
| [NPC behaviour (M7)](index-npc-behaviour.md) | 5 |
| [Worlds: landforms, climate, weather, water, particles (proposed, before M4)](index-worlds.md) | 18 |

## Reference Sets

Work on a Generator or on what a player sees starts from a **Reference Set**, gathered during research, never from memory. Remembered shapes get the idea right and the numbers wrong: N0a found leaves 2 to 3 times too long and needles a tenth as dense ([nature-leaf-reference.md](nature-leaf-reference.md)).

- **Photographs:** 5 to 10 per subject, from several angles and at the distances the game shows the subject, with natural variety: young and old, healthy and damaged. CC0 or public domain, or images whose owner permits any use, such as NASA and JPL's, used as references only with the source recorded (ESA's CC BY-SA IGO images stay out). No screenshots or renders from other games. For vehicles and buildings, photographs guide proportions and construction, never one maker's design.
- **Measured numbers:** sizes, counts, ratios and colour ranges from primary sources, such as floras, standards or surveys. A photograph rarely shows scale, so the numbers set sizes and the photographs set the look.
- **Targets:** a table of the numbers the Recipe must hit, which the slice's tests or Preview statistics check.
- **Where:** the photographs live in the reference library outside the repository, laid out `<area>/<subject>/`. `CLAUDE.local.md` names its folder on each machine. The write-up's Reference Set section lists each photograph's source, author and licence, and holds the numbers and targets. No photograph is committed.
- **Done-check:** the slice's sheet sets the generated result beside the photographs at the same distances, as N0a's did. The session checks itself against the sheet before the maintainer sees it.
- **Tooling:** the `reference-set` skill (`.claude/skills/reference-set/`) searches Wikimedia Commons for CC0 and public-domain photographs, fetches them into the library with a `sources.md`, scaffolds the write-up's section and composes the sheet.
