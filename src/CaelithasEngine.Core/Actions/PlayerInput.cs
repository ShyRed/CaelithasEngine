using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Core.Actions;

/// <summary>The Actions of one Local Player: their context stack of Action Maps, their Bindings, and the values read this Frame.</summary>
/// <remarks>
/// <para>
/// Once per Frame the Frame loop passes the Frame's <see cref="DeviceEvent"/>s to <see cref="Update"/>; game code then
/// reads <see cref="Pressed"/>, <see cref="Held"/>, <see cref="Released"/> and <c>Value</c>. Reading and updating
/// allocate nothing. Owned by the main thread.
/// </para>
/// <para>
/// The top Map of the context stack sees each input first and takes every input it binds away from the Maps below
/// (a stick counts as one input with its four directions). Its <see cref="ActionMap.Blocking"/> decides whether inputs it
/// doesn't bind reach them. When the stack or the Bindings change, an input held at that moment that now goes to
/// another Map reaches no Action until it is released, so the Escape that opened a menu doesn't also close it.
/// </para>
/// <para>
/// When the window loses focus every held input is released and every axis returns to 0; releases that arrive later
/// are ignored. Several Bindings on one Action: the largest value wins. In M1 one Local Player owns every device.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var input = new PlayerInput(OnFoot.Map, Menu.Map);
/// input.Push(OnFoot.Map);
///
/// input.Update(deviceEvents, frame.Time);              // the Frame loop, once per Frame
/// if (input.Pressed(OnFoot.Jump)) character.Jump();
/// character.Move(input.Value(OnFoot.Move));            // dead zones already applied
/// if (input.Pressed(OnFoot.Pause)) input.Push(Menu.Map);
/// </code>
/// </example>
public sealed partial class PlayerInput
{
    /// <summary>The most gamepads one <see cref="PlayerInput"/> reads, numbered from 0.</summary>
    public const int MaxPads = 8;

    /// <summary>The most Bindings an Action has per device family.</summary>
    public const int SlotsPerFamily = 4;

    private const int SlotsPerAction = SlotsPerFamily * 2;
    private const int MouseButtonSources = 128;
    private const int MouseMotionSource = MouseButtonSources + 5;
    private const int MouseWheelSource = MouseMotionSource + 1;
    private const int PadButtonSources = MouseWheelSource + 1;
    private const int StickSources = PadButtonSources + 15;
    private const int TriggerSources = StickSources + 2;
    private const int SourceCount = TriggerSources + 2;
    private const float PressPoint = 0.5f;

    private readonly ActionMap[] _maps;
    private readonly int[] _firstAction;
    private readonly InputAction[] _actions;
    private readonly ActionState[] _states;
    private readonly Binding[] _bindings;
    private readonly bool[] _bindingDown;
    private readonly int[] _stack;
    private readonly bool[] _live;
    private readonly short[] _owner = new short[SourceCount];
    private readonly short[] _previousOwner = new short[SourceCount];

    // Per input source and pad (keyboard and mouse use pad 0): value now, went down this Frame, ignored until released.
    private readonly float2[] _values = new float2[SourceCount * MaxPads];
    private readonly bool[] _wentDown = new bool[SourceCount * MaxPads];
    private readonly bool[] _suppressed = new bool[SourceCount * MaxPads];

    private int _stackCount;
    private bool _focusLost;

    /// <summary>Creates the Actions of one Local Player with every Action Map they can use.</summary>
    /// <param name="maps">The game's Maps. <see cref="TextEntry.Map"/> is always included. The stack starts empty.</param>
    /// <exception cref="ArgumentException">Two Maps share a name.</exception>
    public PlayerInput(params ReadOnlySpan<ActionMap> maps)
    {
        var all = new List<ActionMap>(maps.Length + 1);
        foreach (var map in maps)
        {
            ArgumentNullException.ThrowIfNull(map, nameof(maps));
            if (all.Contains(map))
            {
                continue;
            }

            foreach (var other in all)
            {
                if (other.Name == map.Name)
                {
                    throw new ArgumentException($"Two Action Maps are named '{map.Name}'. Settings store Maps by name, so give each its own.", nameof(maps));
                }
            }

            all.Add(map);
        }

        if (!all.Contains(TextEntry.Map))
        {
            all.Add(TextEntry.Map);
        }

        _maps = [.. all];
        _firstAction = new int[_maps.Length];
        var actions = new List<InputAction>();
        for (var m = 0; m < _maps.Length; m++)
        {
            _maps[m].Seal();
            _firstAction[m] = actions.Count;
            actions.AddRange(_maps[m].Actions);
        }

        _actions = [.. actions];
        _states = new ActionState[_actions.Length];
        _bindings = new Binding[_actions.Length * SlotsPerAction];
        _bindingDown = new bool[_bindings.Length];
        _stack = new int[_maps.Length];
        _live = new bool[_maps.Length];
        ResetBindings();
    }

