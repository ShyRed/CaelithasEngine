# Large-world research (CaelithasEngine)

Legend: [V] checked against the linked page or search summary this session. [M] from memory/secondary, verify. "calc" = computed from IEEE-754 (float32 24-bit mantissa, double 53-bit).

## 1. Coordinates
**Findings**
- Precision (calc): float32 spacing is ~0.06 mm at 1 km, ~1 mm at 10 km, ~8 mm at 100 km, ~6 cm at 1,000 km, ~64 m at 1e6 km. Double: ~30 um at 1 AU, ~1 mm at Neptune, ~1-2 m at 1 ly; a galaxy (~1e5 ly) does not fit one double.
- Jolt: float builds are accurate within ~5 km of origin; double builds stay accurate thousands of km out, 5-10% slower [V]: https://github.com/jrouwe/JoltPhysics/blob/master/Docs/Architecture.md
- UE5 LWC: double positions, camera-relative "Translated World Space" in shaders, convert as early as possible; emulated double (High+Low floats) replaced the old Tile(256k)+Offset type that jittered at tile edges [V]: https://dev.epicgames.com/documentation/en-us/unreal-engine/large-world-coordinates-rendering-in-unreal-engine-5
- Star Citizen: ~8 months to move to 64-bit world space; camera-relative rendering; not all code 64-bit; zone system instead of octree [V, secondary]: https://gamersnexus.net/gg/2622-star-citizen-sean-tracy-64bit-engine-tech-edge-blending , https://starcitizen.tools/Star_Engine
- Kitten Space Agency (BRUTAL): double-precision sim with own double math lib; hierarchy of right-handed celestial-centered frames up to CCI (inertial) [V partial]: https://forums.ahwoo.com/forums/kitten-space-agency/developer-updates/celestial-coordinate-frames-in-ksa.619/ , https://github.com/ahwootech/BRUTAL
- Space Engine mixes real catalogs with procedural fill, ~10 Gpc cube; internals undocumented in sources found [V]: https://en.wikipedia.org/wiki/SpaceEngine
- Elite Stellar Forge: ~400 billion systems built by simulated accretion, ~160k real systems seeded; coordinate scheme not public [V, fan wiki]: https://elite-dangerous.fandom.com/wiki/Stellar_Forge
- Outerra: see section 2. Book on vertex-transform/depth precision: https://outerra.blogspot.com/2011/07/book-3d-engine-design-for-virtual.html

**Recommendation**
- `UniversePos = (long3 sector, double3 local)` for galaxy scale (cells ~1 pc/8 ly; int64 allows multi-galaxy), renormalise on cell exit.
- In a system: double3 metres relative to the star barycentre. Per-body frames: body-centred inertial -> body-fixed -> local tangent, named as in KSA, each a double `Frame` (translation + double quaternion) cached per tick.
- Render camera-relative: subtract in double on CPU, upload float offsets. Rebase float-only subsystems when >2-5 km from origin.
- Stars are rendered as direction+magnitude on a sky sphere, never at true distance.

**Gotchas**: convert to float only after subtracting. Compose frames from the player's frame, not through the galaxy root. World-space matrices lose precision on GPU even with double inputs.

## 2. Depth
**Findings**
- Reversed-Z with float depth makes finite vs infinite far plane equivalent; Reed: use float depth + reversed-Z always [V]: https://www.reedbeta.com/blog/depth-precision-visualized/
- Outerra: reversed float32 is slightly better than 24-bit log; 32-bit log is ~20x finer but needs gl_FragDepth (kills early-Z); vertex-only log breaks large near triangles [V]: https://outerra.blogspot.com/2012/11/maximizing-depth-buffer-range-and.html , https://outerra.blogspot.com/2013/07/logarithmic-depth-buffer-optimizations.html

**Recommendation**: reversed-Z, D32_SFLOAT, infinite far, near ~0.1 m (Vulkan [0,1] clip). Optional two-layer split (far: planets/stars/atmo; near: terrain/ships) with a depth clear between; skip log depth.

**Gotchas**: clear to 0, compare GREATER, fix shadow conventions; no UNORM depth with reversed-Z; blend atmosphere at the layer boundary.

## 3. Terrain LOD and generator interface
**Findings**
- CDLOD: quadtree, LOD by exact 3D distance, vertex geomorphing for continuous transitions, draws from source heightmap like clipmaps [V]: https://aggrobird.com/files/cdlod_latest.pdf
- Skirts/stitching (chunked LOD, Ulrich 2002) and tessellation limits/crack issues [M, not fetched]. Planetary multi-res survey: https://arxiv.org/pdf/1803.04612

**Recommendation**
- Cube-sphere, 6 quadtrees, node = (face, level, x, y); select by distance to node bounding sphere (double, camera-relative).
- Generator interface works on nodes: `IPlanetSurface { Bounds(NodeId); Task<NodePayload> Build(NodeId, ct); }`. Height generators return height+normal+material tiles (R32F, 65x65 + border) displaced on a shared grid mesh. Voxel/dual-contouring generators return meshes for surface cells (radial 3rd axis). Gas giants return a volume descriptor for a raymarch pass. One shared streaming layer: priority by screen-space error, job system, LRU by NodeId, async upload, parent kept until children ready.
- Sample noise by unit-sphere direction in double; emit float relative to a per-node origin.

