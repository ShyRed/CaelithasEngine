// Effects (CaelithasEngine.Rendering.Effects.EffectsPass): fire, sparks, smoke, dust and whatever else is seen and never touched.
// placeParticles, once for each slot of each part a View draws, works out where its particle is from its age and the memory of its
// Effect, and lights it once, at its middle; effectVertex spreads it to a quad that faces the eye; and effectFragment draws its
// picture over the scene in one premultiplied blend, where an opacity of 0 only adds light. EffectParticles is the CPU twin of
// particleAt, which the tests drive, so a change here changes it there. docs/design/effects.md gives the reasons.

#include "instances.slang"
#include "shadows.slang"
import shading;
#include "ambient.slang"

[[vk::push_constant]] cbuffer Effects
{
    ViewConstants* view;
    uint firstJob;       // the View's first job and particle in the buffers
    uint firstParticle;
    float4 area;         // the View's area in the target's pixels: xy offset, zw size
    float4 mist;         // x: e^MistCurve - 1; y: the mist grid's slices; z: 1 while there is mist
    float octaves;       // how many layers of noise a puff has
    float flat;          // 1 for flat tones (Anime)
};

// EffectPartRecord.
struct EffectPart
{
    float4 births;       // x: kind; y: how many; zw: how long each lives, seconds, from and to
    float4 start;        // x: the birth disc's radius, or less than 0 for a ring's; yz: speed, from and to; w: spread, radians
    float4 motion;       // x: 1 for outward; y: lift; z: drag; w: wind
    float4 more;         // x: follow; y: swirl; z: tint; w: 1 where the picture lies along the particle's way
    float4 widthAt;
    float4 width;
    float4 heightAt;
    float4 height;
    float4 opacityAt;
    float4 opacity;
    float4 brightnessAt;
    float4 brightness;
    float4 color;        // rgb: what the world's light falls on; w: the picture
    float4 glowAt;       // the glow's colour over the life: the places, and the colour at each
    float4 glow[4];
};

// EffectDrawRecord.
struct EffectDraw
{
    uint seed;
    uint slots;
    uint newest;
    float newestAge;     // of what lasts: a clock in seconds
    float3 up;
    uint moments;
    float3 way;
    float share;
    float3 side;
    float strength;
    float3 velocity;
    uint firstMoment;
    float4 row0;         // from the Effect's axes into the View's; w: the tint
    float4 row1;
    float4 row2;
    uint part;
    uint firstParticle;
    float dense;         // how many particles each that shows stands for
    float beat;          // the flicker's brightness, about 1, as the Effect's light has it
};

// EffectMoment.
struct EffectMoment
{
    float4 place;        // xyz: where the Effect was, from the eye, in its axes; w: how long ago
    float4 drift;        // xyz: the wind added up; w: the strength
    float4 pull;         // xyz: the same, fading at the part's drag
};

// One particle as it is drawn.
struct Particle
{
    float4 place;        // xyz: its middle in view axes; w: its opacity, 0 to 1
    float4 right;        // xyz: half its width across; w: its own number, which its picture is made from
    float4 up;           // xyz: half its height along; w: the share of its life that has passed, a flame's age in seconds
    float4 lit;          // rgb: what it shows of light from everywhere and of the mist before it; w: its picture, and after the
                         // point how much of the directed light is firelight, 0 to 0.9 for all of it
    float4 directed;     // rgb: what it shows of light from one way, facing it; w: metres it softens over before the ground.
                         // A flame: x: how torn it is, 0 to 1; y: how many of its heights its picture climbs a second;
                         // z: how bright it is beside its brightest, 0 to 1; its lit.r: what bright ground behind it shows
    float4 toLight;      // xyz: that way, as long as the light has one; w: how much shows where the light passes through a puff,
                         // how many times longer than wide a dot is
    float4 glow;         // rgb: what it shines by itself; w: how much of it is there, 0 to 1
};

[[vk::binding(0, 0)]] StructuredBuffer<EffectPart> parts;
[[vk::binding(1, 0)]] StructuredBuffer<EffectDraw> draws;
[[vk::binding(2, 0)]] StructuredBuffer<EffectMoment> moments;
[[vk::binding(3, 0)]] StructuredBuffer<uint2> jobs;
[[vk::binding(4, 0)]] RWStructuredBuffer<Particle> placedParticles;
[[vk::binding(5, 0)]] Texture2D<float> depthTarget;        // reversed-Z, 0 at infinity
[[vk::binding(6, 0)]] Sampler3D<float4> mistSum;           // mist.slang's sum: light gathered up to a slice's end, transmittance
[[vk::binding(7, 0)]] StructuredBuffer<Particle> particles;     // placedParticles, as the vertex shader reads them

