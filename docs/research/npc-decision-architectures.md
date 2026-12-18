# NPC decision architectures research (CaelithasEngine)

Date: 2026-12-18. Part of the NPC behaviour research; overview, decisions and the recommended stack: [npc-behaviour.md](npc-behaviour.md).

Legend: [V] checked against the linked page this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

Scope: decision architectures only (not perception, pathfinding or animation). Context: `docs/design/gameplay.md` (5 Hz near, 1 Hz far, 0.3 ms per Tick). A scored choice is an **Option**, its parts are **Considerations**, the curve on one is a **Response Curve**. Sources are cited by short name; full URLs are in Sources.

## 1. State machines and option stacks

**Findings**

- An FSM has one active state, conditions on transitions and enter/update/exit hooks. Transitions grow roughly with the square of the states, so cost scales badly. [V] Dawe ch. 4; Dill ch. 5.
- Flat FSMs reuse badly: a watchman who answers a phone needs one Conversation state per patrol state. A hierarchical FSM nests machines; a history state resumes the last active child. [V] Dawe.
- Option stacks: push a high-priority Option, suspend the one below, pop to resume. A lasting decision (flee) drops the old Option's inertia and may add a cooldown; a temporary reaction (reload) returns with inertia kept. [V] Dill ch. 5.
- F.E.A.R. cut its FSM to three states (Goto, Animate, UseSmartObject) and moved decisions into a planner. A tiny FSM is a good actuation layer. [V] Orkin.

**Recommendation**

- Small code-first state machines (or an Option stack) run the chosen Option and handle reactive interrupts (hit reaction, mount/dismount, flee, talk). Few, long-lived states (inferred). Never a flat FSM as the top-level brain. Keep history as an explicit field.

## 2. Behaviour trees

**Findings**

- Halo 2 (Isla): a DAG of about 50 behaviours; children compete on binary relevancy tests, usually a prioritised list that higher priorities can pre-empt. Isla prefers binary tests to floats, hard to tune past about 20 options. [V] Isla.
- Second-generation BTs split shared node data from per-agent state; many games tick a tree every other frame or less. A Parallel node needs explicit success and failure policies. [V] Champandard, Dunstan.
- Unreal Observer Aborts has four modes (None, Self, Lower Priority, Both). [V] Epic decorators.
- Event-driven BTs register more monitors the deeper the running node is, and switching to a lower-priority branch is hard. To reach one, designers add exclusion conditions to every higher branch ("precondition bleed"); the global-flag workaround makes a hidden FSM. [V] Anguelov.
- Anguelov: decisions are cyclic, a BT is acyclic and executes a plan already chosen. so use it for actuation only. [V] Anguelov.
- Francis: build no condition language before you know the domain (ours is closed, Decided 3). [V] Francis.
- A stateless tree has no memory: a fleeing citizen stops once clear, and a higher priority walks him back in. [V] Dawe.

**Recommendation**

- The criticism targets the BT as decider, matching "utility, not BTs". A step sequence (walk to bench, sit, wait, stand) is a small state machine over a fixed-size per-NPC struct (inferred). No BT executor or BT editor. Priority comes from rank (section 4), not branch order.

## 3. Decision trees

**Findings**

- A decision tree is stateless and re-evaluated from the root, so it can switch on any Tick. A BT keeps state and switches only when the running branch ends or an abort fires. [V] Anguelov.

**Recommendation**

- Plain `switch` or table code for coarse classes (alert level, day phase).

## 4. Utility AI

**Findings**

- Score every Option from the situation at runtime, then choose among the best. [V] Dill GAP2.
- Graham: normalise to 0..1, then map through a curve (linear, quadratic, logistic, piecewise). [V] Graham.
- Lewis (Guild Wars 2): an Option has Considerations; each input is normalised between bookends, run through a Response Curve, and the results multiply. A zero vetoes and stops evaluation, so cheap Considerations go first. "Not busy" and "not immobilised" are ordinary Considerations, not hard-coded. [V] Lewis.
- Multiplying penalises Options with more Considerations: four at 0.9 give about 0.66 and lose to one at 0.7. Mark's compensation factor restores part of each shortfall; a geometric mean removes the bias. [M] considerate repo.
- GAIA (Dill): weight = (sum of addends) * (product of multipliers), rank = max of ranks, weight 0 vetoes. [V] Dill GAP3.
- Pure max is "robotic"; pure weighted random can pick something stupid. Fix: weighted random among the top N or within a percent of the best. [V] Graham.
- Dual utility (Zoo Tycoon 2): each Option has a rank and a weight. Drop weight 0, keep the highest rank, drop weights far below the best, pick by weighted random. Most needs were rank 0; scripted shows ranked 98 to 102, set by a small FSM; dying was rank 1,000,000. [V] Dill GAP2.
- Objects advertise what they offer and carry the instructions, which made Zoo Tycoon 2 expansions content-only. [V] Dill ch. 5.
- Targets: GAIA picks the target in a separate step and vetoes the Option if none is found; F.E.A.R. selects target and weapon outside the planner. [V] Dill GAP3; Orkin. Option x target scoring grows multiplicatively; answers: early-out, target first, nearby advertised objects. [inferred]
- Inertia: a bonus for the current Option, a cooldown, or no new decision until it ends (Sims Medieval). Lewis: these only move where oscillation happens; add a Consideration that separates the scores. GAIA's ExecutionHistory Consideration covers cooldown, hysteresis and repeat penalty. [V] Graham; Lewis; Dill GAP3.

