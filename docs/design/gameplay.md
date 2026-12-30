# Gameplay systems

Status: steering and herds built ([herds.md](herds.md), M4 slice B6); the rest designed · Packages: `CaelithasEngine.Gameplay` (headless; depends on Physics, Networking, AI and Procedural; hosts the LLM Dialogue writer adapter over AI)

The systems most games need, so a game does not rewrite them: pathfinding over any **Surface**, **Dialogue**, **Stats**, interaction, inventory, NPC behaviour, saves, quests and a calendar driven by **Rails** time. All of it runs on the **Authority** and replicates only what each player needs ([networking.md](networking.md)). Everything is testable headless.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Navmesh | Own tile navmesh built from collision data with a Recast-like pipeline. Evaluate DotRecast (C# port, licence zlib [M], to verify) in a spike; adopt only if it is AOT-clean and allocation-free in queries | Surfaces are spherical and chunked, so tiles must align to Surface Chunks. A port may not fit that or our memory rules |
| Heightmap terrain | Cheaper grid/tile graph straight from the height field, no voxelisation | Most terrain is walkable slopes, and it builds in microseconds per tile |
| Search | A* on the tile graph, hierarchical (tile portals first, detail path on demand) | Paths across many Surface Chunks stay cheap |
| Scheduling | Dedicated `Paths` scheduler (also builds navmesh tiles), budget per tick, one search in flight per agent | Generation must never starve pathfinding ([threading.md](threading.md)) |
| NPC decisions | Utility AI, not behaviour trees | Scores are data, easy to debug and tune, and blend well when many needs compete |
| Dialogue | Graph of nodes with conditions and effects; stable line ids; Authority holds conversation state | Written graph is the truth and the fallback for generated lines |
| Saves | Deltas only on top of regenerated content, in our own versioned files with an atomic write | Recipes and seeds rebuild everything generated ([ADR 0006](../adr/0006-pure-deterministic-generators.md)). SQLite adds a native dependency for little gain |
| Quests | Small optional module over flags and Stats | Most games need a few objectives, not a quest engine |
| Time | Calendar derived from Universe Time (the same time that drives Rails), never a second clock | One clock, no drift |

## Goals and non-goals

- Goals: deterministic rules on the Authority; no per-tick allocation; every system has a Debug View; a game uses a system with a few lines.
- Non-goals: a visual scripting tool, a full quest editor, procedural story generation, voxel/destructible navigation (later, behind the same seam).

## Design

### Pathfinding

- **Navmesh tiles per Surface Chunk.** A tile is built on the `Paths` scheduler (so generation can never starve pathfinding) from the Chunk's collision data (walkable slope, step height, agent radius and height from an `AgentProfile`). Tiles carry portals to neighbours. Tiles are keyed by node id plus the collision hash, so identical terrain reuses a tile from the **Asset Cache**.
- **Spherical bodies.** Each tile works in its Surface Chunk's local frame, where gravity is "down", so no tile needs global coordinates. A path across Chunks is a list of tile ids and portal points, converted to local points as the agent moves.
- **Flying and swimming** use coarse volumes (sparse voxel grid around the agent, A* over free cells). Later; the `INavigation` interface already takes an `AgentProfile` so nothing changes for callers.
- **Dynamic obstacles** (doors, buildings, felled trees) cut holes in tiles with a bounded rebuild: at most 2 tile rebuilds per tick on `Paths`, nearest players first. Agents re-path when their path touches a changed tile.
- **Budgets.** `Paths` scheduler default: 8 searches and 4000 node expansions per tick for the whole Authority. A search that hits its cap returns the best partial path and flags it. One request in flight per agent; a new request replaces the old one.
- **Synchronous mode** for tests: `PathQueue.RunSync` runs the same code on the calling thread, with no timing dependence.
- **Steering over open ground** without a path is built: `Steering`, and `Herd` for what keeps together ([herds.md](herds.md)). A path will be the way it wants.
- **Crowd steering.** Local avoidance (reciprocal velocity obstacles) for agents within 12 m of a player, simple separation beyond. Agents only steer; physics moves them.

### Dialogue

- A `DialogueGraph` is a set of nodes: line, choice, branch and effect. Conditions read **Stats**, flags and inventory. Effects change Stats and flags, give items and start quests.
- Every line has a stable id (`npc.smith.greeting.01`). Localisation tables and recorded **Speech** key on it. Renaming an id is a breaking change a test catches.
- **State lives on the Authority.** The client sends a choice index only; the Authority checks it against the choices it offered. The client receives the line id and text for that player alone. Conversations are private per player, so two players can talk to one NPC at once.
- **Writer seam.** `IDialogueWriter` turns a node and context into line text. The default returns the written text. An optional LLM writer (an adapter in Gameplay over the AI package, [generative-ai.md](generative-ai.md)) asks a model; its output is validated, and the written graph is the fallback on any failure. Generated text is saved with the conversation and never regenerated.

### Stats

- A `StatDefinition` names a Stat, its range, rounding and replication class. **Modifiers** carry a source, an amount, an operation (add, multiply) and a duration in ticks. Removing a source removes its modifiers.
- Derived Stats are pure functions of other Stats, recomputed only when an input changes. Formulas use restricted deterministic arithmetic ([ADR 0006](../adr/0006-pure-deterministic-generators.md)), so client prediction matches the Authority.
- Threshold events (health below 25%) fire on the tick of the change, once per crossing, with hysteresis.
- **Replication:** the owner gets all Stats; others get coarse values (8 bits, 256 steps) and only the Stats marked public.

### Interaction and inventory

- An `Interactable` offers verbs (use, pick up, talk). The client shows a prompt with the **Glyph** of the bound **Action**. The client sends "use X"; the Authority checks range and line of sight.
- Inventory: `Container` with slots, stack sizes and weight limit. Items are definitions plus a stack count and optional state. Moves are Authority commands; the owner sees the full container, others see nothing unless it is a world container they have opened.

### NPC behaviour

- **Utility AI.** Each action scores 0 to 1 from curves over Stats and perception; the best score above a threshold runs, with a commitment bonus so agents do not flicker. Reasons: scores can be printed per decision, tuned in data, and tested as pure functions.
- Runs on the Authority. Budget: NPCs near players think at 5 Hz, far ones at 1 Hz, 0.3 ms per tick total by default; excess NPCs skip a round and are counted.
- Debug View shows scores, chosen action and path.

### Saves

- A save holds the Universe Seed, the engine and game versions, Universe Time, and **deltas**: changed entities, Stats, inventories, Dialogue and quest state, destroyed or placed objects per Surface Chunk. Generated content is rebuilt from **Recipes** and seeds.
- Storage: own versioned files, one per Zone or Chunk group, with an index, written to a temp file then renamed. Corrupt files are skipped and counted; a backup of the previous save is kept.
- Migration: each file has a version and a chain of pure upgrade steps; a golden test per version pins that old saves load.
- Saves are written by the Authority from a tick-consistent snapshot, off the tick thread.

### Quests and objectives

A small optional module: a quest is a graph of objectives (flag set, item held, Stat reached, place visited) with rewards as effects. Proposals from an LLM must pass the same validation as written quests. Anything bigger is a non-goal.

### Time of day and calendar

`Calendar` converts Universe Time to day, season and hour for a chosen body (day length from its rotation, year from its Rails). Events fire at sunrise and so on. Pure function of time, so nothing is replicated.

## API sketch

```csharp
// Pathfinding: tick-safe request and handle, polled on later ticks
PathHandle path = game.Paths.Request(npc, goal, AgentProfile.Humanoid);   // PathQueue, replaces npc's old request
if (path.IsReady) npc.Follow(path.Value);
// Tools and tests at the edges may instead `await game.Paths.FindAsync(...)` or use PathQueue.RunSync.

// Dialogue
var graph = Dialogue.Load("smith");                 // stable line ids
game.Interact.OnTalk(smith, player => game.Dialogue.Start(graph, player, writer: DialogueWriters.Llm.Optional));

// Stats and items
player.Stats.Add(Stat.Health, new Modifier(source: potion, +25, ticks: 300));
player.Stats.OnBelow(Stat.Health, 0.25f, p => p.Say("hurt"));
player.Inventory.TryAdd(Items.Bread, count: 3);

// Saves
game.Saves.Write("slot1");                          // deltas only
```

## Gotchas we design around

- A path request per agent per tick floods the scheduler: one in flight per agent, global caps, partial paths on cap.
- Tiles built from half-generated Chunks: build only when the Chunk's collision is final, and rebuild when its hash changes.
- Float error far from the origin: tiles use Chunk-local coordinates.
- Clients cheating by sending text: choices are indices checked against the offered list.
- Generated lines changing on reload: text is stored in the save.
- A save breaking after an update: version chain plus golden old-save tests.
- A calendar drifting from the sky: one Universe Time for both.

## Debug Views and tests

- Debug Views: navmesh tiles and portals, active paths and node counts, crowd avoidance, utility scores, Dialogue state per player, Stats and Modifiers per entity, save sizes and write time.
- Tests: A* optimality on fixed tiles; synchronous path mode; budget caps counted; Dialogue graphs validate (no dead ends, unique ids); Stat formulas golden; save round-trip and migration from every old version; allocation tests for path queue, Stats and behaviour tick; `Bench` scenario with 2000 NPCs.

## Open questions

- Does DotRecast meet AOT, allocation and spherical-tile needs, or do we port only its voxel and region steps? Spike on one Surface Chunk.
- How many tile rebuilds per tick fit in the tick budget on a mid-range CPU?
- Is RVO avoidance worth it versus separation only at the NPC counts the sample game uses?
- Do saves per Chunk group stay under about 1 MB for a long-played world?

## Sources

- [audio-ai-tools.md](../research/audio-ai-tools.md) section 2 (determinism and generated text in saves)
- [ADR 0004](../adr/0004-single-player-is-an-in-process-authority.md), [ADR 0006](../adr/0006-pure-deterministic-generators.md), [ADR 0012](../adr/0012-generative-ai-over-plain-http.md)
- [generative-ai.md](generative-ai.md), [networking.md](networking.md), [universe.md](universe.md)
- Recast Navigation: https://github.com/recastnavigation/recastnavigation; DotRecast: https://github.com/ikpil/DotRecast
