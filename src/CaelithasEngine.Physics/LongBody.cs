using System.Numerics;
using Brutal.JoltApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe;
using Shape = Brutal.JoltApi.Shape;

namespace CaelithasEngine.Physics;

/// <summary>Something long that is steered in a Physics Scene: a horse, a hand cart, a hull. It has a length and a heading, goes the way it faces, turns only as
/// far as there is room, and lies on the ground under its fore and its hind end. From <see cref="PhysicsScene.AddLongBody"/>.</summary>
/// <remarks>
/// <para>
/// It is steered by data (<see cref="Input"/>): which way and how fast. It gains and loses speed by and by, bends no tighter than its speed allows, and never goes
/// sideways by itself. How much it looks out for itself is a number (<see cref="LongBodySettings.Will"/>).
/// </para>
/// <para>
/// As a <see cref="Character"/> it isn't a body to others: they neither stop it nor see it. A game that wants it in their way puts a <see cref="MovingBody"/> where it
/// is, on a layer that it doesn't collide with itself. Owned by the scene's thread.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var horse = scene.AddLongBody(meadow, north, new LongBodySettings { Will = 0.6f });
///
/// // Each Frame:
/// horse.Input = new LongBodyInput { Way = whereTheRiderPoints, Speed = 3.3f };
/// scene.Advance(elapsed);
/// Show(horse.ViewPosition, horse.ViewRotation);
/// </code>
/// </example>
public sealed partial class LongBody
{
    private const float StepSeconds = 1f / PhysicsScene.StepsPerSecond;

    // Corners of each round end, seen from above.
    private const int Corners = 9;

    // How much of what is left to its height above the ground it makes up for in a second, how fast at most, and how much of a tilt in a step.
    private const double Settling = 15;
    private const double FastestSettling = 3;
    private const double Tilting = 0.2;

    // What it keeps between itself and things as it turns, in metres. Jolt keeps 2 cm as it goes.
    private const float Near = 0.01f;

    // The share of what it is inside something that a step pushes it out by.
    private const float PushOut = 0.2f;

    // The farthest an end of it swings before it is asked again whether there is room, in metres.
    private const double Swing = 0.1;

    // Its feet are felt for with balls of this radius, in metres, at this share of its half width to either side.
    private const float Foot = 0.08f;
    private const double FootAside = 0.7;

    // From this speed on it turns only as it rolls, in m/s.
    private const double Rolls = 1;

    // Slower than this it counts as standing, in m/s, and turns first if its way is farther off than this, in radians.
    private const double Stands = 0.3;
    private const double FarOff = 0.5;

    private readonly PhysicsScene _scene;
    private readonly Shape _shape;
    private readonly CharacterVirtual _body;
    private DefaultObjectLayerFilter _filter;
    private LongBodySettings _settings;
    private LongBodyInput _input;
    private double3 _up = new(0, 1, 0);
    private double3 _heading;
    private double _pitch;
    private double _roll;
    private double _speed;
    private double _turnRate;
    private double _falls;
    private bool _isPlaced;
    private bool _isStranded;
    private bool _isAhead;

    // One over the friction of the ground below it, 0 where that holds; and how hard it is pulled, in m/s².
    private double _slip;
    private double _pull;
    private Stand _stand;
    private WayOut _wayOut;
    private (double3 Place, double3 Heading, double Pitch, double Roll) _before;

