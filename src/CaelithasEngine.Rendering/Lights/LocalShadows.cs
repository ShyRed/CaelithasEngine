using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Lights;

// Where a light is this Frame, in the shadows' frame, and how much it lights the camera's surroundings (candela over
// distance squared, 0 for not at all).
internal readonly record struct LightPlace(double3 Centre, double Weight);

// One face to draw this Frame.
internal readonly record struct LightFace(int Slot, int Face);

// Which local lights cast shadows, and which faces of their cubes draw (docs/design/local-lights.md): on the CPU, without
// a GPU, so the tests drive it. A slot holds one light's cube. The lights that light most get the slots; one that lights
// half as much again as the weakest that casts takes its place, and that one's shadow fades out before the slot changes
// hands, so two torches passing each other don't swap back and forth and no shadow pops. A light that stands still keeps
// what its faces hold until a caster near it changes (Touch); one that moves draws anew each face a View sees.
//
// Each Frame: Choose, then Touch for what changed, See for the faces a View sees, Plan; and Recorded once they are drawn.
internal sealed class LocalShadows
{
    public const int MostLights = 4;
    public const int Faces = 6;
    public const int AllFaces = (1 << Faces) - 1;

    // The most faces that draw in one Frame: two whole cubes.
    public const int MostFaces = 12;

    // The near plane of a face, metres.
    public const double Near = 0.05;

    // How far a caster may stand from its light, metres: a standing light's, and one's that moves.
    public const double StandingReach = 30;
    public const double MovingReach = 15;

    // A light this far from where its faces were drawn has moved; what flickers stays within it.
    public const double MovedMetres = 0.05;

    // For this long a light must hold still to count as standing, seconds.
    public const double StandSeconds = 0.5;

    // How much more than the weakest that casts another light must light to take its place.
    public const double TakeOver = 1.5;

    private readonly Slot[] _slots = new Slot[MostLights];
    private readonly LightFace[] _faces = new LightFace[MostFaces];
    private int _faceCount;

    // What each slot's each face needs.
    private readonly Need[] _needs = new Need[MostLights * Faces];

    public LocalShadowSettings Settings { get; private set; }

    // Whether a light casts or is about to: then what the casters do matters.
    public bool Any
    {
        get
        {
            foreach (ref readonly var slot in _slots.AsSpan())
            {
                if (slot.Light is not null)
                {
                    return true;
                }
            }

            return false;
        }
    }

    // The faces to draw this Frame, after Plan.
    public ReadOnlySpan<LightFace> Drawn => _faces.AsSpan(0, _faceCount);

    // Where a slot's faces are drawn from, in the shadows' frame, and how far its casters may stand.
    public double3 CentreOf(int slot) => _slots[slot].Centre;

    public double ReachOf(int slot) => _slots[slot].Reach;

    // How far the slot's light reaches: what it can cast a shadow onto.
    public double LightReachOf(int slot) => _slots[slot].Light?.Reach ?? 0;

    public bool Holds(int slot) => _slots[slot].Light is not null;

    // Everything drawn is lost: new maps, or another frame.
    public void Forget()
    {
        foreach (ref var slot in _slots.AsSpan())
        {
            (slot.Held, slot.Dirty, slot.Fade) = (0, AllFaces, 0);
        }
    }

