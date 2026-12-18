# NPC perception, memory, Options, Smart Objects, Schedules, squads and animals research (CaelithasEngine)

Date: 2026-12-18. Part of the NPC behaviour research; overview, decisions and the recommended stack: [npc-behaviour.md](npc-behaviour.md).

Legend: [V] checked against the linked page this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

Sources are cited by short name; URLs are in Sources. Epic's Smart Objects page and the Creation Kit wiki could not be fetched: [M].

## 1. Perception

**Findings**

- Thief gives one awareness value per object of interest. Awareness is a few discrete states: rising passes a reaction-delay filter then jumps, falling steps down through every state. [V] Leonard
- Thief vision is an ordered list of 3D view cones; only the first containing the target counts. Visibility is 0..1 from light, movement and exposure; player light is sampled on the floor beneath them. [V] Leonard
- Crytek turns every event into a **Stim**: type, source, position, radius, optional second entity. Agents subscribe by type, out-of-range Stims are dropped, "hostile only" drops friendly noise early. [V] Welsh
- Crytek sight: cheap distance and FOV tests, then an async raycast. A wider second FOV with lower peak gives peripheral vision. Crackdown 2 cut 136 raycasts to 16 by testing hostile targets only. [V] Welsh
- Crytek keeps an envelope per Stim type per target. Peaks: footsteps 25, weapon sound 50, primary sight 100. Best target = highest track. [V] Welsh
- Unreal sight has Sight Radius, a larger Lose Sight Radius, a peripheral half-angle and Max Age. Hearing reacts only to explicit noise events with a range. [V] Unreal Perception

**Recommendation**

- Producers push, consumers are budgeted. Sounds, damage and "body seen" are Stims pushed into a per-**Tick** queue. Sight is the only polled sense.
- Sight: interest filter, range, FOV cone, then a raycast through the physics query seam, budgeted like `Paths` (N per Tick, round-robin). Results return through a queue. Inferred.
- Two cones (primary, peripheral). Multiply visibility by a coarse light factor that the **Authority** computes from sun and moon via Rails time plus registered light sources (decided).
- Hearing is distance falloff plus one cheap occlusion test; no room or portal propagation (decided).
- One awareness level per (NPC, target), fast up, slow down through steps. Perception is Authority-only.

## 2. Knowledge and memory

**Findings**

- Halo 2 knowledge is a flat list of props (potential targets only), each with perceived position and path location, so belief can differ from truth. Per-target memory (search failures, path failures) lives on the prop and is kept small. [V] Isla
- Thief awareness links store time, location and line of sight. Peers share them with limited cascade. [V] Leonard
- Crytek decays tracks by release time and a distance multiplier (0 at 50 m). A "pulse" boost keeps the current target best. [V] Welsh
- Carlisle's knowledge system began as a get/set blackboard and failed because each new knowledge type needed code. [V] Carlisle

**Recommendation**

- One **Belief** per (NPC, observed entity): last position and velocity, time, awareness level, confidence 0..1, a few flags ("searched here", "path failed"). Fixed size, pooled per NPC, capped at 8 to 16.
- Confidence decays on the NPC's Tick; low Beliefs drop. Search goes to the last known position, then a predicted area.
- Target choice scores Beliefs (per-source peak, distance, stickiness) as a **Consideration** input.
- Squads share Beliefs by an event with range and delay. Inferred.
- Beliefs are not saved (default, see Decided).

## 3. State shared between systems

**Findings**

- Halo 2 had no blackboard: knowledge lived in props and a few named variables. [V] Isla. Carlisle's get/set blackboard did not scale (section 2). [V] Carlisle

**Recommendation**

- No string-keyed blackboard. The NPC's typed components are the state: `Beliefs`, `Needs`, `CurrentOption`, `Schedule`, `Claim`. One owner system, no reflection.
- Shared state (squad, alert level, attack budget) is a few typed resources, one writer each.
- Data conditions use the closed typed set with all/any/not (decided).
- No change notification. Scoring re-runs on a cadence; immediate reactions (damage, ally died) use a queued event.

## 4. Running an Option

**Findings**

- Halo 2 uses a prioritised list where higher siblings interrupt a running child. Relevance is binary because it is easier to reason about. Dithering is to be avoided at all costs. [V] Isla
- Creation Kit "Must Complete" packages survive schedule changes; Bethesda runs the top of a per-NPC package stack. [M] CK wiki
- Unreal: claim a slot, move, use, release; the agent must release, and a state change invalidates claims. A higher-priority claim can take a lower one unless the slot is in use. [M] Unreal Smart Objects

**Recommendation**