static const uint PerSecond = 0;
static const uint Lasting = 2;
static const float Tau = 6.28318530718;

// EffectParticles' constants and draws.
static const float ShareEdge = 0.1;
static const float SwirlRate = 2.0;
// EffectImage.
static const uint Puff = 0;
static const uint Flame = 2;

static const uint DrawnLife = 0;
static const uint DrawnTurn = 1;
static const uint DrawnAway = 2;
static const uint DrawnSpeed = 3;
static const uint DrawnBirth = 4;
static const uint DrawnSwirlX = 5;
static const uint DrawnSwirlY = 6;

// A picture is at least this many pixels wide, about half of which shows; what is thinner shines that much less, so a spark far off
// doesn't flicker and a slanted one isn't cut into dots. A dot, bright to its middle, needs one more to look round.
static const float LeastPixels = 2.5;
static const float LeastDotPixels = 3.5;

// As mist.slang.
static const float MistFar = 200.0;
static const float MistCurve = 4.0;

// How far dust and smoke throw light onwards, and how much of it comes back.
static const float Onward = 0.55;

uint mixed(uint x)
{
    x = (x ^ (x >> 16)) * 0x7FEB352Du;
    x = (x ^ (x >> 15)) * 0x846CA68Bu;
    return x ^ (x >> 16);
}

float number(uint seed, uint index, uint what)
{
    return float(mixed(seed ^ mixed((index * 8u) + what + 0x9E3779B9u)) >> 8) * (1.0 / 16777216.0);
}

float faded(float x)
{
    return x < 0.3 ? 1.0 - (x * (0.5 - (x * ((1.0 / 6.0) - (x * ((1.0 / 24.0) - (x / 120.0))))))) : (1.0 - exp(-x)) / x;
}

float risen(float x)
{
    return x < 0.3 ? 0.5 - (x * ((1.0 / 6.0) - (x * ((1.0 / 24.0) - (x * ((1.0 / 120.0) - (x / 720.0))))))) : (x - 1.0 + exp(-x)) / (x * x);
}

float3 along3(float4 at, float life)
{
    return saturate((life - at.xyz) / (at.yzw - at.xyz));
}

float curve(float4 at, float4 value, float life)
{
    float3 a = along3(at, life);
    return value.x + ((value.y - value.x) * a.x) + ((value.z - value.y) * a.y) + ((value.w - value.z) * a.z);
}

EffectMoment remembered(uint first, uint count, float age)
{
    uint older = 0;
    uint newer = count - 1;
    while (newer - older > 1)
    {
        uint middle = (older + newer) / 2;
        bool before = moments[first + middle].place.w >= age;
        older = before ? middle : older;
        newer = before ? newer : middle;
    }

    EffectMoment from = moments[first + older];
    EffectMoment to = moments[first + newer];
    float along = saturate((from.place.w - age) / max(from.place.w - to.place.w, 1e-6));
    EffectMoment m;
    m.place = lerp(from.place, to.place, along);
    m.drift = lerp(from.drift, to.drift, along);
    m.pull = lerp(from.pull, to.pull, along);
    return m;
}

// EffectParticle.
struct Placed
{
    float3 place;
    float3 velocity;
    float life;
    float width;
    float height;
    float opacity;
    float brightness;
    float fade;
    float clock;         // seconds: its age, and of what lasts how long the Effect goes on
};

