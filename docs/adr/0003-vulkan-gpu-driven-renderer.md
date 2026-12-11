# A Vulkan 1.3 renderer: GPU-driven, bindless, clustered forward

The renderer targets Vulkan 1.3 as its floor, and uses 1.4 features when present. It uses:

- Dynamic rendering, synchronization2, timeline semaphores, buffer device address and bindless descriptor indexing.
- A render graph.
- Compute culling with two-pass Hi-Z occlusion and indirect-count draws.
- Clustered forward shading.
- Slang shaders compiled at run time, behind a two-layer cache: SPIR-V by content hash, then a validated per-GPU pipeline cache.

Mesh shaders, ray tracing and descriptor buffers are optional paths, never requirements.

We chose clustered forward over deferred because Shading Presets (Photoreal, Anime and others), MSAA, transparency and VR all get simpler. Deferred would push every preset into one G-buffer layout.

## Considered options

- An OpenGL fallback. Rejected: it would double every rendering feature.
- WebGPU. Rejected: web is a non-goal.
