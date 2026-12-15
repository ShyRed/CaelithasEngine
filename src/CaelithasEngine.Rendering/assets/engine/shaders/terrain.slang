// Terrain (CaelithasEngine.Rendering.Terrain.TerrainDraw): one shared 65 x 65 grid mesh with skirts, instanced once
// per drawn Node, its vertices read from the Tile Pool by the Node's slot. TerrainMorph is the CPU mirror of the morph,
// TerrainPosition of the camera-relative position; docs/design/terrain-rendering.md gives the reasons.

// One View's constants: the same block as mesh.slang's, in the Views pass's per-frame-slot ring.
struct ViewConstants
{
    float4 view0;        // rows of the rotation-only view matrix: frame axes to view axes (xyz)
    float4 view1;
    float4 view2;
    float4 projection;   // x = f / aspect, y = f, z = near; clip = (x * px, -y * py, pz, -z)
    float4 toLight;      // xyz: unit direction towards the directional light, in view axes
    float4 light;        // rgb: what a white surface facing the light shows; w: the ambient fraction of it
    float4 sky;          // rgb: the sky fill's colour
};

// One drawn Node, in a per-frame-slot ring: TerrainDraw.NodeRecord. Nothing here places a vertex: that comes from the
// sample and the View alone, so Nodes sharing a vertex draw it with the same bits.
struct NodeRecord
{
    float4 morph;        // x: where the morph starts, metres; y: where it ends; z: skirt depth
    uint4 info;          // x: Tile Pool slot; y: edges facing a coarser Node; z: edges facing finer Nodes; w: level
    float4 uv;           // xy: the ground textures' coordinates at sample (0, 0), in repeats, whole repeats taken
                         // off; z: repeats per sample step (TerrainDraw.TextureOrigin)
};

// One Tile Pool sample, TerrainPosition.Sample: a ground point in the body-fixed frame as whole units (floats) plus
// 16-bit fractions of a unit, and its packed normal. The pool holds it as a uint4 and a uint2 (TilePool).
struct TileSample
{
    float3 high;
    uint normal;
    uint lowXY;          // x in the low half, y in the high half
    uint lowZ;           // z in the low half
};

// One terrain in one View.
[[vk::push_constant]] cbuffer Draw
{
    float4 model0;       // rows of the turn from body axes into the camera frame's axes (xyz); model0.w: body radius
    float4 model1;       // w: one fraction step in metres
    float4 model2;
    float4 eyeHigh;      // xyz: the eye in body axes, encoded as the samples are (TerrainPosition.Eye)
    float4 eyeLow;       // xyz: its fractions, whole numbers
    float4 eyeRest;      // xyz: what the encoding leaves out, metres
    uint4* pool;         // the Tile Pool's whole units and normals: per slot 67 x 67
    uint2* poolLow;      // its fractions, by the same index
    NodeRecord* nodes;   // this View's drawn Nodes, by instance
    ViewConstants* view;
};

static const uint Samples = 65;      // SurfaceChunk.Samples
static const uint Stride = 67;       // SurfaceChunk.Stride: the tile's row length, border included
static const uint Quads = 64;
static const uint GridVertices = Samples * Samples;

struct TerrainOut
{
    float4 position : SV_Position;
    float3 normal : NORMAL;     // view axes
    float height : HEIGHT;      // metres above the body's radius
    float slope : SLOPE;        // cosine between the ground normal and the way up
    float2 uv : TEXCOORD;       // the ground textures' coordinates, in repeats
    float3 alongI : TANGENT;    // the ground along the grid's i and j, view axes, for the normal maps
    float3 alongJ : BINORMAL;
};

// A TerrainMaterial's textures: the Shore, Flat and Steep colours, then their normal maps (TerrainDraw.UpdateMaterial).
[[vk::binding(0, 0)]] Sampler2D ground[6];

float4 clipOf(float3 p)
{
    float4 projection = view->projection;
    return float4(p.x * projection.x, -p.y * projection.y, projection.z, -p.z);
}

float3 toView(float3 p)
{
    return float3(dot(view->view0.xyz, p), dot(view->view1.xyz, p), dot(view->view2.xyz, p));
}

float3 turned(float3 p)
{
    return float3(dot(model0.xyz, p), dot(model1.xyz, p), dot(model2.xyz, p));
}

// SurfaceChunk.DecodeNormal: octahedral, two snorm16 with x in the low half.
float3 decodeNormal(uint packed)
{
    float x = max(float(int(packed << 16) >> 16) / 32767.0, -1.0);
    float y = max(float(int(packed) >> 16) / 32767.0, -1.0);
    float z = 1.0 - abs(x) - abs(y);
    if (z < 0.0)
    {
        float fx = (1.0 - abs(y)) * (x >= 0.0 ? 1.0 : -1.0);
        float fy = (1.0 - abs(x)) * (y >= 0.0 ? 1.0 : -1.0);
        x = fx;
        y = fy;
    }

    return normalize(float3(x, y, z));
}

