# NPC AI engineering research: LOD, data layout, threading, Replication, determinism, debugging, testing, libraries (CaelithasEngine)

Date: 2026-12-18. Part of the NPC behaviour research; overview, decisions and the recommended stack: [npc-behaviour.md](npc-behaviour.md).

Legend: [V] checked against the linked page this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

Scope: Authority-side Option selection, 30 Hz Tick, 5 Hz near and 1 Hz far thinking, 0.3 ms per Tick, 2000-NPC Bench, Arch ECS, NativeAOT, no Hot Path allocation.

## 1. LOD and budgeting

**Findings**

- Hitman has two NPC tiers: crowd agents on a simple state machine, which can be "possessed" by a behaviour-tree AI when needed. Hitman 2016 has 300+ BT characters and 1,000+ crowd NPCs per level. [V] https://www.gamedeveloper.com/design/the-ai-of-hitman-2016-
- Mass has four LOD levels (High, Medium, Low, Off) with distances and entity caps, a continuous "significance" value, and per-client replication relevance. [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/overview-of-mass-gameplay-in-unreal-engine
- Sunshine-Hill's LOD Trader (Game AI Pro ch. 14) says distance thresholds must be set so near that cheap locomotion shows. It picks a detail level per feature per character, each with a cost and a "probability the player notices", under a CPU budget: 57 microseconds per frame for hundreds of characters, 48 bytes per entity. A blinded study preferred it to distance LOD; its criticality numbers were subjective. [V] http://www.gameaipro.com/GameAIPro/GameAIPro_Chapter14_Phenomenal_AI_Level-of-Detail_Control_with_the_LOD_Trader.pdf
- Zubek (Project Highrise, 1000 NPCs at 60 FPS) runs steps open loop: selection only when the step queue is empty; a failure flushes the queue and re-selects. He removed hidden per-NPC state (hunger, tiredness) because nobody could explain population behaviour. Rule: the more NPCs, the higher the abstraction. [V] http://www.gameaipro.com/GameAIPro3/GameAIPro3_Chapter34_1000_NPCs_at_60_FPS.pdf
- Graham's background system is a function from time to activity, so a complex component can be swapped for a simple one. Reusing combat AI for background NPCs is often a mistake. [V, first third read] http://www.gameaipro.com/GameAIPro/GameAIPro_Chapter36_Breathing_Life_into_Your_Background_Characters.pdf

**Recommendation**

- Think rate follows an integer **relevance tier**, not raw distance: Active (5 Hz), Far (1 Hz), Dormant (Schedule or event only), Virtual (no entity). Inputs: distance to nearest viewer, whether a viewer's Interest holds it, whether its Zone has a player, "recently seen" (inferred from Mass and the LOD Trader).
- Keep gameplay.md's counted-skip rule and add a starvation guarantee: oldest due first, with a maximum wait per tier, both counted in the Bench.
- A stable phase (`entityId % period`) makes 2000 NPCs at 5 Hz about 333 per Tick (inferred).
- Off-screen is a cheap abstract simulation (decision 4). Named and quest NPCs always persist. Background NPCs are Virtual: rebuilt from Recipe + Seed + Schedule when a viewer approaches, and only changes (deaths, moves, key flags) are saved as deltas.
- No LOD Trader solver in M7: a fixed cost per tier plus a per-Tick budget with oldest-first admission.

## 2. Data layout and Option selection

**Findings**

- Unreal StateTree mixes behaviour-tree selectors with state transitions; selection runs when a transition fires. Its page gives no memory layout or cost figures. [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/overview-of-state-tree-in-unreal-engine
- In Mass, a StateTree is per entity and woken by payload-free signals; the entity reads its data from fragments afterwards. [V] Mass page.
- Mark and Lewis's Infinite Axis Utility System maps each **Consideration** to 0..1 through a **Response Curve** and multiplies them with a compensation for their count, so a zero blocks the Option. [M] https://www.gdcvault.com/play/1012410/Improving-AI-Decision-Modeling-Through

**Recommendation**

- Per NPC, `unmanaged` Arch components without references: `Mind` (Option id, start and next-think Tick, tier, RNG state), `Needs`, `Belief` slots, `Intent`.
- Layers (decision 1): **Schedule** gives time-of-day intent; dual-utility selection ranks Options, then weights within the top rank; a small code-first state machine runs the chosen Option; a **Stage Manager** optionally coordinates a squad. Each works alone.
- Schedule blocks marked "must" (shop hours, guard shift) become a rank only threats beat; other blocks are a strong weight.
- Considerations are static struct arrays (curve kind, parameters, input id). One scoring pass writes fixed-size scores into a system-owned scratch buffer. SIMD only if the Bench shows the scalar loop is the cost.
- Commit on transition. An NPC keeps its Option until it is due to think, the Option ends, or a **Stim** (damaged, new threat) forces a re-think. A minimum commitment and a bonus for the current Option stop flicker (inferred).
- Sequences (go to door, open, walk through) are short step queues with failure flush and re-think. No planner in M7 (decision 10), but shape the queue as a partial plan so one can be added.

## 3. Threading

**Findings**

- Young's recorder must have "no impact on the outcome" and uses a fixed buffer; apply this to any observer. [V] http://www.gameaipro.com/GameAIPro3/GameAIPro3_Chapter06_Debugging_AI_with_Instant_In-Game_Scrubbing.pdf

**Recommendation**

- Decisions run on the Authority thread inside 0.3 ms. 333 NPCs per Tick at a few hundred nanoseconds each fits. No workers for scoring until measured.
- The `AI` latency class is for long, Tick-independent work: path queries and bulk off-screen Schedule advancement (inferred from threading.md). The owner copies a small immutable request; a worker returns a result through a queue; the owner applies it only if the entity exists and the request id matches.
- If scoring ever moves to workers: a read-only snapshot pass writes proposals, then a single-threaded apply pass (inferred).
- Workers never read live Arch components. State per class how late a result may be, and what happens past that.

## 4. Replication

**Findings**

- Mass Replication is one-way, server to client, with per-client LOD. [V] Mass page.
- Jakatdar (Game AI Pro 3 ch. 10): the client AI "does not make any decisions but merely follows the server". The server sends a few bits per agent (an 8-bit animation state index plus small row indices); the client looks poses up in tables it holds. Both sides pick the same variation from a Seed, because hits use the server pose. [V] http://www.gameaipro.com/GameAIPro3/GameAIPro3_Chapter10_A_Reactive_AI_Architecture_for_Networked_First-Person_Shooter_Games.pdf

**Recommendation**

- Replicate state, not decisions: position and velocity (already in the snapshot), an Option id with a few parameters (target id, phase counter), and a Seed or Tick for variation. Never Needs, scores or Beliefs.
- Interest decides which NPCs exist for a client. Virtual NPCs are not replicated; the Authority materialises one on entering Interest and sends full state once (inferred).
- Interpolate remote NPCs about 100 ms behind; no NPC prediction. Companions are Authority-run (decision 9). NPC riders replicate with their Mount or Vehicle; the Seat is state.
- Cosmetic client AI (birds, fish) is fine if the Authority never queries it. Seed it from (Zone, creature index, epoch) (inferred).

## 5. Determinism and randomness

**Findings**

- Skarupke's testing chapter asserts "wait until X, with timeout", not exact frames. [V, first half] http://www.gameaipro.com/GameAIProOnlineEdition2021/GameAIProOnlineEdition2021_Chapter01_Automated_AI_Testing_Simple_tests_will_save_you_time.pdf
- Cross-machine float determinism needs strict IEEE mode and a restricted operation set; debug and release builds may differ, and estimate intrinsics differ between Intel and AMD. [M] https://gafferongames.com/post/floating_point_determinism/

**Recommendation**

- Split by layer (decision 7). **Schedules** and off-screen placement are pure functions of Recipe, Seed and Schedule in ADR 0006's restricted arithmetic, with golden tests like a Generator. Live decisions promise only same-binary reproducibility for tests and traces. The design doc says so.
- Per-NPC RNG: SplitMix-style state in `Mind`, seeded from `hash(worldSeed, stable id)`; a shared RNG would let one skipped NPC change everyone's choices. Prefer pure draws `rand(seed, npcId, decisionTick, salt)` (inferred).
- A seeded decision trace of (Tick, NPC, chosen, scores) must be byte-identical across two runs of one binary.

## 6. Senses and debugging

**Findings**

- Young's recorder stores per-object packets and debug primitives each frame in a fixed buffer that drops the oldest frames, with rewind, step and object selection. It records the visible result, so it needs no determinism. [V] Young.
- Unreal's Visual Logger records per-Actor text, snapshots and shapes into a timeline you scrub later, which helps with rare bugs. FFXV logging uses typed chunks sharing a context id, double-buffered, with no gameplay impact as the aim. [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/visual-logger-in-unreal-engine ; http://www.gameaipro.com/GameAIPro3/GameAIPro3_Chapter03_Logging_Visualization_in_FINAL_FANTASY_XV.pdf

**Recommendation**

- Senses (decision 8): light-aware sight (cones, budgeted line-of-sight raycasts, a coarse light factor from sun and moon via Rails time plus registered light sources); hearing by distance plus one cheap occlusion test. Raycasts count against the per-Tick budget.
- "Why" is first-class output. Each decision fills a fixed-size `DecisionRecord` (Tick, entity, tier, chosen and runner-up Option, per-Option scores, raw inputs) in a preallocated ring buffer; off costs one branch.
- Decision 10: the "why" panel lives in the Editor and dev builds; traces are opt-in. The Debug View reads the same buffer, so live view and saved trace match. Add freeze-and-step and a per-entity filter. Traces use a source-generated stable format, so one loads in a test.
- Always-on counters: NPCs per tier, thinks and skips per Tick, oldest wait per tier, AI time, stale results dropped, Options started per second per id (stuck is zero churn, flicker is huge).

## 7. Testing

**Findings**

- Skarupke: most AI bugs reproduce with two characters. Unit tests suit small utilities and should run well under 10 ms or be deleted. Scenario tests spawn a few characters and wait for a condition with a timeout and a failure message. Make hard-to-test code easier to test. [V, first half] Skarupke.

**Recommendation**

Behaviours at the package seam, with fake time and seeded RNG:

1. One theory per Response Curve family and condition combinator: score in [0,1], never NaN, zero blocks the Option.
2. Two-NPC scenarios with `Eventually.Until` on Ticks: hungry NPC eats within N Ticks; NPC flees when a threat appears; a "must" Schedule block loses only to a threat.
3. Budget: 2000 NPCs, fixed Seed, nobody waits past the tier maximum, skips reported. Count work units, not wall time.
4. A warmed Tick with 2000 NPCs allocates zero bytes.
5. Golden decision trace for a seeded 60-second scenario, and golden Schedule placement as for Generators.
6. A Scripted Run soak (hundreds of NPCs, simulated hours, headless): no NPC stuck in one Option, no NaN positions, plausible Option histogram (inferred).

## 8. Authoring

**Findings**

- Zubek's daily schedules are data (blocks and one-shots with probabilities). Graham wants background behaviour data-driven so designers do 90% of the work. [V] Zubek; Graham.

**Recommendation**

- Decision 2: structure and building blocks are C#. Designers compose a closed set of typed blocks in diffable text data with stable ids and schema versions, a source-generated registry, validated at load and in CI.
- Decision 3: a closed set of typed conditions plus combinators (all, any, not, comparisons on typed inputs). Anything new is a small C# change. No expression language, no string keys.
- Curves are a closed struct set (linear, logistic, step, inverse) evaluated by a switch.
- Loading compiles blocks to flat struct arrays; hot reload swaps them between Ticks. Code is not hot reloaded (inferred).
- The Editor gets a list and inspector, a curve editor, a Schedule strip and the "why" panel. A graph view of the execution layer is planned for M7/M8 as a view over the text format, never the source of truth.

## 9. Existing C#/.NET libraries

- Fluid HTN (MIT) [V]: default context allocates collections; design reading only. NPBehave, CrystalAI, ZorPastaman/UtilityAI, Xerios/ECS-AI (all MIT) [V]: Unity-based. Curvature (custom BSD-style, header read only) [V]: a curve editor, not a runtime. Arch (Apache-2.0) [V]: our ECS (ADR 0005). Licences from the GitHub API.
- No Arch-native utility AI library was found. [M]

**Recommendation**

- Write the small utility core ourselves. Copy no code; Curvature's licence is not plain permissive.

## Gotchas

- Distance-only LOD needs short thresholds where sight lines are long; criticality numbers need playtests. LOD Trader [V].
- Floats differ across builds and CPU vendors (JIT versus NativeAOT, inferred). Gaffer [M].
- Arch query order shifts with archetype moves, so same-Tick reads of live neighbour state are order-dependent; read the previous Tick's snapshot (inferred).

## Decided

Maintainer decisions of 2026-12-18 relevant here:

1. Layered core (Schedule, dual-utility Option selection, small code-first state machines, optional Stage Manager), each layer usable alone.
2. C# structure and blocks; typed text data for designers; live Editor; graph view later, as a view only.
3. Closed typed conditions plus combinators; no expression language.
4. Off-screen: cheap abstract simulation; named NPCs persist; background NPCs rebuilt from Recipe + Seed + Schedule; deltas saved.
5. Schedules are soft weights with hard "must" slots that only threats beat.
6. Co-op combat: one shared attack budget per fight, scaled by player count, assigned by a Stage Manager.
7. Schedules and placement are pure and cross-machine; live decisions are same-binary only.
8. Senses: light-aware sight, distance-plus-occlusion hearing, no portal propagation.
9. M7: townsfolk routines, combat enemies, animals, Authority-run companions, NPC riders on Mounts and Vehicles.
10. Defaults still open to overrule: no planner in M7; "why" view in Editor and dev builds, traces opt-in; Beliefs not saved, only a settlement alert level.

## Still open

1. How exact must a far Zone be on arrival? Schedules plus deltas give "plausible"; "exact" needs an event log.
2. Failure policy when the budget is exceeded for several Ticks: keep skipping, shed tiers (Far to Dormant), or warn the host? The starvation cap follows from it.
3. Does cosmetic client AI live in engine packages or the game?

## Sources

Primary: Game AI Pro chapters (LOD Trader, Graham, Zubek, Young, FFXV, Jakatdar, Skarupke), http://www.gameaipro.com/; Epic docs (Mass, StateTree, Visual Logger); Game Developer on Hitman; Fluid HTN repo. Secondary [M]: Mark and Dill, Fiedler.
