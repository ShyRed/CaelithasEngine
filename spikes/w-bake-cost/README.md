# W0a and W0b: what a Bake costs

Throwaway code for the first two slices of the [Worlds phase](../../docs/plans/worlds-sessions-base.md#w0-two-spikes-and-a-gate). It is not in the solution and CI does not build it. W0b reuses it, then deletes the folder.

```bash
dotnet build -c Release spikes/w-bake-cost
artifacts/bin/w-bake-cost/release/WBakeCost.exe check      # every stage on small bodies
artifacts/bin/w-bake-cost/release/WBakeCost.exe            # the other commands
```

| File | Holds |
| --- | --- |
| `Grid.cs` | Cells, neighbours across cube edges, areas in whole units, edge normals |
| `Plates.cs` | Height and uplift from plates and noise |
| `Climate.cs` | Energy balance by latitude, moisture sweep, runoff |
| `Drainage.cs` | Flood (two ways), routing, accumulation, implicit erosion step |
| `Bake.cs` | The stages in order with their times and hashes, sea level, refinement from a coarser size |
| `PlayLoad.cs` | Threads that keep the machine busy as play does |
| `Team.cs` | The threads a Bake runs on |
| `Checks.cs`, `Program.cs` | Checks on small cases, and the commands |

The numbers and what follows from them are in [planet-bake.md](../../docs/design/planet-bake.md#bake-timing-and-tiers).