TileSample sampleAt(uint tile, int i, int j)
{
    uint index = tile + uint((j + 1) * int(Stride) + i + 1);
    uint4 high = pool[index];
    uint2 low = poolLow[index];
    TileSample s;
    s.high = asfloat(high.xyz);
    s.normal = high.w;
    s.lowXY = low.x;
    s.lowZ = low.y;
    return s;
}

float3 lowOf(TileSample s)
{
    return float3(float(s.lowXY & 0xFFFFu), float(s.lowXY >> 16), float(s.lowZ & 0xFFFFu));
}

// A sample's point relative to the eye, in body axes (TerrainPosition.Relative). Near the eye both differences are
// exact and the sum rounds once; the result depends only on the sample and the View.
// That holds only as written: TerrainDraw.Shader asks for NoContraction on every float operation, since a driver that
// reassociates adds the fraction to the whole units first, where floats step by half a metre.
float3 relativeOf(TileSample s)
{
    return ((s.high - eyeHigh.xyz) + (lowOf(s) - eyeLow.xyz) * model1.w) - eyeRest.xyz;
}

// Whether x orders before y by their bits, x first: the same answer from every Node holding both.
bool before(float3 x, float3 y)
{
    uint3 u = asuint(x);
    uint3 w = asuint(y);
    return u.x != w.x ? u.x < w.x : u.y != w.y ? u.y < w.y : u.z < w.z;
}

// Vertex ids below GridVertices are the grid, row by row; the next 4 x 65 are skirts, one per edge vertex, by edge
// MinY, MaxX, MaxY, MinX.
// The untextured pipelines skip the texture coordinates and the four extra samples the normal maps' directions take.
[shader("vertex")]
TerrainOut terrainVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    return vertexOf(vertex, instance, false);
}

[shader("vertex")]
TerrainOut texturedVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    return vertexOf(vertex, instance, true);
}

TerrainOut vertexOf(uint vertex, uint instance, bool textured)
{
    NodeRecord node = nodes[instance];
    uint tile = node.info.x * Stride * Stride;

    bool skirt = vertex >= GridVertices;
    int i;
    int j;
    if (skirt)
    {
        uint s = vertex - GridVertices;
        uint edge = s / Samples;
        int t = int(s % Samples);
        i = edge == 1 ? int(Quads) : edge == 3 ? 0 : t;
        j = edge == 0 ? 0 : edge == 2 ? int(Quads) : t;
    }
    else
    {
        i = int(vertex % Samples);
        j = int(vertex / Samples);
    }

    TileSample own = sampleAt(tile, i, j);
    float3 v = relativeOf(own);

    // The morph factor by the unmorphed vertex's distance, then the edge rules: odd vertices facing a coarser Node
    // snap fully, those facing finer Nodes stay (TerrainMorph.EdgeFactor).
    float k = saturate((length(v) - node.morph.x) / (node.morph.y - node.morph.x));
    uint edge = i == 0 ? 1u : i == int(Quads) ? 2u : j == 0 ? 4u : j == int(Quads) ? 8u : 0u;
    k = (node.info.y & edge) != 0 ? 1.0 : (node.info.z & edge) != 0 ? 0.0 : k;

    // Towards the midpoint of the two even vertices the coarser grid joins (TerrainMorph.Position). A vertex that
    // does not move takes v itself, and the two targets are summed in an order fixed by their bits, not by the Node's
    // orientation: a driver may reassociate without NoContraction, so shared vertices must take identical paths.
    int di = i & 1;
    int dj = j & 1;
    TileSample a = sampleAt(tile, i - di, j - dj);
    TileSample b = sampleAt(tile, i + di, j + dj);
    float3 ra = relativeOf(a);
    float3 rb = relativeOf(b);
    float3 first = before(rb, ra) ? rb : ra;
    float3 second = before(rb, ra) ? ra : rb;
    float3 middle = (first + second) * 0.5;
    float3 p = (di | dj) == 0 || k == 0.0 ? v : v + ((middle - v) * k);

    float3 normal = decodeNormal(own.normal);
    float3 coarseNormal = normalize(decodeNormal(a.normal) + decodeNormal(b.normal));
    normal = normalize(normal + ((coarseNormal - normal) * k));

    // The point from the body's centre, to about half a metre: enough for the way up and the height's colours.
    float3 body = own.high + lowOf(own) * model1.w;
    float3 up = normalize(body);
    if (skirt)
    {
        p -= up * node.morph.z;
    }

    float3 relative = turned(p);

    TerrainOut output;
    output.position = clipOf(toView(relative));
    output.normal = toView(turned(normal));
    output.height = length(body) - model0.w;
    output.slope = dot(normal, up);
    output.uv = float2(0.0, 0.0);
    output.alongI = float3(0.0, 0.0, 0.0);
    output.alongJ = float3(0.0, 0.0, 0.0);
    if (textured)
    {
        // The ground's directions along the grid, by central differences over the tile's border, for the normal maps.
        float3 alongI = relativeOf(sampleAt(tile, i + 1, j)) - relativeOf(sampleAt(tile, i - 1, j));
        float3 alongJ = relativeOf(sampleAt(tile, i, j + 1)) - relativeOf(sampleAt(tile, i, j - 1));
        output.uv = node.uv.xy + float2(float(i), float(j)) * node.uv.z;
        output.alongI = toView(turned(alongI));
        output.alongJ = toView(turned(alongJ));
    }

    return output;
}

