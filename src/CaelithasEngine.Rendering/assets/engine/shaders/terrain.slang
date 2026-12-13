// Terrain (CaelithasEngine.Rendering.Terrain.TerrainDraw): one shared 65 x 65 grid mesh with skirts, instanced once
// per drawn Node, its vertices read from the Tile Pool by the Node's slot. TerrainMorph is the CPU mirror of the morph,
// CameraView and CameraRelative of the camera-relative maths; docs/design/terrain-rendering.md gives the reasons.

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

// One drawn Node, in a per-frame-slot ring: TerrainDraw.NodeRecord.
struct NodeRecord
{
    float4 offsetHigh;   // xyz: camera-to-origin offset as a hi/lo float pair; w: where the morph starts, metres
    float4 offsetLow;    // xyz: the low half; w: where the morph ends, metres
    float4 origin;       // xyz: the Node's origin from the body's centre, body axes (to about 0.5 m); w: skirt depth
    uint4 info;          // x: Tile Pool slot; y: edges facing a coarser Node; z: edges facing finer Nodes; w: level
};

// One terrain in one View.
[[vk::push_constant]] cbuffer Draw
{
    float4 model0;       // rows of the turn from body axes into the camera frame's axes (xyz); model0.w: body radius
    float4 model1;
    float4 model2;
    uint4* pool;         // the Tile Pool: per slot 67 x 67 samples of (float3 vertex bits, packed normal)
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
};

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

uint4 sampleAt(uint4* tile, int i, int j)
{
    return tile[(j + 1) * Stride + i + 1];
}

// Vertex ids below GridVertices are the grid, row by row; the next 4 x 65 are skirts, one per edge vertex, by edge
// MinY, MaxX, MaxY, MinX.
[shader("vertex")]
TerrainOut terrainVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    NodeRecord node = nodes[instance];
    uint4* tile = pool + node.info.x * Stride * Stride;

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

    uint4 own = sampleAt(tile, i, j);
    float3 v = asfloat(own.xyz);

    // The morph factor by the unmorphed vertex's distance, then the edge rules: odd vertices facing a coarser Node
    // snap fully, those facing finer Nodes stay (TerrainMorph.EdgeFactor).
    float3 unmorphed = (node.offsetHigh.xyz + turned(v)) + node.offsetLow.xyz;
    float k = saturate((length(unmorphed) - node.offsetHigh.w) / (node.offsetLow.w - node.offsetHigh.w));
    uint edge = i == 0 ? 1u : i == int(Quads) ? 2u : j == 0 ? 4u : j == int(Quads) ? 8u : 0u;
    k = (node.info.y & edge) != 0 ? 1.0 : (node.info.z & edge) != 0 ? 0.0 : k;

    // Towards the midpoint of the two even vertices the coarser grid joins (TerrainMorph.Position).
    int di = i & 1;
    int dj = j & 1;
    uint4 a = sampleAt(tile, i - di, j - dj);
    uint4 b = sampleAt(tile, i + di, j + dj);
    float3 middle = (asfloat(a.xyz) + asfloat(b.xyz)) * 0.5;
    float3 p = v + ((middle - v) * k);

    float3 normal = decodeNormal(own.w);
    float3 coarseNormal = normalize(decodeNormal(a.w) + decodeNormal(b.w));
    normal = normalize(normal + ((coarseNormal - normal) * k));

    float3 body = node.origin.xyz + p;
    float3 up = normalize(body);
    if (skirt)
    {
        p -= up * node.origin.w;
    }

    precise float3 relative = (node.offsetHigh.xyz + turned(p)) + node.offsetLow.xyz;

    TerrainOut output;
    output.position = clipOf(toView(relative));
    output.normal = toView(turned(normal));
    output.height = length(body) - model0.w;
    output.slope = dot(normal, up);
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

// The wireframe Debug View's lines: as bright as lit white ground.
[shader("fragment")]
float4 wireFragment(TerrainOut input) : SV_Target
{
    return float4(view->light.rgb * (1.0 + view->light.w), 1.0);
}
