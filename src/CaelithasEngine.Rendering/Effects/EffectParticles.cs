using System.Numerics;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Effects;

namespace CaelithasEngine.Rendering.Effects;

// An EffectPart as the GPU reads it (effects.slang's EffectPart): 288 bytes, the same for every Effect of a Recipe.
[StructLayout(LayoutKind.Sequential)]
internal readonly struct EffectPartRecord
{
    public readonly float Kind;
    public readonly float Number;
    public readonly Vector2 Life;
    public readonly float Radius;       // of the disc births come from, or less than 0 for a ring
    public readonly Vector2 Speed;
    public readonly float Spread;
    public readonly float Outward;
    public readonly float Lift;
    public readonly float Drag;
    public readonly float Wind;
    public readonly float Follow;
    public readonly float Swirl;
    public readonly float Tint;
    public readonly float Turned;       // 1 where the picture lies along the particle's way
    public readonly Vector4 WidthAt;
    public readonly Vector4 Width;
    public readonly Vector4 HeightAt;
    public readonly Vector4 Height;
    public readonly Vector4 OpacityAt;
    public readonly Vector4 Opacity;
    public readonly Vector4 BrightnessAt;
    public readonly Vector4 Brightness;
    public readonly Vector4 Color;      // w: the picture, an EffectImage
    public readonly Vector4 GlowAt;     // the glow's colour over the life: the places, and the colour at each
    public readonly Vector4 Glow0;
    public readonly Vector4 Glow1;
    public readonly Vector4 Glow2;
    public readonly Vector4 Glow3;

    public EffectPartRecord(EffectPart part)
    {
        part.Validate();
        var motion = part.Motion;
        (Kind, Number) = ((float)part.Births.Kind, part.Births.Number);
        Life = new Vector2(part.Life.From, part.Life.To);
        Radius = part.From.IsRing ? -part.From.Radius : part.From.Radius;
        Speed = new Vector2(motion.Speed.From, motion.Speed.To);
        Spread = motion.Spread;
        Outward = motion.Way == BirthWay.Outward ? 1 : 0;
        Drag = EffectMemory.DragOf(part);
        (Lift, Wind, Follow, Swirl, Tint) = (motion.Lift, Drag > 0 ? motion.Wind : 0, motion.Follow, motion.Swirl, part.Tint);
        Turned = part.Height is null && part.Image != EffectImage.Flame ? 0 : 1;
        var height = part.Height ?? part.Width;
        (WidthAt, Width) = (part.Width.Places, part.Width.Values);
        (HeightAt, Height) = (height.Places, height.Values);
        (OpacityAt, Opacity) = (part.Opacity.Places, part.Opacity.Values);
        (BrightnessAt, Brightness) = (part.Glow.Brightness.Places, part.Glow.Brightness.Values);
        Color = new Vector4(part.Color, (float)part.Image);
        var glow = part.Glow;
        GlowAt = glow.Kelvin.Places;
        (Glow0, Glow1, Glow2, Glow3) = (Glowing(glow, 0), Glowing(glow, 1), Glowing(glow, 2), Glowing(glow, 3));
    }

    // Of a luminance of 1 where it has a temperature.
    private static Vector4 Glowing(in Glow glow, int point)
    {
        if (!(glow.Kelvin.Values[point] > 0))
        {
            return new Vector4(glow.Color, 0);
        }

        var color = LocalLight.ColorOf(glow.Kelvin.Values[point]);
        return new Vector4(color.X, color.Y, color.Z, 0);
    }
}

// How it was at one moment of a part's memory (EffectMemory), seen from now: 48 bytes.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct EffectMoment(Vector3 Place, float Age, Vector3 Drift, float Strength, Vector3 Pull)
{
    public readonly float Unused = 0;
}

// What one draw of a part adds to its record, this Frame.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct EffectDraw
{
    public uint Seed { get; init; }

    // How many slots it draws. PerSecond: slot 0 is the newest birth, whose number is Newest and whose turn began NewestAge seconds ago.
    public uint Slots { get; init; }

    public uint Newest { get; init; }

    public float NewestAge { get; init; }

    // Unit axes: against gravity; the way births go; and one across that way, which turns with it without a jump.
    public Vector3 Up { get; init; }

    public uint Moments { get; init; }

    public Vector3 Way { get; init; }

    // The share of the particles that shows, by Quality, distance and the fill limit.
    public float Share { get; init; }

    public Vector3 Side { get; init; }

    // Lasting particles: the Effect's strength, eased.
    public float Strength { get; init; }

    // The Effect's own velocity, eased.
    public Vector3 Velocity { get; init; }
}

// One particle now. Fade is 0 for one not born, gone, or left out.
internal readonly record struct EffectParticle(Vector3 Place, Vector3 Velocity, float Life, float Width, float Height, float Opacity, float Brightness, float Fade);

