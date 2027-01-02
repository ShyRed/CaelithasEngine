# CaelithasEngine

A code-first 3D engine for games set in a universe at true scale: walk on a planet, fly to its moon, and travel to any star you can see in the night sky. This glossary is the shared language for code, docs, issues and prompts. If a word here has an _Avoid_ list, use the bold term instead.

## Universe

**Universe**:
Everything a game can reach, organised as Galaxies of Star Systems. It is generated from one Seed, so it is effectively unbounded.
_Avoid_: world (that is the ECS World), map

**Galaxy**:
A collection of Star Systems laid out by a Galaxy Generator. A Universe holds one or more.

**Star System**:
One or more stars and the Orbital Bodies that move on Rails around them. Always write the full term.
_Avoid_: system (alone), solar system (unless it is ours)

**Orbital Body**:
Anything with a mass and a Surface that sits on Rails in a Star System: a planet, moon, gas giant or asteroid. A star is the root body of its Star System.
_Avoid_: planet (that is one kind), celestial, CB

**Rails**:
The fixed path an Orbital Body follows, computed from its orbit and the time. Nothing pushes it off its path.
_Avoid_: orbital simulation, n-body

**Universe Time**:
The one clock that places every Orbital Body on its Rails. The Authority owns it, and time warp changes its rate.
_Avoid_: game time, world time

**Time Warp**:
Running Universe Time faster than its normal rate at the player's request, eased in and out, so hours of the sky pass in seconds.
_Avoid_: fast-forward, time skip (a skip jumps without passing through)

**Rise Search**:
Finding a place and a Universe Time on a body's surface where its moon rises a set time before its sun, both limbs on the horizon. A scene such as a pre-dawn moonrise starts there.
_Avoid_: sunrise finder, ephemeris (that is a table of positions)

**Universe Position**:
An exact location anywhere in the Universe, written relative to a Reference Frame.
_Avoid_: world position, global position

**Sector**:
A cube of a Galaxy, a few light-years across, that is the unit of star generation and the coarsest step of a Universe Position.
_Avoid_: cell, grid square

**Reference Frame**:
A coordinate space attached to something that moves or rotates: a Galaxy, a Star System, an Orbital Body (rotating with it) or a ship. Frames nest.
_Avoid_: space (alone), coordinate system

