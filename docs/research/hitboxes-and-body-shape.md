# Hitboxes and body shape research (CaelithasEngine)

Legend: [V] checked against the linked page or search summary this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

Follows [human-variation-and-content.md](human-variation-and-content.md): the human **Generator** ([ADR 0026](../adr/0026-human-generator.md)) produces children, dwarves, tall elves and heavy or thin builds. This note asks whether hit volumes, movement colliders and physics proxies should follow each body or be normalised, what shipped games do, and what the engine should offer. Related design: [physics.md](../design/physics.md) (Character controller), [animation.md](../design/animation.md) (hitbox poses), [networking.md](../design/networking.md#lag-compensation).

## 1. What shipped games do
**Findings**
- **Valorant:** Riot's developer said every agent has the same health and exactly the same hitboxes whatever the textures, so agents are chosen for toolkits, not passive stats [V, 2020-era article]: https://www.dexerto.com/valorant/valorant-dev-explains-every-agent-same-stats-hitbox-1336740/
- **Guild Wars 2:** lead designer Eric Flannum said all player characters share one collision cylinder; it is larger than an asura and smaller than a norn. Race size ranges were set with that in mind. Skill areas ignore race size, only the effect visual scales [V, secondary summary of a 2012 interview]: https://www.guildwars2junkies.com/tag/hitbox/
- **Fortnite:** community sources say every skin shares one predetermined hitbox, with rare exceptions. No official Epic link was found, so treat as unconfirmed [V secondary, weak]: https://www.sportskeeda.com/fortnite/which-fortnite-skin-smallest-hitbox-everything-need-know . Visible limbs can extend past the hitbox [weak].
- **Counter-Strike 2:** community tests say all player models share capsule hitboxes; Valve has not documented it. CS:GO-era reports claim differences of about 16 to 17% in head size between models [V secondary, disputed]: https://www.hltv.org/forums/threads/2679238/hitbox-player-model-difference . Valve's console variable `sv_showlagcompensation` draws the rewound hitboxes [V secondary]: https://theglobalgaming.com/cs/agents-hitbox
- **FFXIV:** race does not change hit detection; the effective hit point is the centre of the target ring. Sources are a wiki and forum posts, no developer quote found [V secondary, weak]: https://forum.square-enix.com/ffxiv/threads/441843
- **WoW:** community tests of Classic show tauren have a larger hit radius and melee reach than other races. No Blizzard statement found; gnome evidence conflicts [V secondary, weak]: https://github.com/magey/classic-warrior/issues/21 . Hitbox follows model size is the old default for the genre [inferred].
- **Aion, TERA, Age of Conan era MMOs:** forum posts disagree whether small races are harder to target; TERA guides advise small-race healers because allies are harder to target [V secondary, weak]: https://www.leveling-guides.com/choosing-your-race-racial-traits-hitboxes/ . Nothing found for Aion 2, Black Desert, Lost Ark or ESO [not verified].
- **Apex Legends (explicit lever):** hitbox size differs per Legend, balanced by the Low Profile passive (small Legends took 5% more damage) and Fortified (large Legends took less). Respawn removed Low Profile in 2021 (Pathfinder in March, Wraith, Lifeline and Wattson in update 1.67, May) and chose to balance through kit and hitbox changes. The Genesis patch then enlarged Lifeline's hitbox and shrank Revenant's [V secondary]: https://www.dexerto.com/apex-legends/apex-legends-devs-want-to-remove-low-profile-from-every-legend-after-pathfinder-buff-1527807/ , https://www.sportskeeda.com/esports/news-apex-legends-chaos-theory-update-caustic-nerf-pathdiner-s-low-profile-removed , https://www.gamespot.com/articles/apex-legends-genesis-event-brings-back-skull-town-patch-notes-released/1100-6493255/
- **Overwatch:** hitboxes differ per hero (Tracer's melee volume is 0.50 m radius, 1.99 m tall; Reinhardt's 0.70 m, 2.30 m) and Blizzard patches them for balance; they are explicitly not standardised [V secondary]: https://workshop.codes/YASRJ , https://github.com/pluzorminuz/ow-hitbox
- **Visibility controversies:** Call of Duty's Roze (2021) and Gaia (2023) skins were near-invisible in shadow or foliage and drew pay-to-win complaints; Activision patched visibility and reportedly disabled one [V secondary]: https://www.techradar.com/gaming/consoles-pc/modern-warfare-3s-notorious-gaia-skin-is-finally-getting-fixed , https://gigazine.net/gsc_news/en/20210421-cosmetic-dlc-pay-to-win-camouflage/ . PUBG: no specific case found [not verified].
- **Fighting games:** hurtboxes are authored per move and per character, independent of the visible model [M]; no source checked.

**Pattern (inferred):** two clean designs exist. Cosmetic bodies on one shared gameplay volume (Valorant, GW2, Fortnite, CS2, FFXIV) when the body is a player choice. Per-character volumes (Apex, Overwatch) only when the character is a designed role and balance is tuned by hand. Games where players pick a body freely do not let the body change the volume, because shape then becomes a free stat.

**Recommendation**: the engine must support both, and make the shared volume the easy default for player-chosen bodies.

## 2. Techniques
**Findings**
- Source stores a 1 s history and rewinds either entity bounds only or bounds plus hitboxes (animation poses) per entity; a hitbox rewind costs more than a bounds rewind [V]: https://developer.valvesoftware.com/wiki/Lag_Compensation
- Overwatch's talk (Tim Ford, GDC 2017) describes the server rewinding the target to the shooter's frame of reference, with a cap on how far, in a strict ECS where only movement, weapons and state scripts carry netcode [V secondary]: https://www.youtube.com/watch?v=W3aieHjyNvw , https://www.gamedeveloper.com/design/video-how-i-overwatch-s-i-gameplay-architecture-creates-variety . Rewinding only what a hit needs is the advice in the Edgegap summary [V secondary]: https://edgegap.com/blog/game-backend-deep-dive-overwatch-2016-netcode-architecture-rollback
- Jolt `CharacterVirtual`: the shape is any convex shape (a capsule is recommended over a cylinder); step height is `ExtendedUpdateSettings::mWalkStairsStepUp` (default 0.4 m) passed to `ExtendedUpdate`, or the `inStepUp` argument of `WalkStairs`; max slope angle defaults to 50 degrees and can change at runtime; `SetShape` with a small max penetration depth switches shape (crouch) only if it fits and returns false otherwise; an optional inner rigid body gives the character presence in the Zone's bodies and needs `SetInnerBodyShape` after a shape change [V]: https://jrouwe.github.io/JoltPhysics/class_character_virtual.html , https://github.com/jrouwe/JoltPhysics/blob/master/Samples/Tests/Character/CharacterVirtualTest.cpp , https://github.com/jrouwe/JoltPhysics/discussions/984
- Movement capsule sizing (inferred): a capsule must scale with height and radius together, with step height about a fraction of leg length, and radius bounded by door and corridor widths in the game's levels. A toddler capsule under about 0.8 m tall and an elf over 2.2 m still need to share doors and ledges designed for one size, which is the real constraint; this is why GW2 sized its races around one cylinder.
- Eye height and reach follow the skeleton (head bone, arm length) and are separate from the capsule (inferred). Where eye height differs from the shared volume, first-person view sees over cover that the hit volume does not (a fairness leak for tall bodies), so games should clamp or scale camera height to the shared class.
- Hit volume options, costs on the Authority (inferred, to measure): (a) one capsule or a few boxes per body class, no pose needed, bounds-only rewind, about 28 bytes per entity per tick in history; (b) template hitbox set (about 8 to 16 bone-bound capsules) scaled per bone from the Skeleton's bone lengths, needs a pose evaluation per tick; history cost is bones x 28 to 40 bytes x 15 ticks (500 ms at 30 Hz); (c) capsules fitted to the generated mesh per Recipe, the same storage as (b) but more bake work, with golden-test churn whenever the mesh changes. (b) and (c) store the same history; the difference is the bake. Option (a) avoids the Authority pose job entirely.

**Recommendation**: three hitbox sources behind one data type: a game-owned class table (a), a deterministic template scaled from the Skeleton (b), a mesh-fitted set (c). The history and the hit test read the same data type, whichever source built it.

## 3. Fairness, accessibility and cosmetics
**Findings**
- If shapes are sold, a shape that changes the hit volume is pay-to-win; skins that change visibility are treated the same way by players (CoD cases above) [V secondary].
- Shared volume with a visible mismatch causes complaints in the other direction: visible limbs that do not hit (Fortnite, weak source) and AoE that hits where the model is not (FFXIV). A Debug View that draws the real volume answers those complaints, as `sv_showlagcompensation` does for CS [V secondary].
- Accessibility: a child body or a tall elf is an identity choice, not a performance choice, so it should not bring a disadvantage (inferred). Giving small bodies a smaller hit volume is the same lever as Apex's Low Profile, which Respawn dropped for needing a compensating penalty (above).
- Split by mode is common in the genre: PvE can let bodies matter (a dwarf fits a tunnel), PvP normalises (GW2's single cylinder, inferred from the interview). A mode switch belongs to the game, not the engine.
- How games decouple mesh from gameplay: collision is authored on a simplified shape, never the render mesh. The engine already says this for `PhysicsDescription` in [physics.md](../design/physics.md); the human Generator should follow it.

**Recommendation**: give each game a policy hook with three stock policies (shared class volume, per-body template, per-body fitted) and let the game switch by mode.

## Recommendation for CaelithasEngine
The engine imposes no policy. It provides data, one seam and tools.

1. **`BodyVolumes` (name to settle)**: a plain data type that holds the movement capsule (radius, height, step height, crouch height), the eye height, the reach, and a hitbox set (bone index, capsule, damage zone id). It is built by a `BodyVolumePolicy` per character, never read from the render mesh. It is a Physics type, part of or next to `PhysicsDescription` ([physics.md](../design/physics.md)), because the package layers ([architecture.md](../design/architecture.md#package-layers)) let Procedural and Animation depend on Physics but not Physics or Networking on Procedural. Networking's lag-compensation history keeps plain hit shapes of its own; Gameplay, which sees both packages, hands the hitbox set over.
2. **Stock policies**: `SharedClass` (game-owned table of classes, the game maps a Recipe to a class with its own rule or an explicit id; default for player-chosen bodies), `Template` (one hitbox template scaled from the Skeleton's bone lengths, deterministic under ADR 0006; for NPCs and PvE), `Fitted` (capsules fitted to the generated mesh; opt-in). A game can also supply its own function. The default for a new project is `SharedClass` with one class, so nothing varies until the game asks.
3. **Determinism**: `Template` and `Fitted` run in the bake with the restricted arithmetic and join the human Generator's golden tests (ADR 0006). `SharedClass` is plain game data. The policy id is part of the Recipe's cache key only where it changes output.
4. **Mode hook**: the game picks the policy per Session or per Zone (for example normalised in a ranked mode, true shape in a PvE Zone). The Authority replicates the class id or the Recipe, never the volumes (cheaper, and clients rebuild the same data).
5. **Lag compensation**: history stores either bounds only (`SharedClass` with a single capsule) or the bone transforms (`Template`, `Fitted`), chosen per policy. Entities with a bounds-only policy skip the Authority pose job entirely (see [animation.md](../design/animation.md) hit poses).
6. **Camera and reach**: eye height and reach are fields of the same type, so a game can clamp them to the class.
7. **Debug Views**: draw movement capsule, hitbox set, rewound hitboxes (Authority versus client), and a per-class overlay that shows how far a body exceeds its class volume.

**Packages touched:** Physics (the type, stock policies, character capsule from the type, `SetShape` crouch with a penetration check, optional inner body), Animation (hitbox bones bound to the Skeleton, Authority hit poses only for bone-bound policies), Procedural (the human Generator emits the data, bake, golden tests), Networking (history of plain hit shapes, class id replication, rewind cap), Gameplay (hands hitbox sets to the history), Rendering and Editor (Debug Views).

**Effects on ADR 0026:** add a Consequence: the human Generator also emits `BodyVolumes` (or the data to build them) next to the mesh and Skeleton, like the creature Generator's `PhysicsDescription`; the policy is the game's choice and the engine never derives a class from body sliders on its own; only the game's mapping does. Games should cap capsule scale ranges for the child, dwarf and elf extremes. No change to the content rule.

**Open questions to spike**
- Authority cost: pose job plus history for N humans with 10 to 16 bone capsules at 30 Hz, versus bounds only. Target a number per 100 characters.
- Does a shared capsule feel right on a 0.8 m child and a 2.2 m elf (feet in the air, head through ceilings), and how far can the visual mesh be from the capsule before it looks wrong. Play-test with the scatter of the human Generator's ranges.
- Does `CharacterVirtual` hold a 0.3 m radius capsule on stairs with the same step settings as a 0.5 m one, and what is a safe minimum capsule?
- Fit quality of `Fitted`: do mesh-fitted capsules stay stable as sliders change, or do golden tests churn?
- Crouch and prone for body classes, and whether the stand-up check uses the class or the real capsule.
- Whether a nearest-class mapping is deterministic at class boundaries across versions.
- Verify the [M] items: fighting game hurtbox practice; Aion 2, Black Desert, Lost Ark and ESO; PUBG; Valve's own statement on CS2 hitboxes; a primary source for the Fortnite and FFXIV claims.

## Sources
- https://www.dexerto.com/valorant/valorant-dev-explains-every-agent-same-stats-hitbox-1336740/
- https://www.guildwars2junkies.com/tag/hitbox/
- https://www.sportskeeda.com/fortnite/which-fortnite-skin-smallest-hitbox-everything-need-know
- https://theglobalgaming.com/cs/agents-hitbox
- https://www.hltv.org/forums/threads/2679238/hitbox-player-model-difference
- https://forum.square-enix.com/ffxiv/threads/441843
- https://github.com/magey/classic-warrior/issues/21
- https://www.leveling-guides.com/choosing-your-race-racial-traits-hitboxes/
- https://www.dexerto.com/apex-legends/apex-legends-devs-want-to-remove-low-profile-from-every-legend-after-pathfinder-buff-1527807/
- https://www.sportskeeda.com/esports/news-apex-legends-chaos-theory-update-caustic-nerf-pathdiner-s-low-profile-removed
- https://www.gamespot.com/articles/apex-legends-genesis-event-brings-back-skull-town-patch-notes-released/1100-6493255/
- https://workshop.codes/YASRJ
- https://github.com/pluzorminuz/ow-hitbox
- https://www.techradar.com/gaming/consoles-pc/modern-warfare-3s-notorious-gaia-skin-is-finally-getting-fixed
- https://gigazine.net/gsc_news/en/20210421-cosmetic-dlc-pay-to-win-camouflage/
- https://developer.valvesoftware.com/wiki/Lag_Compensation
- https://developer.valvesoftware.com/wiki/Source_Multiplayer_Networking
- https://www.youtube.com/watch?v=W3aieHjyNvw
- https://www.gamedeveloper.com/design/video-how-i-overwatch-s-i-gameplay-architecture-creates-variety
- https://edgegap.com/blog/game-backend-deep-dive-overwatch-2016-netcode-architecture-rollback
- https://jrouwe.github.io/JoltPhysics/class_character_virtual.html
- https://github.com/jrouwe/JoltPhysics/blob/master/Samples/Tests/Character/CharacterVirtualTest.cpp
- https://github.com/jrouwe/JoltPhysics/discussions/984
