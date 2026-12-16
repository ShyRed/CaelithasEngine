// Foliage wind (docs/design/foliage.md): a Foliage vertex moved by the Zone's Wind from its Wind Word, in the mesh's
// own axes with +y up. FoliageWind is the CPU mirror, byte for byte in its constants, and its property tests bound the
// displacement and check that it is continuous in time; the cull grows a mesh's sphere by FoliageWind.Margin.
// Research: docs/research/foliage-shading-and-wind.md, after Crysis (GPU Gems 3, chapter 16).

// Every wave's frequency is a whole number of cycles per WindPeriod, so the time can wrap at the period without a jump.
static const float WindPeriod = 64.0;
static const float WindTau = 6.28318530718;

// The tree's lean at the top, as a fraction of its height, per unit of strength squared: drag grows as speed squared.
static const float WindMainBend = 0.03;
// The most the top leans, as a fraction of the height: a limp tree in a gale bends over, it does not fold.
static const float WindMaxLean = 0.5;
// A limb's sway at its tip, as a fraction of the tree's height times its size byte, per unit of strength.
static const float WindBranchSway = 0.04;
// A leaf's flutter along its normal at its tip, in mesh units, per unit of strength.
static const float WindFlutter = 0.03;

// The waves, in cycles per period: the slow gusts, the trunk's sway, a big and a small limb's sway, the limbs' bob and
// the leaves' flutter.
static const float WindGustA = 3.0;
static const float WindGustB = 5.0;
static const float WindTrunk = 20.0;
static const float WindBranchBig = 64.0;
static const float WindBranchSmall = 96.0;
static const float WindBob = 80.0;
static const float WindLeaf = 224.0;

// What drives one vertex: the wind's horizontal direction and strength in the mesh's axes, its gusts, the time, the
// instance's own phase and the mesh's response and height.
struct WindDrive
{
    float3 direction;    // unit and horizontal (y = 0) in the mesh's axes, or 0 for still air
    float strength;      // the wind's speed over 10 m/s, at most 3, times the calm of a far instance
    float gusts;         // 0 steady, 1 between none and twice the mean
    float time;          // seconds into the period, [0, WindPeriod)
    float phase;         // the instance's own, [0, 1)
    float response;      // 1 over the mesh's stiffness, 0 for one that does not move
    float height;        // the mesh's top above its origin, mesh units
};

// The wave's angle wrapped to one turn before it reaches sin: the leaves' 224 cycles in a period would otherwise hand it
// some 1,400 radians, where a GPU's sin loses its precision.
float windWave(float cycles, float time, float phase)
{
    return sin(WindTau * frac((cycles * time / WindPeriod) + phase));
}

// The gusts' factor on the mean wind: 1 +- gusts.
float windGust(WindDrive d)
{
    return 1.0 + (d.gusts * 0.5 * (windWave(WindGustA, d.time, d.phase) + windWave(WindGustB, d.time, 0.37 + (2.0 * d.phase))));
}

// A vertex at p with normal n and Wind Word word (lever, phase, flutter, size: linear, as baked) moved by the wind:
// the trunk bends towards the wind by its height squared and keeps each point's distance from the root, a limb sways
// and bobs by its lever squared and its size, a leaf flutters along its normal.
float3 windDisplaced(float3 p, float3 n, float4 word, WindDrive d)
{
    float drive = d.strength * d.response;
    if (drive <= 0.0)
    {
        return p;
    }

    float gust = windGust(d);
    float height = max(d.height, 1e-3);

    // Main bend: a lean of 0.75 to 1 times the mean, a fraction of the height at the top.
    float lean = min(WindMainBend * d.response * (d.strength * d.strength) * gust, WindMaxLean)
        * (0.875 + (0.125 * windWave(WindTrunk, d.time, d.phase)));
    float y = max(p.y, 0.0) / height;
    float3 bent = p + (d.direction * (lean * y * y * height));
    float reach = length(p);
    bent *= reach / max(length(bent), 1e-6);

    // Branch sway: downwind and back about a mean push, slower for big limbs, and a smaller bob.
    float lever = word.x * word.x;
    float limbPhase = word.y + d.phase;
    float sway = lerp(windWave(WindBranchSmall, d.time, limbPhase), windWave(WindBranchBig, d.time, limbPhase), word.w);
    float bob = windWave(WindBob, d.time, (1.3 * word.y) + d.phase);
    float limb = lever * WindBranchSway * drive * gust * word.w * height;
    float3 branch = ((d.direction * (0.5 + (0.5 * sway))) + (float3(0.0, 0.3, 0.0) * bob)) * limb;

    // Flutter: each leaf on its own phase, from where it is on the tree.
    float leafPhase = (3.0 * word.y) + d.phase + (0.25 * (p.x + p.y + p.z));
    float3 flutter = n * (word.z * WindFlutter * drive * gust * windWave(WindLeaf, d.time, leafPhase));
    return bent + branch + flutter;
}

// The most any vertex moves, mesh units: twice the capped lean at the top (keeping the root distance can move a point at most
// that far), the limb's full sway and bob at lever, size and flutter 1. The cull grows a Foliage mesh's sphere by it.
float windMargin(float strength, float gusts, float response, float height)
{
    float gust = 1.0 + gusts;
    float lean = min(WindMainBend * response * strength * strength * gust, WindMaxLean);
    return (2.0 * lean * height) + (response * gust * ((1.05 * WindBranchSway * strength * height) + (WindFlutter * strength)));
}