// EffectParticles.At.
Placed particleAt(EffectPart part, EffectDraw draw, uint slot)
{
    Placed none = (Placed)0;
    uint kind = uint(part.births.x);
    bool perSecond = kind == PerSecond;
    if (slot >= draw.slots || (perSecond && slot > draw.newest))
    {
        return none;
    }

    uint index = perSecond ? draw.newest - slot : slot;
    EffectMoment now = moments[draw.firstMoment + draw.moments - 1];
    float age = 0.0;
    if (perSecond)
    {
        age = draw.newestAge + ((float(slot) - number(draw.seed, index, DrawnBirth)) / part.births.y);
    }
    else if (kind != Lasting)
    {
        age = moments[draw.firstMoment].place.w;
    }

    float span = part.births.z + ((part.births.w - part.births.z) * number(draw.seed, index, DrawnLife));
    if (age < 0.0 || (kind != Lasting && age >= span))
    {
        return none;
    }

    EffectMoment born = now;
    if (kind != Lasting)
    {
        born = remembered(draw.firstMoment, draw.moments, age);
    }

    float strength = kind == Lasting ? draw.strength : born.drift.w;
    float rank = perSecond ? float(index * 2654435769u) * (1.0 / 4294967296.0) : float(index) / float(draw.slots);
    float kept = draw.share * strength;
    float fade = kept > 0.0 ? saturate(((kept * (1.0 + ShareEdge)) - rank) / (kept * ShareEdge)) : 0.0;
    if (fade <= 0.0)
    {
        return none;
    }

    float life = kind == Lasting ? 0.0 : age / span;
    float3 across = cross(draw.way, draw.side);
    float turn = number(draw.seed, index, DrawnTurn);
    if (part.start.x < 0.0)
    {
        // On a ring each goes on from the last by the golden section, which leaves no large gap at any number of them.
        turn = (float(index * 2654435769u) * (1.0 / 4294967296.0)) + (0.05 * turn);
    }

    turn *= Tau;
    float3 outwards = (draw.side * cos(turn)) + (across * sin(turn));
    float away = number(draw.seed, index, DrawnAway);
    bool outward = part.motion.x > 0.0;
    float tilt = part.start.w * (outward ? away : sqrt(away));
    float3 way = outward ? (outwards * cos(tilt)) + (draw.way * sin(tilt)) : (draw.way * cos(tilt)) + (outwards * sin(tilt));
    float3 start = way * (part.start.y + ((part.start.z - part.start.y) * number(draw.seed, index, DrawnSpeed)));
    float3 place = lerp(born.place.xyz, now.place.xyz, part.more.x) + (outwards * (part.start.x < 0.0 ? -part.start.x : part.start.x * sqrt(away)));
    float3 velocity = start;
    float drag = part.motion.z;
    float wind = part.motion.w;
    if (kind != Lasting)
    {
        float x = drag * age;
        float slowed = exp(-x);
        float3 lift = draw.up * part.motion.y;
        place += (start * (age * faded(x))) + (lift * (age * age * risen(x)));
        place += (now.drift.xyz - born.drift.xyz - now.pull.xyz + (born.pull.xyz * slowed)) * wind;
        velocity = (start * slowed) + (lift * (age * faded(x))) + ((now.pull.xyz - (born.pull.xyz * slowed)) * (drag * wind));
        float a = Tau * number(draw.seed, index, DrawnSwirlX);
        float b = Tau * number(draw.seed, index, DrawnSwirlY);
        float wander = part.more.y * (1.0 - exp(-SwirlRate * age));
        place += ((draw.side * sin((3.1 * age) + a)) + (across * sin((2.3 * age) + b))) * wander;
    }
    else
    {
        velocity += now.pull.xyz * (drag * wind);
    }

    float size = 0.5 + (0.5 * strength);
    Placed p;
    p.place = place;
    p.velocity = velocity - (draw.velocity * part.more.x);
    p.life = life;
    p.width = curve(part.widthAt, part.width, life) * size;
    p.height = curve(part.heightAt, part.height, life) * size;
    p.opacity = curve(part.opacityAt, part.opacity, life);
    p.brightness = curve(part.brightnessAt, part.brightness, life) * strength;
    p.fade = fade;
    p.clock = kind == Lasting ? draw.newestAge : age;
    return p;
}

float3 intoView(EffectDraw draw, float3 v)
{
    return float3(dot(draw.row0.xyz, v), dot(draw.row1.xyz, v), dot(draw.row2.xyz, v));
}

float brightnessOf(float3 color)
{
    return dot(color, float3(0.2126, 0.7152, 0.0722));
}

// What a local light gives a particle, summed over the grid's cell by lights.slang's loop: its colour, and the way to it weighed by
// how bright it is there.
struct LightColor : IShadingModel
{
    static float3 shade(SurfaceData s, LightSample light, float2* dfg) { return float3(0.0); }
    static float3 ambient(SurfaceData s, AmbientSample ambient, float2* dfg) { return float3(0.0); }
    static float shadow(float visibility, SurfaceData s) { return visibility; }
    static float3 transmitted(SurfaceData s, LightSample light) { return float3(0.0); }
    static float3 local(SurfaceData s, LightSample light) { return light.color * light.visibility; }
};