**Recommendation**

- Dual-utility Option selection (rank + weight) is the selector. Rank gives "threat beats chores" and "must-do block beats idle" without tuning floats against each other (inferred).
- Inputs normalised between bookends; Response Curves from a preset palette stored as data (piecewise-linear table as the general form); multiply with compensation or a geometric mean; any Consideration can veto. Considerations are typed blocks (Decided 2, 3).
- Pick among the top N within a percentage of the best, from a seeded per-NPC stream: same-binary reproducible, as Decided 7 promises.
- Targets: a cheap first pass (nearest K), then score each Option for at most K targets.
- Commitment is a Consideration (ExecutionHistory style). The "why" panel shows rank, weight and Consideration scores per Option.

## 5. GOAP

**Findings**

- Orkin: steps have preconditions and effects, goals are chosen by priority, A* finds the cheapest sequence over world states. Unlike STRIPS: a cost per step, a fixed-size array of world-state values, procedural preconditions. A step drives the small FSM. [V] Orkin.
- Benefits: new behaviours added without editing others, and re-planning with knowledge of failure (a blocked door is recorded, then kicked). Limits: one weapon and one target; Orkin suggests HTN for squads. [V] Orkin.
- Just Cause 2 and Deus Ex: Human Revolution used GOAP; directorial control is lost (a plan can skip a set piece). [V] Dawe.
- High Moon moved from GOAP to HTN; Humphreys says HTN was considerably faster because it needs no heuristic or sorting. [V] Humphreys.

**Recommendation**

- No GOAP or HTN planner in M7 (Decided 9). Keep a step-queue and partial-plan shape so one can be added. Revisit if a creature needs multi-step problem solving a Smart Object cannot express (inferred).

## 6. HTN planning

**Findings**

- Humphreys: primitive tasks have conditions, an operator and effects; compound tasks have ordered methods. The planner decomposes depth-first on a copy of the world state and backtracks by restoring it. The plan runner re-checks remaining conditions each Tick and forces a re-plan on failure. Re-plan on no plan, plan done or failed, or a sensor change. [V] Humphreys.
- Horizon Zero Dawn slides show HTN methods tried in order with declarative preconditions and a backtracking solver [V]; a utility link from the group agent is [M]. Guerrilla HZD.
- Fluid HTN: small C# MIT library with partial planning. [V] Fluid HTN. Not checked: AOT safety; the default factory allocates.

**Recommendation**

- HTN is the best-documented planner for designer-authored multi-step behaviour if one is added later. A small own planner with preallocated stacks; Fluid HTN needs an AOT and allocation audit first (inferred).
- Copy two ideas now: plan only the next step (e.g. "navigate", not "navigate then melee") and re-check the running step's conditions each Tick.

## 7. Hybrids and layering

**Findings**

- Dill: a top-level reasoner chooses between "daily schedule", "talk to the player" and "combat", each Option holding its own reasoner. Cost drops from n squared to a sum of smaller squares (625 to 125 in his example). [V] Dill ch. 5.
- Red Dead Redemption: the town has hundreds of hotspots, each with who may use it, valid hours and the behaviour to run; some coordinate several actors (four at poker). The closest match for villagers with routines. [V] Dill ch. 5.
- Radiant AI (Bethesda): an NPC owns packages (type, location, time window, priority); the highest eligible runs; far cells simulate coarsely. Per a blogger. [M] Radiant blog.
- F.E.A.R. squads: a coordinator sends orders, at most one squad behaviour per squad; the AI's own goals decide whether to obey. [V] Orkin.

**Recommendation (layered core, each layer usable alone; inferred)**

1. **Schedule** (slow). Time-of-day blocks map to an intent and a **Slot** on a **Smart Object**. It raises the weight of "work at forge" or "eat at tavern" (soft), or the rank for blocks marked "must" (shop hours, guard shift). Driven by Rails time.
2. **Dual-utility Option selection** (1 to 5 Hz). Needs, schedule pressure, threat, social. Smart Objects advertise what they offer, so candidates are nearby objects.
3. **State machines** (per Tick) run the chosen Option: walk to Slot, sit, work, flee, attack, mount. Interrupts push and pop.
4. **Stage Manager** (optional). Hands out the shared attack budget and sends orders that become high-rank Options.

## Gotchas

