// Shared by cull.slang and mesh.slang (CaelithasEngine.Rendering.Views.ViewPass): the records of the GPU-driven
// instance path. InstanceCull is the CPU mirror of this maths, and its records mirror these structs byte for byte;
// docs/design/rendering.md#gpu-driven-pipeline gives the reasons.

#include "sky-light.slang"

// One shadow cascade as a View's receivers read it (SunShadows.Receiver, ShadowCascadeConstants): a point in the
// View's axes, camera-relative, goes to the cascade's light axes through the rows, whose w is the camera's offset from
// the cascade's centre along that row's axis.
struct ShadowCascade
{
    float4 rowX;
    float4 rowY;
    float4 rowZ;
    float4 scales;       // x: 1 / half the map's side in metres; y: depth per metre; z: depth at the centre; w: the texel in metres
    float4 offset;       // xy: where the box's first texel lives in its layer, in texels: a cached cascade's layer wraps
                         // (SunShadows), any other's is 0; z: 1 where its casters sway in the wind, 0 where they keep the
                         // rest pose
    float4 pick;         // the part of the box that takes points, and that the blend into the next cascade runs in: xy: its
                         // centre from the box's, in metres; z: 1 / half its side. The whole box, unless it scrolls by steps
};

// The sun's shadows as a View's receivers read them (ShadowConstants); shadows.slang samples them.
struct ShadowConstants
{
    float4 params;       // x: cascades, 0 for none; y: the map's side in texels; z: the filter's taps per side; w: the
                         // normal offset in texels
    ShadowCascade cascades[4];
};