struct LightWay : IShadingModel
{
    static float3 shade(SurfaceData s, LightSample light, float2* dfg) { return float3(0.0); }
    static float3 ambient(SurfaceData s, AmbientSample ambient, float2* dfg) { return float3(0.0); }
    static float shadow(float visibility, SurfaceData s) { return visibility; }
    static float3 transmitted(SurfaceData s, LightSample light) { return float3(0.0); }
    static float3 local(SurfaceData s, LightSample light) { return light.toLight * (brightnessOf(light.color) * light.visibility); }
};

// The light scattered on the way to a point and what comes through it, as the mist's pass laid it over the scene behind.
float4 mistBefore(float3 p)
{
    if (mist.z == 0.0)
    {
        return float4(0.0, 0.0, 0.0, 1.0);
    }

    float depth = max(-p.z, 1e-3);
    float2 uv = (float2(p.x * view->projection.x, -p.y * view->projection.y) / depth * 0.5) + 0.5;
    float slice = mist.y * log(1.0 + (min(depth, MistFar) * mist.x / MistFar)) / MistCurve;
    float4 sum = mistSum.SampleLevel(float3(uv, (slice - 0.5) / mist.y), 0);
    return lerp(float4(0.0, 0.0, 0.0, 1.0), sum, saturate(slice));
}

