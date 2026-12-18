# NPC behaviour research: overview and decisions (CaelithasEngine)

Date: 2026-12-18. Legend: [V] checked against the linked page this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

Question: what building blocks should `CaelithasEngine.Gameplay` ship for NPCs (state machines, decision trees, behaviour trees, utility, planners and what surrounds them), and which best practices and gotchas apply to an allocation-free, NativeAOT engine whose NPCs run on the **Authority** at a 30 Hz **Tick**? It feeds the "NPC behaviour" section of [gameplay.md](../design/gameplay.md) and the M7 milestone.

The detail and every citation are in four parts:

| Part | Covers |
| --- | --- |
| [npc-decision-architectures.md](npc-decision-architectures.md) | FSM, HFSM and option stacks, behaviour trees, decision trees, utility and dual utility, GOAP, HTN, shipped hybrids, a comparison table |
| [npc-world-model.md](npc-world-model.md) | Perception and Stims, Beliefs, blackboards, running an Option, Smart Objects, Schedules and needs, squads and Stage Managers, animals and Mounts |
| [npc-engineering.md](npc-engineering.md) | AI level of detail and budgets, ECS data layout, threading, Replication, determinism, debugging, testing, C# libraries and licences |
| [npc-authoring.md](npc-authoring.md) | Unreal StateTree, Unity Behavior, Godot LimboAI, studio practice, text formats, graph-editor pitfalls, AOT-safe registries |

## Decided by the maintainer (2026-12-18)

| Topic | Decision |
| --- | --- |
| Scope | A layered core whose layers are usable alone, not one closed system and not a bag of unrelated primitives |
| NPC kinds in M7 | Townsfolk routines, combat enemies, animals and creatures, companions that take orders, NPC riders on **Mounts** and **Vehicles** |
| Authoring | Structure and building blocks in C#. Designers compose a closed set of typed blocks in diffable text data, edited live in the **Editor**. A graph view of the execution layer is planned for M7 or M8, as a view over the text, never the source of truth |
| New conditions | Closed set of typed conditions plus combinators (all, any, not, comparisons on typed inputs). Anything new is a small C# change. No expression language |
| Off-screen | Cheap abstract simulation. Named and quest NPCs always persist. Background NPCs are rebuilt from **Recipe**, **Seed** and Schedule; only changes (deaths, moves, key flags) are saved as deltas |
| Schedules | Soft (a strong weight), with hard slots: a block marked "must" (shop hours, guard shift) becomes a rank that only threats beat |
| Co-op combat | One shared attack budget per fight, scaled by player count, handed out by a Stage Manager |
| Determinism | Split by layer: Schedules and off-screen placement are pure functions in restricted arithmetic, the same on every machine (as for **Generators**, ADR 0006). Live decisions promise same-binary reproducibility only, for tests and traces |
| Senses | Light-aware sight: cones, budgeted line-of-sight raycasts, a coarse light factor the Authority can compute (sun and moon from **Rails** time, plus registered light sources). Hearing by distance plus a cheap occlusion test |

Defaults the maintainer may still overrule: no GOAP or HTN planner in M7, but Options keep a short queue (partial plan) shape so one can be added; the "why" view runs in the Editor and dev builds, decision traces are opt-in; NPC Beliefs are not saved, only a settlement's alert level.

## The recommended stack

Each layer reads the one above and can be used without the ones below it. All of it is inferred from the parts' sources; the closest published precedents are named.

