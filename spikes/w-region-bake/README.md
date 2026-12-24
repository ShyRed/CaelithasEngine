# W0b: can a region be baked alone

Throwaway code for the second slice of the [Worlds phase](../../docs/plans/worlds-sessions-base.md#w0-two-spikes-and-a-gate). It is not in the solution and CI does not build it. It starts from a copy of W0a's spike at 4ee949c, and is deleted once its answers are recorded.

```bash
dotnet build -c Release spikes/w-region-bake
artifacts/bin/w-region-bake/release/WBakeCost.exe check    # W0a's checks of every stage
artifacts/bin/w-region-bake/release/WBakeCost.exe edges    # what crosses a region's edge, with deliberate faults
```

| File | Holds |
| --- | --- |
| `Lattice.cs` | Cells of a body at any size, without storing them |
| `CoarseMap.cs` | What a region may read, and base ground and rain at any fine cell |
| `Crossings.cs` | Where water crosses, the large rivers' fine courses, levels and banks |
| `Regions.cs` | Squares, watersheds, shifted squares, and a region's edge |
| `EdgeChecks.cs` | Checks of all that, each with a fault it must catch |
| `RegionBake.cs` | Erosion of one region, two ways to treat its edge |
| `OrderChecks.cs` | Nine regions in several orders |
| The rest | W0a's stages, load and checks |