[shader("compute")]
[numthreads(64, 1, 1)]
void placeParticles(uint3 group : SV_GroupID, uint lane : SV_GroupIndex)
{
    uint2 job = jobs[firstJob + group.x];
    EffectDraw draw = draws[job.x];
    uint slot = job.y + lane;
    if (slot >= draw.slots)
    {
        return;
    }

    EffectPart part = parts[draw.part];
    Placed placed = particleAt(part, draw, slot);
    float3 p = intoView(draw, placed.place);
    uint image = uint(part.color.w);
    bool puff = image == Puff;
    bool flame = image == Flame;
    float3 along = intoView(draw, part.more.w > 0.0 ? placed.velocity : draw.up);
    along /= max(length(along), 1e-6);
    if (flame)
    {
        // It stands on its foot.
        p += along * (0.5 * placed.height);
    }

    float depth = -p.z;

    // What comes too near the eye thins out before it fills the View or is cut by it: a puff is whole at 1.4 of its widths and gone at
    // 0.6, so that none covers more than about a quarter of the View.
    float gone = (2.0 * view->projection.z) + (puff ? 0.6 * placed.width : 0.0);
    float fade = placed.fade * saturate((depth - gone) / ((puff ? 0.8 * placed.width : 0.0) + 0.05));
    Particle o = (Particle)0;
    if (fade > 0.0 && placed.width > 0.0)
    {
        // Along its way, as long as that shows from here, or upright.
        float3 toEye = -p / max(length(p), 1e-6);
        float3 flatAlong = along - (toEye * dot(along, toEye));
        float shows = length(flatAlong);
        flatAlong = shows > 1e-3 ? flatAlong / shows : normalize(float3(0.0, 1.0, 0.0) - (toEye * toEye.y));
        float3 across = cross(flatAlong, toEye);
        float width = placed.width;
        float height = placed.height;
        if (part.more.w > 0.0)
        {
            height = sqrt((height * height * shows * shows) + (width * width));
        }

        // Thinner than a pixel, it is drawn as wide as one and shines and hides less.
        float least = (puff || flame ? LeastPixels : LeastDotPixels) * view->projection.w * depth / view->projection.y;
        float thin = saturate(width / least) * saturate(height / least);
        width = max(width, least);
        height = max(height, least);

        SurfaceData s = (SurfaceData)0;
        LightSample first;
        LightSample second;
        lightsAt(view, 1.0, p, first, second);
        float shadow = lerp(1.0, airShadowAt(view, p), first.strength);
        float3 color = part.color.rgb * lerp(float3(1.0), float3(draw.row0.w, draw.row1.w, draw.row2.w), part.more.z);
        float3 sun = first.color * shadow;
        float3 fires = localLightSum<LightColor>(view, s, p);
        float3 directed = sun + second.color + fires;
        float3 toLight = (first.toLight * brightnessOf(sun)) + (second.toLight * brightnessOf(second.color)) + localLightSum<LightWay>(view, s, p);
        toLight /= max(brightnessOf(directed), 1e-9);

        // Light that goes through thin dust is thrown onwards: brightest with the sun behind it. A quarter of the lobe (Henyey and
        // Greenstein's), as the light's colour is what a white surface facing it shows, its irradiance over pi. Half of it was turned
        // more than once in the puff and comes out alike all round.
        float onwards = -dot(toLight, toEye);
        float d = 1.0 + (Onward * Onward) - (2.0 * Onward * onwards);
        float through = 0.125 + (0.125 * (1.0 - (Onward * Onward)) / (d * sqrt(d)));

        AmbientLight* a = view->ambient;
        float3 mean = max(a->sh[0].rgb, float3(0.0)) * canopyAt(view, p);
        float4 before = mistBefore(p);
        o.place = float4(p, 1.0 - pow(1.0 - min(placed.opacity, 0.98), puff ? draw.dense : 1.0));
        o.place.w *= thin;
        o.right = float4(across * (0.5 * width), number(draw.seed, uint(part.births.x) == PerSecond ? draw.newest - slot : slot, 7u));
        o.up = float4(flatAlong * (0.5 * height), flame ? placed.clock : placed.life);
        o.lit = float4((color * mean * before.a) + before.rgb, part.color.w + (0.9 * brightnessOf(fires) / max(brightnessOf(directed), 1e-9)));
        o.directed = float4(color * directed * before.a, puff ? 0.5 * width : 0.02);
        o.toLight = float4(toLight, puff ? through : height / width);
        float3 g = along3(part.glowAt, placed.life);
        float3 glow = part.glow[0].rgb + ((part.glow[1].rgb - part.glow[0].rgb) * g.x) + ((part.glow[2].rgb - part.glow[1].rgb) * g.y)
            + ((part.glow[3].rgb - part.glow[2].rgb) * g.z);
        o.glow = float4(glow * (placed.brightness * draw.beat * view->sky.w * before.a * thin), fade);
        if (flame)
        {
            // A candle's is smooth. What is higher tears, all of it from a fifth of a metre on. Those that show stand for the others.
            float most = max(max(max(part.brightness.x, part.brightness.y), max(part.brightness.z, part.brightness.w)), 1e-9);
            float beside = placed.brightness / most;
            // How much nearer its tip is than its middle: its picture faces the eye, but wind bends it towards or away.
            o.toLight = float4(0.0, 0.0, 0.0, 0.5 * placed.height * dot(along, toEye));
            o.directed = float4(smoothstep(0.03, 0.22, placed.height), length(placed.velocity) / max(placed.height, 1e-3), beside, 0.05 * placed.height);

            // It shows nearly as bright in every light, as a photograph is exposed for its flame, and by day lifted, by three stops at
            // most. Where the picture is exposed for a dark night, what it lights runs to white, and it goes with that by the same rule
            // (hold-color.slang). As a whole, so its folds keep their contrast.
            float start = view->localLook.x;
            float own = max(brightnessOf(glow), 1e-9);
            float whole = own * most * view->sky.w;
            float shows = whole > start ? start * pow(whole / start, 0.0625) * pow(max(whole / (4000.0 * start), 1.0), 0.1875) : min(start, 8.0 * whole);

            // Fewer sheets shine more each, but not all of what is left out, or they would be white.
            o.glow.rgb = glow * (shows / own * lerp(1.0, 0.52, o.directed.x) * beside * draw.beat * before.a * thin * sqrt(draw.dense));

            // What bright ground behind it shows: in the light of sun and sky, and a metre off in its own, by its size. Its own counts
            // more than twice, as the ground is nearer than that at its foot, and golden ground that a sheet covers with an orange no
            // brighter turns pink.
            float ownLight = 0.03 * whole * placed.width * placed.height;
            o.lit.x = (0.3 * brightnessOf(mean + sun + second.color)) + (2.5 * brightnessOf(holdColor(glow * (ownLight / own), start)));
        }
    }

    placedParticles[draw.firstParticle + slot] = o;
}

struct Drawn
{
    float4 position : SV_Position;
    float2 at : AT;                             // -1 to 1 across and along
    float depth : DEPTH;                        // metres before the eye
    nointerpolation float4 color : COLOR0;      // Particle's place.w, up.w, right.w and glow.w
    nointerpolation float4 lit : COLOR1;
    nointerpolation float4 directed : COLOR2;
    nointerpolation float4 toLight : COLOR3;    // xyz: across, along and towards the eye
    nointerpolation float3 glow : COLOR4;
};