    /// <summary>How long a held <see cref="ButtonAction.Repeats"/> Action waits before its first repeat. Default 0.4 s.</summary>
    public TimeSpan RepeatDelay { get; set; } = TimeSpan.FromSeconds(0.4);

    /// <summary>The time between repeats of a held <see cref="ButtonAction.Repeats"/> Action. Default 0.1 s.</summary>
    public TimeSpan RepeatInterval { get; set; } = TimeSpan.FromSeconds(0.1);

    /// <summary>Makes <paramref name="map"/> the top of the context stack.</summary>
    /// <exception cref="ArgumentException">This <see cref="PlayerInput"/> wasn't created with the Map.</exception>
    /// <exception cref="InvalidOperationException">The Map is already on the stack.</exception>
    public void Push(ActionMap map)
    {
        var index = MapIndex(map);
        if (StackPosition(index) >= 0)
        {
            throw new InvalidOperationException($"Action Map '{map.Name}' is already on the context stack. Pop it before pushing it again.");
        }

        _stack[_stackCount++] = index;
        Reroute(suppressAllHeld: false);
    }

    /// <summary>Takes <paramref name="map"/> off the context stack, wherever it is.</summary>
    /// <exception cref="ArgumentException">This <see cref="PlayerInput"/> wasn't created with the Map.</exception>
    /// <exception cref="InvalidOperationException">The Map is not on the stack.</exception>
    public void Pop(ActionMap map)
    {
        var position = StackPosition(MapIndex(map));
        if (position < 0)
        {
            throw new InvalidOperationException($"Action Map '{map.Name}' is not on the context stack.");
        }

        Array.Copy(_stack, position + 1, _stack, position, _stackCount - position - 1);
        _stackCount--;
        Reroute(suppressAllHeld: false);
    }

    /// <summary>Whether <paramref name="map"/>'s Actions can fire: it is on the stack and no Map above blocks everything.</summary>
    public bool IsLive(ActionMap map) => _live[MapIndex(map)] && ListenState != ListenState.Listening;

    /// <summary>Reads this Frame's device events and works out every Action's value. Call once per Frame.</summary>
    /// <param name="events">The Frame's events, in the order they happened.</param>
    /// <param name="now">The Frame's time, for repeats and listening; any steady clock.</param>
    [HotPath]
    public void Update(ReadOnlySpan<DeviceEvent> events, TimeSpan now)
    {
        Array.Clear(_wentDown);
        _values[MouseMotionSource * MaxPads] = default;
        _values[MouseWheelSource * MaxPads] = default;
        _focusLost = false;

        foreach (ref readonly var deviceEvent in events)
        {
            Apply(deviceEvent);
        }

        if (ListenState == ListenState.Listening)
        {
            FinishListening(now);
        }

        for (var m = 0; m < _maps.Length; m++)
        {
            var live = _live[m] && ListenState != ListenState.Listening;
            var end = m + 1 < _maps.Length ? _firstAction[m + 1] : _actions.Length;
            for (var a = _firstAction[m]; a < end; a++)
            {
                switch (_actions[a])
                {
                    case ButtonAction button:
                        UpdateButton(a, m, live, button.Repeats, now);
                        break;
                    case AxisAction:
                        _states[a].Value = new float2(live ? ReadAxis(a, m) : 0f, 0f);
                        break;
                    default:
                        _states[a].Value = live ? ReadAxis2D(a, m) : default;
                        break;
                }
            }
        }
    }