// Where an Effect's particle is and how it looks, from its age alone and the memory of its Effect (docs/design/effects.md). The twin
// of effects.slang's compute shader: what the tests check
// here, it does.
[VisualOutput]
internal static class EffectParticles
{
    // How soft the edge of a share is: a particle fades over this much of it.
    public const float ShareEdge = 0.1f;

    // How fast wandering comes in, a second.
    private const float SwirlRate = 2;

    private enum Drawn : uint
    {
        Life, Turn, Away, Speed, Birth, SwirlX, SwirlY,
    }

    public static EffectParticle At(in EffectPartRecord part, in EffectDraw draw, ReadOnlySpan<EffectMoment> moments, uint slot)
    {
        var kind = (BirthKind)part.Kind;
        var perSecond = kind == BirthKind.PerSecond;
        if (slot >= draw.Slots || (perSecond && slot > draw.Newest))
        {
            return default;
        }

        var index = perSecond ? draw.Newest - slot : slot;
        var now = moments[^1];
        var age = kind switch
        {
            BirthKind.PerSecond => draw.NewestAge + ((slot - Number(draw.Seed, index, Drawn.Birth)) / part.Number),
            BirthKind.Once => moments[0].Age,
            _ => 0,
        };
        var span = part.Life.X + ((part.Life.Y - part.Life.X) * Number(draw.Seed, index, Drawn.Life));
        if (age < 0 || (kind != BirthKind.Lasting && age >= span))
        {
            return default;
        }

        var born = kind == BirthKind.Lasting ? now : Remembered(moments, age);
        var strength = kind == BirthKind.Lasting ? draw.Strength : born.Strength;

        // Numbered births leave from the last on, so that a single one stays to the end; a stream thins evenly.
        var rank = perSecond ? (index * 2_654_435_769u) * (1f / 4_294_967_296f) : (float)index / draw.Slots;
        var share = draw.Share * strength;
        var fade = share > 0 ? Math.Clamp(((share * (1 + ShareEdge)) - rank) / (share * ShareEdge), 0, 1) : 0;
        if (fade <= 0)
        {
            return default;
        }

        var life = kind == BirthKind.Lasting ? 0 : age / span;
        var across = Vector3.Cross(draw.Way, draw.Side);
        var (sin, cos) = MathF.SinCos(2 * MathF.PI * TurnOf(part, draw.Seed, index));
        var out_ = (draw.Side * cos) + (across * sin);
        var away = Number(draw.Seed, index, Drawn.Away);
        var (tiltSin, tiltCos) = MathF.SinCos(part.Spread * (part.Outward > 0 ? away : MathF.Sqrt(away)));
        var way = part.Outward > 0 ? (out_ * tiltCos) + (draw.Way * tiltSin) : (draw.Way * tiltCos) + (out_ * tiltSin);
        var start = way * (part.Speed.X + ((part.Speed.Y - part.Speed.X) * Number(draw.Seed, index, Drawn.Speed)));

        // A disc is filled evenly by the root of the draw that also tilts: what is born at its rim leans out.
        var place = Vector3.Lerp(born.Place, now.Place, part.Follow) + (out_ * (part.Radius < 0 ? -part.Radius : part.Radius * MathF.Sqrt(away)));
        var velocity = start;
        if (kind != BirthKind.Lasting)
        {
            // v' = lift + drag (wind - v), solved: what it set out with fades, the lift grows to its limit, and the wind it met since
            // its birth comes from the two sums of the memory.
            var x = part.Drag * age;
            var kept = MathF.Exp(-x);
            var lift = draw.Up * part.Lift;
            place += (start * (age * Faded(x))) + (lift * (age * age * Risen(x)));
            place += (now.Drift - born.Drift - now.Pull + (born.Pull * kept)) * part.Wind;
            velocity = (start * kept) + (lift * (age * Faded(x))) + ((now.Pull - (born.Pull * kept)) * (part.Drag * part.Wind));

            var (a, b) = (2 * MathF.PI * Number(draw.Seed, index, Drawn.SwirlX), 2 * MathF.PI * Number(draw.Seed, index, Drawn.SwirlY));
            var wander = part.Swirl * (1 - MathF.Exp(-SwirlRate * age));
            place += ((draw.Side * MathF.Sin((3.1f * age) + a)) + (across * MathF.Sin((2.3f * age) + b))) * wander;
        }
        else
        {
            velocity += now.Pull * (part.Drag * part.Wind);
        }

        velocity -= draw.Velocity * part.Follow;
        var size = 0.5f + (0.5f * strength);
        return new EffectParticle(
            place, velocity, life,
            Curve(part.WidthAt, part.Width, life) * size, Curve(part.HeightAt, part.Height, life) * size,
            Curve(part.OpacityAt, part.Opacity, life), Curve(part.BrightnessAt, part.Brightness, life) * strength, fade);
    }