    // This Frame's lights and where they are, in the same order. Afterwards each light's ShadowSlot and ShadowShare say how
    // its receivers read it.
    [HotPath]
    public void Choose(in LocalShadowSettings settings, List<LocalLight> lights, ReadOnlySpan<LightPlace> places, double seconds)
    {
        Settings = settings;
        for (var s = 0; s < MostLights; s++)
        {
            // Gone with its light, or with the setting.
            if (_slots[s].Light is { } held && (s >= settings.Lights || !lights.Contains(held)))
            {
                (held.ShadowSlot, held.ShadowShare) = (-1, 0);
                _slots[s] = default;
            }
        }

        for (var i = 0; i < lights.Count; i++)
        {
            var light = lights[i];
            var far = Distance(places[i].Centre, light.StoodAt) > MovedMetres;
            (light.StoodAt, light.StoodFor) = far ? (places[i].Centre, 0) : (light.StoodAt, light.StoodFor + seconds);
        }

        // The best light without a slot takes a free one, or starts the weakest one's fade.
        var (best, bestWeight) = (-1, 0.0);
        for (var i = 0; i < lights.Count; i++)
        {
            if (lights[i].ShadowSlot < 0 && MayCast(lights[i], settings) && places[i].Weight > bestWeight)
            {
                (best, bestWeight) = (i, places[i].Weight);
            }
        }

        var (free, weakest, least) = (-1, -1, double.MaxValue);
        for (var s = settings.Lights - 1; s >= 0; s--)
        {
            ref var slot = ref _slots[s];
            if (slot.Light is not { } light)
            {
                free = s;
                continue;
            }

            var weight = places[lights.IndexOf(light)].Weight;
            slot.Leaving = !MayCast(light, settings) || !(weight > 0);
            (weakest, least) = weight < least ? (s, weight) : (weakest, least);
        }

        if (best >= 0 && free >= 0)
        {
            _slots[free] = new Slot { Light = lights[best], Centre = places[best].Centre, Dirty = AllFaces };
            lights[best].ShadowSlot = free;
        }
        else if (best >= 0 && weakest >= 0 && bestWeight > least * TakeOver)
        {
            _slots[weakest].Leaving = true;
        }

        for (var s = 0; s < settings.Lights; s++)
        {
            ref var slot = ref _slots[s];
            if (slot.Light is not { } light)
            {
                continue;
            }

            slot.Moves = light.StoodFor < StandSeconds;
            slot.Reach = Math.Min(light.Reach, slot.Moves ? MovingReach : StandingReach);
            var now = places[lights.IndexOf(light)].Centre;
            if (Distance(now, slot.Centre) > (slot.Moves ? 0 : MovedMetres))
            {
                (slot.Centre, slot.Dirty) = (now, AllFaces);
            }

            // It takes on the farther casters of one that stands.
            if (slot.Moved && !slot.Moves)
            {
                slot.Dirty = AllFaces;
            }

            slot.Moved = slot.Moves;
            slot.Seen = 0;
            var ready = (slot.Wanted & ~slot.Held) == 0 && slot.Held != 0;
            var step = settings.FadeSeconds > 0 ? seconds / settings.FadeSeconds : 1;
            slot.Fade = Math.Clamp(slot.Leaving ? slot.Fade - step : ready ? slot.Fade + step : slot.Fade, 0, 1);
            light.ShadowShare = (float)slot.Fade;
            if (slot.Leaving && slot.Fade == 0)
            {
                light.ShadowSlot = -1;
                slot = default;
            }
        }
    }

    // Something that casts changed, moved, came or went within this sphere, in the shadows' frame.
    [HotPath]
    public void Touch(double3 centre, double radius)
    {
        for (var s = 0; s < MostLights; s++)
        {
            ref var slot = ref _slots[s];
            if (slot.Light is null || slot.Dirty == AllFaces || Distance(centre, slot.Centre) > slot.Reach + radius)
            {
                continue;
            }

            for (var face = 0; face < Faces; face++)
            {
                slot.Dirty |= Reaches(face, centre - slot.Centre, radius) ? 1 << face : 0;
            }
        }
    }

    // A View sees something this face could throw a shadow onto.
    public void See(int slot, int face) => _slots[slot].Seen |= 1 << face;

