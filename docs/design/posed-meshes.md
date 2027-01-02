# Posed Meshes

Status: one shape an instance built (M4 slice B4, first part); shared shapes and rates by distance designed · Packages: `CaelithasEngine.Rendering` (`MeshInstance.SetPose`, `PosedShape`, `ViewPass.Posing`, `posing.slang`), `CaelithasEngine.Procedural` (`MeshBones`, `BoneWeights`)

A **Posed Mesh** is any mesh whose vertices hang on bones and that a pose bends: an animal, a person, a tail, a rope, a crane's arm. Rendering knows nothing of legs, gaits or clips; [animation.md](animation.md) makes the poses. Why skinning works this way: [skeletal-animation.md](../research/skeletal-animation.md#1-skinning-on-the-gpu).

## What a game does

```csharp
// Once, while loading: what each vertex hangs on.
var mesh = renderer.CreateMesh(vertices, indices, levels, hide, new MeshBones(skeleton, weights));
var animal = renderer.AddMesh(mesh, position);

// Each Frame it moves.
animal.Position = where;
animal.SetPose(pose.Bones);
```

- **Bones** come from a Creature's `Skeleton` or are any joints a game names: up to 256. A pose says where each bone is in the mesh's own axes, so what hangs on what is the poser's business.
- **Bone Weights:** up to four bones a vertex, in shares of 255 that always add up.
- **Until its first pose** an instance draws the mesh at rest and costs what any mesh costs. A pose equal to the last costs nothing.
- **Give each Detail Level vertices of its own**, one level after another. Only the levels that may show are bent; levels that share vertices are bent whole.

A Generator hands a body over as it hands over a tree. `MeshDraft.Weigh` says what a vertex hangs on, and `MeshBundle.Create` takes the joints:

```csharp
mesh.Weigh(mesh.AddVertex(vertex), BoneWeights.Between(upper, lower, 0.5f));
// ... Weld, Normals, Simplify and ToDetailLevel as for any mesh ...
var bundle = MeshBundle.Create(levels, budgets, physics, joints: skeleton.Joints);
var animal = renderer.AddMesh(renderer.CreateMesh(bundle, [hide]), position);
```

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Where | A compute pass, `posing`, before the cull, once a Frame for all Views and shadow maps | Every later pass reads the same bits, so depth `EQUAL` holds, and no pass needs a bending variant |
| Output | The ordinary 32-byte vertex, in the mesh buffer; the shape is a mesh of its own in the mesh table, with its source's triangles and materials | The cull, the shading, the shadows, the cut-outs and the Anime hulls draw it as they draw a rock |
| Blend | Linear, four bones | glTF weights are made for it; a rig gets twist bones where a joint collapses |
| Last Frame | Each shape's run holds its vertices twice, and a bend writes the other copy | Motion without bending twice |
| Bones through the Detail Levels | A draft keeps a vertex's Bone Weights where its second UV set would be, so every mesh op carries them, and `Simplify` counts a change of bones beside a change of normal | A straight leg is even along its length: by its shape alone a simplifier drops the rings its knee bends at. A body of 1,000 triangles, bent by a radian at every joint, then lay up to 19 cm off the full one, and 7 cm with bones counted; a rope gained little (trial, 2026-12-29) |
| Colours through the Detail Levels | On a mesh with bones and more than one colour `Simplify` counts brightness as well. Any other mesh, a rock or a tree with its wind words, comes out as before, to the bit | A deer's eyes and nose are a few dark vertices on a smooth head: by shape alone they were gone at 1,000 triangles, which Low draws from 15 m |
| Borders through the Detail Levels | On a mesh with bones whose vertices' alpha varies, `Simplify` counts alpha too, and more than colour. A Generator can say there what a vertex is of, and sets it back to 1 afterwards. Any other mesh comes out as before | Skin and a linen cap are about equally bright: at 8,000 triangles a person's cap ran into the forehead, and the iris was gone |
| Impostor, Caster Level | None for a bundle with bones | Both show it at rest |
| Without bones | A renderer whose meshes have no bones has no `posing` pass, no pipelines of it and no buffer, unless `RenderingOptions.PosedMeshes` asks for them | Nothing pays for what it doesn't use |

The first mesh with bones adds the pass and its pipelines and compiles the graph anew, which idles the GPU once. In play that is a hitch, so **a game whose animals, people or flags arrive in play sets `RenderingOptions.PosedMeshes`**: both are then made with the first View, in the one graph that is compiled there anyway. It is off by default, as only the game knows, and a game that forgets it reads so in its log. Either way the pipelines are there before the first Frame that draws it, so a body is never missing or unbent for a Frame.