// One View's constants for one Frame, in a per-frame-slot buffer reached by its device address. terrain.slang reads
// the same block. A shadow cascade's draws read one too (SunShadows.ViewOf): its rows are the light's axes and its
// projection orthographic.
struct ViewConstants
{
    float4 view0;        // rows of the rotation-only view matrix: frame axes to view axes (xyz)
    float4 view1;
    float4 view2;
    float4 projection;   // x = f / aspect, y = f, z = near; clip = (x * px, -y * py, pz, -z); w = 2 / the View's
                         // height in pixels: NDC units per pixel
    float4 toLight;      // xyz: unit direction towards the light that casts the shadows, the sun or the moon, in view
                         // axes; w: how much of its shadow shows, 0 to 1, which fades where the two lights cross
    float4 light;        // rgb: what a white surface facing it shows; w: DirectionalLight.Ambient
    float4 sky;          // rgb: the sky fill's colour; w: Scene Target units per cd/m², for emission
    float4 scatter;      // the GPU Scatter's thinning (ScatterQuality): x: the distance in metres it keeps every
                         // instance out to; y: the distance it keeps none past; z: the widest a far instance grows;
                         // w: the factor on every Detail Level switch distance, 2^-DetailBias (a camera's only)
    float4 depth;        // clip z = x + y * z and clip w = z * z + w for view-space z: (near, 0, -1, 0) for a camera,
                         // reversed-Z with an infinite far plane; (offset, scale, 0, 1) for a cascade, orthographic
    float4 origin;       // xyz: added to a terrain's camera-relative point, in frame axes: 0 for a camera, the camera's
                         // offset from the cascade's centre for a cascade, so terrain morphs as the camera sees it
    ShadowConstants shadow;
    float2* materials;   // the material table (MaterialTable): its DFG table, then a MaterialRecord per row, for the
                         // draws that push no address of it (terrain.slang)
    AmbientLight* ambient; // this View's sky light (sky-light.slang); a caster has the first View's and reads none
    float4 wind;         // xyz: the Zone's Wind in frame axes, its direction times its strength (speed over 10 m/s, at
                         // most 3); 0 in a cascade that keeps the rest pose; w: its gusts (wind.slang)
    float4 windTime;     // x: seconds into WindPeriod; y: the focal length (projection.y) of the camera whose distance
                         // calms instances near their Impostor's switch, times the Detail Level bias's factor (as
                         // scatter.w); z: parallax's most steps
                         // (RenderingSettings.ParallaxSteps); w: the factor on every texture's gradients, 2^mip
                         // bias, which follows the Render Scale under TAA (TemporalAa.GradientScale); 1 at 100%
    float4 toLight2;     // xyz: unit direction towards the second light, which casts no shadow, in view axes
    float4 light2;       // rgb: what a white surface facing it shows; 0 for none
    float4 local0;       // rows of the turn from view axes into the sky's local axes (z up, x towards the sun's azimuth)
    float4 local1;
    float4 local2;
    float4 occlusionArea; // the View's area in GTAO's half-resolution texels, written this Frame before its shading
                         // (ambient.slang): xy offset, zw size; 0 while GTAO is off
    float4 canopy0;      // rows from view axes, camera-relative, into the canopy map: x and y in texels, z metres above
    float4 canopy1;      // its plane
    float4 canopy2;
    float4 canopyInfo;   // x: 1 while the map holds crowns; y: its side in texels; z: the texels it fades out over at its edge
    float4 previous0;    // the last Frame's camera, which the depth pre-pass places every vertex with again for its motion
    float4 previous1;    // (Pose): rows of its view matrix (xyz), from its own frame's axes, as view0 to view2; the last
    float4 previous2;    // Frame's GroupViews below are relative to it
    float4 previousProjection; // the last Frame's projection, as projection
    float4 previousWind; // the last Frame's wind, as wind
    float4 previousWindTime; // the last Frame's wind clock and calm, as windTime
    GroupView* previousGroups; // this View's groups' transforms in the last Frame, by the same rows as this Frame's
    float4* terrainMotion;     // per terrain in this View, three rows (TerrainMotion in terrain.slang)
    float4 jitter;       // xy: TAA's sub-pixel offset this Frame in NDC units (TemporalAa.Jitter), added to every
                         // placement's clip position, this Frame's and the last's, so motion carries none; z: the
                         // offset of a cut-out's threshold this Frame (TemporalAa.CutoutOffset), in [0, 1); w: the fade
                         // dither's (TemporalAa.FadeOffset), in 1/128ths, a whole number. All 0 without TAA and in a
                         // cascade, where each pixel keeps one threshold.
    float4 contactArea;  // the View's area in pixels of the contact shadows written this Frame before its shading
                         // (ambient.slang's contactAt): xy offset, zw size; 0 while they are off and in a cascade
    float4 cloud0;       // rows from view axes, camera-relative, into the clouds' shadow map's window (ambient.slang's
    float4 cloud1;       // cloudShadowAt): x and y in texels across it, z the altitude in metres, before the body's curve;
    float4 cloud2;       // cloud2.xyz is up in view axes
    float4 cloudInfo;    // x: the window's side in texels, 0 for no cloud shadows; yz: where its texel 0 is in the map; w: 1 / (2 x the body's radius)
    float4 cloudSun;     // xy: the texels a shadow moves along the map per metre below the layer's base; z: the base's altitude; w: 1 / the light's up part
    float4 cloudFade;    // x: the share of the map's shadow, which fades out as the light sets below 6 degrees; y: the rest's
                         // uniform dimming by the coverage, for a casting moon; z: 1 to give the rest the clouds'
                         // transmittance towards the sun from the View's camera instead (cloudSunThrough)
    float* cloudSunThrough; // the clouds' transmittance along this View's ray to the sun (the clouds pass's sunMain, which
                         // the glare reads too); 0 without clouds
    float4* terrainWater; // per terrain in this View, TerrainWater in water.slang, a dry one's too; a caster has the first View's and reads none
    float4 groundCover0; // rows from view axes, camera-relative, into the Ground Cover map (ambient.slang's
    float4 groundCover1; // groundCoverAt): x and y in texels across it
    float4 groundCover2; // the same into the last anchor's map while the new one fades in; 0 otherwise
    float4 groundCover3;
    float4 groundCoverInfo; // x: 1 while the map holds fields; y: its side in texels; z: the texels it fades out over at
                         // its edge; w: the layer of its images to read
    float4 groundCoverFade; // x: how far the new anchor's map has faded in, 0 to 1, 1 with no fade; y: the last one's layer;
                         // z: the blades' far distance; w: the fallen leaves' (GrassDraw.Cards), 0 with no grass
    float4 groundCoverShift; // xy: the map's centre in texels from its anchor's, which places its texels in the images,
                         // toroidally (GroundCover.MapFrame.Shift); zw: the last anchor's map's
    float4* terrainLooks; // per terrain in this View, 91 rows (TerrainLook in terrain.slang); a caster has the first View's and reads none
    uint* meshData;      // the mesh buffer, for the radii its Foliage meshes keep in it (MeshRow.arrival.w); a caster has the first View's and reads none
    PlacedInstance* placements; // this View's Foliage instances the cull placed (placement.slang); a caster has the first View's and reads none
    int* placementsLeft; // how many more placements holds, counted down by the cull, below 0 once it is full; a caster's cull never comes to it
    float4 localLights;  // x: this View's local lights, 0 for none and in a cascade; y: its first cell; z: its first light
                         // (lights.slang)
    float4 localLook;    // x: the luminance, pre-exposed, from which what local lights light holds its colour (hold-color.slang);
                         // yzw: unused
};