[shader("vertex")]
Drawn effectVertex(uint vertex : SV_VertexID, uint instance : SV_VulkanInstanceID)
{
    static const float2 Corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
    Particle q = particles[firstParticle + instance];
    float2 at = Corners[vertex];
    float3 p = q.place.xyz + (q.right.xyz * at.x) + (q.up.xyz * at.y);
    Drawn o;
    o.position = q.glow.w > 0.0 ? jittered(view, clipFor(view, p)) : float4(0.0, 0.0, 0.0, 1.0);
    o.at = at;
    o.depth = -p.z;
    o.color = float4(q.place.w, q.up.w, q.right.w, q.glow.w);
    o.lit = q.lit;
    o.directed = q.directed;
    float3 toEye = -q.place.xyz / max(length(q.place.xyz), 1e-6);
    o.toLight = float4(
        dot(q.toLight.xyz, q.right.xyz) / max(length(q.right.xyz), 1e-9), dot(q.toLight.xyz, q.up.xyz) / max(length(q.up.xyz), 1e-9),
        dot(q.toLight.xyz, toEye), q.toLight.w);
    if (uint(q.lit.w) == Flame)
    {
        o.depth = -(p + (toEye * (q.toLight.w * at.y))).z;
    }

    o.glow = q.glow.rgb;
    return o;
}

float cell(int2 at, uint seed)
{
    uint h = (uint(at.x) * 0x9E3779B1u) ^ (uint(at.y) * 0x85EBCA77u) ^ seed;
    h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
    h ^= h >> 13;
    return float(h >> 8) * (1.0 / 16777216.0);
}

// Value noise around 0, -1 to 1, with its slope: x the value, yz how it changes across and along.
float3 noiseAt(float2 at, uint seed)
{
    float2 low = floor(at);
    float2 f = at - low;
    int2 i = int2(low);
    float2 u = f * f * (3.0 - (2.0 * f));
    float2 du = 6.0 * f * (1.0 - f);
    float a = cell(i, seed);
    float b = cell(i + int2(1, 0), seed);
    float c = cell(i + int2(0, 1), seed);
    float d = cell(i + int2(1, 1), seed);
    float k = a - b - c + d;
    float value = a + ((b - a) * u.x) + ((c - a) * u.y) + (k * u.x * u.y);
    return float3((2.0 * value) - 1.0, 2.0 * du * float2((b - a) + (k * u.y), (c - a) + (k * u.x)));
}

// Layers of it, each finer, fainter and turned against the last, so that no grid shows. The first bends the puff's whole shape. A puff
// rolls: its picture spreads from the middle and turns into another one.
float3 raggedAt(float2 at, float life, float own)
{
    uint seed = uint(own * 16777216.0);
    float2 turn = float2(cos(Tau * own), sin(Tau * own));
    float2x2 turned = float2x2(turn.x, -turn.y, turn.y, turn.x);
    float2 bend = noiseAt((mul(turned, at) * 1.1) + (37.7 * own), seed + 99u).yz;
    float2 from = (mul(turned, at + (0.17 * bend)) * (2.1 - (0.7 * life))) + (5.3 * own);
    float3 sum = float3(0.0);
    float weight = 0.62;
    float whole = 0.0;
    for (int layer = 0; layer < int(octaves); layer++)
    {
        sum += noiseAt(from + (0.7 * life) + (11.3 * float(layer)), seed + uint(layer)) * float3(weight, weight, weight);
        from = (mul(turned, from) * 2.07) + (sum.yz * 0.1);
        whole += weight;
        weight *= 0.55;
    }

    // As ragged with one layer as with four.
    return sum * (1.25 / whole);
}

// Light from one way as a particle shows it: the part of it that fires give keeps its colour as on the ground beside them
// (hold-color.slang), the sun's and the moon's passes as it is.
float3 shown(float3 light, float picture)
{
    float fires = saturate(frac(picture) / 0.9);
    return (light * (1.0 - fires)) + holdColor(light * fires, view->localLook.x);
}