    // The faces to draw, those that need it most first: by how many Frames a face has waited in view, and by how far its
    // light has gone since it was drawn. So no light starves, however many move: what isn't drawn now stands higher next
    // Frame, a light just lit gets its turn between two that are carried, and a face that comes into view long out of date
    // comes at once.
    [HotPath]
    public void Plan()
    {
        _faceCount = 0;
        for (var s = 0; s < MostLights; s++)
        {
            ref var slot = ref _slots[s];
            slot.Wanted = slot.Light is null ? 0 : slot.Seen;
            for (var face = 0; face < Faces; face++)
            {
                ref var need = ref _needs[(s * Faces) + face];
                if ((slot.Dirty & slot.Wanted & (1 << face)) == 0)
                {
                    need = default(Need) with { DrawnAt = need.DrawnAt };
                    continue;
                }

                need.Waited++;
                need.Score = need.Waited + ((slot.Held & (1 << face)) == 0 ? 0 : Math.Min(Distance(slot.Centre, need.DrawnAt) / MovedMetres, 100));
            }
        }

        while (_faceCount < Settings.Faces)
        {
            var (best, score) = (-1, 0.0);
            for (var n = 0; n < _needs.Length; n++)
            {
                (best, score) = _needs[n].Score > score ? (n, _needs[n].Score) : (best, score);
            }

            if (best < 0)
            {
                return;
            }

            _needs[best].Score = 0;
            _faces[_faceCount++] = new LightFace(best / Faces, best % Faces);
        }
    }

    // The planned faces are drawn.
    [HotPath]
    public void Recorded()
    {
        for (var i = 0; i < _faceCount; i++)
        {
            ref var slot = ref _slots[_faces[i].Slot];
            slot.Dirty &= ~(1 << _faces[i].Face);
            slot.Held |= 1 << _faces[i].Face;
            _needs[(_faces[i].Slot * Faces) + _faces[i].Face] = new Need { DrawnAt = slot.Centre };
        }

        FacesRecorded += _faceCount;
        _faceCount = 0;
    }

    // For tests: how many faces have been drawn so far.
    internal long FacesRecorded { get; private set; }

    // Whether a sphere at an offset from the light lies in a face's pyramid: 90 degrees wide, its tip at the light.
    [HotPath]
    public static bool Reaches(int face, double3 offset, double radius)
    {
        var (x, y, z) = Axes(face);
        var along = -Dot(offset, z);
        var margin = radius * 1.4142135623730951;
        return Math.Abs(Dot(offset, x)) <= along + margin && Math.Abs(Dot(offset, y)) <= along + margin;
    }

    // A face's camera axes in the shadows' frame: x along its columns, y up its rows, looking down -z. In Vulkan's order,
    // +X -X +Y -Y +Z -Z, with its table's s and t, so the hardware finds a direction's face and texel by itself. That
    // makes them left-handed; no caster culls a side.
    public static (double3 X, double3 Y, double3 Z) Axes(int face) => face switch
    {
        0 => (new double3(0, 0, -1), new double3(0, 1, 0), new double3(-1, 0, 0)),
        1 => (new double3(0, 0, 1), new double3(0, 1, 0), new double3(1, 0, 0)),
        2 => (new double3(1, 0, 0), new double3(0, 0, -1), new double3(0, -1, 0)),
        3 => (new double3(1, 0, 0), new double3(0, 0, 1), new double3(0, 1, 0)),
        4 => (new double3(1, 0, 0), new double3(0, 1, 0), new double3(0, 0, -1)),
        _ => (new double3(-1, 0, 0), new double3(0, 1, 0), new double3(0, 0, 1)),
    };

    private static bool MayCast(LocalLight light, in LocalShadowSettings settings) =>
        light.CastsShadows && (!settings.OnlyStanding || light.StoodFor >= StandSeconds);

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Distance(double3 a, double3 b)
    {
        var d = a - b;
        return Math.Sqrt(Dot(d, d));
    }

    // Since when a face waits in view to be drawn, in Frames; where its light was when it was; and how much it needs it.
    private struct Need
    {
        public int Waited;
        public double3 DrawnAt;
        public double Score;
    }

    private struct Slot
    {
        public LocalLight? Light;
        public double3 Centre;
        public double Reach;

        // Bits, one a face: what it holds, what no longer fits, what a View sees now, and what one saw at the last Plan.
        public int Held;
        public int Dirty;
        public int Seen;
        public int Wanted;
        public double Fade;
        public bool Moves;
        public bool Moved;
        public bool Leaving;
    }
}