// Clip space for a view-space point: x and y as the projection scales them, y flipped; z and w by the depth row.
float4 clipFor(ViewConstants* view, float3 p)
{
    return clipWith(view->projection, view->depth, p);
}

float4 clipWith(float4 projection, float4 depth, float3 p)
{
    return float4(p.x * projection.x, -p.y * projection.y, depth.x + (depth.y * p.z), (depth.z * p.z) + depth.w);
}

// A clip position moved by the View's jitter this Frame (ViewConstants.jitter): a whole pixel's NDC offset times w, so
// the image shifts by the same fraction of a pixel everywhere. Both poses of a vertex take this Frame's, so the
// difference of the two, its motion, carries no jitter, and a still vertex still gets the same bits twice.
float4 jittered(ViewConstants* view, float4 clip)
{
    return float4(clip.xy + (view->jitter.xy * clip.w), clip.zw);
}

// One instance, 32 bytes, in the instance pool (InstanceRecord). Written only when it changes.
struct Instance
{
    float3 position;     // its origin from its Instance Group's origin, in the group's axes, metres
    float scale;         // uniform, positive and finite (Renderer.AddInstances checks)
    uint2 rotation;      // a unit quaternion as four snorm16: x | y << 16, then z | w << 16
    uint mesh;           // low 24 bits: the mesh's row in the mesh table; high 8 bits: flags (FlagFoliage)
    uint albedo;         // a tint on its materials' base colour: linear R10G10B10 unorm in bits 0 to 29
};

// An Instance Group seen from one View, per frame slot (GroupView): the turn and scale from the group's axes into
// the camera frame's axes, and the camera-to-origin offset as a hi/lo pair. A vertex is
// ((high + M * position) + M * (R * (scale * local))) + low, so near the camera the first sum cancels exactly.
struct GroupView
{
    float4 row0;         // xyz: row 0 of M; w: M's largest scale, which a bounding radius grows by
    float4 row1;         // w: a fading-in group's arrival threshold (InstanceGroup.Arrival), 0 when whole
    float4 row2;
    float4 high;
    float4 low;
};

// What places a vertex in one Frame: this Frame's View and group transforms and wind, or the last Frame's, which the
// depth pre-pass places every vertex with again through the same function to write its motion. Where nothing moved
// the two give the same bits.
struct Pose
{
    GroupView* groups;
    float4 view0;
    float4 view1;
    float4 view2;
    float4 projection;
    float4 wind;
    float4 windTime;
};

Pose poseNow(ViewConstants* view, GroupView* groups)
{
    Pose p;
    p.groups = groups;
    p.view0 = view->view0;
    p.view1 = view->view1;
    p.view2 = view->view2;
    p.projection = view->projection;
    p.wind = view->wind;
    p.windTime = view->windTime;
    return p;
}

