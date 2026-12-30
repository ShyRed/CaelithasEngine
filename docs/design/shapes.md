# Shape tools

Status: soft Shapes built (2026-12-29); Profiles with exact edges designed; cuts between solids waiting for a need · Package: `CaelithasEngine.Procedural` (`Shapes/`) · Used by: the rock Generator, creatures, a game's own Generators

What a Generator builds solids with, ours or a game's: a body, a vessel, a root, a weathered stone. Everything ends as a `MeshDraft` ([procedural.md](procedural.md#building-blocks)). It is a toolkit to extend, not a CAD program.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Soft and sharp | Two ways: a field meshed by surface nets for what is round, exact edges for what is flat | A grid gives a flat wall thousands of triangles and worn edges; exact edges can't blend flesh |
| A Shape | `ShapeDraft`: parts that flow into one another, tools that cut, in the order of the calls | A handle added after the hollow stays whole |
| Parts | `Loft` through Stations, `RoundedBox`, or any `IShapeField` of a game's own | One small interface is the whole seam |
| Blends | A part flows into the one it is put onto and nothing else | Limbs that stand close never grow a web between them, which Spore's metaballs did |
| Grid | One fine grid for the whole Shape, then the simplifier takes triangles where it is flat | A developer gives one `Cell`. No finer blocks for thin parts are needed ([below](#thin-parts)) |
| Too thin | `ToMesh` refuses, and names the place and a Cell that would do. It knows Lofts, boxes, drafts and what cuts leave; a game's own field it can't judge | The other outcome is a hole that nobody asked for |
| Who made a point | `At` lists the parts, their shares, and where along and around each | Bones and colours follow from it by construction |
| Closed | Every level is closed and manifold, or the call fails | Volume, mass and hull come from it |
| Arithmetic | Exact throughout, `DetMath` for the one angle | A collider may be made from the mesh ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)). `ShapeDraftTests` pins the colliders of five unlike Shapes on every OS |
| A change in these tools | Raises the Version of every Generator whose collider or mass comes from a Shape, and the Look Revision of every other that uses one, in the same change | They have no Version of their own; the pinned hashes and the rocks' fail where it matters |

## Soft Shapes

A clay jug, 24 cm tall with walls of 10 to 11 mm, as `ShapeDraftTests` builds and checks it:

```csharp
var jug = new ShapeDraft();
var body = jug.Add(new Loft([Round(0, 0.05f), Round(0.1f, 0.085f), Round(0.2f, 0.045f), Round(0.24f, 0.055f)], LoftEnds.Flat, LoftLine.Flowing));
jug.Loft([Grip(0.042f, 0.205f), Grip(0.1f, 0.205f), Grip(0.125f, 0.15f), Grip(0.077f, 0.09f)], onto: body, blend: 0.012f);
jug.Cut(new Loft([Round(0.012f, 0.045f), Round(0.1f, 0.074f), Round(0.15f, 0.051f), Round(0.2f, 0.035f), Round(0.26f, 0.051f)], LoftEnds.Flat, LoftLine.Flowing, edge: 0.015f), blend: 0.004f);

static Station Round(float height, float radius) => Station.Round(new(0, height, 0), radius);
static Station Grip(float x, float y) => new(new(x, y, 0), Vector3.UnitZ, 0.012f, 0.012f, 0.007f);
```

From a Shape to a Mesh Bundle, here an animal's with bones:

```csharp
var deer = new ShapeDraft();
int trunk = deer.Loft(trunkStations);
int leg = deer.Loft(legStations, onto: trunk, blend: 0.034f, reach: 0.1f);
MeshDraft level0 = deer.ToMesh(new ShapeMeshing { Cell = 0.01f, MaxTriangles = budgets.Of(0) }, context);
// colours, bones: deer.At(position, shares) ... level0.Weigh(v, BoneWeights.Of(...))
return SolidMesh.Levels(ref level0, budgets, physics, context, joints: skeleton.Joints);
```