    /// <summary>Whether the Action went down this Frame, or repeated if it <see cref="ButtonAction.Repeats"/>.</summary>
    [HotPath]
    public bool Pressed(ButtonAction action) => State(action).Pressed;

    /// <summary>Whether the Action is down. With Toggle on, whether it is latched on.</summary>
    [HotPath]
    public bool Held(ButtonAction action) => State(action).Held;

    /// <summary>Whether the Action came up this Frame, including when its Map stopped being live or focus was lost.</summary>
    [HotPath]
    public bool Released(ButtonAction action) => State(action).Released;

    /// <summary>The Action's value after its axis chain, usually in -1..1; mouse motion is in pixels.</summary>
    [HotPath]
    public float Value(AxisAction action) => State(action).Value.X;

    /// <summary>The Action's value after its axis chain, length usually up to 1; mouse motion is in pixels.</summary>
    [HotPath]
    public float2 Value(Axis2DAction action) => State(action).Value;

    /// <summary>Turns Toggle on or off for <paramref name="action"/>: a press latches it held, the next press releases it.</summary>
    /// <remarks>An accessibility setting for held Actions such as Sprint or Aim. The latch also lets go on focus loss and when its Map stops being live.</remarks>
    public void SetToggle(ButtonAction action, bool toggle)
    {
        ref var state = ref State(action);
        state.Toggle = toggle;
        state.Latched = false;
    }

    /// <summary>Whether Toggle is on for <paramref name="action"/>.</summary>
    public bool IsToggle(ButtonAction action) => State(action).Toggle;

    private void Apply(in DeviceEvent deviceEvent)
    {
        switch (deviceEvent.Kind)
        {
            case DeviceEventKind.FocusLost:
                Array.Clear(_values);
                Array.Clear(_wentDown);
                Array.Clear(_suppressed);
                _focusLost = true;
                return;
            case DeviceEventKind.PadDisconnected:
                for (var source = PadButtonSources; source < SourceCount; source++)
                {
                    var slot = (source * MaxPads) + deviceEvent.Pad;
                    _values[slot] = default;
                    _wentDown[slot] = false;
                    _suppressed[slot] = false;
                }

                return;
            case DeviceEventKind.InputChanged when deviceEvent.Input.IsValid:
                break;
            default:
                // default(DeviceEvent), undefined kinds and codes come from a broken producer or replay: ignore them.
                return;
        }

        var input = deviceEvent.Input;
        var sourceIndex = Source(input);
        var index = (sourceIndex * MaxPads) + deviceEvent.Pad;
        var value = deviceEvent.Value;
        if (sourceIndex is MouseMotionSource or MouseWheelSource)
        {
            var total = _values[index];
            _values[index] = new float2(total.X + value.X, total.Y + value.Y);
            return;
        }

        var before = _values[index];
        _values[index] = value;
        var atRest = !AboveRest(sourceIndex, value);
        if (atRest)
        {
            _suppressed[index] = false;
        }

        if (sourceIndex < StickSources && !atRest && before.X == 0f)
        {
            _wentDown[index] = true;
        }

        if (ListenState == ListenState.Listening && !_suppressed[index])
        {
            Hear(input, sourceIndex, value, before);
        }
    }

