// The Anime Shading Preset's lines (CaelithasEngine.Rendering.Views.ViewEdges): right after a View whose preset
// draws outlines, one full-screen triangle over its area reads the View's depth and darkens the Scene Target where the
// surface bends sharply or ends. Reversed-Z depth is affine across any plane on screen, so its second difference is
// zero on a flat face and large at a crease. A step in depth is a silhouette: its near side gets the line, which closes
// the gaps an inverted hull leaves at hard edges. Lines fade out with distance. The pipeline's stencil test skips ground
// pixels, terrain's and the grass's, so they get no line of their own; their depth still feeds their neighbours' tests. The multiply blend only
// darkens, so no stored value can grow past the Scene Target's cap or become NaN. docs/design/shading-presets.md gives
// the reasons and constants.

[[vk::push_constant]] cbuffer Edges
{
    int4 area;     // the View's pixels: left, top, right and bottom, exclusive
    float near;    // the camera's near plane, metres: depth is near / distance
    float unused0;
    float unused1;
    float unused2;
};

[[vk::binding(0, 0)]] Sampler2D depth;   // reversed-Z, 0 at infinity

// A crease starts at this second difference of depth over depth, and is a full line at the next.
static const float EdgeStart = 0.001;
static const float EdgeFull = 0.003;
// A neighbour this much nearer or farther, as a share of depth, is across a silhouette.
static const float EdgeJump = 0.05;
// Lines fade out between these distances, in metres.
static const float EdgeFadeStart = 60.0;
static const float EdgeFadeEnd = 120.0;
// How dark a full line makes its pixel.
static const float EdgeStrength = 0.8;

float depthAt(int2 p)
{
    return depth.Load(int3(p, 0)).r;
}

// The line's strength along one axis: 1 on a silhouette's near side, a crease's sharpness, 0 on a plane or on a
// silhouette's far side.
float lineAlong(float before, float here, float after)
{
    float jump = EdgeJump * here;
    if (here - min(before, after) > jump)
    {
        return 1.0;
    }

    if (max(before, after) - here > jump)
    {
        return 0.0;
    }

    return smoothstep(EdgeStart, EdgeFull, abs((before + after) - (2.0 * here)) / here);
}

// The line along one axis at p, from its two neighbours. At the View's edge one is missing, and a clamped or mirrored
// one would turn the second difference into a first and draw a crease along the border, so that axis draws none.
float lineAt(int2 p, int2 step, float here)
{
    int2 before = p - step;
    int2 after = p + step;
    if (any(before < area.xy) || any(after >= area.zw))
    {
        return 0.0;
    }

    return lineAlong(depthAt(before), here, depthAt(after));
}

[shader("vertex")]
float4 edgesVertex(uint vertex : SV_VertexID) : SV_Position
{
    float2 corner = float2(float((vertex << 1) & 2), float(vertex & 2));
    return float4(corner * 2.0 - 1.0, 0.0, 1.0);
}

[shader("fragment")]
float4 edgesFragment(float4 position : SV_Position) : SV_Target
{
    int2 p = int2(position.xy);
    float here = depthAt(p);
    if (here <= 0.0)
    {
        return float4(1.0);
    }

    float x = lineAt(p, int2(1, 0), here);
    float y = lineAt(p, int2(0, 1), here);
    float fade = 1.0 - smoothstep(EdgeFadeStart, EdgeFadeEnd, near / here);
    return float4(float3(1.0 - (EdgeStrength * fade * max(x, y))), 1.0);
}