1. **Schedule** (minutes of game time, pure). Per NPC role, time blocks from the Rails calendar map to an intent and a place (work at the forge, eat at the tavern, sleep at home). It sets weights, or a rank for "must" blocks, and chooses nothing itself. Precedents: The Sims Medieval schedules [V] (Graham, Game AI Pro ch. 36), Bethesda AI packages [M], Red Dead Redemption hotspots with valid hours [V] (Dill, Game AI Pro ch. 5). Add a Gaussian offset to switch times and let the current Option finish, or the whole village leaves the inn in the same second [V, Graham].
2. **Dual-utility selection** (1 to 5 Hz). Every candidate Option has a rank and a weight: drop weight 0, keep the top rank, drop weights far below the best, then pick at random among the rest with the NPC's seeded random stream. Shipped in Zoo Tycoon 2 [V] (Dill, Game AI Pro 2 ch. 3). Ranks give "fleeing beats chores" and "the guard shift beats a nap" without tuning floats against each other. Weights come from Considerations: a raw input normalised between bookends, sent through a Response Curve from a small preset palette, multiplied, with any zero vetoing the Option and cheap ones evaluated first (Guild Wars 2, [V] Lewis, Game AI Pro 3 ch. 13). Correct the bias against Options with many Considerations (Mark's compensation factor [M] or a geometric mean).
3. **Candidates come from the world.** **Smart Objects** advertise what they offer (rest, food, work, a seat), so an NPC scores the few nearby objects, not every object [V] (The Sims via Dill; Graham). A Smart Object has Slots that go Free, Claimed, Occupied; a claim has a lease and is released on every exit path, and the Authority settles contention once per Tick in a stable order (inferred from Unreal's model [M]). Ownership by type (my bed, my forge) is the village default [V, Graham]. Targets for combat are chosen in a cheap first pass, then the Options are scored for at most K targets [V] (F.E.A.R. attention selection, GAIA).
4. **Running an Option** (every Tick it needs). A small code-first state machine with `Enter`, `Tick` (Running, Succeeded, Failed) and `Exit(reason)`, safe to abort on any Tick, with no `async`. It owns its path request and its **Montage**, waits on animation events with a timeout, and turns failure into a cooldown on that (Option, target) pair. Short Option queues cover sequences such as "walk to the door, open it, go through" [V] (Zubek, Game AI Pro 3 ch. 34). An option stack handles interrupts: a temporary reaction (reload) returns to the old Option and keeps its inertia, a lasting one (flee) drops it [V] (Dill ch. 5). This is the layer behaviour trees are good at [V] (Anguelov), and it is the one a graph view would show.
5. **Coordination** (optional). A Stage Manager per fight hands out attack and position capacity: creatures have grid and attack weights, the budget scales with difficulty and player count, Slots lock during an attack and rotate after it [V] (Dawe, Kingdoms of Amalur, Game AI Pro ch. 28). Companion orders and squad orders become high-rank Options that the NPC's own ranks can still beat (fleeing beats advancing) [V] (Orkin, F.E.A.R.).

Around the stack:

- **Senses and Beliefs.** Sounds, damage and "body seen" are Stims pushed into a queue; sight is the only polled sense: interest filter, range, two cones (primary and peripheral), then a raycast on a per-Tick budget [V] (Crytek Target Tracks, Game AI Pro ch. 31; Crackdown 2 cut 136 raycasts to 16 by testing hostile targets only). Awareness rises fast and falls through steps [V] (Thief). An NPC acts on a small fixed array of Beliefs (last seen position, time, confidence that decays), never on the true position.
- **No generic blackboard.** The NPC's typed ECS components are its blackboard. A get/set blackboard stalled iteration in practice [V] (Carlisle, Game AI Pro ch. 34), and string keys break the AOT rule.
- **Animals.** Herds are boids on a spatial hash with one herd-level mode (graze, move, flee) chosen by a cheap score [V] (Reynolds). Predators and prey use the same Stims and Beliefs. A ridden Mount takes its movement intent from its rider; an NPC rider claims the **Seat** like a Smart Object Slot (inferred).

## Budget, level of detail and threads

- **Relevance tiers, not raw distance:** Active (5 Hz), Far (1 Hz), Dormant (Schedule and events only), Virtual (no entity, a compact record advanced by the pure Schedule). Distance-only thresholds had to be set so short that cheap behaviour became visible [V] (Sunshine-Hill, LOD Trader, Game AI Pro ch. 14). Hitman runs crowd agents on a small state machine and "possesses" one with full AI when needed [V].
- **Spread the work:** a stable phase per NPC (`id % period`) turns 2000 NPCs at 5 Hz into about 333 thinks per Tick (inferred). A skipped NPC keeps its due time and goes first next Tick, each tier has a maximum wait, and the wait is a counter: the starvation guarantee gameplay.md lacks today.
- **Commit, then sleep:** an NPC does not re-score until it is due, its Option ends, or a high-priority Stim wakes it, as in Mass's signal-driven StateTree [V] (Epic Mass overview).
- **Threads:** decisions run on the Authority thread in the Tick. Paths, environment queries and bulk off-screen Schedule work go to workers with immutable requests and results through queues. If scoring ever moves to workers, use a read-only propose pass and a single-threaded apply pass (inferred).
- **Virtual NPCs** become entities when a player's **Interest** reaches them, placed where the pure Schedule says they are now (alibi generation, [V] Sunshine-Hill, Game AI Pro ch. 37). Their placement must agree with saved deltas (a dead smith stays dead).

## Replication, randomness and debugging

- Replicate state, not decisions: Option id, a few parameters, a phase counter and a seed. Clients interpolate NPCs like any remote entity and pick the same animation variant from the seed [V] (Jakatdar, Game AI Pro 3 ch. 10, about 23 bits per agent). Scores, needs and Beliefs never leave the Authority. Purely cosmetic client-side creatures (birds, fish) are seeded from Zone and index and never read by the Authority (inferred).
- Each NPC's random draw is a pure function of (seed, NPC id, decision Tick, salt), so level-of-detail skips cannot change other NPCs' choices (inferred).
- "Why did it do that" is a fixed-size `DecisionRecord` (inputs, scores per Option, rank, winner, runner-up) in a preallocated ring buffer. It must not change results [V] (Young, Game AI Pro 3 ch. 6). The **Debug View**, the Editor's "why" panel and saved traces read the same buffer. Always-on counters: NPCs per tier, thinks per Tick, skips, maximum wait, Option churn (a stuck NPC shows zero churn, a flickering one shows a lot).

## Authoring

- Programmers write typed Considerations, conditions, Options and their state machines. Designers compose them in text data: one stable string id and schema version per block type, a source-generated registry and parameter descriptors, System.Text.Json source generation, validation at load and in CI, deterministic sorted output with a "reserialise is a no-op" check (inferred from BehaviorTree.CPP's registered ids and generated schemas [V] and Unity Behavior's breakage [V]).
- The text is compiled at load into flat arrays of structs; the Tick never sees ids or strings. Curves are a closed set of structs evaluated by `switch`. Data reloads on the Authority between Ticks; code needs a restart under NativeAOT.
- Unity Behavior shows the failure to avoid: node identity by C# type name broke graphs on rename, and assets were rewritten on load and failed to merge [V] (Unity discussions).
- Editor panels: a list view of the composition, a curve editor, a 24-hour Schedule strip, the "why" panel, and Curvature-style sandbox scenarios [V] (apoch/curvature). Creation Kit packages show that forms over a closed set carried several shipped games [M].

## Gotchas that shape the design

1. Utility oscillation is never fully cured by a commitment bonus or cooldown; they move where it happens. Add a Consideration that separates the two scores and tune with sliders [V] (Lewis).
2. Multiplying many Considerations biases against Options that have more of them [M] (Mark).
3. Pure maximum looks robotic, pure weighted random sometimes picks nonsense; use the top band [V] (Graham ch. 9).
4. Reusing the full combat AI for background NPCs is a common mistake: a cheap Schedule allows 20 to 30 NPCs where deep AI allows 4 or 5 [V] (Graham ch. 36).
5. Schedules must yield to reactions and then re-evaluate "what should I do now", not resume a stale plan [V] (Graham).
6. Smart Object claims leak unless every exit path releases them; leases are the backstop (inferred from Epic [M]).
7. Individual cover or Slot choice causes contention; central assignment only for scarce things [V] (Jack, Game AI Pro ch. 26).
8. Raycasts dominate perception cost; filter by interest first [V] (Crytek).
9. Hidden per-NPC state made population behaviour hard to explain [V] (Zubek); show it in the Debug View or leave it out.
10. Arch query order shifts with archetype changes; an NPC reading other NPCs' live state mid-Tick becomes order-dependent. Read the previous Tick's snapshot (inferred).
11. An Option locked to an animation event needs a timeout, or one lost event freezes the NPC (inferred).
12. Mounted pathfinding is expensive even for a few riders: KCD built it for two NPCs that owned horses [M]. NPC riders need their own `AgentProfile` and long-distance paths.

## What the design docs need next

- [gameplay.md](../design/gameplay.md): replace "single 0..1 score above a threshold" with dual utility; add Schedules, Smart Objects with Slots, Stims and Beliefs, the Option lifecycle, the Stage Manager, relevance tiers with the starvation guarantee, and the Replication shape. It will pass 16 KB, so NPC behaviour probably becomes its own design doc.
- A new ADR: "NPCs use a layered Schedule, dual-utility and state-machine stack; behaviour trees are not the decision layer", recording the reasons above.
- [GLOSSARY.md](../../GLOSSARY.md): Option, Consideration, Response Curve, Schedule, Smart Object, Slot, Stim, Belief, Stage Manager, once the design settles them. "Action" stays the input term.
- [editor-and-tools.md](../design/editor-and-tools.md): the NPC panels and the graph view question for M8.
- A spike for the M7 row in [roadmap.md](../design/roadmap.md): score 2000 NPCs per the tiers on the **Bench** and confirm the 0.3 ms budget before building on it.

## Still open

- Can the Authority compute a usable light factor cheaply on every **Surface**, including inside buildings, or does sight fall back to time of day indoors?
- How much does a Virtual NPC remember (owned items, relationships, a grudge against a player), and where does that live in the save?
- What happens when the AI budget is overrun for many Ticks in a row: keep skipping, demote whole tiers, or warn the host?
- Does a companion owned by a player ever need client prediction (for example while it carries the player as a Mount)? networking.md predicts only owned entities.
- Which named NPCs are always Active regardless of distance, and how many can a **Zone** afford?

## Key sources

Every claim above is cited in full in its part. Most primaries are free Game AI Pro chapters (https://www.gameaipro.com/) by Dill, Graham, Lewis, Anguelov, Humphreys, Welsh, Dawe, Sunshine-Hill, Zubek, Young, Jakatdar and Skarupke, plus Isla on Halo 2, Orkin on F.E.A.R., Leonard on Thief, and Epic's StateTree and Mass overviews.