- Selection picks an **Option**; a small code-first state machine runs it (decided). Lifecycle: `Enter`, `Tick` (Running, Succeeded, Failed), `Exit(reason)` with Completed, Interrupted or Failed. Safe to abort at any Tick. No `async`.
- Dual-utility selection (decided): each Option has a rank (Survive > React > Obey Schedule > Idle) and a weight. Only the top rank competes; weights decide within it.
- Against dithering: a minimum run time, an interruptibility level and a current-Option bonus. Inferred.
- No GOAP or HTN planner in M7 (default, see Decided). Keep an Option-queue or partial-plan shape so one can be added.
- Move Options own an async path request, polled each Tick; "no path" is Failed, with back-off.
- An Option requests a **Montage** and waits for a notify on the owner thread, with a timeout. Hits and Stim emission fire from notifies. A failed Option puts a cooldown on its (Option, target) pair and shows in the **Debug View**.
- The Authority runs Options. Companions that take orders are Authority-run, not client-predicted (decided).

## 5. Smart Objects

**Findings**

- The Sims Medieval: Options target an object type, not an instance. An NPC owns objects by type (its bed, its forge), so one "go to bed" works for all; with none owned, use the nearest or fail. [V] Graham
- When individuals pick their own cover, one takes the point another needed. Squad assignment fixes that but couples behaviours. [V] Jack

**Recommendation**

- A **Smart Object** is an ECS entity with affordances: kind, **Slots** (local-frame transform), use duration, animation id, Need effects. The advertisement is data the scorer reads.
- Slot states: Free, Claimed, Occupied. A claim has a lease so a dead NPC cannot hold a chair. Release on every exit path, including Interrupted. Inferred.
- Resolve claims on the Authority in one system per Tick in stable order (rank, then entity id); the loser gets Failed and picks another Option.
- Ownership by type is the village default; unowned objects are open to all. A destroyed object invalidates its claims.
- A **Seat** on a **Mount** or **Vehicle** is a Slot, so NPC riders share the claim path (decided).

## 6. Schedules, routines, needs

**Findings**

- A Schedule is a black box from time to choice: time blocks, each a small strategy (single Option, weighted random, full scoring). The core AI must override it (attacked baker fights or flees, then resumes). Fixed times send everyone off at once: add a Gaussian offset. Hash string ids. [V] Graham
- Reusing the deep combat AI for background NPCs is a mistake; a cheap system gives 20 to 30 NPCs instead of 4 or 5. [V] Graham
- Alibi generation: do not simulate off-screen NPCs. Generate what is visible, and the backstory only when needed; it must match what full simulation would have produced, or the player can detect the cheat. [V] Sunshine-Hill

**Recommendation**

- **Schedule** is the first layer (decided): time blocks from the Rails calendar give an intent (sleep, work, eat). Option selection scores within it and handles reactions and Needs.
- Schedules are soft (a strong weight). Blocks marked "must" (shop hours, guard shift) become a rank only threats beat (decided), with a timeout.
- Hashed ids, templates, a per-NPC Gaussian switch offset. After an interruption, re-evaluate, do not resume.
- Off-screen is a cheap abstract simulation (decided). Near: full. Mid: Schedule position along a route, no steering. Far: position derived from time and Schedule on demand, and placed there on entering the near tier.
- Named and quest NPCs always persist. Background NPCs are rebuilt from **Recipe** + **Seed** + Schedule; only deltas (deaths, moves, key flags) are saved (decided).
- Schedule position and off-screen placement are pure functions in restricted arithmetic, as for **Generators** (decided). Live decisions promise same-binary reproducibility only.
- The Authority owns Schedules; clients see NPCs in their **Interest** area.

## 7. Squads and tactical positions

**Findings**

- Environment queries: generate candidates, filter, score with weighted tests. Bulletstorm's was asynchronous and time-sliced. [V] Zielinski
- Cheap candidates first, expensive tests such as occlusion last, async raycasts. [V] Jack
- Dawe ("Belgian AI"): a grid around the target has grid capacity and attack capacity; creatures and attacks carry weights. A central stage manager assigns Slots, locks one during an attack and takes it back afterwards so attackers rotate. Raising capacities scales difficulty. [V] Dawe

**Recommendation**

- Squad coordination is the optional top layer (decided). A **Stage Manager** on the Authority uses Dawe's weighted capacities with one shared attack budget per fight, scaled by player count (decided). Lock a Slot during an attack, then rotate.
- Position queries (flank, cover, ring) are a small code-first API: generator, filters, scored tests, run on a worker with an immutable snapshot, results via queue, like `Paths`. Start with a ring generator and a few tests, in the **Surface Chunk** local frame. Inferred.
- Squad assignment only for scarce things (attack Slots, cover). Defer influence maps.

## 8. Animals, creatures, Mounts

**Findings**

- Boids: separation, alignment, cohesion over a distance-and-angle neighbourhood. Naive cost is O(n squared); a spatial structure brings it near O(n). [V] Reynolds
- KCD: only two NPCs owned horses, yet horse pathfinding and riding had to be built. [M] GamesRadar KCD

**Recommendation**

