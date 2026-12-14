// Shared by cull.slang and terrain-cull.slang: whether a bounding sphere lies behind a View's Hi-Z pyramid (hiz.slang).
// HiZ.Occluded is the CPU mirror. docs/design/gpu-culling.md#pyramid gives the reasons.

// The slopes c / forward of the two tangents from the eye to a circle at (c, forward), radius r; a tangent past 90
// degrees from the view axis has none, so that side is open (Mara and McGuire 2013, written from the maths).
float2 tangents(float c, float forward, float radius, float c2)
{
    float length = sqrt((c * c) + c2);
    float lowDenominator = (forward * length) + (c * radius);
    float highDenominator = (forward * length) - (c * radius);
    float low = lowDenominator > 0.0 ? ((c * length) - (radius * forward)) / lowDenominator : -1e30;
    float high = highDenominator > 0.0 ? ((c * length) + (radius * forward)) / highDenominator : 1e30;
    return float2(low, high);
}

int pixel(float clip, uint size)
{
    return int(clamp(floor(((clip * 0.5) + 0.5) * float(size)), 0.0, float(size - 1)));
}

// Whether the sphere, in view axes, lies behind every texel of the pyramid under its projected box. Under reversed Z
// the pyramid keeps the farthest depth as the MIN, and the sphere's nearest depth is near / (forward - radius).
// projection is the View's (x = f / aspect, y = f, z = near), area its size in pixels, levels the pyramid's for it.
bool occludedBy(Texture2D<float> pyramid, float4 projection, uint2 area, uint levels, float3 centre, float radius)
{
    float forward = -centre.z;
    float near = projection.z;
    if (forward - radius <= near)
    {
        return false;
    }

    float c2 = (forward * forward) - (radius * radius);
    float2 x = tangents(centre.x, forward, radius, c2);
    float2 y = tangents(centre.y, forward, radius, c2);
    int x0 = pixel(projection.x * x.x, area.x);
    int x1 = pixel(projection.x * x.y, area.x);
    int y0 = pixel(-projection.y * y.y, area.y);
    int y1 = pixel(-projection.y * y.x, area.y);

    // The finest level whose texels split the box's pixel span at most once per axis.
    int differ = (x0 ^ x1) | (y0 ^ y1);
    int highest = differ == 0 ? 0 : firstbithigh(differ);
    int level = min(max(highest, 1) - 1, int(levels) - 1);
    int shift = level + 1;
    float farthest = min(
        min(pyramid.Load(int3(x0 >> shift, y0 >> shift, level)), pyramid.Load(int3(x1 >> shift, y0 >> shift, level))),
        min(pyramid.Load(int3(x0 >> shift, y1 >> shift, level)), pyramid.Load(int3(x1 >> shift, y1 >> shift, level))));
    return near / (forward - radius) < farthest;
}