## The run of a shape

- **Levels held:** from the finest level any View picks, or the nearest shadows draw, down to the last. It is chosen on the CPU by the cull's own rule with 2% to spare (`ViewPass.LevelOf`), so a level the GPU picks is always there. A shape that needs a finer level gets a new run at once; one that needs only a coarser level gives its run back after 120 Frames.
- **Memory:** 64 bytes a held vertex. A hundred bodies at 5 to 100 m take about 17 MB at Low's meshes and 40 MB at High's [calc]; sharing shapes is to bring that down.
- **Level by the mesh at rest:** the row's switch heights are scaled by how much the pose grew the sphere, so a rearing horse doesn't change its level.

## Motion

The pre-pass is the only pass that knows of bending. Its pipelines for posed meshes (`KindPosed` in `mesh.slang`, a specialisation constant, so other meshes' pipelines are the code they were) read a vertex's place in the other copy and set it with the last Frame's transform: moving and bending in one motion vector. The mesh's row says how far away that copy lies, 0 where the shape is the last Frame's.

The bending has no motion, and only the moving does, in the Frame of the first pose and in one where a new run was needed. A camera cut leaves the bending's motion in; TAA drops its history there anyway. **A body that teleports** calls `MeshInstance.Cut` in the Frame it jumps, as `View.Cut` does for a camera: that Frame has no motion of its move or its pose. It serves rigid meshes too. A jump isn't guessed from its length, since no length is right for a snail and a bird alike.

## Bounds

Each bone has a sphere at rest around what hangs on it (`PosedShape.SpheresOf`). A pose moves the spheres, and the shape's sphere holds them all. A bent vertex is a mix of where its bones would put it, so it lies among them: the bounds are never too small, for any pose. They serve the frustum, the Hi-Z test and the shadows.

## Shadows

The cached cascades redraw a caster where it was and where it is when anything about it changes ([sun-shadows.md](sun-shadows.md#refresh)). Each new pose changes the signature of the shape's row, so a body that bends on the spot redraws its patch too. While it moves, only the body is drawn there: what stands around it comes from the cascade's [Still Map](still-maps.md).

## Cost

At Low on an AMD integrated GPU (RDNA 2), 20 plain bodies that all bend add 0.3 ms in the sample's forest, a hundred 1.6 [M]. Bending is 0.02 and 0.10 ms of it. Before [Still Maps](still-maps.md#cost) they added 1.5 and 3.3, most of it the cached shadows, drawn again where a body moves together with every tree over that place ([spike 4](../plans/m4-bodies-in-motion.md#spikes)). A bent vertex costs about 2.4 ns there. Without bodies the meadow took 18.61 ms, against 18.58 before this change; two launches of one build differ by up to 0.02.

## Designed, not built

- **Shared shapes:** several instances of a mesh draw one shape. A herd of a hundred far animals then bends a few phases of one gait. It takes the place of vertex animation textures: no texture, no shader of its own, right motion and shadows, and any pose.
- **Rates by size:** a far body takes a new pose every second or fourth Frame, blended between. Its shadows follow at once: with Still Maps they are too cheap to be worth renewing more rarely.
- **Unseen bodies:** one that no View and no shadow sees isn't bent.
- **glTF skins** in Cook, which drops them today.

## Known limits

- A bone scales nothing: a pose holds places and turns.
- A Cooked Mesh has no place for bones, so a bundle with bones is generated, not loaded.
- A mesh with bones is never Foliage: it doesn't sway, and it has no Impostor.
- Linear blending thins a joint that twists far.

## Tests

`MotionTests` holds the pre-pass's motion to a CPU twin (`PosedShape.Bent`) for a tube that curls, without a Skeleton, and for a four-legged body on a `GaitDriver`'s pose, and a held pose and a cut teleport to none. `ViewTests` holds a cached cascade with a tube bending on the spot, at the end far outside its rest pose, to the same cascade drawn whole with a rigid mesh of that shape in its place, and the Frames before it to no allocation. `MeshDraftTests` bends every Detail Level of a rope and of a body on a Skeleton, simplified from Level 0, and holds each near Level 0 bent alike. `PosedShapeTests` checks on random bones and poses that shares add up and that the bounds hold every vertex.