Pose poseBefore(ViewConstants* view)
{
    Pose p;
    p.groups = view->previousGroups;
    p.view0 = view->previous0;
    p.view1 = view->previous1;
    p.view2 = view->previous2;
    p.projection = view->previousProjection;
    p.wind = view->previousWind;
    p.windTime = view->previousWindTime;
    return p;
}

// Whether two values are the same bits. A vertex whose every input is the same bits as in the last Frame takes this
// Frame's position as the last one: the driver may compile the two placements differently (the position is Invariant,
// the second placement is not), and a still pixel's motion must still be exactly 0.
bool sameBits(float4 a, float4 b)
{
    return all(asuint(a) == asuint(b));
}

// Whether a View's camera, wind and clock are as in the last Frame: its view and projection always; for a swaying
// vertex its wind and clock too, unless there was no wind in either Frame, as its clock runs on in still air.
bool poseStill(ViewConstants* view, bool sways)
{
    bool camera = sameBits(view->view0, view->previous0) && sameBits(view->view1, view->previous1)
        && sameBits(view->view2, view->previous2) && sameBits(view->projection, view->previousProjection);
    bool calm = dot(view->wind.xyz, view->wind.xyz) <= 0.0 && dot(view->previousWind.xyz, view->previousWind.xyz) <= 0.0;
    return camera && (!sways || calm || (sameBits(view->wind, view->previousWind) && sameBits(view->windTime, view->previousWindTime)));
}

// Whether a group's transform from this View is as in the last Frame. Row 1's w is its arrival fade, not its transform.
bool groupStill(GroupView a, GroupView b)
{
    return sameBits(a.row0, b.row0) && sameBits(float4(a.row1.xyz, 0.0), float4(b.row1.xyz, 0.0)) && sameBits(a.row2, b.row2)
        && sameBits(a.high, b.high) && sameBits(a.low, b.low);
}

// A point in the camera frame's axes, camera-relative, into a pose's view axes.
float3 toViewOf(Pose pose, float3 p)
{
    return float3(dot(pose.view0.xyz, p), dot(pose.view1.xyz, p), dot(pose.view2.xyz, p));
}

// One mesh's row in the mesh table, per frame slot (MeshRow): its bounds and its Detail Levels' draw commands.
struct MeshRow
{
    float4 sphere;       // xyz: centre, w: radius, in the mesh's axes, around every Detail Level
    float4 switchHeight; // level i draws while the sphere's height on screen, as a fraction of the screen's, is at least this
    uint4 info;          // x: its first draw command, one per Detail Level and Submesh, level by level, then one for
                         // its Impostor; y: its mesh Detail Levels, 0 to 4 (0 draws none); z: its Submeshes, 1 or more;
                         // w: its Impostor's word (impostor-frames.slang), 0 while it has none ready
    float4 impostorSphere; // its Impostor's frames and card: xyz centre, w radius, around Level 0 only
    float4 wind;         // a Foliage mesh's: x: 1 over its stiffness (0: it does not move); y: its top above its origin;
                         // z: the most the Frame's Wind moves a vertex (windMargin), all in mesh units; 0 for a Static mesh
    uint4 arrival;       // a CPU Scatter variant slot fading in to this mesh (cull.slang's arrive): x: the fade threshold
                         // it keeps, 0 for none; y: the row of the mesh it replaces plus 1, 0 for none; z: its caster
                         // Level's command from info.x plus 1, 0 for none (cull.slang's castCached); w: a Foliage
                         // mesh's radii, a byte a vertex, from this 32-byte unit of the mesh buffer (VertexRadii), 0 for none;
                         // a posed mesh's: how many vertices on, signed, each one's place in the last Frame lies, 0 where it
                         // kept its shape (PosedShape.Back)
};

// VkDrawIndexedIndirectCommand: 20 bytes.
struct DrawCommand
{
    uint indexCount;
    uint instanceCount;
    uint firstIndex;
    int vertexOffset;
    uint firstInstance;
};

// Where one instance stands in one Frame, for every vertex of it (placementOf in placement.slang).
struct Placement
{
    float4 row0;         // xyz: rows of the turn and scale from the mesh's axes to the View's; w: its origin in the View's
    float4 row1;         // axes
    float4 row2;
    float4 wind;         // WindPose: x, y: direction; z: bend; w: limb
    float4 more;         // x: flutter; y: phase; z: how far its bounding sphere's centre is; w: the sphere's radius, metres
};