- **Loft:** Stations with a middle, an up, and a reach above, below and to the side, from oval to nearly square. A cross-section lies as it is drawn, leaning if its up does: a tall chest on a bent back keeps its outline. Between them the sizes are held, a monotone cubic that never bulges past its neighbours, or flow as one line (`LoftLine.Flowing`), as a potter's does. Held, a belly of few Stations looks like two cones; flowing, four make a jug. A hollow needs Stations close to the body's shape, or its wall comes out uneven. It ends round, like a snout, or flat with a small round edge, like a jug's foot. One Station alone is an egg.
- **Blend:** Quilez's quadratic smooth minimum. It adds up to a quarter of its width in flesh where two parts lie close, so check an animal's weight with `Volume`, not only its outline. A part that tapers steeply to its end inside another swells to a ring there, as its distance reads too small beside a steep taper; a blunt round end doesn't.
- **Distance without a jump:** a Blend reads how far a part is up to its own width away from the skin, so a jump out there shows as a crack where two parts meet. The tests check along the skin that no field changes faster than twice the way; a game's own `IShapeField` has to keep to that too.
- **Up:** where no Station gives one, it is carried along the Loft without a twist. One that swings through the Loft's own way between two Stations is refused.
- **Order:** each call works on what is there so far. `Cut` and `Keep` shape everything before them, `Displace` moves its skin by noise, both skins of a wall apart or together, so it changes how thick a wall is. A draft added to another goes in as it is then.
- **Shares (`At`):** a joint's `reach` is wider than its Blend, as a hip bends over more than its crease. A share fades to 0 before its part leaves the list, so none jumps on the skin. Parts not joined to one another share a place only near what they both grow from: a left leg has no say on the right one. A part that lies flat under another, such as the trunk under a thigh, still counts by its distance; who wants less of it fades it by the other's `Along`. Known limit: between two parts that aren't joined, the widest reach on the way decides, so on a small eye the neck behind the head still has a say.
- **Meshing:** the mesher the rocks have always used, `SurfaceMesher`: surface nets with a vertex a patch, a shifted grid when a handle thinner than a cell leaves them open, simplifying with folds dropped, and vertices moved onto the skin ([rock-generators.md](../research/rock-generators.md#8-answers-from-slice-9-an-exact-hull-manifold-nets-simplifier-folds)). For a Shape it samples on all of the run's threads and skips what lies outside a ball round each piece of a part: a Loft's own distance can overstate, as beside a thin stem under a wide head. The grid and the raw mesh lie in memory the run shares, so a call fits the Generation Scheduler's 16 MiB of scratch.
- **No texture coordinates:** shade triplanar, as rocks, or give the finished bundle `WithBoxUvs`. One Shape has one material; make two of a thing of two.
- **`SolidMesh`** serves any closed mesh, whoever made it: volume, mass and one convex hull, and levels that stay closed. Where two sheets of skin touch, in a crevice narrower than a cell or because the simplifier brought them together, each gets vertices of its own. Where a rock's level falls back to a hull, a Shape's fails, as a deer's hull is no deer.

### Thin parts

A trial on a red deer of 1.05 m with legs 4 to 5 cm thick (2026-12-29), reduced by `MeshDraft.Simplify` to Level 0's 8,000 triangles with bones: the most a lower leg loses of its diameter, and how far the ears are off at most.

| Cell | Raw triangles | Leg | Ears |
| --- | --- | --- | --- |
| 10 mm | 69,000 | 1.8 mm | 4.5 mm |
| 15 mm | 31,000 | 1.7 mm | 8.6 mm |
| 29 mm, not reduced | 8,000 | 7.8 mm | 29 mm |

So a fine grid costs time and memory in the Generation run, but no triangles in the game. A part needs two cells across, or its mesh gets holes; the legs above had four.

## Exact edges (designed)

Most sharp things are a **Profile**, a flat outline with holes, given depth, turned round an axis or swept along a curve: a wall with a window, a plate, a bench's leg. Its edges and triangles are decided on whole numbers, as the hull's are, and its convex pieces become colliders. No Boolean is needed for that.

Real cuts between two solids wait until a building or a Vehicle needs one. Dual contouring is ruled out for them: its edges are only as good as its grid, and its surface may cut through itself. A native library behind a thin shim ([native-code.md](native-code.md)) is the likely way, decided then.

## Left out on purpose

An editor for Shapes, subdivision surfaces, edges rounded after a cut, unwrapping, Shapes that change while the game runs.