    internal LongBody(PhysicsScene scene, double3 place, double3 heading, LongBodySettings settings)
    {
        settings.Validate();
        (_scene, _settings, Place) = (scene, settings, place);
        SurveyedAt = new double3(double.NaN, double.NaN, double.NaN);
        _isAhead = !scene.HasGroundAt(place);
        TurnUp(scene.Gravity.At(place));
        _heading = Level(heading) ?? throw new ArgumentException($"A Long Body faces along the ground, which {heading} doesn't.", nameof(heading));
        _before = (Place, _heading, 0, 0);
        GroundNormal = _up;
        _filter = FilterOf(settings);

        // Upright sides and round ends, from the height of what passes below it on. Its corners stand out a little, so that no edge between two cuts into the round.
        Span<float3> points = stackalloc float3[(4 * Corners) + 4];
        var (keel, rake) = (settings.Stance / 2, MathF.Tan(settings.Rake));
        float Under(float z) => Math.Min(settings.StepHeight + (Math.Max(Math.Abs(z) - keel, 0) * rake), settings.Height - 0.1f);
        var straight = Math.Max((settings.Length / 2) - settings.Radius, 0.001f);
        var round = settings.Radius / MathF.Cos(MathF.PI / 2 / (Corners - 1));
        for (var i = 0; i < Corners; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.PI * i / (Corners - 1));
            var (x, z) = (cos * round, straight + (sin * round));
            points[4 * i] = new float3(x, Under(settings.Ahead + z), settings.Ahead + z);
            points[(4 * i) + 1] = new float3(x, settings.Height, settings.Ahead + z);
            points[(4 * i) + 2] = new float3(x, Under(settings.Ahead - z), settings.Ahead - z);
            points[(4 * i) + 3] = new float3(x, settings.Height, settings.Ahead - z);
        }

        // Flat between its feet, as far as it reaches there.
        var (fore, hind) = (Math.Min(keel, settings.Ahead + straight), Math.Max(-keel, settings.Ahead - straight));
        for (var i = 0; i < 4; i++)
        {
            points[(4 * Corners) + i] = new float3(i % 2 == 0 ? settings.Radius : -settings.Radius, settings.StepHeight, i < 2 ? fore : hind);
        }

