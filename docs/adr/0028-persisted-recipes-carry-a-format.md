---
status: proposed
---

# Persisted Recipes carry a Format and upgrade steps

Research: [character-data-versioning.md](../research/character-data-versioning.md).

Some **Recipes** outlive a release: player characters, share codes, saved townsfolk. Such a Recipe carries a Format number. Its parameters have stable integer ids that are never reused (deleted ids are reserved; a registry is checked in CI) and quantised values with a fixed meaning. A Format change (a new base mesh, a changed slider meaning) ships a pure upgrade step from each older Format. Upgrades run on load, on share-code import and on the **Authority** for joining players, which pin one Generator version per **Session** at handshake.

The **Generator**'s integer `Version` from ADR 0006 is unchanged: any change in output still bumps it, with exact golden tests. Since [ADR 0029](0029-exact-determinism-covers-gameplay-output.md) that means Gameplay Output; a look change bumps the Look Revision, which no Session pins. For Generators whose Recipes persist, a drift test over a fixed corpus of Recipes also bounds how far a version bump may move output. Saves keep a fingerprint of their last bake, so drift beyond the budget is reported instead of silently changing a face.

## Considered options

- Pinning a Generator version per saved character and keeping old versions runnable: the build grows forever and old code cannot take fixes. Allowed only across a Format break, for a stated support window.
- Storing the baked mesh: tens to hundreds of KB per character, cannot be edited, and still breaks on skeleton changes.
- A (Format, Revision) pair as the Generator version, amending ADR 0006: the Format describes the data, so it belongs in the Recipe, and the `Generator<,>` contract keeps one integer.

## Consequences

- One `Validate` function per Generator serves the Authority, importers and the bake. Out-of-range values are rejected, not clamped.
- Encoded Recipes have a sparse and a dense mode chosen by a format byte; the hard size cap is derived from the worst case of the denser mode.
- Rules that depend on parameters, such as [ADR 0027](0027-human-content-rule.md), are checked on the upgraded Recipe.
- `procedural.md` gains the Format field and drift tests when this is accepted.