// One Foliage instance a View shows, 176 bytes, in the View's placements: named by Visible.instance's low bits where
// that has FlagPlaced.
struct PlacedInstance
{
    Placement now;
    Placement before;    // in the last Frame; now's bits where nothing it depends on moved
    uint slot;           // its slot in the instance pool
    uint albedo;         // Instance.albedo; bit 31 set where nothing moved
    uint radii;          // MeshRow.arrival.w
    float scale;         // its scale, its group's included
};

// One visible instance, 8 bytes: the cull appends it at its command's firstInstance, the vertex shader reads it by
// gl_InstanceIndex.
struct Visible
{
    uint instance;       // its slot in the instance pool, or with FlagPlaced its row in the View's placements
    uint group;          // low 24 bits: its group's row in the View's GroupView table; high 8 bits: its fade
};

// Visible.instance's flag: the cull placed the instance for all its vertices (PlacedInstance in placement.slang).
static const uint FlagPlaced = 1u << 31;

// The low 24 bits of Instance.mesh and Visible.group.
static const uint IndexMask = 0xFFFFFF;

// Instance.mesh's flag for alpha-tested or animated instances: drawn last, culled against the finished Hi-Z pyramid,
// and never written into it, so they cannot hide what they let through.
static const uint FlagFoliage = 1u << 24;

// Instance.mesh's flag for GPU Scatter instances (scatter.slang): only the cull's scatter mode takes them, thinned by
// distance, and the vertex shader shrinks and widens them as they thin.
static const uint FlagScatter = 1u << 25;

// A Scatter instance's roll, in [0, 1): a hash of its position's bits, so it stays put while the camera moves.
float scatterRoll(Instance instance)
{
    uint h = asuint(instance.position.x) * 0x9E3779B1u;
    h ^= asuint(instance.position.y) * 0x85EBCA77u;
    h ^= asuint(instance.position.z) * 0xC2B2AE3Du;
    h ^= h >> 15;
    h *= 0x2C1B3C6Du;
    h ^= h >> 13;
    return float(h >> 8) * (1.0 / 16777216.0);
}

// The share of Scatter instances kept at distance d: all out to scatter.x, then halving as the distance doubles, none
// from scatter.y. An instance is kept while its roll is below it, so thinning is stateless and nested.
float scatterDensity(float4 scatter, float d)
{
    return d >= scatter.y ? 0.0 : min(1.0, scatter.x / max(d, 1e-6));
}

// How a kept Scatter instance is drawn at distance d: x, its horizontal scale, which keeps the ground covered as the
// instances thin (1 / sqrt of the density, at most scatter.z); y, its height's scale, which shrinks it into the ground
// over the last 15% of the density above its roll and of the distance before scatter.y, so it leaves without a pop or
// a discard.
float2 scatterShape(float4 scatter, float d, float roll)
{
    float density = scatterDensity(scatter, d);
    float widen = min(rsqrt(max(density, 1e-6)), scatter.z);
    float leave = min(saturate((density - roll) / (0.15 * max(density, 1e-6))), saturate((scatter.y - d) / (0.15 * scatter.y)));
    return float2(widen, smoothstep(0.0, 1.0, leave));
}

// Where Visible.group keeps its fade: 0 draws every pixel; otherwise bits 0 to 6 are the threshold q (1 to 127) and
// bit 7 says which side. Inside a Detail Level's fade band an instance draws in both levels: the finer keeps the pixels
// whose dither value is below q, the coarser the rest, so every pixel shows exactly one of them.
static const uint FadeShift = 24;
static const uint FadeCoarser = 128;

// How far above a switch height the fade band reaches, as a fraction of it (InstanceCull.FadeBand).
static const float FadeBand = 0.1;