        using var hull = ConvexHullShapeSettings.Create(points, Math.Min(0.05f, settings.Radius / 4));
        _shape = hull.CreateShape();
        using var made = CharacterVirtualSettings.Create();
        made.SetShape(_shape);
        made.SetUp(Axes.ToFloat(_up));
        made.SetMaxSlopeAngle(settings.MaxSlope);
        made.SetPenetrationRecoverySpeed(PushOut);
        _body = CharacterVirtual.Create(made, scene.ToLocal(place), TurnOf(_heading, 0, 0), scene.Jolt);
    }

    /// <summary>What it can do. All but its shape may be changed at any time.</summary>
    /// <exception cref="ArgumentException">Its length, radius, height, step height or how far its middle is ahead is another.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A setting is outside what makes sense.</exception>
    public LongBodySettings Settings
    {
        get => _settings;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Validate();
            if (!value.HasShapeOf(_settings))
            {
                throw new ArgumentException("A Long Body keeps its shape: remove it and add one of another.", nameof(value));
            }

            if (value.CollidesWith != _settings.CollidesWith)
            {
                // It may be one combination of layers too many: then the old one stays.
                var filter = FilterOf(value);
                _filter.Dispose();
                _filter = filter;
            }

            _body.SetMaxSlopeAngle(value.MaxSlope);
            _settings = value;
        }
    }

    /// <summary>Which way and how fast from now on.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The way or the speed isn't finite.</exception>
    public LongBodyInput Input
    {
        get => _input;
        set
        {
            if (!double.IsFinite(value.Way.Length()) || !float.IsFinite(value.Speed))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The way and the speed must be finite; a way of zero is straight on.");
            }

            _input = value;
        }
    }

    /// <summary>Where it is after the last step: the ground in the middle between its feet.</summary>
    public UniversePosition Position => new(_scene.Origin.Frame, Place);

    /// <summary>Where it is to be seen: between the last two steps, by the time since then (<see cref="PhysicsScene.Advance"/>).</summary>
    public UniversePosition ViewPosition => new(_scene.Origin.Frame, double3.Lerp(_before.Place, Place, _scene.Blend));

    /// <summary>The unit way up where it is, in the scene's frame.</summary>
    public double3 Up => _up;

    /// <summary>The unit way it faces along the ground, in the scene's frame.</summary>
    public double3 Heading => _heading;

    /// <summary>The way it is to be seen facing, between the last two steps.</summary>
    public double3 ViewHeading => Level(double3.Lerp(_before.Heading, _heading, _scene.Blend)) ?? _heading;

    /// <summary>How it lies on the ground after the last step: turned from +Z ahead and +Y up to its heading and tilt.</summary>
    public doubleQuat Rotation => Axes.ToDouble(TurnOf(_heading, _pitch, _roll));

    /// <summary>The same as it is to be seen, between the last two steps.</summary>
    public doubleQuat ViewRotation => Axes.ToDouble(TurnOf(ViewHeading, double.Lerp(_before.Pitch, _pitch, _scene.Blend), double.Lerp(_before.Roll, _roll, _scene.Blend)));

    /// <summary>How far its front is tilted up, in radians.</summary>
    public double Pitch => _pitch;

    /// <summary>How far its left side is tilted up, in radians.</summary>
    public double Roll => _roll;

    /// <summary>How fast it goes the way it faces, along the level, in m/s; below 0 backwards.</summary>
    public double Speed => _speed;

    /// <summary>How fast it turns, in radians a second, to the left above 0.</summary>
    public double TurnRate => _turnRate;

    /// <summary>What holds it up: ground, however steep, nothing, or the scene while the ground isn't made.</summary>
    public Footing Footing { get; private set; } = Footing.Air;

    /// <summary>The unit normal of the ground between its feet; <see cref="Up"/> without any.</summary>
    public double3 GroundNormal { get; private set; }

    /// <summary>The friction of the ground between its feet, its own <see cref="LongBodySettings.Grip"/> counted in; positive infinity where that holds whatever it asks
    /// (<see cref="GroundFriction"/>).</summary>
    public double Friction => _slip > 0 ? _settings.Grip / _slip : double.PositiveInfinity;

    /// <summary>Whether its feet or wheels slide, as the ground holds them less than it asks to gain or lose speed, or to keep to a slope.</summary>
    public bool IsSlipping { get; private set; }

    /// <summary>How deep its deeper end is in liquid, in metres; 0 on dry ground.</summary>
    public double LiquidDepth => _stand.Depth;

    // In the scene's frame.
    internal double3 Place { get; private set; }

    // Where it was when its ground was last looked after.
    internal double3 SurveyedAt { get; set; }

    private double3 Left => double3.Cross(_up, _heading);

    // The steepest ground it goes onto, as rise over run.
    private double Steepest => DetMath.Sin(_settings.MaxSlope) / DetMath.Cos(_settings.MaxSlope);

    // The most the ground takes up along itself, in m/s²: to push off, to brake or to lean into a bend.
    private double Holds => Friction * _pull * double3.Dot(GroundNormal, _up);

    // How far the ground may be below its place and still carry it: level on a slope its front rests on that long before its feet do.
    private double Hangs => Math.Max(_settings.StepHeight, 0.3) + (_settings.Length / 2 * Steepest);

    /// <summary>Puts it elsewhere at once, standing still. It isn't seen on the way.</summary>
    /// <param name="position">Where the middle between its feet is to be.</param>
    /// <param name="heading">Which way it is to face, of any length; only the part along the ground counts.</param>
    /// <exception cref="ArgumentException">The position is in another frame than the scene, or the heading points straight up or down.</exception>
    public void Teleport(in UniversePosition position, double3 heading)
    {
        var place = _scene.PlaceOf(position);
        TurnUp(_scene.Gravity.At(place));
        _heading = Level(heading) ?? throw new ArgumentException($"A Long Body faces along the ground, which {heading} doesn't.", nameof(heading));
        (Place, _pitch, _roll, _speed, _turnRate, _falls, _stand, Footing) = (place, 0, 0, 0, 0, 0, default, Footing.Air);
        _before = (Place, _heading, 0, 0);
        GroundNormal = _up;
        (_slip, IsSlipping) = (0, false);
        _isPlaced = false;
        _isAhead = !_scene.HasGroundAt(Place);
        _wayOut = default;
        _came = default;
        ForgetWay();
        _body.SetUp(Axes.ToFloat(_up));
        Put();
    }

    /// <summary>Puts it where it is seen from the scene's new origin.</summary>
    internal void Replace() => _body.SetPosition(_scene.ToLocal(Place));

    /// <summary>Whether it is deeper in something than a touch.</summary>
    internal bool IsInsideSomething() => _scene.DepthOf(_body, _scene.ToLocal(Place), TurnOf(_heading, _pitch, 0), _shape, _filter, out _) > 0;

    internal void Dispose()
    {
        _body.Dispose();
        _shape.Dispose();
        _filter.Dispose();
    }

    [HotPath]
    internal void Step()
    {
        _before = (Place, _heading, _pitch, _roll);
        IsSlipping = false;
        if (_scene.Ground is { } ground)
        {
            if (!ground.Carries(Place))
            {
                (Footing, _isAhead) = (Footing.Waiting, true);
                return;
            }

            if (_isAhead)
            {
                // As a Character: it was put there before anybody knew how high the ground is.
                _isAhead = false;
                if (ground.OutOfGround(Place, _filter) is var free && free != Place)
                {
                    _before.Place = Place = free;
                    _wayOut = default;
                }
            }
        }

        var pull = _scene.Gravity.At(Place);
        _pull = pull.Length();
        TurnUp(pull);
        _heading = Level(_heading) ?? _heading;
        _body.SetUp(Axes.ToFloat(_up));
        Put();
        if (_wayOut.Next(Place) is { } next)
        {
            (Place, _speed, _turnRate, _falls, _stand, Footing) = (next, 0, 0, 0, default, Footing.Air);
            _isPlaced = false;
            Put();
            return;
        }

        if (_stand.Feet == 0)
        {
            Fall(_pull);
        }
        else
        {
            Go();
        }

        _wayOut.Look(_scene, _body, _shape, _filter, Place, _up, _settings.Height);
    }

    // Turns, goes and lies down on the ground there. What it may not stand on it doesn't get to: then it only turns. That it may anywhere, or it could never leave a place where every turn puts a foot
    // on worse ground.
    private void Go()
    {
        var (way, most) = Choose();
        var off = Off(_back > 0 ? Level(_came) ?? way : way);
        GainSpeed(most, off);
        var turn = GainTurn(off);
        var from = (Place, _heading, _pitch);
        Turn(turn);
        Drive();
        var stand = Feel(_settings.StepHeight);
        if (!MayStand(stand))
        {
            Put(from);
            _speed = 0;
            Turn(turn);
            stand = Feel(_settings.StepHeight);
            if (stand.Feet == 0)
            {
                Put(from);
                (_turnRate, stand) = (0, _stand);
            }
        }

        SeeWhetherItTurns(from.Place, from._heading);

        // A drop that no foot reached and no slope explains: it was put there, or the ground was taken away.
        LieOn(stand.Rise < -Hangs ? default : stand);
        _falls = 0;
    }

    private void Fall(double pull)
    {
        if (!_isPlaced)
        {
            // Put onto a slope it lies on it at once. Level, its front would be in the ground.
            _isPlaced = true;
            if (Feel(_settings.StepHeight) is { Feet: > 0, Rise: > -0.1 } ground)
            {
                (_pitch, _roll) = (DetMath.Atan(ground.Along), DetMath.Atan(ground.Across));
                _before = (Place += _up * ground.Rise, _heading, _pitch, _roll);
                Put();
                LieOn(ground with { Rise = 0 });
                return;
            }
        }

        // The mean of before and after the step.
        var falls = _falls + (pull * StepSeconds / 2);
        _falls += pull * StepSeconds;
        var start = Place;
        Push((_heading * _speed) - (_up * falls));
        var fell = -double3.Dot(Place - start, _up);
        _falls = Math.Min(_falls, (fell / StepSeconds) + 0.5);
        var stand = Feel(_settings.StepHeight + Math.Max(fell, 0));
        var isHeld = fell < 0.5 * falls * StepSeconds && stand.Rise > -Hangs;
        var lands = stand.Feet > 0 && (stand.Rise > -Near || isHeld);
        if (lands && stand.Rise > 0)
        {
            Place += _up * stand.Rise;
            stand = stand with { Rise = 0 };
            Put();
        }

        LieOn(lands ? stand : default);
        _falls = lands ? 0 : _falls;
    }

    private void LieOn(in Stand stand)
    {
        // From the air onto ground that is too steep, until it has left that.
        _isStranded = (_isStranded || _stand.Feet == 0) && stand.Steep > Steepest;
        _stand = stand;
        _roll += (DetMath.Atan(stand.Across) - _roll) * Tilting;
        var normal = _up - (_heading * stand.Along) - (Left * stand.Across);
        GroundNormal = normal * (1 / normal.Length());
        Footing = stand.Feet > 0 ? Footing.Ground : Footing.Air;

        // What it stands on may be a bridge over the ground.
        _slip = stand.Feet > 0 && _scene.Ground is { } ground && ground.SlipAt(Place) is > 0 and var slip && _scene.IsGroundBelow(Place, _up, _settings.StepHeight + 0.1, Hangs, Foot, _filter) ? slip : 0;
    }

    // Not onto ground that is too steep, too deep or not there, unless it is on such ground already and this leads out of it. Who was put onto a steep slope may go down it.
    private bool MayStand(in Stand there)
    {
        var isSteep = there.Steep > Steepest && !(_stand.Steep > Steepest && (there.Steep < _stand.Steep || (_isStranded && there.Altitude < _stand.Altitude)));
        var isDeep = there.Depth > _settings.WadeDepth && !(_stand.Depth > _settings.WadeDepth && there.Depth <= _stand.Depth);
        return there.Feet >= _stand.Feet && !isSteep && !isDeep;
    }

    private void GainSpeed(double most, double off)
    {
        var asked = Math.Clamp((double)_input.Speed, -_settings.BackSpeed, Math.Min(_settings.TopSpeed, most));
        if (_back > 0)
        {
            asked = -_settings.BackSpeed;
        }
        else if (_settings.SpotTurn > 0 && Math.Abs(_speed) < Stands && Math.Abs(off) > FarOff)
        {
            asked = 0;
        }

        var (slow, steep) = (_settings.SlowSlope, DetMath.Atan(_stand.Steep));
        var climbs = steep <= slow ? 0 : Math.Min((steep - slow) / Math.Max(_settings.MaxSlope - slow, 1e-6), 1);
        var wades = float.IsFinite(_settings.WadeDepth) && _settings.WadeDepth > 0 ? Math.Clamp(((_stand.Depth / _settings.WadeDepth) - 0.1) / 0.9, 0, 1) : 0;
        asked *= (1 - ((1 - _settings.SteepPace) * climbs)) * (1 - ((1 - _settings.WadePace) * wades));

        var slows = Math.Abs(asked) < Math.Abs(_speed) || asked * _speed < 0;
        var quickest = (slows ? _settings.Braking : _settings.Acceleration) * StepSeconds;
        var change = Math.Clamp(asked - _speed, -quickest, quickest);
        if (_slip > 0)
        {
            // Its feet hold it on the slope and change its speed, both together no more than the ground takes.
            var falls = -_pull * _stand.Along / Math.Sqrt(1 + (_stand.Along * _stand.Along)) * StepSeconds;
            var (pushes, holds) = (change - falls, Holds * StepSeconds);
            IsSlipping = Math.Abs(pushes) > holds;
            change = falls + Math.Clamp(pushes, -holds, holds);
        }

        _speed += change;
    }

    // How far it turns in this step.
    private double GainTurn(double off)
    {
        // Straight behind it is no side: it goes on round the way it turns.
        off = Math.Abs(off) > Math.PI - 0.2 && _turnRate * off < 0 ? -off : off;
        var most = FastestTurn(Math.Abs(_speed));

        // Slowly enough at last to end the turn there.
        var wanted = Math.Min(most, Math.Min(Math.Sqrt(1.6 * _settings.TurnAcceleration * Math.Abs(off)), Math.Abs(off) / StepSeconds)) * Math.Sign(off);
        var change = _settings.TurnAcceleration * StepSeconds;
        _turnRate = Math.Clamp(_turnRate + Math.Clamp(wanted - _turnRate, -change, change), -most, most);
        return _turnRate * StepSeconds;
    }

    // On the spot at its own pace, rolling by its tightest bend, and faster still by what holds it in the bend.
    private double FastestTurn(double speed)
    {
        var turns = Math.Max(_settings.SpotTurn * Math.Max(1 - (speed / Rolls), 0), speed / _settings.LeastBend);
        return speed > 0 ? Math.Min(turns, (_slip > 0 ? Math.Min(_settings.SideGrip, Holds) : _settings.SideGrip) / speed) : turns;
    }

    private void Turn(double angle)
    {
        var reach = (_settings.Length / 2) + Math.Abs(_settings.Ahead) + Math.Abs(_settings.Pivot);
        var parts = (int)Math.Clamp(Math.Ceiling(Math.Abs(angle) * reach / Swing), 1, 16);
        var pitch = _pitch + ((DetMath.Atan(_stand.Along) - _pitch) * Tilting);
        var turned = 0.0;
        for (var i = 0; i < parts; i++)
        {
            var part = angle / parts;
            var did = TryTurn(part, pitch) ? part
                : TryTurn(part, _pitch) ? part
                : part != 0 && TryTurn(part / 3, _pitch) ? part / 3
                : 0;
            turned += did;
            if (did != part)
            {
                // Its tilt may still have room by itself.
                TryTurn(0, pitch);
                break;
            }
        }

        _turnRate = turned == angle ? _turnRate : turned / StepSeconds;
    }

    // Jolt turns a character without a look, so it is asked first. An end that would swing into something may push the whole body off it, as fast as it gives way.
    private bool TryTurn(double angle, double pitch)
    {
        if (angle == 0 && pitch == _pitch)
        {
            return true;
        }

        var heading = _heading;
        if (angle != 0)
        {
            heading = Turned(_heading, angle);
        }

        var place = Place + ((_heading - heading) * _settings.Pivot);
        var turn = TurnOf(heading, pitch, 0);
        var depth = _scene.DepthOf(_body, _scene.ToLocal(place), turn, _shape, _filter, out var axis);
        if (depth > -Near && depth > _scene.DepthOf(_body, _scene.ToLocal(Place), TurnOf(_heading, _pitch, 0), _shape, _filter, out _))
        {
            var aside = Axes.ToDouble(axis) * -1;
            aside -= _up * double3.Dot(aside, _up);
            var length = aside.Length();
            var push = depth + (1.5 * Near);
            if (!(length > 0.5 * axis.Length()) || push > (_settings.Give * StepSeconds) + (1.5 * Near))
            {
                return false;
            }

            place += aside * (push / length);
            if (_scene.DepthOf(_body, _scene.ToLocal(place), turn, _shape, _filter, out _) > -Near)
            {
                return false;
            }
        }

        (Place, _heading, _pitch) = (place, heading, pitch);
        Put();
        return true;
    }

    // Goes the way it faces along the ground's own slope, and up or down to it. What it meets slides it aside no faster than it gives way: head on into a trunk it
    // stops rather than step round it.
    private void Drive()
    {
        var rises = Math.Clamp(_stand.Rise * Settling, -FastestSettling, FastestSettling);
        var ahead = _heading + (_up * _stand.Along);
        var start = Place;
        Push((ahead * _speed) + (_up * rises));
        var aside = Math.Abs(double3.Dot(Place - start, Left)) / StepSeconds;
        if (aside > _settings.Give && Math.Abs(_speed) > 0)
        {
            Place = start;
            Put();
            Push((ahead * (_speed * _settings.Give / aside)) + (_up * rises));
        }

        // Stopped by something: it doesn't keep the speed it didn't get.
        var went = double3.Dot(Place - start, _heading) / StepSeconds;
        if (Math.Abs(_speed) - (went * Math.Sign(_speed)) > (0.02 * Math.Abs(_speed)) + 1e-4)
        {
            _speed = _speed > 0 ? Math.Max(went, 0) : Math.Min(went, 0);
        }
    }

    private void Push(double3 velocity)
    {
        _body.SetLinearVelocity(Axes.ToFloat(velocity));
        _scene.Move(_body, _filter, StepSeconds, default);
        Place = _scene.Origin.Offset + Axes.ToDouble(_body.GetPosition());
    }

    // Lets its four feet down where it is, from a height above where they should be.
    private Stand Feel(double above)
    {
        var (half, aside) = (_settings.Stance / 2.0, _settings.Radius * FootAside);
        var below = Hangs + (_settings.Stance * Steepest) + 0.1;
        Span<double> heights = stackalloc double[4];
        var feet = 0;
        for (var i = 0; i < heights.Length; i++)
        {
            var (z, x) = (i < 2 ? half : -half, i % 2 == 0 ? aside : -aside);
            var stands = z * _stand.Along;
            var found = _scene.FeelDown(Place + (_heading * z) + (Left * x) + (_up * stands), _up, above + 0.1, below, Foot, _filter);
            heights[i] = found is { } height ? stands + height : double.NaN;
            feet += found is null ? 0 : 1;
        }

        if (feet == 0)
        {
            return default;
        }

        var (fore, hind) = (Mean(heights[0], heights[1]), Mean(heights[2], heights[3]));
        var (left, right) = (Mean(heights[0], heights[2]), Mean(heights[1], heights[3]));
        var along = double.IsNaN(fore - hind) ? 0 : (fore - hind) / _settings.Stance;
        var across = double.IsNaN(left - right) ? 0 : (left - right) / (2 * aside);
        var rise = Mean(fore, hind);
        var depth = Math.Max(DepthAt(half, fore), DepthAt(-half, hind));
        return new Stand(feet, rise, along, across, depth, double3.Dot(Place, _up) + rise);
    }

    // How deep the liquid is over the ground at one of its ends.
    private double DepthAt(double ahead, double height)
    {
        if (_scene.Ground is not { } ground || double.IsNaN(height))
        {
            return 0;
        }

        var place = Place + (_heading * ahead) + (_up * height);
        return Math.Max(ground.LiquidAt(place).DepthAt(place.Length() - ground.Radius), 0);
    }

    private static double Mean(double a, double b) => double.IsNaN(a) ? b : double.IsNaN(b) ? a : (a + b) / 2;

    private DefaultObjectLayerFilter FilterOf(LongBodySettings settings) =>
        _scene.ObjectLayers.Filter(_scene.ObjectLayers.Of(LayerMask.None, settings.CollidesWith));

    private void Put()
    {
        _body.SetRotation(TurnOf(_heading, _pitch, 0));
        _body.SetPosition(_scene.ToLocal(Place));
    }

    private void Put((double3 Place, double3 Heading, double Pitch) pose)
    {
        (Place, _heading, _pitch) = pose;
        Put();
    }

    private void TurnUp(double3 pull)
    {
        var strength = pull.Length();
        _up = strength > 0 ? pull * (-1 / strength) : _up;
    }

    // The unit way along the level, or null for one that has none.
    private double3? Level(double3 way)
    {
        var level = way - (_up * double3.Dot(way, _up));
        var length = level.Length();
        return length > 1e-9 * Math.Max(way.Length(), 1e-3) && double.IsFinite(length) ? level * (1 / length) : null;
    }

    // How far a level way is to the left of where it faces, in radians.
    private double Off(double3 way) => DetMath.Atan2(double3.Dot(double3.Cross(_heading, way), _up), double3.Dot(_heading, way));

    // A level way turned to the left.
    private double3 Turned(double3 way, double angle)
    {
        var turned = (way * DetMath.Cos(angle)) + (double3.Cross(_up, way) * DetMath.Sin(angle));
        return turned * (1 / turned.Length());
    }

    // From +Z ahead, +Y up and so +X to the left.
    private floatQuat TurnOf(double3 heading, double pitch, double roll)
    {
        var left = double3.Cross(_up, heading);
        var (sin, cos) = (DetMath.Sin(pitch), DetMath.Cos(pitch));
        var (ahead, up) = ((heading * cos) + (_up * sin), (_up * cos) - (heading * sin));
        if (roll != 0)
        {
            var (tilt, level) = (DetMath.Sin(roll), DetMath.Cos(roll));
            (left, up) = ((left * level) + (up * tilt), (up * level) - (left * tilt));
        }

        var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            (float)left.X, (float)left.Y, (float)left.Z, 0,
            (float)up.X, (float)up.Y, (float)up.Z, 0,
            (float)ahead.X, (float)ahead.Y, (float)ahead.Z, 0,
            0, 0, 0, 1));
        turn = Quaternion.Normalize(turn);
        return new floatQuat(turn.X, turn.Y, turn.Z, turn.W);
    }

    // What its feet found. Rise: how far the ground in their middle is above its place. Along and across: the ground's rise over run ahead and to the left.
    private readonly record struct Stand(int Feet, double Rise, double Along, double Across, double Depth, double Altitude)
    {
        public double Steep => Math.Sqrt((Along * Along) + (Across * Across));
    }
}
