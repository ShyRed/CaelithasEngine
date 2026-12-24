# Impostors

Status: built (M3 slice 18) · Package: `CaelithasEngine.Rendering` · Split out of [rendering.md](rendering-scene.md#detail-levels-and-impostors)

How the renderer bakes an octahedral Impostor of a Mesh Bundle and draws it as the Detail Level past the bundle's last mesh level. Research: [impostors.md](../research/impostors.md) (spike 1a) and [impostor-baking.md](../research/impostor-baking.md); results in [m3-results-forest.md](../plans/m3-results-forest.md#18-impostor-baking-and-drawing).

## Decisions

| Area | Decision | Why |
| --- | --- | --- |
| Layout | `ImpostorRequest`'s: hemi-octahedral 12 × 12 frames in 2048 texels by default; each frame a whole cell of `AtlasSize / Views` texels (170), the 8-texel rest a border | Spike 1a's choice; whole cells keep a frame's texels on the grid |
| Channels | Two BC7 textures: sRGB albedo with coverage, unorm object-space normal with depth | Spike 1a's; 2 × 5.3 MiB with mips |
| Bake source | Level 0 with its own materials, drawn by the mesh's own copy in the mesh buffer | The atlas is the finest look; no second upload |
| When | First use: a View draws the mesh, and every Level 0 material's base colour and normal texture is whole on the GPU | A bake from a half-streamed texture would be cached wrong |
| Cache | Asset Cache, section `Generated`, producer `impostor-atlas`, version `ImpostorAtlas.Version`; the key hashes the request, the vertex kind, Level 0's sphere, vertices, indices and Submeshes, and per Submesh its material's record and its textures' headers and resident tails | Re-baking only when an input changes; a texture is known by its smallest levels without reading it all |
| Schedule | One row of 12 frames a Frame, recorded on the graphics queue at the start of the `cull` pass | Bounds a Frame's cost to one row; no second queue to synchronise (research §1) |
| Raster | Each row into a strip at twice the atlas's resolution, then a compute resolve halves it into a host-visible copy of the atlas | 2 × 2 samples give coverage a value per texel, not a bit |
| Finish | On the baker's own threads below the Generation pool's priority (`ImpostorWorkers`): per-frame jump-flooding dilation, coverage-preserving mips (Castaño), BC7, the cache write | GPU post-processing and encoding are later work; a mesh without its Impostor still draws, so finishing takes only the cores Generation leaves ([#348](https://github.com/ShyRed/CaelithasEngine/issues/348)). Not as jobs of the pool: it runs on half the cores on purpose, and the atlases of the sample's forest are as much work as all its Nodes |
| Fallback | Until the Impostor is ready, the last mesh level draws at every size | No hole and no pop: the mesh's own coarsest look |
| Cull | No new mode: every phase picks the Impostor as the level past the mesh's, below the last switch height | A far tree culls in its usual phase, early or foliage |
| Sphere | Level 0's own (box centre, farthest vertex), not the bundle's, which spans all four levels; it sizes the frames and the card and is in the mesh row | Spike 1a's sphere: on the broadleaf the bundle's is 1.35 times wider, so its cards would cover 1.83 times the pixels at a lower texel density |
| Draw | A camera-facing card through that sphere's centre, one bucket and pipeline per Shading Preset, no outline | Spike 1a's card; an Impostor has no hull to outline |
| Blend | The three frames around the view (Brucks' triangle weights), each shifted by one parallax step from its depth, one mip from the card's own gradients | Spike 1a's quality bars passed with these |
| Depth | Card depth only, early test kept; the fragment shader `discard`s by coverage and fade | Only fading and cut-out draws may `discard`; an Impostor is a cut-out |
| Light | Relit from the stored normals by the View's Shading Preset, one roughness and metalness per Impostor | The atlas keeps no roughness; research §5 |

## Bake

`ImpostorBaker` owns every bake. `ViewPass.Prepare` asks it to `Want` each drawn mesh with an Impostor and then to `Update`, which moves each pending Impostor on by at most one state on the main thread: waiting for materials, probing the cache (a worker hashes the inputs and reads the entry), queued, baking, finishing (a worker), uploading, ready. One bake runs at a time, and the next starts once the last one is finished, about 0.1 s of rows later. The next is the queued mesh a View wants most: its largest projected size from the first View, then its instances in groups (PC2). A mesh with a `Material.Coarse` material, a Ladder's 64² rung, waits for materials until its fine material is swapped in (`Mesh.SetMaterials`), so nothing made from a coarse rung or a Stand-in is baked or cached ([progressive-content.md](progressive-content.md)). A mesh disposed mid-bake frees the strip once no Frame in flight draws into it.

A bake draws each row of frames into three strip targets: `R8G8B8A8_UNORM` albedo that the bake shader encodes to sRGB itself (lavapipe's sRGB store rounds differently on Intel and AMD CPUs, which flipped edge pixels between CI runners), `R8G8B8A8_UNORM` normal and depth, and `D32_SFLOAT` depth, one viewport per frame. `impostor-bake.slang` projects Level 0 orthographically along the frame's direction so Level 0's sphere fills the frame, and writes the base colour, the shading normal after the normal map, and the depth along the view as a fraction of the radius. A cut-out tests its shape at the texture's finest level, since a leaf a few texels across would take a level where its coverage had averaged away. `impostor-resolve.slang` then averages the 2 × 2 samples each atlas texel covers: colour in linear light, the normal renormalised, depth, and the share covered as coverage. Barriers carry the copy to the host; the baker reads it once the last row's Frame has passed its fence (`Swapchain.FramesInFlight` recorded Frames later).

`ImpostorAtlas.FinishRgba` dilates every empty texel to the nearest covered texel of its own frame by jump flooding, so filtering and mips never pull in black or a neighbour's colour; border texels take any. Each mip level scales its coverage so the share of texels passing the 0.5 threshold stays level 0's. `ImpostorAtlas.Encode` makes BC7 with the engine's encoder, and `Write` lays out the cache entry; `TryRead` rejects an entry cut short, of another version or of another size, which is then baked again.

The atlas's two textures stream in through `GpuStreaming` like any texture made in code. Their material, `MeshImpostor.Material`, is a cut-out with the albedo as base colour and the normal and depth as normal texture. The mesh's row gets its Impostor word (`ImpostorFrames.Word`: views, layout, atlas size) once both are whole.

A bake is deterministic on one GPU: two bakes into two empty caches write the same bytes (`ImpostorTests`). Across GPUs the raster may differ in its last bits, so an atlas from one GPU is reused on another rather than baked again.

## Draw

The cull treats a ready Impostor as Detail Level `Levels`: one command after the levels' commands, drawing the renderer's card mesh (four corners) with the Impostor's material in `ViewPass.ImpostorBucket`. In the Fade Band above Level 3's switch height, Level 3 and the Impostor both draw with complementary dither, as between any two levels.

`impostor.slang`'s vertex shader turns the camera into the mesh's axes, faces the card to it at the sphere's centre and grows it by `d / sqrt(d² − r²)` so it covers the sphere's outline in perspective. It picks the three frames around the view and their weights. The fragment shader intersects the view ray with each frame's plane, steps once to the stored depth, samples both textures there with one gradient for all three, and blends. Coverage is sharpened to a pixel's width and dithered as a mesh cut-out's; a fading instance also keeps or drops its pixel by its fade. The normal turns back into view axes, and the Shading Preset's `shade` and `ambient` light it. Light is stored as a mesh's: NaN to 0, at most 32,768.

The Impostor's metalness and roughness are Level 0's factors weighted by index count. A factor that multiplies a metallic-roughness texture counts as dielectric: a generated material's factor of 1 says nothing of its map, and an Impostor of bark lit as metal turns black. It is `Foliage` when any of Level 0's materials is, so its leaves pass light from behind, its bark too. It does not sway; the mesh calms to still before the fade band into it ([foliage.md](foliage.md#hand-over-to-the-impostor)).

## Constraints and limits

- `ImpostorRequest.Pivot` is unused: the card turns about Level 0's sphere's centre, as spike 1a's did.
- The Anime preset draws Impostors without outlines and has no Impostor golden.
- The `Occlusion` channel is not baked; the request must ask for albedo with coverage and normal with depth.
- Views: 2 to 255 a side, the atlas a power of two from 64 to 8192 texels, at least 4 texels a frame.
- The Impostor casts no shadow yet (slice 20) and has no alpha-to-coverage path for MSAA.
- The cull appends instances in no order, so the depth test rejects few hidden Impostor pixels before the fragment shader's nine samples: 100k cost 0.50 to 0.62 ms at 1440p against spike 1a's 0.5 ms bar, and spike 1a's own draw costs 0.58 ms unsorted against 0.30 ms front to back ([results](../plans/m3-results-forest.md#18-impostor-baking-and-drawing)). A coarse front-to-back order or a depth pre-pass is the next lever; the pre-pass is built (N1a), so an Impostor's frames are shaded once a pixel, though its pre-pass still samples them to test coverage.
- Far proxies (one per Surface Chunk) are not built in M3; the results file gives the measurement behind that.