- Herds and flocks: boids on a spatial hash per Surface Chunk, no per-agent decision. One herd mode (graze, move, flee) chosen by a cheap score; flee triggers from Stims.
- A ridden Mount takes movement intent from its rider (player input or an NPC rider's move Option); an unridden Mount runs the creature layer. Navmesh needs an `AgentProfile` per Mount size.
- Far animals are rebuilt from Recipe and a time-seeded position.

## Gotchas

- A friendly bumping a barrel must not alarm allies: carry the causer's id on Stims. [V] Welsh
- Awareness must fall in steps, or combat snaps to idle in one **Frame**. [V] Leonard
- Alibi: entry rate must match initial population, or an area starts empty and fills. [V] Sunshine-Hill
- Release Smart Object claims on every exit path; "must" blocks can trap NPCs, so add a timeout. [M] Unreal Smart Objects, CK wiki

## Decided

1. Layered core, each layer usable alone: Schedule, dual-utility Option selection (rank + weight), small code-first state machines, optional squad and Stage Manager coordination.
2. Authoring: structure and blocks in C#. Designers compose a closed set of typed blocks in diffable text data (stable ids, schema versions, source-generated registry, validated at load and in CI), edited live in the in-game **Editor** (list, inspector, curve editor, Schedule strip, "why" panel). A graph view of the execution layer is planned for M7/M8, a view over the text format, never the source of truth.
3. Conditions: closed typed set plus all/any/not and comparisons. New ones are a small C# change. No expression language.
4. Off-screen: cheap abstract simulation; named NPCs persist, background NPCs are rebuilt, deltas saved.
5. Schedules are soft with hard "must" slots that only threats beat.
6. Co-op: one shared attack budget per fight, scaled by player count, via a Stage Manager.
7. Schedules and off-screen placement are pure restricted arithmetic; live decisions promise same-binary reproducibility only.
8. Senses: light-aware sight (coarse Authority light factor); hearing by distance plus a cheap occlusion test.
9. M7 scope: townsfolk routines, combat enemies, animals and creatures, companions (Authority-run, not client-predicted), NPC riders on Mounts and Vehicles.
10. Defaults the maintainer may overrule: no GOAP or HTN in M7; "why" view in Editor and dev builds, traces opt-in; Beliefs not saved, only a settlement alert level.

## Still open

1. **Animation completion contract.** Wait on animation notifies (more correct) or run on a timer with animation as decoration (more robust under load and over the network)? Section 4 assumes notify plus timeout.
2. **Replication of NPC state.** Replicate the Option id plus parameters and let clients animate, or replicate pose-level state? This sets how much determinism the Option layer needs for **Replication**.

## Sources

- Leonard, Thief sensory system: https://www.gamedeveloper.com/programming/building-an-ai-sensory-system-examining-the-design-of-i-thief-the-dark-project-i-
- Isla, Halo 2 AI (GDC 2005): https://www.gamedeveloper.com/programming/gdc-2005-proceeding-handling-complexity-in-the-i-halo-2-i-ai
- Welsh, Crytek Target Tracks, ch. 31: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter31_Crytek's_Target_Tracks_Perception_System.pdf
- Carlisle, Knowledge, ch. 34: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter34_A_Simple_and_Robust_Knowledge_Representation_System.pdf
- Zielinski, Environment queries, ch. 33: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter33_Asking_the_Environment_Smart_Questions.pdf
- Graham, Background Characters, ch. 36: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter36_Breathing_Life_into_Your_Background_Characters.pdf
- Sunshine-Hill, Alibi Generation, ch. 37: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter37_Alibi_Generation_Fooling_All_the_Players_All_the_Time.pdf
- Dawe, Kung-Fu Circle, ch. 28: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter28_Beyond_the_Kung-Fu_Circle_A_Flexible_System_for_Managing_NPC_Attacks.pdf
- Jack, Tactical Position Selection, ch. 26: http://www.gameaipro.com/GameAIPro/GameAIPro_Chapter26_Tactical_Position_Selection.pdf
- Unreal AI Perception: https://dev.epicgames.com/documentation/en-us/unreal-engine/ai-perception-in-unreal-engine
- Reynolds, Boids: https://www.red3d.com/cwr/boids/
- [M] Unreal Smart Objects: https://dev.epicgames.com/documentation/en-us/unreal-engine/smart-objects-in-unreal-engine---overview
- [M] CK wiki: https://ck.uesp.net/wiki/Package_Flags , https://ck.uesp.net/wiki/Package_Stack , https://ck.uesp.net/wiki/Sandbox_(Procedure)
- [M] GamesRadar KCD: https://www.gamesradar.com/games/rpg/kingdom-come-deliverance-had-to-add-complex-pathfinding-for-just-2-npcs-that-owned-horses-if-you-want-to-do-this-feature-you-have-to-support-it/