// How much of a flame's light a point of its picture gives: x across, -1 to 1, y from its foot to its tip, 0 to 1. Folded veils, thin
// and see-through between their folds, that climb, sway and tear the more the higher; a small flame is one smooth drop.
float flameAt(float2 at, float clock, float own, float torn, float climbs)
{
    uint seed = uint(own * 16777216.0);
    float flow = clock * climbs;
    float v = at.y;
    float sway = (noiseAt(float2(0.5, (v * 1.2) - (flow * 0.8)), seed + 1u).x * 0.6) + (noiseAt(float2(0.5, (v * 2.9) - (flow * 1.05)), seed + 2u).x * 0.3);
    float2 q = float2((at.x + (torn * (0.12 + v) * sway * 0.8)) * 1.5, (v * 2.1) - flow);
    float2 bend = float2(noiseAt((q * float2(1.2, 1.1)) + float2(3.0, 0.0), seed + 3u).x, noiseAt((q * float2(1.2, 1.1)) + float2(9.0, 7.0), seed + 4u).x);
    float tears = noiseAt((q * float2(2.1, 1.35)) + (0.6 * bend), seed + 5u).x;
    if (octaves > 2.0)
    {
        // A finer outline. Finer folds would fray the sheets into strands.
        tears += 0.5 * v * noiseAt((q * float2(4.6, 2.6)) + (bend.yx * float2(1.2, 1.0)), seed + 6u).x;
    }

    float outline = 1.62 * sqrt(v + 0.012) * pow(1.0 - v, 0.8);
    float inside = outline - abs(q.x / 1.5) - (torn * (0.10 + (0.95 * v)) * ((tears * 0.8) + 0.22));

    // The picture's own sides never show.
    inside = min(inside, (2.0 * (1.0 - abs(at.x))) - (0.2 * torn * (tears + 1.0)));
    // An edge is never thinner than a pixel and a half, nor is a fold, or they fall apart into dots as they move.
    float body = smoothstep(0.0, max(0.09 + lerp(0.4, 0.25 * v, torn), 1.5 * fwidth(inside)), inside);

    // Broad folds shine where a sheet is seen edge on: long ones along the way, and finer ones between them.
    float2 from = (q * float2(1.5, 0.62)) + (bend * float2(1.1, 0.5));
    float folds = 0.0;
    float weight = 1.0;
    float whole = 0.0;
    for (int layer = 0; layer < 2; layer++)
    {
        float across = noiseAt(from, seed + 10u + uint(layer)).x;
        float edge = saturate(1.0 - length(float2(across, 0.5 * fwidth(across))));
        folds += weight * pow(edge, 4.0 + (2.0 * float(layer)));
        whole += weight;
        weight *= 0.62;
        from = (from * float2(1.9, 1.75)) + (bend.yx * float2(0.9, 0.6)) + float2(5.0, 0.0);
    }

    float thick = saturate(inside / 0.8);
    float veil = 0.05 + (1.7 * folds / whole) + (0.45 * thick * thick);
    veil *= (1.0 - smoothstep(0.72, 1.0, v)) * smoothstep(0.0, 0.16, v) * max(1.7 - (1.6 * v), 0.15);

    // A candle: dark over the wick, brightest above the middle.
    float drop = smoothstep(-0.05, 0.4, v - 0.1 + (0.35 * abs(at.x))) * (1.05 - (0.25 * v));

    return body * lerp(drop, veil, torn);
}

struct Shown
{
    float4 color : SV_Target0;    // premultiplied: an opacity of 0 only adds
    float4 changed : SV_Target1;  // r, a: how much of the pixel is an Effect's, which TAA then trusts more than its history
};