1. Define HFSM history, and keep lasting decisions (flee) apart from temporary interrupts (reload) in inertia rules, or NPCs flip-flop or resume the wrong task. Dawe; Dill ch. 5.
2. BT cost and structure: monitors grow with depth, exclusion conditions bleed, global flags make a hidden FSM. Anguelov.
3. A wrong Unreal Observer Aborts mode can cut off a running branch or never re-enter one (inferred); Parallel nodes need exact policies. Epic; Champandard.
4. GOAP's fixed world state allows one weapon or target, and plans can skip set pieces. Orkin; Dawe.
5. HTN needs the whole domain hand-written, and plans go stale: plan one step, re-check each Tick. Humphreys.
6. Multi-actor Smart Objects need a coordination mechanism and a rule for when a participant leaves. Dill ch. 5.

## Decided

Maintainer decisions, 2026-12-18, relevant to this part.

1. Layered core, each layer usable alone: Schedule, dual-utility Option selection (rank + weight), small code-first state machines, optional Stage Manager.
2. Behaviour structure and building blocks are C#. Designers compose a closed set of typed blocks in diffable text data (stable ids, schema versions, source-generated registry, validated at load and in CI), edited live in the in-game Editor (list/inspector, curve editor, schedule strip, "why" panel). A graph view of the execution layer is planned for M7/M8 as a view over the text format, never the source of truth.
3. Conditions are a closed set of typed conditions plus combinators (all/any/not, comparisons on typed inputs). Anything new is a small C# change. No expression language.
4. Off-screen is a cheap abstract simulation. Named and quest NPCs always persist; background NPCs are rebuilt from Recipe + Seed + Schedule, and only changes (deaths, moves, key flags) are saved as deltas.
5. Schedules are soft (a strong weight) with hard slots: blocks marked "must" become a rank only threats beat.
6. Co-op combat: one shared attack budget per fight, scaled by player count, assigned by a Stage Manager.
7. Determinism by layer: Schedules and off-screen placement are pure functions in restricted arithmetic (like Generators); live decisions promise only same-binary reproducibility for tests and traces.
8. M7 covers townsfolk routines, combat enemies, animals and creatures, companions that take orders (Authority-run, not client-predicted), and NPC riders on Mounts and Vehicles.
9. Defaults the maintainer may still overrule: no GOAP/HTN planner in M7 (keep a step-queue and partial-plan shape); "why" view in Editor and dev builds, traces opt-in; Beliefs not saved, only a settlement alert level.

## Still open

1. Squad tactics beyond the attack budget (flanking, suppression): M7 or later?
2. Hard cap on the near set with many co-op players, beyond the 0.3 ms budget.
3. Legibility: should Options emit Barks so the AI looks intentional (F.E.A.R. dialogue)?
4. Default combiner: compensation factor (source is [M]) or geometric mean.

## Sources

- Dawe et al., Behavior Selection Algorithms, Game AI Pro (GAP) 1 ch. 4: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter04_Behavior_Selection_Algorithms.pdf
- Dill, Structural Architecture, GAP1 ch. 5: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter05_Structural_Architecture_Common_Tricks_of_the_Trade.pdf
- Champandard, Dunstan, BT Starter Kit, GAP1 ch. 6: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter06_The_Behavior_Tree_Starter_Kit.pdf
- Graham, Utility Theory, GAP1 ch. 9: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter09_An_Introduction_to_Utility_Theory.pdf
- Humphreys, HTN Planners, GAP1 ch. 12: https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter12_Exploring_HTN_Planners_through_Example.pdf
- Dill GAP2 (Dual-Utility Reasoning, ch. 3): https://www.gameaipro.com/GameAIPro2/GameAIPro2_Chapter03_Dual-Utility_Reasoning.pdf
- Dill GAP3 (Modular AI / GAIA, ch. 8): https://www.gameaipro.com/GameAIPro3/GameAIPro3_Chapter08_Modular_AI.pdf
- Francis, BT pitfalls, GAP3 ch. 9: https://www.gameaipro.com/GameAIPro3/GameAIPro3_Chapter09_Overcoming_Pitfalls_in_Behavior_Tree_Design.pdf
- Lewis, Utility Considerations, GAP3 ch. 13: https://www.gameaipro.com/GameAIPro3/GameAIPro3_Chapter13_Choosing_Effective_Utility-Based_Considerations.pdf
- Anguelov, Breaking the Cycle of Misuse: https://takinginitiative.net/wp-content/uploads/2020/01/behaviortrees_breaking-the-cycle-of-misuse.pdf
- Isla, Halo 2 AI (GDC 2005): https://www.gamedeveloper.com/programming/gdc-2005-proceeding-handling-complexity-in-the-i-halo-2-i-ai
- Orkin, F.E.A.R. (GDC 2006): https://pages.cs.wisc.edu/~dyer/cs540/handouts/gdc2006_orkin_jeff_fear.pdf
- Guerrilla HZD: https://www.guerrilla-games.com/media/News/Files/The-AI-of-Horizon-Zero-Dawn.pdf
- Epic decorators: https://dev.epicgames.com/documentation/en-us/unreal-engine/unreal-engine-behavior-tree-node-reference-decorators
- Fluid HTN (MIT): https://github.com/ptrefall/fluid-hierarchical-task-network
- [M] considerate repo, quoting Mark: https://github.com/pirchh/considerate
- [M] Radiant AI blog: https://blog.paavo.me/radiant-ai/