    private void UpdateButton(int action, int map, bool live, bool repeats, TimeSpan now)
    {
        ref var state = ref _states[action];
        var wasDown = state.Down;
        var wasHeld = state.Held;
        var down = false;
        var tapped = false;
        var first = action * SlotsPerAction;
        for (var slot = first; slot < first + SlotsPerAction; slot++)
        {
            ref readonly var binding = ref _bindings[slot];
            if (!live || binding.IsEmpty)
            {
                _bindingDown[slot] = false;
                continue;
            }

            // Each Binding has its own hysteresis, so a stick resting between release and press points never keeps
            // up an Action that a key pressed.
            var value = MathF.Abs(Read1D(binding, map, ref tapped));
            var on = value >= (_bindingDown[slot] ? ReleasePoint(binding.First) : PressPoint);
            _bindingDown[slot] = on;
            down |= on;
        }

        var went = tapped || (down && !wasDown);
        state.Down = down;

        if (state.Toggle)
        {
            if (!live || _focusLost)
            {
                state.Latched = false;
            }
            else if (went)
            {
                state.Latched = !state.Latched;
            }

            state.Held = state.Latched;
            state.Pressed = state.Held && !wasHeld;
            state.Released = wasHeld && !state.Held;
            return;
        }

        // Against Held rather than Down, so turning Toggle off while latched still reports the release.
        state.Held = down;
        state.Pressed = went;
        state.Released = (wasHeld && !down) || (tapped && !down);
        if (!repeats)
        {
            return;
        }

        if (went)
        {
            state.NextRepeat = now + RepeatDelay;
        }
        else if (down && now >= state.NextRepeat)
        {
            state.Pressed = true;
            state.NextRepeat = now + RepeatInterval;
        }
    }

    private float ReadAxis(int action, int map)
    {
        var best = 0f;
        var tapped = false;
        foreach (ref readonly var binding in _bindings.AsSpan(action * SlotsPerAction, SlotsPerAction))
        {
            if (!binding.IsEmpty)
            {
                var value = Read1D(binding, map, ref tapped);
                best = MathF.Abs(value) > MathF.Abs(best) ? value : best;
            }
        }

        return best;
    }

    private float2 ReadAxis2D(int action, int map)
    {
        var best = default(float2);
        var bestLength = 0f;
        foreach (ref readonly var binding in _bindings.AsSpan(action * SlotsPerAction, SlotsPerAction))
        {
            if (binding.IsEmpty)
            {
                continue;
            }

            float2 raw;
            if (binding.Parts == 1)
            {
                raw = ReadSource(Source(binding.First), map, out _);
            }
            else
            {
                var tapped = false;
                raw = new float2(
                    ReadPart(binding.Fourth, map, ref tapped) - ReadPart(binding.Third, map, ref tapped),
                    ReadPart(binding.First, map, ref tapped) - ReadPart(binding.Second, map, ref tapped));
            }

            var value = binding.EffectiveChain.Apply(raw);
            var length = (value.X * value.X) + (value.Y * value.Y);
            if (length > bestLength)
            {
                best = value;
                bestLength = length;
            }
        }

        return best;
    }

    private float Read1D(in Binding binding, int map, ref bool tapped)
    {
        var raw = binding.Parts == 1
            ? ReadPart(binding.First, map, ref tapped)
            : ReadPart(binding.Second, map, ref tapped) - ReadPart(binding.First, map, ref tapped);
        return binding.EffectiveChain.Apply(raw);
    }

    // A 1D input's value from 0 at rest: a key, a button, a trigger or one direction of a stick.
    private float ReadPart(DeviceInput part, int map, ref bool tapped)
    {
        var value = ReadSource(Source(part), map, out var wentDown);
        tapped |= wentDown;
        if (part.Kind != DeviceInputKind.PadAxis || part.Code >= (byte)PadAxis.LeftTrigger)
        {
            return value.X;
        }

        return (part.Code & 3) switch
        {
            0 => MathF.Max(0f, value.Y),
            1 => MathF.Max(0f, -value.Y),
            2 => MathF.Max(0f, -value.X),
            _ => MathF.Max(0f, value.X),
        };
    }

    // The value of one input source for `map`: zero unless the map owns it. Of several pads, the one pushed furthest.
    private float2 ReadSource(int source, int map, out bool wentDown)
    {
        wentDown = false;
        if (_owner[source] != map)
        {
            return default;
        }

        var pads = source >= PadButtonSources ? MaxPads : 1;
        var best = default(float2);
        var bestLength = 0f;
        for (var pad = 0; pad < pads; pad++)
        {
            var index = (source * MaxPads) + pad;
            if (_suppressed[index])
            {
                continue;
            }

            wentDown |= _wentDown[index];
            var value = _values[index];
            var length = (value.X * value.X) + (value.Y * value.Y);
            if (length > bestLength)
            {
                best = value;
                bestLength = length;
            }
        }

        return best;
    }

