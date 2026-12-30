using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Effects;

// One Effect as it goes on: its parts' memories, its axes and its eased strength. Owned by the main thread; allocates in its
// constructor only, and serves the next burst of its Recipe when it is over.
internal sealed class EffectRun
{
    // How fast what lasts follows the strength, and how fast it leans when the Effect is moved, a second.
    private const double StrengthRate = 10;
    private const double VelocityRate = 12;

    // Faster than this an Effect was put somewhere else, not carried there: m/s.
    private const double Carried = 100;

    // What lasts has a clock instead of an age, which starts again before a float is too coarse for it: seconds.
    private const double Clock = 4_096;

    private readonly EffectRecipe _recipe;
    private readonly EffectPart[] _parts;
    private readonly EffectMemory[] _memories;
    private readonly uint[] _seeds;
    private readonly double _longest;
    private double _seconds;
    private double _dark;
    private double _strength;
    private double3 _place;
    private double3 _velocity;
    private double3 _up;
    private double3 _way;
    private double3 _side;

    public EffectRun(EffectRecipe recipe)
    {
        _recipe = recipe;
        _parts = [.. recipe.Parts];
        _memories = new EffectMemory[_parts.Length];
        _seeds = new uint[_parts.Length];
        for (var i = 0; i < _parts.Length; i++)
        {
            _memories[i] = new EffectMemory(_parts[i]);
            var lives = _parts[i].Births.Kind == BirthKind.Lasting ? 0 : Math.Max(_parts[i].Life.From, _parts[i].Life.To);
            _longest = Math.Max(_longest, lives);
            GoesOn |= _parts[i].Births.Kind != BirthKind.Once;
        }
    }

    // Whether it goes on by itself: a part of it is born all the time, or lasts.
    public bool GoesOn { get; }

    // Whether nothing of it is left: all that was born at once has lived, and what goes on has no strength and no living particle.
    public bool IsOver => _seconds >= _longest && (!GoesOn || (_dark >= _longest && _strength == 0));

    // Begins anew: a run is used again for the next burst of its Recipe.
    [HotPath]
    public void Start(Seed seed, double3 place, double3 up, double3 way, double3 wind, double strength)
    {
        for (var i = 0; i < _parts.Length; i++)
        {
            _memories[i].Start(place, wind, strength);
            _seeds[i] = (uint)_recipe.Seed.At(seed.Value).Derive(_parts[i].Name).Value;
        }

        (_place, _strength, _seconds, _dark, _velocity) = (place, strength, 0, 0, default);
        (_up, _way) = (Unit(up), Unit(way));
        _side = Across(_way);
    }

    // The Effect goes on in another Reference Frame, and what lives with it.
    public void Move(in FrameTransform to)
    {
        foreach (var memory in _memories)
        {
            memory.Move(to);
        }

        (_place, _velocity, _side) = (to.Apply(_place), to.ApplyDirection(_velocity), to.ApplyDirection(_side));
    }

    // How far the wind and the path took a part's particles, at most.
    public double Reach(int part) => _memories[part].Reach();

    // Where a part's particles of this age are on the mean, and how far about that they spread.
    [HotPath]
    public (double3 Centre, double Spread) MeanAt(int part, double age)
    {
        var (way, up, spread) = EffectParticles.MeanAt(_parts[part], age);
        return (_place + _memories[part].Since(age) + (_way * way) + (_up * up), spread);
    }

    // The seconds since it began.
    public double Seconds => _seconds;

    // How many moments a draw of a part reads.
    public int Moments(int part) => _memories[part].Count;

    public double Strength => _strength;

    public double3 Place => _place;

    public int Parts => _parts.Length;

    [HotPath]
    public void Advance(double seconds, double3 place, double3 up, double3 way, double3 wind, double strength)
    {
        foreach (var memory in _memories)
        {
            memory.Advance(seconds, place, wind, strength);
        }

        if (seconds > 0)
        {
            var velocity = (place - _place) * (1 / seconds);
            _velocity += ((velocity.Length() < Carried ? velocity : default) - _velocity) * (1 - Math.Exp(-VelocityRate * seconds));

            // The last hundredth at once, or what was stopped would never be gone.
            _strength += (strength - _strength) * (1 - Math.Exp(-StrengthRate * seconds));
            _strength = Math.Abs(strength - _strength) < 0.01 ? strength : _strength;
            _seconds += seconds;
            _dark = strength > 0 ? 0 : _dark + seconds;
        }

        (_place, _up, _way) = (place, Unit(up), Unit(way));

        // The side axis turns as little as the way does, so no particle's direction jumps.
        var side = _side - (_way * Dot(_side, _way));
        _side = side.Length() > 1e-3 ? Unit(side) : Across(_way);
    }

    // What a draw of a part needs, with its moments about an origin, which is the eye.
    [HotPath]
    public EffectDraw Draw(int part, double share, double3 origin, Span<EffectMoment> moments)
    {
        var births = _parts[part].Births;
        var turn = births.Kind == BirthKind.PerSecond ? Math.Floor(_seconds * births.Number) : 0;
        return new EffectDraw
        {
            Seed = _seeds[part],
            Slots = (uint)_parts[part].Alive,
            Newest = (uint)turn,
            NewestAge = births.Kind == BirthKind.Lasting ? (float)(_seconds % Clock) : (float)(_seconds - (turn / births.Number)),
            Up = Single(_up),
            Way = Single(_way),
            Side = Single(_parts[part].From is { IsRing: true, FacesEye: true } ? Facing(origin) : _side),
            Moments = (uint)_memories[part].Write(moments, origin),
            Share = (float)share,
            Strength = (float)_strength,
            Velocity = Single(_velocity),
        };
    }

    // A ring that faces the eye counts from the side the eye is on: however few a Quality or the fill limit leaves, the first burns before what stands in it.
    private double3 Facing(double3 eye)
    {
        var to = eye - _place;
        var side = to - (_way * Dot(to, _way));
        return side.Length() > 1e-3 ? Unit(side) : _side;
    }

    private static double3 Across(double3 way)
    {
        var other = Math.Abs(way.X) < 0.9 ? new double3(1, 0, 0) : new double3(0, 1, 0);
        return Unit(other - (way * Dot(other, way)));
    }

    private static double3 Unit(double3 v)
    {
        var length = v.Length();
        return length > 0 && double.IsFinite(length) ? v * (1 / length) : new double3(0, 1, 0);
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static Vector3 Single(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
}
