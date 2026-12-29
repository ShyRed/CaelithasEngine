// One local light and the cells of a View's light grid (CaelithasEngine.Rendering.Lights.LocalLights): shared by
// light-grid.slang, which fills the cells, and lights.slang, whose receivers read them. LightGrid is this file's maths on
// the CPU, which the tests drive, so a change here changes it there. docs/design/local-lights.md gives the reasons.

// 64 bytes, in a View's axes, camera-relative: LocalLights.Record.
struct LocalLight
{
    float4 place;        // xyz: where it is, metres; w: 1 over its reach squared
    float4 color;        // rgb: what a white Lambertian a metre off shows facing it, pre-exposed; w: its source radius squared
    float4 cone;         // xyz: unit, the way a cone shines; w: with offset below, the cone's edge; 0 for a round light
    float4 more;         // x: the cone's offset, 1 for a round light; y: its shadow's cube, from 1 on, 0 for none; z: how wide
                         // a texel of it is a metre from the light; w: how much of the shadow shows, 0 to 1
};

static const uint3 GridCells = uint3(16, 9, 24);
static const uint CellsPerView = GridCells.x * GridCells.y * GridCells.z;
static const float GridNear = 0.5;
static const float GridFar = 200.0;

// The slice a view depth lies in, as a number with its share: 0 at GridNear, 24 at GridFar.
float gridSlice(float depth)
{
    return log(max(depth, GridNear) / GridNear) * (float(GridCells.z) / log(GridFar / GridNear));
}

float gridDepth(float slice)
{
    return GridNear * exp(slice * (log(GridFar / GridNear) / float(GridCells.z)));
}