// A stand-in for M3's materials: sand by the sea, grass, rock on steep ground, snow up high, a dark sea floor.
float3 groundAlbedo(float height, float slope)
{
    float3 seabed = float3(0.10, 0.11, 0.10);
    float3 sand = float3(0.40, 0.36, 0.26);
    float3 grass = float3(0.10, 0.17, 0.05);
    float3 rock = float3(0.24, 0.22, 0.20);
    float3 snow = float3(0.80, 0.82, 0.86);
    float3 colour = lerp(sand, grass, smoothstep(4.0, 40.0, height));
    colour = lerp(colour, rock, smoothstep(0.93, 0.80, slope));
    colour = lerp(colour, snow, smoothstep(2200.0, 2600.0, height) * smoothstep(0.70, 0.85, slope));
    return lerp(seabed, colour, smoothstep(-30.0, 0.0, height));
}

[shader("fragment")]
float4 terrainFragment(TerrainOut input) : SV_Target
{
    float3 normal = normalize(input.normal);
    float lit = max(dot(normal, view->toLight.xyz), 0.0) + view->light.w;
    return float4(groundAlbedo(input.height, input.slope) * view->light.rgb * lit, 1.0);
}

// A layer's colour, blended with itself turned a quarter and MacroRepeats times larger, so its repeats show less.
// TerrainDraw.TextureOrigin keeps Nodes that meet a whole multiple of MacroRepeats apart, and a quarter turn keeps
// whole numbers whole, so both samples join across Node edges.
static const float MacroRepeats = 7.0;

float3 layerColour(uint layer, float2 uv)
{
    float2 macro = float2(-uv.y, uv.x) / MacroRepeats + 0.37;
    return (ground[layer].Sample(uv).rgb + ground[layer].Sample(macro).rgb) * 0.5;
}

// A layer's normal in its texture's axes: BC5 holds x and y, OpenGL style.
float3 layerNormal(uint layer, float2 uv)
{
    float2 xy = ground[3 + layer].Sample(uv).xy * 2.0 - 1.0;
    return float3(xy, sqrt(saturate(1.0 - dot(xy, xy))));
}

// The ground with a TerrainMaterial: Shore, Flat and Steep blend by height and slope as groundAlbedo's sand, grass and
// rock do; snow and the sea floor keep their stand-in colours. A normal map's +Y is up in its image, which is the
// grid's -j, as image rows run with j.
[shader("fragment")]
float4 texturedFragment(TerrainOut input) : SV_Target
{
    float steep = smoothstep(0.93, 0.80, input.slope);
    float shore = (1.0 - smoothstep(4.0, 40.0, input.height)) * (1.0 - steep);
    float plain = (1.0 - shore) * (1.0 - steep);
    float3 colour = float3(0.0);
    float3 bent = float3(0.0);
    if (shore > 0.001)
    {
        colour += layerColour(0, input.uv) * shore;
        bent += layerNormal(0, input.uv) * shore;
    }

    if (plain > 0.001)
    {
        colour += layerColour(1, input.uv) * plain;
        bent += layerNormal(1, input.uv) * plain;
    }

    if (steep > 0.001)
    {
        colour += layerColour(2, input.uv) * steep;
        bent += layerNormal(2, input.uv) * steep;
    }

    float3 snow = float3(0.80, 0.82, 0.86);
    float3 seabed = float3(0.10, 0.11, 0.10);
    float snowy = smoothstep(2200.0, 2600.0, input.height) * smoothstep(0.70, 0.85, input.slope);
    colour = lerp(colour, snow, snowy);
    colour = lerp(seabed, colour, smoothstep(-30.0, 0.0, input.height));

    float3 normal = normalize(input.normal);
    float3 alongI = normalize(input.alongI - normal * dot(normal, input.alongI));
    float3 alongJ = normalize(input.alongJ - normal * dot(normal, input.alongJ));
    bent = normalize(bent);
    float3 shaded = normalize(alongI * bent.x - alongJ * bent.y + normal * bent.z);
    shaded = normalize(lerp(shaded, normal, snowy));
    float lit = max(dot(shaded, view->toLight.xyz), 0.0) * smoothstep(-0.05, 0.05, dot(normal, view->toLight.xyz)) + view->light.w;
    return float4(colour * view->light.rgb * lit, 1.0);
}

// The wireframe Debug View's lines: as bright as lit white ground.
[shader("fragment")]
float4 wireFragment(TerrainOut input) : SV_Target
{
    return float4(view->light.rgb * (1.0 + view->light.w), 1.0);
}
