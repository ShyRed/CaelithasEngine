using Brutal.JoltApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Physics;

/// <summary>Somebody who walks in a Physics Scene: an upright capsule that ground and things stop, that takes steps, jumps,
/// slides, wades and floats. From <see cref="PhysicsScene.AddCharacter"/>.</summary>
/// <remarks>
/// <para>
/// Up is against the scene's gravity where it stands, anew in each step, so walking around a small body needs nothing
/// special. A direction to walk in is a vector in the scene's frame: turn it with the up as you go.
/// </para>
/// <para>
/// It isn't a body to others: they neither stop it nor see it. Owned by the scene's thread.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// player.Input = new CharacterInput { Move = ahead, Jump = wasPressed };
/// scene.Advance(elapsed);
/// camera.Position = Eyes(player.ViewPosition, player.Up);
/// if (player.LandingSpeed > 10) { /* a rule of the game's own */ }
/// </code>
/// </example>
public sealed class Character
{
    private const float StepSeconds = 1f / PhysicsScene.StepsPerSecond;

    // A jump is remembered for a tenth of a second.
    private const int JumpSteps = PhysicsScene.StepsPerSecond / 10;

    // Wedged for half a second without falling: it can walk and jump again.
    private const int WedgedSteps = PhysicsScene.StepsPerSecond / 2;

    // On the ground it presses against it a little, along the ground's own normal, so that it keeps its contact and doesn't creep
    // downhill as it would under the pull.
    private const float Press = 0.1f;

    private const float EarthPull = 9.80665f;

    private readonly PhysicsScene _scene;
    private readonly CharacterVirtual _body;
    private DefaultObjectLayerFilter _filter;
    private CharacterSettings _settings;
    private CharacterInput _input;
    private double3 _before;
    private float3 _up = new(0, 1, 0);
    private float3 _velocity;
    private int _jump;
    private int _wedged;
    private bool _isFloating;

    internal Character(PhysicsScene scene, double3 place, CharacterSettings settings)
    {
        settings.Validate();
        (_scene, _settings, Place, _before) = (scene, settings, place, place);
        SurveyedAt = new double3(double.NaN, double.NaN, double.NaN);
        TurnUp(scene.Gravity.At(place));
        _filter = FilterOf(settings);

        // The origin is at the feet, so turning it with the up keeps them where they are.
        using var capsule = CapsuleShape.Create(Math.Max((settings.Height / 2) - settings.Radius, 0.001f), settings.Radius);
        using var shape = RotatedTranslatedShape.Create(new float3(0, settings.Height / 2, 0), floatQuat.Identity, capsule);
        using var made = CharacterVirtualSettings.Create();
        made.SetShape(shape);
        made.SetUp(_up);
        made.SetMaxSlopeAngle(settings.MaxSlope);
        _body = CharacterVirtual.Create(made, scene.ToLocal(place), Axes.TurnTo(_up), scene.Jolt);
    }