**Zone**:
A bounded volume inside a Reference Frame where entities get full simulation: physics, animation and full-detail rendering. Each Zone has its own origin.
_Avoid_: region, cell, chunk (a chunk is a Surface's streaming unit)

**Surface**:
The matter of an Orbital Body: solid terrain, voxels, liquid, gas or a mix. Its Atmosphere is separate.
_Avoid_: terrain (that is one kind), landscape, ground

**Surface Chunk**:
One streamable piece of a Surface at one Detail Level, with its own mesh, collision and navigation data.
_Avoid_: tile (a navmesh tile is built from a Surface Chunk), patch

**Node**:
One square of a body's cube-sphere quadtree: a cube face, a Detail Level and a position in that face's grid. A Surface Chunk holds one Node's data, and neighbouring Nodes differ by at most one Detail Level.
_Avoid_: cell (S2's word), quad, patch, tile

**Level Error**:
A bound, in metres, on how far a Detail Level's drawn Surface lies from the true ground, one value per level from the Surface's Recipe, for the body's ordinary ground. Selection splits a Node where its Level Error shows more than the pixel error, unless its points are close together on screen anyway. The nominal vertex spacing is not it.
_Avoid_: geometric error (in prose), screen-space error (that is the Level Error seen from a distance)

**Node Error**:
The same bound within one Node, where something deep and narrow such as a river's channel makes its ground rougher than the body's. It comes from the Recipe too. From twice the Level Error on, that Node splits farther away than others of its level, and those around it as far as balancing needs.
_Avoid_: local error, vertex spacing (what "node error" once meant)

**Atmosphere**:
The air around an Orbital Body that scatters light, carries sound, causes drag and holds weather.

**Bake**:
The generation of an Orbital Body's Body Map from its Recipe: height from plates and large Stamps, then the annual Climate, then drainage, erosion and the River Network, then Biomes. It is Gameplay Output, runs while the game plays when a body is approached, and is cached in the Asset Cache. A game with a few fixed bodies may also cook it ahead. Other bakes say what they bake (an Impostor Atlas, a Leaf Cluster).
_Avoid_: world generation, simulation (it runs once, not over time)

**Body Map**:
An Orbital Body's cube-sphere maps that the Bake writes: height, drainage, Climate and Biomes. It comes in tiers, coarsest first: the whole body coarsely, then a Bake Region at a time finely. Surface Chunks add finer detail on top.
_Avoid_: world map, heightmap (it holds more than height), planet texture

**Relief**:
How high an Orbital Body's ground rises and falls, as a parameter of its Recipe: times the heights it has otherwise. 0 is a smooth ball.
_Avoid_: height scale, amplitude, bumpiness

**Coarse ground**:
An Orbital Body's Surface before its exact ground exists: the coarse tiers of its Body Map with noise finer than their cells. It is for looking only: nothing stands on it, is placed on it, collides with it or is saved with its height.
_Avoid_: preview terrain, low-detail terrain (a far Detail Level of exact ground is coarse too), placeholder

**Exact ground**:
An Orbital Body's Surface as it stays: what things stand on, are placed on, collide with and are saved on. A generated body gets it a Bake Region at a time, in place of its coarse ground.
_Avoid_: fine terrain, final terrain, high-detail terrain

**Resting**:
What a generated Orbital Body does while nobody wants it and memory is short: it has let go of its Body Map and ground, and keeps only the heights of its first shape, to be seen by. Wanted again, it gets them back with the same bits.
_Avoid_: unloaded, evicted (a region or a cache entry is), asleep

**Bake Region**:
A square part of an Orbital Body whose Body Map is refined at once, where someone goes. It is made from the coarse map alone and mixed with its neighbours where they meet. It is not a Surface Chunk, which is far smaller.
_Avoid_: tile, sector, zone (a Zone is a simulation volume)

**Archipelago**:
A stretch of shallow sea thick with small islands, a Landform: hill country whose floor lies under the sea. It is one layer of the Body Map, and the ground alone holds the islands.
_Avoid_: Island group, island cluster

**Lookout**:
A place on an Orbital Body with something to see, and the way to look from it, such as where a traveller lands. Found by a search with a game's own wishes.
_Avoid_: viewpoint, vista, view (a View is a camera's), landing (somebody's arrival)

**Landform**:
A recognisable shape of the ground, such as a crater, volcano, canyon, dune field or glacial valley, made by a Stamp or by a Bake process. A game can pin one by name and position.
_Avoid_: feature (that is a host Feature), POI

**Plate**:
One of the pieces an Orbital Body's crust is divided into. Large ones carry the continents. Where two close, a **belt** of mountains or an arc of islands rises, and where they part, a ridge or a rift opens. The Bake makes plates first and moves them once, in closed form.
_Avoid_: tile, cell, region

**Stamp**:
A Landform placed as a pure function with a finite reach and known height range, such as a crater or a volcano. Stamps smaller than a Body Map cell are evaluated per Node without the Bake; larger ones go into the Bake before erosion. Each kind combines by a rule whose result doesn't depend on the order they are found in: the highest volcano counts, a newer crater replaces an older one.
_Avoid_: decal, brush, splat

**Resurfacing Age**:
How long an Orbital Body's surface has kept its craters, which sets the density of crater Stamps: old for the Moon, young for Earth. Derived from the body and overridable.
_Avoid_: crater count, planet age

**River Network**:
The rivers of an Orbital Body as smoothed curves with discharge, width and a water surface that never rises downstream, derived from the Body Map's drainage. One pure function carves them into Surface Chunks, so heights, collision and the liquid layer agree.
_Avoid_: river mesh, river spline (alone), flow map (that is drawn)

**Unevenness** (of rivers):
How much a river's width changes along its way and its banks stray from an even line, as a share of what Earth's rivers do. Where it is wide it is shallow, so an uneven river has fords. At 0 it is a canal.
_Avoid_: noise (of a bank), roughness (that is the ground's), wobble

**Side Arm** (of a river):
A part of a large river that leaves it and comes back some kilometres on, with a share of its water. The land between it and the main arm is an island. A river that comes from elsewhere is a side river.
_Avoid_: branch (that joins and doesn't leave), channel, fork, delta (its arms don't come back)

**Liquid Layer**:
The liquid part of a Surface: at every direction the level it stands at, its Liquid Kind and its flow, or none. Liquid shows where the level is above the ground; the level itself goes on under dry land. Drawing, buoyancy and audio all read it (`ISurface.SampleLiquid`).
_Avoid_: water level (alone), sea (that is one case)

**Liquid Kind**:
What a body's liquid layer is made of, with the density, viscosity, refractive index, absorption, back-scatter and freezing point that buoyancy, waves and drawing read: water, and later methane or lava.
_Avoid_: water type, fluid

**Lasting Ice**:
Ice on a body's sea, lakes and rivers that no summer melts and that is thick enough to carry: the ground there is its top. A body has it only if its Recipe asks.
_Avoid_: sea ice, lake ice (each is one case), ice (alone: glaciers are ice too)

**Climate**:
An Orbital Body's long-run weather: temperature, moisture, rainfall, prevailing winds and storm statistics. The Bake stores its annual mean and seasonal swing; the season comes from Universe Time.
_Avoid_: weather (that is what happens on one day), environment

**Biome**:
The kind of ground and life the Climate and height give a place on a body with life, picked from a Whittaker-style table. It sets the ground's materials and the Scatter rules. One row of the Surface Class table.
_Avoid_: zone (a Zone is a simulation volume), region, ecosystem

**Surface Class**:
What covers the ground at a place on any Orbital Body: a Biome where there is life, otherwise regolith, ice, lava plain, dune sea and so on. The first row of the table in the body's Recipe that fits the place, so alien bodies change rows, not code.
_Avoid_: terrain type, ground type

**Ground Patterns**:
One tiling texture, made once by a Generator, that tells where plants grow, how rock is weathered, its cracks and how high crowns stand. A terrain reads it on the ground of Surface Classes that are wooded, weathered or overgrown.
_Avoid_: noise texture, detail map, splat map

**Weather System**:
One low with its fronts, area of rain or convective cell, placed by the Seed in a ring of latitude that the wind carries round the body, with a fixed track and lifetime, so its state at any time is a closed-form function. Weather is the sum of the Weather Systems near a place, on top of its Climate.
_Avoid_: storm (one kind of it), weather event, weather state

**Weather Kind**:
A family of Weather Systems a body can have, such as fronts and convective cells on an Earthlike body or dust storms on a Mars-like one. The Weather Recipe lists a body's.
_Avoid_: weather type, weather preset

**Weather Override**:
A small replicated record that forces weather on an area for a time, such as a spell's storm: an area, ramps in and out, and the wind, rain or temperature to set. With lightning strikes, the only weather state that is sent.
_Avoid_: weather event, forced weather

**Weather Map**:
The cube-sphere texture the renderer builds on the GPU from the weather's Gameplay fields: cloud coverage, precipitation and cloud type. Clouds, rain and fog read it. It is Visual Output.
_Avoid_: cloud map, weather texture

**Star Id**:
A star's address in a Galaxy: its Sector and its index there, which names its Star Tier. The star's Seed comes from it, so the star in the sky and its Star System are the same, and a save stores only the Star Id and the Generator Version.
_Avoid_: star index (alone), catalogue number

**Stellar Population**:
What kind of star a Seed gives: a mass from the initial mass function and an age, so stars that have outlived the main sequence come out as giants, white dwarfs and remnants. Star Systems and the Galaxy share it.
_Avoid_: star distribution, IMF (that is only the masses)

**Star Tier**:
The stars of a Stellar Population whose brightest visual luminosity falls in one band, each band twice as bright as the one below. A Galaxy draws each Star Tier on its own, so a sky visits only the Tiers bright enough to show at each distance.
_Avoid_: luminosity class (that is the spectroscopic one), magnitude bin, layer

**Sector Block**:
A cube of Sectors, a power of two on each edge, over which one Star Tier's stars are drawn: bigger for brighter Tiers, one Sector for the faintest.
_Avoid_: cell, chunk, super-sector, octree node

**Habitable Zone**:
The range of distances from a star where a planet can hold liquid water, from the runaway greenhouse limit to the maximum greenhouse limit (Kopparapu).
_Avoid_: Goldilocks zone, HZ (in prose)

**Sky Object**:
Anything seen from far enough away that it renders as a point or disc of light. Every star in the night sky is a real Star System that can be visited.
_Avoid_: skybox, backdrop

**Glow Tile**:
A Sky Object holding the summed light, in one texel of a cube map around the observer, of the stars too faint to draw as points: together they are the band of the Galaxy.
_Avoid_: skybox, background stars, nebula

## Procedural content

**Feature**:
A package's switch on the app builder (`UseRendering()`, `UseEditor()`) that creates its services and registers its systems, settings and Debug Views. It names the Features it requires, and starts after them.
_Avoid_: module, plugin

**Settings**:
The choices a player or operator can change: records with defaults in code, saved as a JSON file that holds only what differs from the defaults.
_Avoid_: config, options, preferences

**Generator**:
A pure producer of content (a mesh, texture, material, creature, sound, Surface, Star System…) from a Recipe.
_Avoid_: builder, factory, spawner

**Recipe**:
The full input of a Generator: its Seed plus parameters. The same Recipe always gives the same output, so a Recipe is also the content's cache key.
_Avoid_: config, settings, preset (that is a Shading Preset)

**Starting Recipe**:
A complete, plain Recipe the engine ships for a game to start from and change, such as the watchtower and the cottage of the stone buildings. What a game may not want, such as ruin, is off in it.
_Avoid_: preset, template

**Pin**:
A value a Recipe sets directly instead of letting physics derive it, such as a moon's apparent size or orbital period. A pinned value wins, and checks it breaks are reported, not refused ([ADR 0023](docs/adr/0023-physics-derives-defaults-overrides-win.md)).
_Avoid_: override, cheat

**System Brief**:
What a game asks of a Star System: constraints to meet with physical values, such as a Habitable home or a Sky Feature, and Pins.
_Avoid_: system config, star system settings

**Sky Feature**:
A constraint that one body looks a set size from another's surface, such as the home's moon at 2.5°. The Generator meets it with physical values or reports the checks it could not meet; a Pin states the size instead.
_Avoid_: skybox element, decoration

**Constraint Check**:
A test of a generated Star System or Orbital Body against physics: Roche limit, Hill stability, a moon rising in the east, the Habitable Zone. It reports that it held, which Pin broke it, or that physics could not meet it; a game decides which outcomes are errors.
_Avoid_: validation, rule (alone)

**Golden Test**:
A test that pins the hash of a Generator's Gameplay Output for fixed Recipes, so any change in it is noticed and versioned. Visual Output is checked for purity and properties instead, and its pictures by the Drift Bound.

**Renderer Golden**:
A screenshot golden of a fixed scene that tests the renderer, drawn from Fixture Content and held to the pixel rule, so a Generator's look change never moves it.
_Avoid_: art golden

**Fixture Content**:
Meshes and maps frozen once from a Generator and kept beside the tests with their Provenance, for Renderer Goldens. Never regenerated to follow the Generator.
_Avoid_: test art

**Scene Golden**:
A screenshot golden of a single-Frame fixed scene of the sample's Generator art, compared by FLIP within a bound, that moves with the art's Look Revision.

**Gameplay Output**:
The part of a Generator's output that the simulation reads, that is saved or sent, or that feeds another Generator's Gameplay Output, such as ground heights, CPU Scatter placements and Tree Skeletons. It is exact on every machine: restricted arithmetic, Golden Tests and a `Version` ([ADR 0029](docs/adr/0029-exact-determinism-covers-gameplay-output.md)). Its types carry `[GameplayOutput]`.
_Avoid_: simulation data, authoritative output

**Visual Output**:
The part of a Generator's output that is only drawn, such as mesh Detail Levels, material maps, grass and Impostors. It is a pure function of its Recipe on one machine and build, may use float maths and the GPU, and may read Gameplay Output, never the other way round. Its types and code carry `[VisualOutput]`, which `CE0003` does not check.
_Avoid_: cosmetic output, render data

**Look Revision**:
The integer a Generator bumps when its Visual Output changes. It joins the cache key, not the Session handshake, and comes with refreshed Contact Sheets instead of new hashes. `Generator.LookRevision`, 0 by default.
_Avoid_: art version, visual version

**Seed**:
The number that picks one result out of everything a Generator can produce. Child Seeds are derived from parents, never drawn from a shared random source.

**Detail Level**:
One rendition of the same content at a set cost, from full detail down to an Impostor. On a Surface it is a Node's level.
_Avoid_: quality level, LOD (in prose; fine in code)

**Impostor**:
A cheap stand-in that looks like content from far away, rendered from views captured ahead of time.
_Avoid_: fake, billboard (a billboard is one kind of Impostor)

**Impostor Atlas**:
The texture pair an Impostor draws from: a grid of frames, each the content seen from one direction, with albedo and coverage in one texture and normal and depth in the other. Baked on the GPU on first use and kept in the Asset Cache.
_Avoid_: impostor texture, sprite sheet

**Impostor Frame**:
One view in an Impostor Atlas, a whole cell of its grid; a drawn Impostor blends the three Impostor Frames around the view direction, or shows the nearest alone where the settings ask for plain Impostors. Plain "frame" is fine inside Impostor code and docs, where no Frame is meant.
_Avoid_: view (in prose), tile, sprite

**Mesh Bundle**:
What every mesh Generator returns: four Detail Levels in the Cooked Mesh layout with Meshlets, bounds around all of them (around what is above the ground, for a tree), each level's cost, error and switch hint, a request for an Impostor, and colliders.
_Avoid_: LOD set, model, prefab

**Shape**:
A solid as parts and how they join, before there is any triangle: what a Generator builds a body, a vessel or a weathered stone with. `ShapeDraft` holds one, and a mesh is made of it.
_Avoid_: SDF, metaballs, CSG tree, model

**Loft**:
A part of a Shape that runs smoothly through a row of Stations: a trunk, a leg, a root, a jug's body.
_Avoid_: tube, sweep (one outline that follows a curve), generalised cylinder

**Station**:
A cross-section of a Loft: its middle, which way is up in it, and how far the skin reaches above, below and to the side. Places along a Loft are counted in Stations.
_Avoid_: ring (that is a mesh's), key, node (that is a Surface's)

**Blend**:
How wide two parts of a Shape flow into one another where they meet, or how round an edge is that a cut leaves, in metres.
_Avoid_: smoothing, fillet, smooth union

**Profile**:
A flat outline, with holes if need be, that is given depth: a wall with a window, a board, a plate. Its edges are exact, and its collider has the holes too.
_Avoid_: outline (the Anime preset's line), polygon, sketch

**Sheet**:
Rows and columns of triangles laid straight on a surface, with a thickness and hems if need be: a tunic, a banner, a helm, a bucket. For what is too thin for a Shape's grid. Not a Contact Sheet, which is a picture.
_Avoid_: patch, cloth (that is what it may look like), shell, surface (that is what it is laid on)

**Board**:
A piece of timber sawn square: a bench's seat, a beam, a post, a door's board. `BoardGenerator` makes it; a round log or a split one is cut wood, `WoodGenerator`'s.
_Avoid_: plank (one laid flat, in the sample), timber, lumber

**Staff**:
A long round shaft that stands on its foot, and what sits on it: a spear, a glaive, a paddle, or nothing on a walking staff. `StaffGenerator` makes it from its length, its head's outline and what is wound round it.
_Avoid_: pole (a body's, or the way a knee points), weapon (a game's rule), polearm

**Vessel**:
A hollow thing of clay turned on a wheel: a jug, a bowl, a storage pot. `VesselGenerator` makes it from its outer line, its wall and its handles.
_Avoid_: vase, container (that may hold items in a game), ship

**Shape Class**:
The family a rock Recipe starts from (Boulder, Slab, Pebble or Cliff Chunk): which signed distance field its Generator builds, with that family's default size, fractures, strata and budgets.
_Avoid_: rock type, archetype, preset (that is a Shading Preset)

**Texture Graph**:
An immutable C# value of tileable, pure ops over float tiles (noise, Worley, waves, gradient, splat, blend, warp, blur, levels, map, height-to-normal, curvature, height-to-AO) that a material Recipe carries. Every op tiles by a whole period, so the maps it makes repeat without seams.
_Avoid_: shader graph, node graph (alone), substance

**Material Bundle**:
What a material Generator returns: tileable float maps at one size, namely albedo with alpha, a two-channel normal, height, and occlusion, roughness and metallic packed in glTF order. Golden hashes and cache keys cover these maps; their block-compressed form is made from them on the worker.
_Avoid_: material set, texture set, PBR set

**Tree Skeleton**:
The limbs and nodes a tree or bush Generator grows before any mesh: each node's position, pipe-model radius and wind lever, each limb's parent, order, length, phase and light. Every Detail Level, the Wind Words and the colliders come from this one skeleton, so they agree.
_Avoid_: rig, armature, bones (nothing skins to it)

**Self-Organising Growth**:
How a tree's Tree Skeleton grows (Palubicki et al. 2009): buds compete for light through a shadow grid, resource follows the light with apical control, and a limb whose light per internode falls under its Recipe's shedding threshold is shed. Crowns thin inside, and a tree whose Light Context puts it inside a stand keeps a clear bole. Its Species Architecture shapes it.
_Avoid_: procedural growth, L-system (it is not one)

**Species Architecture**:
A tree species' branching rules in its Recipe, after Hallé and Oldeman's models: for the trunk, the limbs and the twigs, whether an axis is monopodial or sympodial, branches continuously or in whorls, at what angle and divergence, and how gravity bends it young and old; with apical control, the shedding threshold and the reiteration age.
_Avoid_: tree style, branching preset

**Light Context**:
The coarse light a tree's Recipe grows it in: open, at a forest edge (shaded from one side) or in a stand's interior. It stands in for real neighbours, so trees stay instanced and cached; a forest picks one per tree from the stand's density.
_Avoid_: neighbourhood, competition map

**Root Flare**:
The widening of a tree's trunk towards the ground, which goes on below it so a slope meets bark. The tree mesher lays it on the trunk's lowest rings; it is not in the Tree Skeleton.
_Avoid_: trunk flare, butt swell, root collar

**Surface Root**:
A root that leaves the trunk inside its Root Flare, shows briefly along the ground and dives below it. In a Tree Skeleton it is an order-0 limb on the trunk, so it never sways and bears no leaves.
_Avoid_: root branch, root limb

**Buttress**:
A Surface Root whose rings are much taller than wide near the trunk, a plate whose top edge reaches the Root Flare's top.
_Avoid_: plank root, buttress root (in prose; fine as the botanical term)

**Leaf Cluster**:
A twig of several leaves, or a spray of needles, drawn as one cell of a leaf atlas, so one tree leaf card shows many leaves. A tree's cards each hold one Leaf Cluster, as many as its leaf area needs, and the merged cards of its coarser Detail Levels show a dense cell of several. Bushes keep one leaf per card. The Twig Generator grows real twigs from a species' leaves and bakes them into the atlas's cells.
_Avoid_: cluster (alone: that is a Meshlet or an Instance Group), leaf clump (a Clump is grass), foliage cluster

**Clump**:
What one grass Generator run makes and one GPU Scatter instance draws: a few blades, and any flower stems with their heads, rooted in one small disc. Density comes from how many Clumps Scatter places, not from blades per Clump. The sample draws none since N6c-2: its grass is blades and Grass Cards.
_Avoid_: tuft, patch, grass instance (alone)

**Grass Card**:
A flower head on its stem, or a fallen leaf, that the grass's blade pass keeps from a blade's candidate and roll, in a band below the blade's, and draws as one camera-facing quad from the head atlas. Cards have no candidates of their own, so they never outnumber the blades. `FlowerHeadGenerator` makes the atlas.
_Avoid_: grass item, debris item, flower billboard

**Grass Contact**:
One thing that presses on the grass in one Frame, such as a foot or a wheel: where it meets the ground, how it moves, its radius and its weight. The game adds each one again every Frame while it touches the ground (`Renderer.GrassContacts`).
_Avoid_: grass collider, interactor, trampler

**Grass Field**:
Per Surface Chunk, where grass grows and how: density, height, the weights of up to four kinds of grass, flower drifts and the crowns' litter, in texels on the chunk's lattice. It is built from Gameplay Output alone (the ground, and the CPU Scatter's trunks, rocks and crowns), never from a View, and it is Visual Output: nothing in the simulation reads it. `SurfaceGrass.Build` writes it.
_Avoid_: grass map, density map (alone), splat map, grass mask

**Interaction Field**:
How far the grass around the first View's camera is pressed down (its **press**) and which way it lies (its **lay**), written from the Frame's Grass Contacts and rising again over seconds. Blades and flower heads read it. It is Visual Output: gameplay never reads it.
_Avoid_: trample map, bend map, displacement texture, grass collision

**Ground Cover map**:
The renderer's view from above of the drawn Grass Fields around the first View's camera: the sward's colour, its cover and the litter that shows, on a plane kept still between anchors. The terrain reads it, so the ground under and past the blades is grass-coloured and the hand-over from blades to ground does not show; past it the terrain's own sward colour stands in. Visual Output, rebuilt from the fields. Not the `GroundCover` grass Recipe, a Clump of low leaves.
_Avoid_: grass map, cover texture, terrain tint (alone)

**Wind Word**:
Four unorm8 bytes of wind data per vertex of a tree, bush or grass Clump, in vertex colour: branch lever (0 on the trunk and its Surface Roots, 1 at the tips), phase, flutter (0 on bark, 1 at a leaf's tip) and size. The renderer's wind shader reads only these and the tree's stiffness.
_Avoid_: wind weights (alone), vertex colour (for this data), pivot data

**Instance Group**:
Instances that share a Reference Frame and an origin, such as a Zone's or a Surface Chunk's: their records hold float offsets from that origin, and each View works out one camera-relative transform for the whole group. A `MeshInstance` is a group of one.
_Avoid_: batch, cluster (a cluster is a group of triangles)

**Fade Band**:
The range of screen heights just above a Detail Level switch, 10% wide, where an instance draws in both levels with complementary dither, so the switch fades as the camera moves. It keeps no timer or state.
_Avoid_: cross-fade (implies a timer), hysteresis, LOD blend

**Stone Recipe**:
What stones lie on a body's ground: their kinds, sizes, how much of the ground they cover and where, such as a stony desert or scree below cliffs. It gives a Scatter's layers and the rocks they show.
_Avoid_: rock scatter, debris field

**GPU Scatter**:
The renderer's placement of a visual-only Scatter Layer, such as grass, Node by Node in compute and straight into the instance pool, from the same hash as the CPU Scatter. `SurfaceScatter.PlaceMirror` is its CPU twin, which tests check it against cell by cell. It never feeds gameplay, and the cull thins it by distance.
_Avoid_: GPU grass (alone), procedural instancing

**Hi-Z Pyramid**:
A View's depth reduced to coarser levels, each texel the farthest depth of what it covers, that the cull tests bounding spheres against to skip instances and terrain Nodes hidden behind what is already drawn.
_Avoid_: HZB (in prose; fine in code), depth mips, occlusion buffer

**fBm**:
Fractional Brownian motion: octaves of noise summed, each at twice the frequency and half the amplitude of the one before.
_Avoid_: fractal noise, octave noise

**Float Twin**:
The C# `float` copy of a GPU noise function, in the shader's order of operations, so CPU and GPU results can be compared bit for bit. The `double` path stays the reference for content.
_Avoid_: CPU mirror, shadow implementation

**Parity Probe**:
A compute readback of noise at fixed points, graded against the Float Twin and the `double` path. It grades a GPU **Exact** (bit-equal to the Float Twin, but for flushed denormals), **Bounded** (within tolerance of `double`) or **Failed** (a hash differs, or out of tolerance). 64 points run at start-up, 4,096 in the nightly.
_Avoid_: noise check, GPU validation

**Continents**:
The low-frequency noise layer of a terrain Surface that decides where land and sea are. Detail adds relief on top.
_Avoid_: landmass map, macro noise

**Generation Scheduler**:
The front end that runs Generator work on the Generation Pool, best priority first and cancellable, merges requests for one Recipe into one run, serves output an earlier run stored in the Asset Cache, and returns results for Integration (`GenerationScheduler`). Surface Chunks have their own front end on the same pool (`SurfaceChunkScheduler`).
_Avoid_: job system, worker pool

**Generation Pool**:
The one set of below-normal engine threads that every kind of generated content runs on, Generators, Surface Chunks and Scatter Nodes alike, by band (Ground, then Placement, then Assets), then priority (`game.Generation`, `GenerationPool`). It is held while the Authority catches up and takes more cores in menus.
_Avoid_: thread pool, worker pool

**Integration**:
Taking finished background work into the owner thread's state, such as uploading a built Surface Chunk, within a budget per Frame. A cancelled request is never integrated.
_Avoid_: commit, apply

**Scatter**:
The rule-driven placement of many instances (trees, rocks, grass, creatures) over a Surface.
_Avoid_: foliage painting, spawning (spawning creates live entities)

**Scatter Layer**:
One kind of Scatter, such as trees, bushes or rocks, with its own spacing, density, masks and variants. It keeps its clearance from every earlier layer's instances. A GPU layer (grass, flowers) comes after every CPU layer and is placed by the GPU Scatter.
_Avoid_: pass, channel

**Asset**:
Content the engine can load by name: imported from a file or produced by a Generator. Either way, the engine can cache and stream it.

**Asset Cache**:
Stored compiled or generated Assets (shaders, meshes, textures), keyed by what produced them, so they are not built twice.

**Ladder**:
A short list of Recipes for one Asset, coarse to fine, requested together, such as a material at 64² and then 1024². Each rung is an ordinary Recipe with its own cache key; every coarse rung runs before any fine one.
_Avoid_: tier, LOD chain

**Stand-in**:
What draws in place of a generated Asset that is not ready yet: a ready sibling variant of the same species, or the Asset's own coarser rung. Nothing made from a Stand-in is cached. Not an Impostor, which is the content's own far form.
_Avoid_: placeholder, fallback mesh

**Readiness**:
How far one kind of generated content has arrived in a region, on one scale for every kind, in three steps. **Placed:** its Gameplay Output in its near reach exists, such as ground points, placements, colliders or a Body Map. **Visible:** everything placed in that near reach shows or plays itself or a Stand-in; for ground, that what is drawn there is its exact ground and no longer changes. **Settled:** everything in its whole reach is at the rung and Detail Level its Views want. Each kind names its near reach: a forest's is where its trees draw as meshes before their Impostors take over. Tests wait on the step they need; the Frame never waits.
_Avoid_: loaded, done

**Pack**:
One file of cooked Assets that a game ships (`.cpack`), read by `PackSource` and written by `Cook`.
_Avoid_: archive

**Importer**:
What turns one source file into cooked Assets, such as a PNG into a KTX2 texture. It has an id and a version; `Cook` keys its output in the Asset Cache by both.
_Avoid_: converter, processor

**Cook Lock**:
`cook.lock.json`, committed beside a folder of sources: each source's content hash, Importer, version and key, and its cooked outputs with what the Importer reports about each (a texture's format, a sound's channel layout and length). `Cook --check` compares the sources with it.
_Avoid_: import manifest, `.import` file

**Cooked Mesh**:
A mesh as `Cook` writes it from a glTF model (`.mesh`, read by `MeshFile`): optimised vertices and indices, a Submesh per glTF primitive, Meshlets, materials and bounds. The game loads it, never the glTF.
_Avoid_: model file, runtime mesh

**Submesh**:
One draw range of a Cooked Mesh with one material: a run of its indices and of its Meshlets.
_Avoid_: primitive (glTF's word for its source), section, mesh part

**Meshlet**:
A small cluster of a Cooked Mesh's triangles, at most 64 vertices and 124 triangles, with a bounding sphere and a normal cone, so the GPU can cull it on its own.
_Avoid_: cluster (alone), chunk (Surface Chunks are terrain)
**Texture Kind**:
What a texture source holds, read from its name, or set in `cook.settings.json` or by the glTF material slot that uses it: sRGB colour, linear data (roughness, ambient occlusion), a normal map (OpenGL style, or DirectX style with green flipped), or HDR. It decides the mips, the block format (BC7, BC5 or BC6H) and the colour space.
_Avoid_: texture type, usage, preset

**Provenance**:
The record of where a shipped Asset came from: author, source, licence, changes, and whether AI made it.
_Avoid_: attribution (that is one part of it), metadata

**Credits**:
Who made the code and Assets a game ships, and under which licences: each engine package's Credits manifest (`notices/notices.json`), the Provenance of its Assets, and every package's licence files, read from the `notices/` folder beside the game.
_Avoid_: about box, third-party notices (those are the files it reads), licences screen

## Rendering

**View**:
One camera rendering into one target: a window, a splitscreen part, a VR eye or an editor panel.
_Avoid_: viewport (that is the ImGui and Vulkan term for the target rectangle)

**Camera**:
Where a View looks from: a Universe Position, an orientation, a field of view and a near plane. Several Views may share one.
_Avoid_: eye (a VR View's camera is still a Camera), viewpoint

**Local Light**:
A light at a place, such as a torch, a campfire or a lamp, that fades with distance and ends at its reach. A game adds and moves it.
_Avoid_: point light, dynamic light, light source (the sun is one too)

**Shading Preset**:
A named art style that decides how lit surfaces look, such as Photoreal or Anime. Materials stay the same when the preset changes. Each View has one; it brings a Shading Model, Post Effects and whether it draws Outlines.
_Avoid_: style, look, shader set

**Shading Model**:
The Slang struct a Shading Preset's module exports as `ShadingModel`, implementing `IShadingModel` (`shade`, `ambient`, `shadow`, `transmitted`); the Views pass's shader is linked with it.
_Avoid_: lighting model, BRDF (that is Photoreal's part of it), shader variant

**Outline**:
The Anime preset's dark line around a mesh: an inverted hull drawn behind each solid mesh, plus lines from the View's depth at creases and silhouettes, drawn right after that View.
_Avoid_: stroke, ink, edge highlight

**Shadow Cascade**:
One of the sun's shadow maps, a layer of one array: an orthographic box around a slice of the first View's frustum, fitted by a sphere and snapped to whole texels, that the Views' receivers read. Up to four, nearest first. Every one after the first is cached, and at Shadow Quality Low the first too: it keeps what it drew, scrolls as the camera moves and redraws only what changed.
_Avoid_: shadow map (the image; a cascade is its fit and its layer), CSM split, shadow level

**Still Map**:
A cached Shadow Cascade's second map while something moves in it: it holds the shadows of what stands still alone, so that where something moves the first map takes them from there and draws only what moves.
_Avoid_: static shadow map, base map, shadow backup

**Caster Level**:
A mesh's optional extra level that only the cached Shadow Cascades draw, never the Views: opaque and still, so it casts with no alpha test and no wind, keeping the mesh's silhouette within its last Detail Level's budget. A tree's is its Level 3 with solid, shrunk leaf cards.
_Avoid_: shadow LOD, shadow proxy, impostor caster

**Shadow Quality**:
How many Shadow Cascades draw, their map size, reach and filter, how closely the cached ones follow the sun, and which Detail Level the nearest casts: Off, Minimal, Low, Medium or High, set in the rendering settings.
_Avoid_: shadow preset (presets are Shading Presets), shadow detail

**Graphics Quality**:
A game's one choice of how much it draws and how finely, which sets several rendering settings at once, such as the Shadow Quality, the GPU Scatter's reach, MSAA, parallax steps and the Detail Level bias, plus the game's own Scatter density and reach. The sample's run from Lavapipe (the software renderer in CI) through Low, Medium and High to Ultra.
_Avoid_: graphics preset (presets are Shading Presets), detail setting

**Material**:
A surface's data for shading, apart from any Shading Preset: glTF 2.0's base colour, metalness, roughness, emission, normal and occlusion, each a factor and an optional texture, plus an alpha mode, sidedness and whether it is thin foliage that passes light from behind. Immutable; each Submesh has one. On the GPU it is a 64-byte record in the material table.
_Avoid_: shader, surface (a Surface is a body's ground), material instance

**Parallax**:
Short for parallax occlusion mapping: a Material's height map moves its other textures' coordinates to where the eye ray meets the height, near the eye only, with no depth written, so silhouettes, shadows and the Hi-Z pyramid keep the flat surface. Never on foliage.
_Avoid_: displacement (that moves vertices), relief mapping, bump mapping

**Gust**:
What the wind of a second adds to its mean over some minutes: eddies that the wind carries along. A formula of place and time, so everybody who asks for one spot and second gets the same. Gusts pass in the seconds of who stands in them, not in Universe Time, which may run faster.
_Avoid_: turbulence (as a name in code), squall

**Wind**:
The air moving through a Zone as the renderer sees it: a direction, a speed and how much it gusts. It sways every Foliage-kind mesh by its Wind Words and stiffness, in the Views and the nearest Shadow Cascade, and calms a mesh to still before its Impostor takes over.
_Avoid_: breeze, wind field (there is one wind, not a field), wind zone

**Vertex Kind**:
What a mesh's vertices carry beyond position, normal, tangent and texture coordinates, which picks its pipeline: Static (a colour) or Foliage (a wind word).
_Avoid_: vertex format, vertex layout (both are the bytes, not the choice)

**Extract**:
The immutable snapshot of simulation state that rendering and audio read for one frame.
_Avoid_: render state, frame data

**Render Graph**:
The passes of a Frame's GPU work, each declaring the targets it reads and writes, ordered by Render Phase.
_Avoid_: frame graph

**Render Plan**:
What a Render Graph compiles to: the pass order, culled passes, barriers and target lifetimes. Frames walk it; it is rebuilt only when the graph changes.

**Scene Target**:
The FP16 image the 3D scene is drawn into, in linear light where 1.0 is Paper White, at the Render Scale. "Scene" here means scene-referred light, not a World. Under an Atmosphere its alpha is the share of each pixel a surface covers, which the sky fills the rest of.

**Post Target**:
The FP16 image at the output's size that the Post Effects and the final pass work on: the Scene Target resolved and upscaled by the Upscaler, or copied when TAA is off.

**Output Size**:
The size a window's Frames render at when it differs from the window's, set with `--output-size`: the Frame renders into an output target of that size, captures read it there, and a present pass scales it into the window. _Avoid_: virtual resolution, render resolution.

**Recording**:
Consecutive presented Frames of a window captured by the engine's own readback as a numbered PNG sequence (`--record`), with the game's clock moving a fixed step a Frame so the clip plays at real speed. _Avoid_: screen recording, capture video.

**Fleeting Mask**:
How much of each pixel is drawn by something that has no motion of its own for TAA to follow, such as sparks, rain or a tracer. TAA holds such a pixel's history loosely and starts it again once the thing has gone. _Avoid_: reactive mask (only what a plug-in upscaler is given).

**Render Scale**:
The share of the output's width and height the Views draw at while TAA is on, 50 to 100%; TAA upscales them to the output. _Avoid_: resolution scale, screen percentage.

**Tripwire**:
A pass group's share of a Graphics Quality's GPU Frame on the local RTX 5090 at 1080p output, at p50 or p95, which a measuring run flags when it is passed: a regression alarm on the local GPU, not the budget, which is the World share on the reference GPU.
_Avoid_: budget (for the alarm), threshold

**World share**:
What the nature scene may spend of a Graphics Quality's Frame on the reference GPU (a 3060 class): terrain, vegetation, shadows, sky, ambient, TAA and post, with the rest kept for characters, Vehicles, water, effects and the UI. High's is 11.5 ms.
_Avoid_: scene budget

**Upscaler**:
What turns the Views, drawn at the Render Scale, into the Post Target at the output's size, behind one seam (`IUpscaler`): TAA's own resolve by default, or a plug-in such as AMD's FSR 3.1 that `RenderingSettings.Upscaler` picks by name. _Avoid_: super-resolution (FSR's product name), DLSS as a generic word.

**Exposure**:
The camera setting, in EV100, that scales absolute light (lux, cd/m²) to Scene Target values. Scene passes multiply by it as they write (pre-exposure), so the final pass only tonemaps.
_Avoid_: brightness, gain

**Auto Exposure**:
Choosing the Exposure each Frame from the scene: a luminance histogram is metered, and the Exposure adapts towards it over time within a clamp per scene, faster towards light than towards dark, as an eye does.
_Avoid_: eye adaptation (Unreal's name), auto brightness

**Middle Grey**:
The Scene Target value 0.18, where Auto Exposure puts a scene's metered mean luminance and where AgX keeps grey unchanged.
_Avoid_: 18% grey card, key value

**Paper White**:
The brightness in nits that SDR white and UI white are shown at on an HDR display.
_Avoid_: SDR white level (Windows' name for the same value), reference white

**Sky-View Table**:
A View's small image of the sky's light in every direction, from its altitude and sun, rebuilt each Frame and sampled where no surface was drawn.
_Avoid_: skybox, sky LUT (name the table)

**Sky Light**:
What a View's sky gives a surface from no one direction: L2 spherical harmonics of its Sky-View Table with one ground colour below the horizon and the night floor, plus the table's mip chain for reflections. Rebuilt each Frame per View; the moon is a light of its own.
_Avoid_: skylight probe, IBL, environment map (there is no cube)

**Canopy**:
The crowns of a body's Scatter seen from above, placed a Node at a time, which hide the sky from the ground and whatever stands beneath them. One per renderer.
_Avoid_: foliage cover, tree shadow (it hides the sky, not the sun)

**Star Splat**:
How a star is drawn: a small Gaussian integrated over each pixel it covers and normalised over its block, so the star gives exactly its light wherever it falls within a pixel, and grows wider rather than brighter past a set peak. A sun or moon too small for its disc is drawn as one too.
_Avoid_: star sprite, point sprite, billboard

**Earthshine**:
Sunlight the home body reflects onto its moon's night side, which shows the dark part of the disc, faintly.
_Avoid_: ashen light, planetshine (for the home body's moon)

**Brightness Multiplier**:
A Recipe's or game's factor on the physical light of the moon, the stars or the galaxy glow (ADR 0023). The light stays in lux and cd/m², so Exposure and HDR still work on it.
_Avoid_: gain, intensity, boost

**Aerial Perspective**:
The light the air adds and takes away between a camera and a surface, stored per View as Froxels.
_Avoid_: fog (Mist is a separate medium)

**Mist**:
A layer of damp air over a body's ground, apart from its Atmosphere's clean air, lit through the shadow maps so that shafts of light show in it.
_Avoid_: fog, haze, volumetric fog

**Froxel**:
A cell of a volume aligned with a View's frustum: a screen tile times a depth slice.
_Avoid_: voxel (voxels are world-aligned)

**Calibration Pattern**:
Two grey blocks the final pass draws at absolute nits, outside the tonemap, so a player can find the display's real peak by eye. The HDR calibration Screen shows one.
_Avoid_: test card, HGIG pattern

**Effect**:
Something drawn for its look alone, made of short-lived particles or lasting ones: a fire, sparks, smoke, dust under a foot. It touches, burns and changes nothing.
_Avoid_: particle system (the means, not the thing), emitter (an Emitter is where sound comes from), VFX

**Effect Recipe**:
The Recipe of an Effect: its Seed and its Effect Parts. Data without a GPU, so a server or a save can name one.
_Avoid_: emitter Recipe, effect preset

**Effect Part**:
One kind of particle in an Effect, such as a campfire's sparks: how many are born and where, how they move and what they look like over their life.
_Avoid_: emitter, layer (a Scatter Layer places things), module

**Flicker**:
How a light or a flame wavers: a pure function of a Seed and the clock, so a fire and its light keep one beat. Never deeper than a tenth of the brightness.
_Avoid_: pulse, light animation

**Post Effects**:
What a Shading Preset does to the Scene Target before and in the tonemap: bloom, the sun's glare, local exposure, Night Vision and the tone curve. One record per preset, Photoreal by default, set on the renderer since every View shares the Scene Target; the player's Settings turn each effect off.
_Avoid_: post stack, post-processing chain, filters

**Bloom Target**:
The half-size FP16 target holding the bloom chain's sum, which the final pass mixes into the scene.
_Avoid_: glow buffer, bloom texture

**Glare**:
The light the eye scatters around a very bright source, drawn as a fixed point-spread function on the sun only. Bloom is the camera-like spread of every bright pixel; Glare is the eye's.
_Avoid_: lens flare (that is the camera's), sun flare, starburst

**Grid Atlas**:
Local exposure's bilateral grid of log luminance, blurred and laid out as one 2D target the final pass reads.
_Avoid_: luminance grid, bilateral texture

**Night Vision**:
The loss of colour as rods take over from cones in the dark: the final pass fades colour towards a blue night tint by the mesopic weight, keeping luminance.
_Avoid_: scotopic filter, Purkinje effect (that is the brightening of blues, which it leaves out), night mode

**Staging Ring**:
The mapped host buffer every texture and mesh upload is copied through, one segment per frame slot, on the transfer queue when the GPU has one.
_Avoid_: upload heap, staging pool

**Upload Budget**:
The most a Frame copies through the Staging Ring: 8 MiB and 2 ms by default. Larger uploads continue over the next Frames.
_Avoid_: upload cap, bandwidth limit

**Resident**:
On the GPU and usable by this Frame's passes. A texture is resident from its `ResidentLevel` down; a loaded mesh is resident or not.
_Avoid_: loaded (an Asset is loaded once its data is in memory, before it is resident), cached

**Tail**:
A texture's levels at most 64 texels across. They load with the texture and stay Resident, so it never samples black.
_Avoid_: mip tail (Vulkan's sparse-residency term for something else), packed mips

**Light Tile**:
The normals of one drawn Node at half the spacing of its points, for its light alone, so that ribs and gullies too narrow for its own points show on far walls. Only rough ground has them, from Medium Graphics Quality up.
_Avoid_: normal map, detail normal, light map

**Tile Pool**:
The GPU buffer a drawn terrain keeps its resident Surface Chunks in: one slot per Node, holding that Surface Chunk's ground points, each encoded on its own, and its normals. A full pool reuses the slot of the Node that no View uses and that the Views least want split, the least recently used among equals.
_Avoid_: tile cache, heightmap atlas, texture pool

**Morph**:
Moving a terrain vertex towards where the next coarser Detail Level puts it, over the last quarter of its Node's range, so merging levels never pops, and splitting pops by no more than the Level Error allows.
_Avoid_: geomorphing (in prose), blend, fade (a fade changes transparency)

**Terrain Grid**:
How many of a Surface Chunk's ground points each terrain Node's triangles use: every one (full), or every second one each way (half), a quarter of the triangles. The game's Graphics Quality chooses.
_Avoid_: terrain quality, tessellation, mesh density

**Skirt**:
A strip hanging down from a terrain Node's edges that hides sub-pixel gaps at T-junctions, where a finer Node's snapped vertex meets a coarser Node's edge.
_Avoid_: flange, curtain

**Ground Camera**:
A Camera that walks a Surface at eye height, following its sampled ground, with no physics.
_Avoid_: walk camera, FPS camera

**Eye Camera**:
A Camera at a body's eyes, turned by mouse and stick, that follows the body's feet and glides over steps.
_Avoid_: first-person camera, FPS camera, head camera

**Follow Camera**:
A Camera behind a body that hangs on its Eye Camera and looks where that looks, and comes nearer when something is in the way.
_Avoid_: third-person camera, chase camera, spring arm, camera boom

**Terrain Material**:
The ground a Surface is drawn with: a Terrain Layer each for shore, flat ground, gentle slopes and steep ground, picked by height and slope rules, projected along the body's own axes and tiled at a set size in metres.
_Avoid_: splat map (that paints weights per texel), terrain shader

**Terrain Layer**:
One ground of a Terrain Material: a Material, or a colour and a normal map. Where two layers meet they blend by their height maps.
_Avoid_: splat, terrain texture, layer (alone, in rendering code)

**Far Field**:
How a Terrain Material's ground looks past what is drawn on it: a meadow in large patches of kind and brightness from the Ground Cover map's edge on, and forest where the game's trees no longer draw. Worked out per pixel from the ground's point, height and slope and where the eye is, so Visual Output with no Asset behind it.
_Avoid_: macro texture, colour map, distant terrain, canopy (that is the renderer's map of crowns)

**Hex Tiling**:
Reading a surface's textures through a lattice of hexagons, each from another place, so that no repeat shows. For surfaces without an order, such as rock and soil.
_Avoid_: stochastic tiling, tile randomisation

**Body-fixed Triplanar**:
Ground texture coordinates taken along the body-fixed frame's three axes, from the eye's position reduced in double plus each point's eye-relative offset, so they depend only on the point and the eye: no seam at cube-face edges and no planet-scale float.
_Avoid_: world-space UVs (there is no one world frame), face UVs

## Simulation and play

**World**:
One ECS world of entities and their components. The Authority holds the authoritative World, and each client process holds a client World.
_Avoid_: scene (scenes are code that fills a World), level

**Tick**:
One fixed-rate step of the Authority's simulation.
_Avoid_: update (ambiguous), step (a physics or movement step is smaller)

**Tick System**:
Code that runs over the World once per Tick, on the Authority thread. Features add Tick Systems, and they run in the order they were added.
_Avoid_: system (alone: see Star System), processor, behaviour

**Component Id**:
The stable number of a component type, the same in every process and build, so saves and Replication can name it. Generated from the type's full name or a key given in `[Component]`.
_Avoid_: type id (Arch's own ids differ between processes)

**Frame**:
One variable-rate pass of the client: input, prediction, rendering and audio.

**Frame System**:
Code that runs once per Frame, on the main thread, after device input reaches the Actions. Features add Frame Systems, and they run in the order they were added.
_Avoid_: system (alone), update loop

**Session**:
One running game that players take part in, whether alone, splitscreen, LAN or internet.
_Avoid_: match, lobby, server (a server is a role in a Session)

**Authority**:
The process whose word is final for a Session: a game client that is also hosting, or a Dedicated Server.
_Avoid_: master, owner

**Process Role**:
What one process runs: the Authority, a client, or both. It follows from the Features the app uses, not from a separate engine build.
_Avoid_: server type, app type

**Dedicated Server**:
An Authority with no window, no local players and no rendering.

**Local Player**:
A person at this machine, with their own input devices and one or more Views. A machine can have several.
_Avoid_: user, client (a client is a process)

**Interest**:
The set of entities and facts the Authority sends to one player, and nothing more.
_Avoid_: relevancy, area of interest, AOI

**Replication**:
Keeping the copies of entities that players hold in line with the Authority, including prediction and smoothing.
_Avoid_: sync (alone), mirroring

**Transport**:
The swappable layer that moves bytes between processes, such as RakNet or in-process loopback.
_Avoid_: network backend, socket layer

**Stat**:
A named number on an entity that game rules read and change, such as health or stamina. Stats can be replicated.
_Avoid_: attribute (overloaded in C#), property

**Modifier**:
A change to a Stat that has a source and, usually, a duration, such as a potion's +10 stamina for a minute.
_Avoid_: buff, effect (an effect is visual)

**Montage**:
A one-shot animation an entity plays on top of its movement, such as reloading or mounting. It is replicated by name and start time.
_Avoid_: action (an Action is player input), animation event

**Creature**:
Anything that lives or moves by itself on its own legs: an animal, a person or a Stone Walker. The Authority moves it as an entity; its body comes from a Recipe, so only an id and its movement travel.
_Avoid_: monster, mob, NPC (that is a role), actor

**Human**:
A Creature with a person's real body, from the human Generator: base data, sliders, a Skeleton with VRM's bone names, and the Garments it wears.
_Avoid_: humanoid (a Skeleton of that build, whoever has it), avatar, character model

**Target Set**:
Shapes a Human's body can be moved towards, all over the same base mesh, with a declared content class: muscle and weight, or a game's own elf ears.
_Avoid_: morphs, blend shapes, morph pack

**Garment**:
One piece of clothing in the order it is worn: a tunic, a hood, a boot. It is made for the body under it, hides what it covers, and bends with it. A helm is none: it is stiff, a mesh of its own on the head's bone.
_Avoid_: outfit (that is all of them), cloth (a material), skin, proxy

**Cloak**:
A Garment that is held at the throat and hangs free from the shoulders on Linked Chains of its own. It is laid over all else that is worn, and is a mesh of its own.
_Avoid_: cape (a short Cloak), mantle, coat (that has sleeves)

**Stone Walker**:
A Creature of 12 to 20 loose rocks on two, four or six legs. Every stone is rigid and hangs on one bone, so nothing bends. `StoneWalkerGenerator` makes it.
_Avoid_: golem, stone golem, rock monster

**Body Plan**:
One kind of animal as numbers alone: its parts with their cross-sections, its joints, which parts are legs, its mass and how it walks. All lengths are shares of its height. `AnimalPlan` holds it, and another kind is another plan.
_Avoid_: archetype, species (that is what it is of), template

**Coat**:
The colours of an animal's fur as data: one all over, and zones on the parts of its Body Plan. Look only. `AnimalCoat` holds it.
_Avoid_: skin (a Skin is a UI theme), pelt, livery

**Crest**:
A part of a Body Plan without bones that lies along another part and bends with it, such as a cropped mane on a neck. `AnimalCrest` says from where to where.
_Avoid_: ridge (a landform), comb

**Hair Plan**:
Where long hair grows on an animal, how it lies and how it swings, tuft by tuft: a mane, a forelock, a tail, a fringe over a hoof. Look only and optional; the short hair all over is the Coat's. `HairPlan` holds it.
_Avoid_: fur (that is the Coat), groom, hair card, wig

**Tack**:
What a body wears to be ridden, led or loaded: saddles, straps such as a girth or a bridle's, and lines such as reins. Look only and optional; where a rider sits comes out of it as a Seat.
_Avoid_: gear, equipment, harness (that is for drawing something), armour

**Tack Plan**:
Which Tack there is and where it lies, as places on a body's parts and sizes in metres. Data that a game sets: one plan with other numbers fits a horse, a goat and a dragon. `TackPlan` holds it.
_Avoid_: saddle config, attachment, socket

**Skeleton**:
A Creature's bones and legs at rest, with parents before their children, and which bone is its head. Gameplay Output of the Creature's Generator. Not a Tree Skeleton, which nothing is posed by.
_Avoid_: rig, armature

**Pose**:
Where every bone of a Skeleton is in one Frame. Look only: it is worked out wherever the Creature is drawn, never saved or sent.
_Avoid_: animation state, keyframe

**Clip**:
A movement made in advance: how some bones, known by name, turn over a stretch of time. It holds no lengths, so it fits bodies of any size. Written in code, or cooked from what somebody recorded or animated.
_Avoid_: animation (alone), motion, take

**Pose Layer**:
Some bones of a body, such as an arm, that play a Clip over what a gait or an earlier layer makes of them.
_Avoid_: animation track, override, slot

**Hand Pose**:
How the fingers of a person's hand are held, counted from straight ones: relaxed, a loose fist, a grip, or closed round a pole that lies slantwise in the hand. It fits any body with fingers and becomes part of a Clip. `HandPose` holds it.
_Avoid_: gesture, grasp, finger rig

**Chain**:
Bones that hang one on another and swing: each lags behind what it hangs on, falls, takes the wind and may be pulled back to its place in the pose. A rope, a tail and a strip of a banner are Chains.
_Avoid_: spring bone, jiggle bone, dynamic bone, physics bone

**Linked Chains**:
Chains side by side that hold on to each other by threads across, which may slacken but not stretch, as the strips of one piece of cloth: a banner, a cloak.
_Avoid_: cloth simulation, soft body, chain sheet (a Sheet is a mesh)

**Held Chain**:
A Chain whose other end is held too, on a bone or anywhere a game says: a rein in a hand, a rope on a ring. Slack it hangs, taut it is straight, and it never stretches.
_Avoid_: rope constraint, tether, cable

**Chain Plan**:
Which bones of a body are Chains, how each joint swings (its pull back, drag, weight, mass, air, flutter and radius) and which capsules on bones they bump against, its shapes. Data that a game sets.
_Avoid_: spring settings, chain config

**Posed Mesh**:
A mesh whose vertices hang on bones, drawn in the shape a Pose, or any other set of bones, bends it into. An animal, a rope and a crane's arm are alike to it.
_Avoid_: skinned mesh, skeletal mesh, skin (a Skin is a UI theme)

**Bone Weights**:
Which bones a vertex of a Posed Mesh hangs on, at most four, and how much of it each carries. The shares always add up to the whole.
_Avoid_: skin weights, influences

**Gait**:
How a Creature's legs take turns: each leg's share of the stride, how long a foot stays down, how far a stride goes and how high a foot lifts. `GaitDriver` turns it and the way walked into a Pose.
_Avoid_: walk cycle (it is no clip), locomotion

**Stride Clips**:
The Clips a body goes by, each one stride at a speed of its own: a walk, a run. The Gait stays the clock and places the feet, everything else is as recorded, mixed by how fast the body goes.
_Avoid_: blend tree, blend space, locomotion set

**Body State**:
What a whole body does until a rule of the game's says otherwise: go by its gait, fall, land, sit; a door's is open or shut. One at a time, and no change jumps. `BodyStates` holds a body's.
_Avoid_: animation state, state machine node

**Stance**:
How a body holds itself by what its physics says, worked out each Frame and not recorded: a `SlideStance` braces it while its feet slide, a `SwimStance` lays it into the water. A plan, such as a `SlidePlan`, says how far. It is the Pose of a Body State.
_Avoid_: procedural animation, slide animation, footing (that is what carries a body)

**Reach**:
A few bones of a body that bend so that their end gets to a place, over what gait and Pose Layers make of them: a muzzle in the grass, a palm on a door, a crane's hook at its load. A `ReachPlan` says which bones and with what.
_Avoid_: IK target, look-at, effector

**Rest Movement**:
Something a body does by itself now and then while it has nothing better to do: an ear that turns, a flick of the tail, a hand through the hair. A `RestPlan` says which bones move, how and how often. For looks alone.
_Avoid_: idle animation, fidget, tic

**Steering**:
How a body gets over open ground without running into anything: it takes the open way nearest to the one it wants, brakes in time and turns softly. It knows no goals. A `SteeringPlan` is one kind of body's room, speed and pushes.
_Avoid_: pathfinding (that finds a way round what is far off), navigation, locomotion

**Herd**:
Some bodies that keep together and do a few things in turn, each by what its nearest neighbours do. Nobody leads. Deer, people on a market place and stone walkers in company are Herds alike. A game makes one itself; a `HerdPlan` holds its numbers.
_Avoid_: flock, crowd (that is people without number), group, boids

**Shyness**:
What frightens a Herd, and how: at which distances its members notice it, leave and flee, how fast something has to be to frighten them from farther off, and when they feel safe again. One for each kind of thing, such as a player or a dog.
_Avoid_: aggro (that is the other way round), fear stat, flight distance (alone: that is one of its numbers)

**Habit**:
One thing the members of a Herd do for a while, such as grazing or walking on: a name, how long, how often and how fast. What it looks like is up to who draws them.
_Avoid_: state, behaviour (alone), activity, animation

**Physics Scene**:
What holds the bodies of one Zone: collision ground, fixed things, Moving Bodies, Characters and Long Bodies, near an origin of its own. A game makes one, or none.
_Avoid_: physics world (a World is the ECS's), scene (alone: that is code that fills a World)

**Character**:
A body that walks in a Physics Scene: an upright capsule that stands, steps, jumps, slides, wades and floats, whoever or whatever steers it. In lower case it is any person or creature of the story.
_Avoid_: character controller, capsule, pawn

**Long Body**:
A body with a length and a heading that is steered in a Physics Scene: a Mount, a hand cart, a hull. It is told which way and how fast, goes only the way it faces, and turns only as far as there is room.
_Avoid_: vehicle controller, long character, horse body

**Grip**:
How well a Character's soles or a Long Body's hooves and wheels hold on slippery ground, as a factor on that ground's friction. 1 is a boot, spikes have more.
_Avoid_: traction, friction (that is the ground's)

**Will**:
How much a Long Body looks out for itself, from 0 to 1: how far it leaves the way it is told, to get round something, and whether it brakes in time before what it can't cross. 0 does as it is told.
_Avoid_: obedience, AI, autopilot

**Paces**:
The speeds that whoever steers a Long Body picks from: a horse's walk, trot and canter, a cart's one. They are no Gaits, which are how legs take turns at a speed.
_Avoid_: gears, speed levels

**Moving Body**:
What goes where the game says in a Physics Scene and pushes Characters out of its way: a Creature's trunk, a gate, a cart. Nothing pushes it back.
_Avoid_: kinematic (Jolt's word), mover, platform

**Mount**:
A Creature that a character can ride.

**Vehicle**:
A machine that a character can control: a cart, boat, plane or ship.

**Seat**:
A place that a character can occupy, on a Mount, a Vehicle or a thing such as a bench. On a Mount or Vehicle it can have controls and a camera of its own.

**Rider**:
Somebody on a saddle with its reins and stirrups, of whatever wears it: a person on a horse, a second one behind them on a dragon. Where the Mount goes, and who may ride it, is no part of it.
_Avoid_: jockey, driver (that is who controls a Vehicle), passenger

**Dialogue**:
A branching conversation with a non-player character, whether written or generated.
_Avoid_: conversation tree, chat (chat is player-to-player)

**Bark**:
A short line a character says without a conversation, such as a greeting in passing or a shout in a fight. Tree bark keeps its plain meaning in flora code (`BarkGenerator`, `MaterialTemplate.Bark`).
_Avoid_: one-liner, ambient line

## Sound

**Emitter**:
A thing in the world that sound comes from: a waterfall, a creature's mouth, a speaking player.
_Avoid_: sound source (fine in code next to an audio API's "source")

**Playback**:
One sound that is currently playing from an Emitter.
_Avoid_: voice (an audio-engine term that collides with Voice Chat and Speech), channel

**Speech**:
Spoken lines from characters, whether recorded, synthesised or generated.
_Avoid_: voice-over (fine for recorded Speech), VO

**Voice Chat**:
Live speech from a player's microphone, heard by other players from that player's Emitter in the world. It gets the same occlusion and room reverb as any other sound.
_Avoid_: VoIP (fine in code), voice (alone), talk

**Room Acoustics**:
How the space around an Emitter and the listener changes a sound: occlusion, reverb and echoes.
_Avoid_: environment effects, EAX

## Tools

**Editor**:
The in-game tool layer (inspectors, Debug Views, generator previews) that a game can turn on or off. It is part of the running game, not a separate program.
_Avoid_: dev tools, IDE

**Hot Path**:
Code that runs per frame, Tick, entity, packet or Surface Chunk and must allocate nothing. Marked `[HotPath]`, and checked by analyzer `CE0002`.
_Avoid_: fast path, critical path

**Debug View**:
A rendering or overlay of what the engine is doing, such as wireframe, Detail Levels, Interest, Zones, physics or audio rays.

**Scripted Run**:
A launch of a game from the command line that performs listed steps (go here, run this, take a screenshot) and exits with a meaningful code: 0 passed, 1 a step failed, 2 timed out, 3 crashed. People and AI agents use it to check work. Its steps run before each Frame, or before each Tick on a Dedicated Server. It is deaf unless told otherwise: the machine's own devices reach nothing in it.
_Avoid_: smoke test, automation run

**Run Log**:
The log file one run of a game writes to the player's own folder: its facts (versions, computer, GPU), then what the engine and the game log. The newest ten runs are kept, and the newest five that crashed; nothing is sent.
_Avoid_: log (alone, when the file is meant), session log (a Session is multiplayer)

**Crash Report**:
The text file beside a Run Log that says where a run went down: what happened, the last steps, the facts and the last log lines. The run writes it itself, or the next start does when the run died without a word.
_Avoid_: crash dump, minidump (a snapshot of memory is something else)

**Careful Submits**:
A way to send a Frame to the GPU for the first draws of new shaders: one pass at a time, with a wait after each and its name in the Run Log before it. Slow, and off by default. It keeps a hang small and names it, but doesn't prevent it.
_Avoid_: safe mode (it isn't), debug mode

**Bench**:
The benchmark tool (`tools/CaelithasEngine.Bench`). It measures time and allocations with fixed seeds in Release builds and compares a commit with a baseline by alternating runs.
_Avoid_: perf test (performance is never asserted in a test)

**Noise Floor**:
How far a Bench measurement typically strays from its median, as a fraction. A difference smaller than a few times the Noise Floor is not reported as a change.
_Avoid_: margin of error, tolerance

**Preview**:
The headless Generator tool (`tools/CaelithasEngine.Preview`). It runs a Generator on a Recipe file for one Seed or a range of them, and writes pictures, GLB files, Contact Sheets and statistics. Its `--check` fails when a checked-in preview no longer matches what the Generator makes, or a picture drifts past the Drift Bound.
_Avoid_: viewer, renderer (it draws with its own small CPU rasteriser, not the renderer)

**Drift Bound**:
How far a regenerated Preview picture may differ from its checked-in file, measured by FLIP, before `--check` calls it a look change without a Look Revision. It passes what float maths moves on another machine and fails what a reviewer would see.
_Avoid_: tolerance, threshold (alone), fuzz factor

**Contact Sheet**:
One picture of a Generator's output over many Seeds, a cell per Seed with the Seed's number burnt in and outliers boxed, small enough for a person or an AI agent to review at once.
_Avoid_: thumbnail grid, atlas (an atlas is a texture)

**Camera Stop**:
A named pose of the sample's morning that approval sheets and measurements reach at once with `--stop`: Meadow, Edge, Interior or Close, each a place, a heading and sunrise+150m (`CameraStop`).
_Avoid_: viewpoint, bookmark

**Reference Set**:
The real-world photographs, measured numbers and target table that a Generator or look slice works from, gathered in research. The photographs stay in a reference library outside the repository; the research write-up lists their sources and holds the numbers.
_Avoid_: mood board, inspiration images, reference pack

**Skin**:
A complete visual theme for engine UI: palette, metrics and font. The engine ships Light and Dark; High Contrast is designed.
_Avoid_: theme (in code), style

**Screen**:
One page of a game's own UI, such as the main menu, Settings or Credits: a type that implements `IScreen`. A Screen draws through the UI kit only, never with raw ImGui calls.
_Avoid_: page, view (a View is a camera), menu (a menu is one kind of Screen)

**Action**:
Something a player can do (jump, open the map), bound to keys, buttons or axes. Code reads Actions, never raw devices. The code's base type is `InputAction`, because `System.Action` has the plain name.
_Avoid_: input event, key binding (a binding maps a device input to an Action)

**Action Map**:
The set of Actions that are live in one context, such as on foot, in a Vehicle or in a menu.
_Avoid_: input context, control scheme

**Binding**:
The link from one device input (a key, button or axis) to an Action.
_Avoid_: key binding (it covers more than keys), mapping

**Context Stack**:
A Local Player's Action Maps in order. The top Map sees each input first and takes the inputs it binds; its blocking decides what reaches the Maps below.
_Avoid_: context priority, input mode

**Device Family**:
A kind of device that an Action keeps its own Bindings for: keyboard and mouse, or gamepad.
_Avoid_: control scheme, device type

**Device Input**:
One physical input of a device: a key by its position, a button, a stick, a stick direction, a trigger, mouse motion or the wheel. Platform reports their changes as `DeviceEvent` values.
_Avoid_: control (a control is a UI widget), raw input

**Active Device**:
The kind of device the player used last in the UI: mouse, keyboard or gamepad. While a Screen is shown, the cursor hides unless it is the mouse. Glyphs follow it. Small stick drift and mouse nudges do not change it.
_Avoid_: input mode (that sounds like the Context Stack), last device

**Glyph**:
The icon of the key or button currently bound to an Action, matching the device in use.
_Avoid_: button prompt icon, key icon

**Glyph Family**:
A set of Glyph shapes: Xbox, PlayStation, Switch, generic pad, or keyboard and mouse. A pad's comes from its type or the player's override; keys or the mouse in use always show keyboard and mouse.
_Avoid_: glyph set, controller style, button style

**Prompt**:
A line of UI text whose `{Action}` markers show as Glyphs, such as "{Interact} Open".
_Avoid_: button hint, input hint