    // How far one gets from where it was born by itself, at most: its speed, its lift, its birth place and its wandering.
    public static double Reach(EffectPart part)
    {
        if (part.Births.Kind == BirthKind.Lasting)
        {
            return part.From.Radius;
        }

        var motion = part.Motion;
        var life = Math.Max(part.Life.From, part.Life.To);
        var speed = Math.Max(Math.Abs(motion.Speed.From), Math.Abs(motion.Speed.To));
        var x = EffectMemory.DragOf(part) * life;
        return part.From.Radius + (1.5 * motion.Swirl) + (speed * life * Faded(x)) + (Math.Abs(motion.Lift) * life * life * Risen(x));
    }

    // Where a part's particles of this age are on the mean, from where they were born and without the wind, along the Effect's way and
    // against gravity, and how far about that they spread.
    public static (double Way, double Up, double Spread) MeanAt(EffectPart part, double age)
    {
        var motion = part.Motion;
        var x = (float)(EffectMemory.DragOf(part) * age);
        var far = age * Faded(x);
        var speed = 0.5 * (motion.Speed.From + motion.Speed.To) * far;
        var outward = motion.Way == BirthWay.Outward;
        var tilt = (outward ? 0.5 : 0.67) * Math.Abs(motion.Spread);
        var (along, aside) = outward ? (Math.Sin(tilt), Math.Cos(tilt)) : (Math.Cos(tilt), Math.Sin(tilt));
        var spread = (Math.Abs(speed) * aside) + (0.5 * Math.Abs(motion.Speed.To - motion.Speed.From) * far * 0.5) + (0.7 * part.From.Radius) + motion.Swirl;
        return (speed * along, motion.Lift * age * age * Risen(x), spread);
    }

    // (1 - e^-x) / x and (x - 1 + e^-x) / x², which float maths loses for a small x.
    private static float Faded(float x) => x < 0.3f ? 1 - (x * (0.5f - (x * ((1f / 6) - (x * ((1f / 24) - (x / 120))))))) : (1 - MathF.Exp(-x)) / x;

    private static float Risen(float x) => x < 0.3f ? 0.5f - (x * ((1f / 6) - (x * ((1f / 24) - (x * ((1f / 120) - (x / 720))))))) : (x - 1 + MathF.Exp(-x)) / (x * x);

    // The memory at an age, on the line between the two moments about it. They go from the oldest to now.
    private static EffectMoment Remembered(ReadOnlySpan<EffectMoment> moments, float age)
    {
        var (older, newer) = (0, moments.Length - 1);
        while (newer - older > 1)
        {
            var middle = (older + newer) / 2;
            (older, newer) = moments[middle].Age >= age ? (middle, newer) : (older, middle);
        }

        var (from, to) = (moments[older], moments[newer]);
        var along = Math.Clamp((from.Age - age) / Math.Max(from.Age - to.Age, 1e-6f), 0, 1);
        return new EffectMoment(
            Vector3.Lerp(from.Place, to.Place, along), age, Vector3.Lerp(from.Drift, to.Drift, along),
            from.Strength + ((to.Strength - from.Strength) * along), Vector3.Lerp(from.Pull, to.Pull, along));
    }

    // How far around it is born, 0 to 1. On a ring each goes on from the last by the golden section, which leaves no large gap at any
    // number of them.
    private static float TurnOf(in EffectPartRecord part, uint seed, uint index)
    {
        var turn = Number(seed, index, Drawn.Turn);
        return part.Radius < 0 ? ((index * 2_654_435_769u) * (1f / 4_294_967_296f)) + (0.05f * turn) : turn;
    }

    // EffectCurve.At.
    private static float Curve(Vector4 at, Vector4 value, float life)
    {
        var a = Math.Clamp((life - at.X) / (at.Y - at.X), 0, 1);
        var b = Math.Clamp((life - at.Y) / (at.Z - at.Y), 0, 1);
        var c = Math.Clamp((life - at.Z) / (at.W - at.Z), 0, 1);
        return value.X + ((value.Y - value.X) * a) + ((value.Z - value.Y) * b) + ((value.W - value.Z) * c);
    }

    // A particle's own number in [0, 1): the same for its whole life, whatever slot it is drawn from.
    private static float Number(uint seed, uint index, Drawn what) => (Mixed(seed ^ Mixed((index * 8) + (uint)what + 0x9E37_79B9u)) >> 8) * (1f / (1 << 24));

    // A bijection on 32 bits (the constants are lowbias32 of Chris Wellons' hash-prospector, in the public domain).
    private static uint Mixed(uint x)
    {
        x = (x ^ (x >> 16)) * 0x7FEB_352Du;
        x = (x ^ (x >> 15)) * 0x846C_A68Bu;
        return x ^ (x >> 16);
    }
}