[shader("fragment")]
Shown effectFragment(Drawn input)
{
    float square = dot(input.at, input.at);
    float opacity = input.color.x;
    float life = input.color.y;
    float fade = input.color.w;
    float glowing = 0.0;
    float3 light = float3(0.0);
    if (uint(input.lit.w) == Puff)
    {
        // A puff: thick in the middle, thinning all the way to a ragged rim, more so as it grows old.
        if (square >= 1.0)
        {
            discard;
        }

        float inner = 1.0 - square;
        float ball = sqrt(inner);
        float3 ragged = raggedAt(input.at, life, input.color.z);
        float thick = (inner * 1.7) - 0.15 + (ragged.x * (0.55 + (0.5 * life)));
        float cover = smoothstep(0.0, 1.3, thick) * smoothstep(0.0, 0.9, inner);
        float3 normal = normalize(float3((input.at * 0.8) - (ragged.yz * 0.22), ball + 0.45));
        float facing = dot(normal, input.toLight.xyz);
        if (flat > 0.0)
        {
            // Two tones and a drawn edge.
            float width = max(fwidth(thick), 0.02);
            cover = smoothstep(0.4 - width, 0.4 + width, thick) * smoothstep(0.0, 0.05, inner);
            light = input.lit.rgb + shown(input.directed.rgb * lerp(0.42, 1.0, smoothstep(-0.03, 0.03, facing - 0.1)), input.lit.w);
        }
        else
        {
            // Where it is thick the lit side shows, where thin the light that passes through.
            float side = saturate((facing + 0.4) / 1.4);
            light = input.lit.rgb + shown(input.directed.rgb * lerp(input.toLight.w, side, 0.35 + (0.65 * cover * opacity)), input.lit.w);
        }

        opacity *= cover;
        glowing = cover;
    }
    else if (uint(input.lit.w) == Flame)
    {
        // An orange body and folds that stand out far brighter. It hides what is behind it, but no more than it outshines: a flame is
        // never darker than the ground or the wall it lights.
        float veil = flameAt(float2(input.at.x, (0.5 * input.at.y) + 0.5), life, input.color.z, input.directed.x, input.directed.y);
        // White at the foot, orange in the middle and towards the tips, by the shares photographs have.
        glowing = (0.15 * veil) + (veil * veil * veil);
        opacity = min(0.9 * saturate(3.0 * veil) * saturate(input.directed.z), brightnessOf(input.glow) * glowing / max(input.lit.x, 1e-9));
        if (flat > 0.0)
        {
            // Three tones: a pale core, the flame and its rim.
            glowing = (smoothstep(0.08, 0.12, glowing) + smoothstep(0.35, 0.4, glowing) + smoothstep(0.75, 0.8, glowing)) / 3.0;
        }
    }
    else
    {
        // A dot, brightest in its middle; drawn out along its way it is as bright up to its head, and its tail fades.
        float2 edge = saturate(1.0 - (input.at * input.at));
        float tail = smoothstep(-1.0, 0.0, input.at.y) * saturate((1.0 - input.at.y) * 4.0);
        glowing = edge.x * edge.x * lerp(edge.y * edge.y, tail, saturate(input.toLight.w - 1.0));
        light = input.lit.rgb + shown(input.directed.rgb, input.lit.w);
        opacity *= glowing;
    }

    // Behind what is drawn it is gone, and just before it a puff thins out, so that the ground doesn't cut it.
    float scene = depthTarget.Load(int3(int2(input.position.xy), 0));
    float before = (view->projection.z / max(scene, 1e-9)) - input.depth;
    fade *= saturate(before / input.directed.w);
    float3 glow = input.glow * (glowing * fade);
    if (uint(input.lit.w) == Puff)
    {
        glow = holdColor(glow, view->localLook.x);
    }
    else if (uint(input.lit.w) != Flame)
    {
        // Held before it falls off to its rim: a spark that is held far would shine at its corners as in its middle.
        glow = holdColor(input.glow * fade, view->localLook.x) * glowing;
    }
    else
    {
        // Its core is yellower and its rim redder than its colour. As photographs have it, the hue goes by how bright it shows: a wood
        // fire's green is 0.15 of its red up to a middle brightness, 0.3 a stop above and half in the core. More so in Anime, whose core
        // is nearly white.
        float3 hue = max(input.glow / max(max(input.glow.r, max(input.glow.g, input.glow.b)), 1e-9), float3(0.05));
        float hot = saturate(glowing * input.directed.z);
        float bright = brightnessOf(glow);
        float turn = clamp(0.4 - (0.4 * log2(max(1.13 * bright / view->localLook.x, 1.0))), -0.5, 0.4);
        glow *= pow(hue, float3(flat > 0.0 ? 0.6 - (1.3 * hot) : turn));
        glow *= flat > 0.0 ? 1.0 : bright / max(brightnessOf(glow), 1e-9);
        glow = lerp(glow, float3(max(glow.r, max(glow.g, glow.b))) * float3(1.0, 0.9, 0.55), flat * smoothstep(0.7, 0.9, hot));
    }

    opacity *= fade;
    Shown o;
    o.color = float4((light * opacity) + glow, opacity);
    float bright = brightnessOf(glow);
    float changed = max(opacity, bright / (bright + 0.2));
    o.changed = float4(changed, 0.0, 0.0, changed);
    return o;
}