    /// <summary>What it can do. All but its size may be changed at any time.</summary>
    /// <exception cref="ArgumentException">The height or the radius is another.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A setting is outside what makes sense.</exception>
    public CharacterSettings Settings
    {
        get => _settings;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Validate();
            if (value.Height != _settings.Height || value.Radius != _settings.Radius)
            {
                throw new ArgumentException("A Character keeps its size: remove it and add one of another size.", nameof(value));
            }

            if (value.CollidesWith != _settings.CollidesWith)
            {
                _filter.Dispose();
                _filter = FilterOf(value);
            }

            _body.SetMaxSlopeAngle(value.MaxSlope);
            _settings = value;
        }
    }

    /// <summary>What it wants to do from now on.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The direction isn't finite.</exception>
    public CharacterInput Input
    {
        get => _input;
        set
        {
            if (!double.IsFinite(value.Move.Length()))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value.Move, "The direction to move in must be finite; zero to stand still.");
            }

            _input = value;
            _jump = value.Jump ? JumpSteps : _jump;
        }
    }

    /// <summary>Where its feet are after the last step.</summary>
    public UniversePosition Position => new(_scene.Origin.Frame, Place);

    /// <summary>Where its feet are to be seen: between the last two steps, by the time since then
    /// (<see cref="PhysicsScene.Advance"/>).</summary>
    public UniversePosition ViewPosition => new(_scene.Origin.Frame, double3.Lerp(_before, Place, _scene.Blend));

    /// <summary>The unit way up where it stands, in the scene's frame.</summary>
    public double3 Up => Axes.ToDouble(_up);

    /// <summary>How fast it moves, in m/s in the scene's frame.</summary>
    public double3 Velocity => Axes.ToDouble(_velocity);

    /// <summary>What holds it up.</summary>
    public Footing Footing { get; private set; } = Footing.Air;

    /// <summary>The unit normal of the ground it stands or slides on; <see cref="Up"/> without any.</summary>
    public double3 GroundNormal { get; private set; } = new(0, 1, 0);

    /// <summary>How deep its feet are in liquid, in metres; 0 on dry ground.</summary>
    public double LiquidDepth { get; private set; }

    /// <summary>How fast it hit the ground, against the ground itself, in m/s, if it landed in the last
    /// <see cref="PhysicsScene.Advance"/> or <see cref="PhysicsScene.Step"/>; else 0.</summary>
    public double LandingSpeed { get; internal set; }

    // In the scene's frame.
    internal double3 Place { get; private set; }

    // Where it was when its ground was last looked after.
    internal double3 SurveyedAt { get; set; }

    /// <summary>Puts it elsewhere at once, standing still. It isn't seen on the way.</summary>
    /// <param name="position">Where its feet are to be.</param>
    /// <exception cref="ArgumentException">The position is in another frame than the scene.</exception>
    public void Teleport(in UniversePosition position)
    {
        Place = _before = _scene.PlaceOf(position);
        (_velocity, _wedged, _isFloating, _jump) = (default, 0, false, 0);
        (Footing, LiquidDepth) = (Footing.Air, 0);
        TurnUp(_scene.Gravity.At(Place));
        _body.SetUp(_up);
        _body.SetRotation(Axes.TurnTo(_up));
        Replace();
        _scene.Refresh(_body, _filter);
    }

    /// <summary>Puts it where it is seen from the scene's new origin.</summary>
    internal void Replace() => _body.SetPosition(_scene.ToLocal(Place));

    internal void Dispose()
    {
        _body.Dispose();
        _filter.Dispose();
    }

    [HotPath]
    internal void Step()
    {
        _before = Place;
        var liquid = LiquidSample.None;
        if (_scene.Ground is { } ground)
        {
            if (!ground.Carries(Place))
            {
                Footing = Footing.Waiting;
                return;
            }

            liquid = ground.LiquidAt(Place);
            LiquidDepth = liquid.DepthAt(Place.Length() - ground.Radius);
        }

        var pull = _scene.Gravity.At(Place);
        TurnUp(pull);
        _body.SetUp(_up);
        _body.SetRotation(Axes.TurnTo(_up));

        var floats = _settings.DepthToFloat;
        _isFloating = LiquidDepth > floats || (_isFloating && LiquidDepth > floats - 0.15);
        var way = _isFloating ? Way.Float
            : _wedged >= WedgedSteps || Footing == Footing.Ground ? Way.Walk
            : Footing == Footing.Steep ? Way.Slide
            : Way.Fall;
        if (way == Way.Walk && _jump > 0 && _settings.JumpHeight > 0)
        {
            _velocity = Axes.Across(_velocity, _up) + (_up * MathF.Sqrt(2 * EarthPull * _settings.JumpHeight));
            (way, _jump) = (Way.Fall, 0);
        }

        _jump = Math.Max(_jump - 1, 0);
        var asked = way switch
        {
            Way.Walk => Walk(),
            Way.Slide => Slide(Axes.ToFloat(pull)),
            Way.Float => Float(liquid),
            _ => Fall(Axes.ToFloat(pull)),
        };
        Move(asked, way);
    }

    private DefaultObjectLayerFilter FilterOf(CharacterSettings settings) =>
        _scene.ObjectLayers.Filter(_scene.ObjectLayers.Of(LayerMask.None, settings.CollidesWith));

    private void TurnUp(double3 pull)
    {
        var strength = pull.Length();
        _up = strength > 0 ? Axes.ToFloat(pull * (-1 / strength)) : _up;
    }

    // Which way it wants to go along the level, up to a length of 1.
    private float3 Wanted()
    {
        var wanted = Axes.Across(Axes.ToFloat(_input.Move), _up);
        var length = wanted.Length();
        return length > 1 ? wanted / length : wanted;
    }

    private float WalkingSpeed()
    {
        var speed = _input.Run ? _settings.RunSpeed : _settings.WalkSpeed;

        // From the ankles to half of what it floats in.
        var floats = _settings.DepthToFloat;
        var wading = float.IsFinite(floats) && floats > 0 ? Math.Clamp((((float)LiquidDepth / floats) - 0.1f) / 0.4f, 0, 1) : 0;
        return speed * (1 - (_settings.WadeSlowdown * wading));
    }

    // Along the ground's own slope, so uphill and downhill are as fast as level ground, and it doesn't leave the ground where that
    // bends away.
    private float3 Walk()
    {
        var normal = Footing == Footing.Ground ? Axes.ToFloat(GroundNormal) : _up;
        var wanted = Wanted();
        var along = wanted - (_up * (float3.Dot(wanted, normal) / Math.Max(float3.Dot(normal, _up), 0.02f)));
        var length = along.Length();
        var target = length > 0 ? along * (wanted.Length() * WalkingSpeed() / length) : default;
        _velocity = Axes.Toward(_velocity, target, _settings.Acceleration * StepSeconds);
        return _velocity - (normal * Press);
    }

    private float3 Slide(float3 pull)
    {
        var normal = Axes.ToFloat(GroundNormal);
        _velocity = Axes.Across(_velocity + (pull * StepSeconds), normal);
        _velocity = Axes.Toward(_velocity, default, _settings.SlideFriction * Math.Max(-float3.Dot(pull, normal), 0) * StepSeconds);
        return _velocity - (normal * Press);
    }

    // The mean of the velocity before and after the step, so a jump gets as high as it should at any rate of steps.
    private float3 Fall(float3 pull)
    {
        var wanted = Wanted();
        if (float3.Dot(wanted, wanted) > 0)
        {
            var level = Axes.Across(_velocity, _up);
            _velocity += Axes.Toward(level, wanted * WalkingSpeed(), _settings.Acceleration * _settings.AirControl * StepSeconds) - level;
        }

        var asked = _velocity + (pull * (StepSeconds / 2));
        _velocity += pull * StepSeconds;
        return asked;
    }

    // Rises or sinks to its depth, and swims against what the liquid itself does.
    private float3 Float(in LiquidSample liquid)
    {
        var target = (Wanted() * _settings.SwimSpeed) + (Axes.Across(Axes.ToFloat(liquid.Flow), _up) * _settings.Drift);
        var level = Axes.Toward(Axes.Across(_velocity, _up), target, _settings.Acceleration * StepSeconds / 2);
        var rising = float3.Dot(_velocity, _up);
        var wanted = Math.Clamp(((float)LiquidDepth - _settings.DepthToFloat) * 3, -1.5f, 1.5f);
        rising += (wanted - rising) * (1 - MathF.Exp(-6 * StepSeconds));
        _velocity = level + (_up * rising);
        return _velocity;
    }

    private void Move(float3 asked, Way way)
    {
        var start = _body.GetPosition();
        var down = _up * -(_settings.StepHeight + 0.1f);
        var holdsOn = way is Way.Walk or Way.Slide;
        var steps = new CharacterVirtual.ExtendedUpdateSettings
        {
            StickToFloorStepDown = holdsOn ? down : default,
            WalkStairsStepUp = _up * _settings.StepHeight,
            WalkStairsMinStepForward = 0.02f,
            WalkStairsStepForwardTest = 0.15f,
            WalkStairsCosAngleForwardContact = MathF.Cos(75 * MathF.PI / 180),
        };
        _body.SetLinearVelocity(asked);
        _scene.Move(_body, _filter, StepSeconds, in steps);
        if (holdsOn && !_body.IsSupported())
        {
            // Jolt only does this on the way down, but whoever comes over a hilltop still goes up a little.
            _scene.Stick(_body, _filter, down);
        }

        var end = _body.GetPosition();
        var place = _scene.Origin.Offset + Axes.ToDouble(end);
        if (_scene.Ground is { } ground && !ground.Carries(place))
        {
            // Not into where the ground isn't made: it stays at the edge.
            _body.SetPosition(start);
            _velocity = _up * float3.Dot(_velocity, _up);
            return;
        }

        Place = place;
        Settle((end - start) / StepSeconds, way);
    }

    // What it stands on now, and how fast it really is after what it met.
    private void Settle(float3 moved, Way way)
    {
        var state = _body.GetGroundState();
        var footing = state switch
        {
            CharacterBase.GroundState.OnGround => Footing.Ground,
            CharacterBase.GroundState.OnSteepGround => Footing.Steep,
            _ => Footing.Air,
        };
        var normal = footing == Footing.Air ? _up : _body.GetGroundNormal();
        GroundNormal = Axes.ToDouble(normal);

        // Whoever leaps is on the ground for one more step: that is no landing.
        var into = -float3.Dot(_velocity, normal);
        if (way == Way.Fall && footing != Footing.Air)
        {
            if (into > 0)
            {
                LandingSpeed = Math.Max(LandingSpeed, into);
                _velocity += normal * into;
            }
            else
            {
                footing = Footing.Air;
            }
        }

        // Stopped by something: it doesn't keep the speed it didn't get.
        var rising = float3.Dot(_velocity, _up);
        var level = Axes.Across(_velocity, _up);
        var movedLevel = Axes.Across(moved, _up);
        var movedUp = float3.Dot(moved, _up);
        var isStopped = movedLevel.LengthSquared() < level.LengthSquared() * 0.998f;
        level = isStopped ? movedLevel : level;
        if (footing != Footing.Air)
        {
            // Whoever leans on something steep has a normal between it and the level, and so meant to go up as well. No more
            // than they meant: a step taken at once would be many metres a second.
            rising = isStopped ? Math.Clamp(movedUp, -Math.Abs(rising), Math.Abs(rising)) : rising;
        }
        else
        {
            rising = rising > 0 ? Math.Min(rising, Math.Max(movedUp, 0)) : Math.Max(rising, movedUp - 0.5f);
        }

        _velocity = level + (_up * rising);
        _wedged = footing != Footing.Ground && way != Way.Float && moved.LengthSquared() < 0.05f * 0.05f ? _wedged + 1 : 0;
        Footing = _isFloating ? Footing.Liquid : footing;
    }

    // How a step goes.
    private enum Way
    {
        Walk,
        Slide,
        Fall,
        Float,
    }
}
