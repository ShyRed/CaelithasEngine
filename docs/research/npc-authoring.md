# NPC behaviour authoring research: programmers and designers (CaelithasEngine)

Date: 2026-12-18. Part of the NPC behaviour research; overview, decisions and the recommended stack: [npc-behaviour.md](npc-behaviour.md).

Legend: [V] checked against the linked page this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

## 1. Unreal Engine 5

**Findings**
- StateTree is a hierarchical state machine that mixes behaviour-tree selectors with states and transitions. Selection descends the tree checking Enter Conditions and activates a leaf plus its parents. Transitions fire on task completion, on tick, or via Next, and are evaluated leaf-upward. [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/overview-of-state-tree-in-unreal-engine
- Building blocks: Tasks (all tasks of an active state run concurrently), Conditions, and Evaluators (hold variables). Designers extend them in Blueprint through three base classes. [V] same page
- Property binding replaces a blackboard. Nodes bind inputs to tree parameters, context data, evaluators or earlier tasks' outputs, with scope rules. [V] same page
- The Schema decides which context data exists (an Actor schema gives the actor; a Smart Object schema gives the object plus the user). Programmers therefore constrain what each asset type can see. [V] same page
- C++ tasks derive from `FStateTreeTaskBase`. Flags such as `bShouldCallTick` and `bShouldAffectTransitions` let the programmer declare what the runtime must do. Nodes are structs, not UObjects, to keep the runtime cheap. [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Plugins/StateTreeModule/FStateTreeTaskBase
- Debugging: a `StateTreeDebug` trace channel records state changes and task, transition and condition execution. In UE 5.7 the editor mostly points to the Rewind Debugger; the older debugger is behind a setting. [M]
- Direction: third-party blogs say Epic now recommends StateTree for new AI work; behaviour trees are not deprecated. [M]
- One forum benchmark (400 NPCs, 5.7) measured StateTree at 16.6% CPU against 0.9% for a behaviour tree. Epic replied that it scales better at higher counts. Treat as anecdote. [M]

**Recommendation**
- Copy the division of labour, not the tool. Programmers write typed nodes with declared capabilities (needs tick? affects transitions?). A schema-like context type per asset kind (Option, Smart Object use, squad order) limits which inputs a designer can bind.
- Store property bindings as typed paths, such as a Consideration input of `Perception.NearestThreat.Distance`, validated at load.
- Do not copy the per-node cost model. An interpreted tree can cost 10x a tuned one (anecdote), so budget it as a Hot Path.

## 2. Unity Behavior package

**Findings**
- Unity Behavior (1.0.x, free) is a visual tool. Its graphs allow branches to merge back, so they are not strict trees. [V] https://docs.unity3d.com/Packages/com.unity.behavior@1.0/manual/index.html
- Custom nodes: a wizard generates a C# script deriving from Action, Modifier or Composite. Link fields become Blackboard variables, and you override OnStart/OnUpdate/OnEnd. [V] https://docs.unity3d.com/Packages/com.unity.behavior@1.0/manual/create-custom-node.html
- Serialization pain (practitioner thread): assets are rewritten on load even without edits, differ between machines, RIDs change unpredictably, UnityYAMLMerge cannot cope, and CI dirty-file checks fail. Unity called it a "first pass", reduced rewrites in 1.0.9/1.0.10, and added a version number to graphs in 1.0.13. [V] https://discussions.unity.com/t/unity-behavior-please-fix-serialization/1661108
- Renaming a node type or the root namespace breaks graphs, because `SerializeReference` lacks type migration. Recovery is a revert or a "Regenerate Graph" button. [M]

**Recommendation**
- Identity by C# type name is the failure mode. Use stable explicit ids per block type (section 8), a version field on every asset from day one, and a deterministic writer: no write if unchanged, sorted keys, no machine-dependent ids.

## 3. Godot

**Findings**
- LimboAI (Godot 4, C++): behaviour trees plus hierarchical state machines. Custom tasks extend BTAction/BTCondition/BTDecorator/BTComposite. BTSubtree gives reuse. The state machine is set up in code, with no GUI editor. It has a visual debugger and an in-game view node. MIT-style licence. [V] https://github.com/limbonaut/limboai
- LimboAI deliberately authors trees in the editor and state machines in code. inferred.

**Recommendation**
- That split matches our layers: data for decision structure, C# for the state machines that run the chosen Option. LimboAI is MIT, so reading it for UX is safe.
- Named reusable fragments (BTSubtree style) are what designers lean on most. Plan for them in the data format.

## 4. Studio practice

**Findings**
- Warhorse (KCD1/KCD2), GDC 2025 talk by Matej Marko: Modular Behavior Trees set the NPC's desired state, which becomes the GOAP goal, because designers prefer to say what they want, not how. [V] https://gdcvault.com/play/1035576/Game-AI-Summit-Combining-GOAP
- Guild Wars 2 / IAUS (Mark and Lewis, GDC 2015): designed to be data-driven and need little programmer support once inputs and outputs are hooked up. A vendor page claims designers build an AI package in minutes (marketing). [M]
- Curvature (open beta, IAUS-based): knowledge base, inputs, Considerations with Response Curves, behaviour sets, archetypes, sandbox scenarios, a curve wizard, and per-tick decision logs showing why an agent chose something. Licence and data format not stated on the page. [V] https://github.com/apoch/curvature
- Horizon Zero Dawn: reported as HTN planning plus utility, with designers assembling macros of steps. [M]
- Bethesda Creation Kit packages are form-based, not a graph. Each NPC has a priority-ordered package list. The first package whose conditions hold and whose time window matches runs. Packages derive from templates with typed parameters, and override lists cover combat and guard warnings. [M]
- Game AI Pro "Modular AI" (Dill, Dragert): behaviour built by plugging predefined components (Considerations, Options, data stores) together. Closest published match to the middle path. Abstract only. [M]
- No designer-tool write-ups were found for Insomniac, Avalanche or CD Projekt. Claim nothing about them.

**Recommendation**
- The Creation Kit model is the precedent for the Schedule layer: ordered list, conditions, time window, typed parameters. It is form-shaped, so it suits the Editor inspector and a diffable text file.
- Curvature is the precedent for Option selection: curve editor plus a per-tick decision log. The ranked, weighted score breakdown is a first-class Debug View (the "why" panel).

## 5. Text and code-first formats

**Findings**
- BehaviorTree.CPP: trees are XML. The tag name is the id registered in a factory, ports are attributes, `<SubTree>` and `<include>` give reuse, and XSD or Schematron schemas can be generated from the registered nodes to validate files without loading them. Groot is the graph editor over the same XML. [V] https://www.behaviortree.dev/docs/learn-the-basics/xml_format
- Data files reload at runtime trivially. Code needs a restart, and under NativeAOT there is no code hot swap. inferred.

**Recommendation**
- Take BehaviorTree.CPP's pattern: registered ids are the format's vocabulary, the schema is generated from the registry, and validation runs in CI without the game.
- Text is the source of truth. The graph view of the execution layer planned for M7/M8 renders the text and never owns it.

## 6. Graph editor gotchas

**Findings**
- Game AI Uncovered says AAA behaviour trees must encode every event response and precondition, and become large and hard to debug. [M]
- The NCCollab paper argues text merge is of little use for visual scripts stored as opaque JSON. [M]
- Unity (section 2) is the best real case: write amplification, unstable ids, rename breakage. [V]

**Recommendation**
- Keep the file format canonical, small, sorted and stable. Add a CI check that reserialising is a no-op. Add a format version and a per-block schema version with a migration table.

## 7. The middle path: closed block set, data composition, live Editor

**Findings (for)**
- The Creation Kit, IAUS/Curvature, Modular AI and BehaviorTree.CPP with generated schemas are all variants of one idea: programmers own a closed set of typed components, designers compose them in data. [M/V as above]
- Warhorse's framing supports keeping the designer surface at goal level. [V]
- Curvature's per-tick logs and sandbox scenarios show that "why" views make tuning practical. [V]

**Findings (against)**
- Designers on Unreal and Unity expect a graph, and both vendors keep investing in visual tools. inferred.
- Pure composition struggles when a designer needs a condition nobody wrote. Unity answers with a stub-generating wizard, Epic with Blueprint. A closed set needs a fast request loop. inferred.
- No head-to-head study of designer productivity (text/form against graph) was found.

**Recommendation**
- Layers, bottom to top: Schedule (time-of-day intent), dual-utility Option selection (rank plus weight), small code-first state machines that run the chosen Option, and optional squad coordination by a Stage Manager. Each layer works alone.
- Designers compose typed blocks in text data. Conditions are a closed set of typed conditions plus combinators (all/any/not, comparisons on typed inputs). Anything new is a small C# change. There is no expression language, so keep that request loop short.
- The Editor offers a list/inspector view (indented, collapsible, drag to reorder), a curve editor, a 24-hour Schedule strip and a "why" panel (per-Consideration score, chosen Option, runner-up margin). Add pause, step and rewind over a recorded decision log, and sandbox scenario replay in the style of Curvature, using Scripted Runs.
- Execution state machines stay in C#; designers pick and parameterise them. Schedules are soft (a strong weight) with hard slots: blocks marked "must" (shop hours, guard shift) become a rank only threats beat.

## 8. NativeAOT and no reflection

**Findings**
- Unity's trouble comes from type-name identity (section 2). BehaviorTree.CPP registers explicit ids and validates against generated schemas. [V]
- StateTree reads node layout through UE reflection; that route is closed to us. inferred.

**Recommendation** (all inferred)
- Each block type (Consideration, Option, Schedule entry, state machine) carries a stable string id such as `"consideration.distance_to_target"` and a schema version. A source generator emits the id-to-factory table, per-type parameter descriptors (names, types, ranges, units) for the inspector and validator, and System.Text.Json converters. No reflection at runtime or in the Editor.
- Validate at load and in CI: unknown id, missing or extra parameter, wrong type, out of range, dangling fragment or curve, schema older (migrate) or newer (refuse). Report file, path and line. The live reload path runs the same validator.
- Resolve ids once into a compact runtime form (arrays of struct indices) so a Tick allocates nothing. The data file is the authoring form only.
- Live tuning: reload data on the owner thread at a Tick boundary, by file watch or inspector write-back. Code changes need a restart, so tell designers which knobs are data.
- Decision traces: structured events in a ring buffer (agent, layer, candidates, per-Consideration scores, chosen Option), opt-in. The "why" view ships in the Editor and dev builds.
- Determinism: Schedules and off-screen placement are pure functions in restricted arithmetic, like Generators. Live decisions promise only same-binary reproducibility for tests and traces.

## Gotchas
- Epic debugger docs were not retrievable. Do not quote debugger capabilities as confirmed.
- The StateTree against behaviour tree numbers come from one forum thread.
- "Designers build AI in minutes" is vendor marketing.
- Curvature and BehaviorTree.CPP licences were not confirmed; check before reading source or reusing formats. LimboAI is MIT.
- Curves in text diff well only as few control points or named presets. Sampled curves flood the diff.

## Decided
Maintainer decisions, 2026-12-18, relevant to authoring:
- Layered core, each layer usable alone: Schedule, dual-utility Option selection, small code-first state machines, optional Stage Manager.
- Structure and blocks are C#. Designers compose a closed set of typed blocks in diffable text data (stable ids, schema versions, source-generated registry, validated at load and in CI), edited live in the Editor. A graph view of the execution layer is planned for M7/M8, as a view over the text, never the source of truth.
- New conditions: closed typed set plus combinators; no expression language.
- Schedules are soft with hard "must" slots that only threats beat.
- Determinism split by layer (section 8).
- Defaults the maintainer may still overrule: no GOAP/HTN planner in M7 (keep an Option-queue or partial-plan shape so one can be added); "why" view in the Editor and dev builds with opt-in traces.

## Still open
1. File granularity: one file per NPC archetype, per fragment, or per Recipe? It affects merge conflicts and reuse.
2. May live reload change a running NPC's active state, or only affect future decisions?
3. How much of the execution layer is composable data versus fixed C# state machines (the M7/M8 graph view depends on it)?
4. Are modders expected, and if so does the "why" view need to ship in release builds?

## Sources
Primary first.
- https://dev.epicgames.com/documentation/en-us/unreal-engine/overview-of-state-tree-in-unreal-engine [V]
- https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Plugins/StateTreeModule/FStateTreeTaskBase [V]
- https://docs.unity3d.com/Packages/com.unity.behavior@1.0/manual/index.html [V]
- https://docs.unity3d.com/Packages/com.unity.behavior@1.0/manual/create-custom-node.html [V]
- https://discussions.unity.com/t/unity-behavior-please-fix-serialization/1661108 [V]
- https://github.com/limbonaut/limboai [V]
- https://gdcvault.com/play/1035576/Game-AI-Summit-Combining-GOAP [V]
- https://github.com/apoch/curvature [V]
- https://www.behaviortree.dev/docs/learn-the-basics/xml_format [V]
- https://forums.unrealengine.com/t/rewind-debug-capabilities/2704907 [M]
- https://forums.unrealengine.com/t/statetree-performance-vs-behaviortree/2705328 [M]
- https://www.strayspark.studio/blog/migrate-behavior-tree-to-statetree-ue5-2026 [M]
- https://discussions.unity.com/t/changing-root-namespace-breaks-all-behavior-graphs/1653956 [M]
- https://gdcvault.com/play/1021848 ; https://www.intrinsicalgorithm.com/techs.php [M]
- https://ck.uesp.net/wiki/AI_Packages_Tab [M]
- https://www.gameaipro.com/GameAIPro3/GameAIPro3_Chapter08_Modular_AI.pdf [M]
- https://www.gamedeveloper.com/design/behind-the-ai-of-horizon-zero-dawn-part-1- [M]
- https://www.gamedeveloper.com/programming/book-excerpt-game-ai-uncovered-volume-one [M]
- https://pmc.ncbi.nlm.nih.gov/articles/PMC9007261/ [M]