// A pixel's dither value, 0 to 127: Roberts' R2 sequence over the pixel's coordinates in 32-bit fixed point, so the CPU
// mirror (InstanceCull.Keeps) gets the same bits, moved by the View's fade offset this Frame (ViewConstants.jitter.w):
// under TAA each pixel steps through eight values 16 apart over the jitter's phases (3k mod 8 sixteenths, an order
// whose neighbours lie far apart, so an exponential history flickers least), and the history blends the two levels in
// the fade's proportion. The sum wraps, which keeps the value in 0 to 127.
uint dither(uint2 pixel, uint offset)
{
    return ((pixel.x * 3242174889u) + (pixel.y * 2447445414u) + (offset << 25)) >> 25;
}

// Whether a pixel of an instance drawn with fade shows this Frame. Both levels of a fade take the same dither value,
// so every pixel still shows exactly one of them.
bool keeps(ViewConstants* view, uint2 pixel, uint fade)
{
    return fade == 0 || ((dither(pixel, uint(view->jitter.w)) < (fade & 127u)) != ((fade & FadeCoarser) != 0));
}

// The coarser level's depth inside a fade, as a share of what it places: 2^-15 nearer the far plane, a few millimetres
// at 100 m. Where the two levels have the same triangle both pass the shading's depth EQUAL, and the pre-pass's
// dither picked only one; this nudge makes the other fail it, so each pixel shades once (docs/design/depth-prepass.md).
// The pre-pass and the shading place by the same function, so both nudge the same vertices by the same bits.
static const float CoarserDepth = 1.0 - (1.0 / 32768.0);

// A cut-out's threshold at a pixel this Frame: interleaved gradient noise (Jimenez 2014), which varies quickly across
// pixels, so a dithered edge reads as partial coverage, moved by the View's cut-out offset (ViewConstants.jitter.z).
// Under TAA the jitter's eight phases take the eight offsets k / 8 in bit-reversed order, so a still pixel's eight
// thresholds are stratified, the history averages its coverage to within 1/8, and each half of the period already
// covers both halves of the range; without TAA the offset is 0 and each pixel keeps one threshold.
float cutoutThreshold(ViewConstants* view, float2 pixel)
{
    float noise = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
    return frac(noise + view->jitter.z);
}

// A unit quaternion from four snorm16, normalised: the record rounds each part to 1 / 32767.
float4 unpackRotation(uint2 packed)
{
    float4 q = float4(
        float(int(packed.x << 16) >> 16),
        float(int(packed.x) >> 16),
        float(int(packed.y << 16) >> 16),
        float(int(packed.y) >> 16)) * (1.0 / 32767.0);
    return q * rsqrt(dot(q, q));
}

// v turned by a unit Hamilton quaternion: v + 2w (u x v) + 2 u x (u x v), as CameraView.Rotate does in double.
float3 rotate(float4 q, float3 v)
{
    float3 t = cross(q.xyz, v) * 2.0;
    return (v + (t * q.w)) + cross(q.xyz, t);
}

float3 unpackAlbedo(uint packed)
{
    return float3(float(packed & 1023u), float((packed >> 10) & 1023u), float((packed >> 20) & 1023u)) * (1.0 / 1023.0);
}

float3 turn(GroupView g, float3 v)
{
    return float3(dot(g.row0.xyz, v), dot(g.row1.xyz, v), dot(g.row2.xyz, v));
}

// The largest channel a pass writes into the FP16 Scene Target, as the Atmosphere's (docs/design/hdr-output.md): half
// of 65504, so one more additive blend stays finite.
static const float SceneLargest = 32768.0;

// Light safe to store: NaN becomes 0, then the colour is scaled down to SceneLargest, keeping its hue. A smooth
// surface's specular peak at grazing light can reach millions times the light's colour.
float4 stored(float3 light)
{
    float3 v = float3(isnan(light.x) ? 0.0 : light.x, isnan(light.y) ? 0.0 : light.y, isnan(light.z) ? 0.0 : light.z);
    v = clamp(v, float3(0.0), float3(3.0e38));
    float brightest = max(v.x, max(v.y, v.z));
    return float4(v * min(1.0, SceneLargest / max(brightest, 1e-30)), 1.0);
}