    // Works out which Map owns each input source after the stack, the Bindings or listening changed, and holds back
    // inputs that are down and change owner until they are released.
    private void Reroute(bool suppressAllHeld)
    {
        Array.Copy(_owner, _previousOwner, SourceCount);
        Array.Fill(_owner, (short)-1);
        Array.Clear(_live);
        if (ListenState != ListenState.Listening)
        {
            var keysBlocked = false;
            for (var position = _stackCount - 1; position >= 0; position--)
            {
                var map = _stack[position];
                _live[map] = true;
                Claim(map, keysBlocked);
                if (_maps[map].Blocking == MapBlocking.All)
                {
                    break;
                }

                keysBlocked |= _maps[map].Blocking == MapBlocking.Keyboard;
            }
        }

        for (var source = 0; source < SourceCount; source++)
        {
            if (source is MouseMotionSource or MouseWheelSource || (!suppressAllHeld && _owner[source] == _previousOwner[source]))
            {
                continue;
            }

            for (var pad = 0; pad < MaxPads; pad++)
            {
                var index = (source * MaxPads) + pad;
                _suppressed[index] |= AboveRest(source, _values[index]);
            }
        }
    }

    private void Claim(int map, bool keysBlocked)
    {
        var end = map + 1 < _maps.Length ? _firstAction[map + 1] : _actions.Length;
        foreach (ref readonly var binding in _bindings.AsSpan(_firstAction[map] * SlotsPerAction, (end - _firstAction[map]) * SlotsPerAction))
        {
            for (var part = 0; part < binding.Parts; part++)
            {
                var source = Source(binding.Part(part));
                if (_owner[source] == -1 && !(keysBlocked && source < MouseButtonSources))
                {
                    _owner[source] = (short)map;
                }
            }
        }
    }

    private int MapIndex(ActionMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        for (var m = 0; m < _maps.Length; m++)
        {
            if (ReferenceEquals(_maps[m], map))
            {
                return m;
            }
        }

        throw new ArgumentException($"This PlayerInput doesn't know Action Map '{map.Name}'. Pass it to the PlayerInput constructor.", nameof(map));
    }

    private int StackPosition(int map)
    {
        for (var position = _stackCount - 1; position >= 0; position--)
        {
            if (_stack[position] == map)
            {
                return position;
            }
        }

        return -1;
    }

    private int ActionIndex(InputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var index = _firstAction[MapIndex(action.Map)] + action.Index;
        return index;
    }

    private ref ActionState State(InputAction action) => ref _states[ActionIndex(action)];

    private static int Source(DeviceInput input) => input.Kind switch
    {
        DeviceInputKind.Key => input.Code,
        DeviceInputKind.MouseButton => MouseButtonSources + input.Code,
        DeviceInputKind.MouseMotion => MouseMotionSource,
        DeviceInputKind.MouseWheel => MouseWheelSource,
        DeviceInputKind.PadButton => PadButtonSources + input.Code,
        DeviceInputKind.PadStick => StickSources + input.Code,
        _ => input.Code >= (byte)PadAxis.LeftTrigger
            ? TriggerSources + input.Code - (byte)PadAxis.LeftTrigger
            : StickSources + (input.Code >> 2),
    };

    // Inputs inside their default dead zone count as released.
    private static bool AboveRest(int source, float2 value) => source switch
    {
        >= TriggerSources => value.X > AxisChain.Trigger.DeadZone,
        >= StickSources => (value.X * value.X) + (value.Y * value.Y) > AxisChain.Stick.DeadZone * AxisChain.Stick.DeadZone,
        _ => value.X != 0f,
    };

    // Stick directions let go below 0.3 and triggers below 0.4, so a value near the press point doesn't flicker.
    private static float ReleasePoint(DeviceInput input) => input.Kind != DeviceInputKind.PadAxis
        ? PressPoint
        : input.Code >= (byte)PadAxis.LeftTrigger ? 0.4f : 0.3f;

    private struct ActionState
    {
        public float2 Value;
        public TimeSpan NextRepeat;
        public bool Down;
        public bool Held;
        public bool Pressed;
        public bool Released;
        public bool Toggle;
        public bool Latched;
    }
}
