# One ground on another in patches

Status: built · Packages: `CaelithasEngine.Universe` (`SurfaceClass.Patches`, `SurfacePatches`), `CaelithasEngine.Procedural` (internal `PatchGround`) · Extends [body-surface-classes.md](body-surface-classes.md)

What lies on other ground here and there, whatever the ground's shape: snow on ice, sand on rock, moss, salt. What gathers in hollows or blows off ridges is `SurfaceClass.Hollow`'s.

```csharp
var table = SurfaceClasses.Default
    .Before("water ice", new SurfaceClass("drift") { Liquid = SurfaceLiquid.Ice, Patches = new SurfacePatches(0.2, 6) { Drawn = 3 } })
    .Before("rock", new SurfaceClass("sand on rock") { Slope = (35, 60), Patches = new SurfacePatches(0.35, 14) { Edge = 2 } });
```

| A game sets | |
| --- | --- |
| `Share` | How much of the ground that fits the row they cover. The rows after it take the rest |
| `Width` | How wide they usually are, 2 to 1,000 m. They lie in groups some seven times as wide |
| `Edge` | Over how many metres they thin out |
| `Drawn` | How many times longer they are from east to west, as prevailing winds blow |

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Where it lives | A rule of a row in the class table, mixed on the processor for each point of a Node | The look, the grip, things placed on the ground and whoever asks `SampleClass` agree without code of their own. No shader, no texture and no register of `terrain.slang`, so nothing on the card at any Graphics Quality |
| Gameplay Output | In the restricted arithmetic. No table that is there has such a row, so no Version changes | A runner who glides over ice stops on snow: 2.2 m instead of 4.2 where it begins 1.5 m ahead |
| The place alone decides | One noise of five waves, above the value that leaves the share. That value is counted at 8,192 places when the body's table is read | The same from every Node and for a place by itself, on any body, with no ground read. The share is right to some hundredths |
| The edge | By its distance in metres: how far the noise is past its value, over how steeply it rises there | By the value alone edges were sharp on one side of a patch and wide on the other |
| Drawn out from east to west | The noise changes so many times quicker from north to south | It costs nothing and has no seam. A way for each place would need one that turns with the winds. Towards the poles it wears off: at 63 degrees patches asked for 3 times as long are 1.6 times |
| From farther off | Waves shorter than the way between two points are left out, and the edge gets as soft as they are strong. So groups show when patches no longer do, each as pale as patches lie in it, and from farther still all ground has the share | Switched off by their own width, patches ended in a ring around the eye, and a lake changed its colour there |
| Only what the answer hangs on | A place works out a rule only where a row that could be first asks for it. A block of a Node that is all ice or all sea leaves out the rows for other ground | With a row that fits everywhere, each place asked for all rules, the mean of the ground within 200 m among them |
| What it costs | A worker takes 4.3 to 5.1 ms for what covers a Node of ice with snow on it, and 4.0 to 4.1 without (`BodyGround.ClassesIcePatches` and `ClassesIce`, two runs of one desktop core, alone). Nodes without such a row take as long as before | The noise's five waves at 4,225 points |

## Limits

- **A Node's points lie 1.2 m apart at best,** 2.4 m at Low. So an edge is no sharper than that and has corners from close above, and little is left of patches under 5 m. Finer ones are a texture's.
- **From high above a frozen shore has fine teeth,** as the line between ice and land is known along the grid's two ways and not across it.
- **Flat:** no patch stands out of the ground.
- **Rows that ask for the same numbers** have their patches in the same places.
- **Not on a body's map,** as all that only ground knows: wind and weather see the ground below.

## Tests

`SurfaceClassTests.Patches_CoverTheirShare_AsWideAsAsked`: share, width and length of two unlike ones, a Node against its places, from afar, no allocation. `LastingIceTests`: a runner onto snow.