**Gotchas**: cracks from different neighbour levels or differently-sampled noise: limit level delta to 1 or morph. Face-edge normals need neighbour borders. Physics collision tiles must come from the same generator and positions as visuals.

## 4. Atmosphere and clouds
**Findings**
- Bruneton: precomputed scattering tables (transmittance, single/multiple scattering, irradiance), ozone and custom density profiles, mapping reparametrised for other planets [V]: https://ebruneton.github.io/precomputed_atmospheric_scattering/ (licence: check the repo).
- Hillaire 2020: small per-frame LUTs (transmittance, multi-scattering, sky-view, aerial-perspective volume), no 4D precompute; space to ground; sizes ~256x64, 32x32, 192x108, 32^3 [M]: https://sebh.github.io/publications/egsr2020.pdf (too large to fetch), https://github.com/sebh/UnrealEngineSkyAtmosphere
- Nubis: SIGGRAPH 2015/2017/2022 (Nubis Evolved)/2023 (voxel Nubis^3) [V]: https://advances.realtimerendering.com/s2022/index.html , https://advances.realtimerendering.com/s2017/Nubis%20-%20Authoring%20Realtime%20Volumetric%20Cloudscapes%20with%20the%20Decima%20Engine%20-%20Final%20.pdf

**Recommendation**: Hillaire-style LUTs driven by per-planet `AtmosphereDesc` (scale heights, coefficients, radii); recompute only on parameter change, nearest planet only. Same LUTs for space limb and terrain aerial perspective. Gas giants: custom (banded/flow noise layers over a deep atmosphere profile; no source found). Clouds: Nubis-style 2.5D, low-res raymarch + temporal reprojection.

**Gotchas**: planet-radius-scale floats: work in planet-relative km in shaders. Mismatched LUTs between sky and terrain break the horizon.

## 5. Galaxy and stars
**Findings**
- Gaia data: CC BY-NC 3.0 IGO plus acknowledgement; check per release [V via search]: https://www.cosmos.esa.int/web/gaia-users/credits , https://gea.esac.esa.int/archive/documentation/GDR1/Miscellaneous/sec_credit_and_citation_instructions.html
- HYG: CC BY-SA 4.0 (data stays SA; code can be MIT) [V via search]: https://www.astronexus.com/projects/hyg , https://github.com/astronexus/HYG-Database/blob/main/hyg/README.md

**Recommendation**
- `seed = hash64(galaxySeed, sx, sy, sz)`, integer hash + counter-based RNG (SplitMix/PCG). Star id = (sector, index); the system regenerates from it, so every star is visitable.
- Density = exponential disc + bulge + log-spiral arm modulation; Poisson star count; masses from an IMF (Kroupa), then luminosity/temperature/colour from main-sequence relations (cite equations in code) [M].
- Render: instance buffer of (direction, absolute magnitude, colour); apparent magnitude per star; HDR point sprites with PSF, adaptive magnitude cut; far cells as aggregated glow.
- Real catalogs as an optional separately-licensed data pack to keep the MIT repo clean; they override procedural stars in their cell.

**Gotchas**: float RNG differs across platforms, use integer hashing and a `GenVersion` in saves. Generate planets only when inside a cell's inner radius. Use float16/32 HDR targets.

## 6. Physics and orbits
**Findings**
- `JPH_DOUBLE_PRECISION`: only positions/transforms (`RVec3`, `RMat44`) double; velocities, rotations, shapes, solver float; ~5-10% cost; defines and serialization must match everywhere; allocators align to `JPH_RVECTOR_ALIGNMENT` [V]: https://github.com/jrouwe/JoltPhysics/blob/master/Docs/Architecture.md , https://jrouwe.github.io/JoltPhysicsDocs/5.1.0/md__docs__a_p_i_changes.html
- Kepler: Newton on M = E - e sin E (elliptic), M = e sinh H - H (hyperbolic) [M]: https://en.wikipedia.org/wiki/Kepler%27s_equation

**Recommendation**
- Build Jolt with DOUBLE_PRECISION=ON (verify BRUTAL's binding supports it). One `PhysicsSystem` per active frame (planet surface, vessel interior, space); only the player's frame plus nearby vessels simulate; hand off via the double `Frame` chain.
- Orbits: store (a, e, i, Omega, omega, M0, epoch, parent). `M = M0 + n(t - t0)`, Newton (E0=M for e<0.8 else pi, tol 1e-12; hyperbolic variant for e>1), perifocal -> parent frame, add parent position recursively. Pure function of time, so warp/save are free. Time as double seconds.
- Patched conics: r_SOI = a (m/M)^(2/5) [M]; ships switch parent at SOI crossing; planets stay fixed Kepler.

**Gotchas**: Jolt has no automatic origin shift (move every body yourself); prefer double build. Float velocities at orbital speeds lose precision: keep fast objects on rails. Many NuGet Jolt wrappers are float builds. Bound solver iterations for e near 1.

## Open items
Read KSA frames article fully; Hillaire paper LUT sizes; Frontier/Space Engine talks; CDLOD seam details; Gaia licence for the shipped release.
