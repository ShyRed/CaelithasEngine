// The Interaction Field (CaelithasEngine.Rendering.Views.InteractionField): how far the grass around the first View's
// camera is pressed down, and which way it lies, a texel each, from the Grass Contacts of each Frame. One pass a Frame
// while anything is pressed, over the rectangle of the map where grass may be down: every texel takes the last field's
// press, risen by the Frame's time, then the strongest contact that reaches it. grass.slang reads the result, and the
// last Frame's for its motion.
// docs/design/grass-interaction.md gives the reasons.

// One contact on the map (InteractionField.ContactRecord), 48 bytes, lengths in texels.
struct Contact
{
    float4 path;         // xy: where it is on the map, from its corner; zw: where it was when the last field was made
    float4 press;        // x: its radius; y: its weight; z: the share of the way the press goes to it this Frame; w: 1 / radius
    float4 way;          // xy: the way it goes, up to length 1 for one that walks, 0 for one that stands
};

[[vk::push_constant]] cbuffer InteractionPush
{
    uint2* last;         // the last field, or null to start from none
    uint2* next;         // this one
    Contact* contacts;
    int2 phase;          // a texel's place in the buffers is its place on the map plus this, modulo the side
    int2 lastPhase;
    int2 move;           // the texels the map's centre moved since the last field
    uint count;
    uint side;
    int2 origin;         // the first texel of the rectangle this pass writes, whole groups
    int4 lastLive;       // the last field's rectangle on its own map: xy its first texel, zw past its last; all else stood
    float4 rise;         // x: exp(-rate dt); y: Linger; z: Floor (InteractionField.Risen)
};

// The field's profile of a contact by the distance over its radius: flat to Core, then easing to a lean at Rim, which
// fades out by Lean radii.
static const float Core = 0.7;
static const float Rim = 1.1;
static const float RimPress = 0.25;
static const float Lean = 1.9;

groupshared uint reaching[8];

// InteractionField.Risen: the press after this Frame's time, exact for any split of it.
float risen(float press)
{
    float g = press + rise.z;
    float h = (g / (1.0 - (rise.y * g))) * rise.x;
    return max((h / (1.0 + (rise.y * h))) - rise.z, 0.0);
}

float pressOf(float distance)
{
    float inner = lerp(1.0, RimPress, smoothstep(Core, Rim, distance));
    return inner * (1.0 - smoothstep(Rim, Lean, distance));
}

float2 nearestOn(float4 path, float2 p)
{
    float2 along = path.xy - path.zw;
    float t = saturate(dot(p - path.zw, along) / max(dot(along, along), 1e-6));
    return path.zw + (along * t);
}

int packSnorm(float v)
{
    return int(round(clamp(v, -1.0, 1.0) * 32767.0));
}

float2 unpackLay(uint word)
{
    return float2(float(int(word << 16u) >> 16), float(int(word) >> 16)) * (1.0 / 32767.0);
}

[shader("compute")]
[numthreads(8, 8, 1)]
void grassInteraction(uint3 group : SV_GroupID, uint3 id : SV_DispatchThreadID, uint index : SV_GroupIndex)
{
    // The contacts that reach this group's texels, tested once a group, up to 256 over its 64 threads.
    if (index < 8u)
    {
        reaching[index] = 0u;
    }

    GroupMemoryBarrierWithGroupSync();
    float2 middle = float2(origin) + (float2(group.xy) * 8.0) + 4.0;
    for (uint c = index; c < count; c += 64u)
    {
        Contact contact = contacts[c];
        float2 away = middle - nearestOn(contact.path, middle);
        float reach = (contact.press.x * Lean) + 5.7;
        if (dot(away, away) < reach * reach)
        {
            InterlockedOr(reaching[c >> 5u], 1u << (c & 31u));
        }
    }

    GroupMemoryBarrierWithGroupSync();

    int2 at = origin + int2(id.xy);
    int mask = int(side) - 1;
    int2 place = (at + phase) & mask;
    int2 was = at + move;
    bool stayed = uint64_t(last) != 0 && all(was >= lastLive.xy) && all(was < lastLive.zw);
    int2 lastPlace = (was + lastPhase) & mask;
    uint2 word = uint2(0u, 0u);
    if (stayed)
    {
        word = last[(uint(lastPlace.y) * side) + uint(lastPlace.x)];
    }

    float2 lay = unpackLay(word.x);
    float press = asfloat(word.y);
    press = press > 0.0 ? risen(press) : 0.0;

    // The strongest contact here: under it the grass lies along its way, at its rim outwards.
    float2 p = float2(at) + 0.5;
    float strongest = 0.0;
    float2 towards = float2(0.0, 0.0);
    float share = 0.0;
    for (uint w = 0; w < 8u; w++)
    {
        uint bits = reaching[w];
        while (bits != 0u)
        {
            uint b = firstbitlow(bits);
            bits &= bits - 1u;
            Contact contact = contacts[(w * 32u) + b];
            float2 out2 = p - nearestOn(contact.path, p);
            float d = length(out2);
            float over = d * contact.press.w;
            float pushed = contact.press.y * pressOf(over);
            if (pushed > strongest)
            {
                strongest = pushed;
                share = contact.press.z;
                float2 outwards = out2 / max(d, 1e-3);
                float walks = length(contact.way.xy);
                float2 under = contact.way.xy + (outwards * (saturate(over) * (1.0 - walks)));

                // Behind one that walks nothing is pushed back against its way, which would comb its trail backwards.
                outwards -= contact.way.xy * min(dot(outwards, contact.way.xy) / max(walks, 1e-3), 0.0);
                float rim = smoothstep(0.3, Rim, over) * min(length(outwards), 1.0);
                towards = lerp(under, outwards, rim);
            }
        }
    }

    if (strongest > press && share > 0.0)
    {
        float pressed = press + ((strongest - press) * share);
        // The way turns by what this contact added, all of it on grass that stood; at least its share where it is as
        // strong as what is there, so grass trodden again lies the new way.
        float turned = max((pressed - press) / pressed, share);
        lay = lerp(lay, towards, turned);
        press = pressed;
    }

    next[(uint(place.y) * side) + uint(place.x)] = uint2((uint(packSnorm(lay.x)) & 0xFFFFu) | (uint(packSnorm(lay.y)) << 16u), asuint(press));
}
