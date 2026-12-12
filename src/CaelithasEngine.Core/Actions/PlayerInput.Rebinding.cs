using Brutal.Numerics;

namespace CaelithasEngine.Core.Actions;

/// <summary>Where <see cref="PlayerInput.Listen"/> stands.</summary>
public enum ListenState : byte
{
    /// <summary>Not listening.</summary>
    Idle,

    /// <summary>Waiting for an input; Actions read nothing meanwhile.</summary>
    Listening,

    /// <summary>An input was heard: see <see cref="PlayerInput.Heard"/>.</summary>
    Heard,

    /// <summary>Escape or Start was pressed, or <see cref="PlayerInput.StopListening"/> was called.</summary>
    Cancelled,

    /// <summary>Nothing was heard in time.</summary>
    TimedOut,
}

/// <summary>One Binding place of an Action: its device family and slot, 0 to <see cref="PlayerInput.SlotsPerFamily"/> - 1.</summary>
/// <param name="Action">The Action.</param>
/// <param name="Family">The device family.</param>
/// <param name="Slot">The slot within the family; slot 0 is the primary Binding.</param>
public readonly record struct BindingSlot(InputAction Action, DeviceFamily Family, int Slot);

/// <content>Rebinding: listening for the next input, conflicts, and saving what differs from the defaults.</content>
public sealed partial class PlayerInput
{
    private DeviceFamily _listenFamily;
    private TimeSpan _listenTimeout;
    private TimeSpan? _listenStart;
    private bool _cancelHeard;
    private float _heardMagnitude;

    /// <summary>Where listening stands.</summary>
    public ListenState ListenState { get; private set; }

    /// <summary>The input heard when <see cref="ListenState"/> is <see cref="ListenState.Heard"/>.</summary>
    public DeviceInput Heard { get; private set; }

    /// <summary>The Binding of <paramref name="slot"/>; <see cref="Binding.None"/> when it is unbound.</summary>
    public Binding BindingAt(BindingSlot slot) => _bindings[SlotIndex(slot)];

    /// <summary>Binds <paramref name="slot"/> to <paramref name="binding"/>, or unbinds it with <see cref="Binding.None"/>.</summary>
    /// <remarks>Check <see cref="FindConflict"/> first and offer a swap; this method doesn't. Reserved inputs are only kept out of <see cref="Listen"/>.</remarks>
    /// <exception cref="ArgumentException">The Binding is of another device family, or doesn't fit the Action's kind.</exception>
    public void Rebind(BindingSlot slot, Binding binding)
    {
        var index = SlotIndex(slot);
        if (!binding.IsEmpty && binding.Family != slot.Family)
        {
            throw new ArgumentException($"The Binding {binding} is for {binding.Family}, not {slot.Family}.", nameof(binding));
        }

        slot.Action.CheckBinding(binding, nameof(binding));
        _bindings[index] = binding;
        _bindingDown[index] = false;
        Reroute(suppressAllHeld: false);
    }

    /// <summary>Finds another slot in the same Action Map whose Binding shares an input with <paramref name="binding"/>.</summary>
    /// <remarks>Maps on top of each other take inputs from the Maps below, so only one Map is checked.</remarks>
    /// <returns>The first such slot, or <see langword="null"/>.</returns>
    public BindingSlot? FindConflict(BindingSlot slot, Binding binding)
    {
        var own = SlotIndex(slot);
        var map = MapIndex(slot.Action.Map);
        var end = map + 1 < _maps.Length ? _firstAction[map + 1] : _actions.Length;
        for (var action = _firstAction[map]; action < end; action++)
        {
            for (var family = 0; family < 2; family++)
            {
                for (var place = 0; place < SlotsPerFamily; place++)
                {
                    var index = (action * SlotsPerAction) + (family * SlotsPerFamily) + place;
                    if (index != own && _bindings[index].Overlaps(binding))
                    {
                        return new BindingSlot(_actions[action], (DeviceFamily)family, place);
                    }
                }
            }
        }

        return null;
    }

    /// <summary>Puts every Binding back to the defaults declared with the Actions.</summary>
    public void ResetBindings()
    {
        for (var action = 0; action < _actions.Length; action++)
        {
            _actions[action].Defaults.CopyTo(_bindings.AsSpan(action * SlotsPerAction, SlotsPerAction));
        }

        Reroute(suppressAllHeld: false);
    }

    /// <summary>Starts listening for the next input of <paramref name="family"/>, for a rebinding screen. Actions read nothing meanwhile.</summary>
    /// <remarks>
    /// Inputs already held, such as the button that opened the prompt, are ignored until released. A stick counts once
    /// pushed past 0.5, as its direction. Of inputs in the same Frame the largest wins. Escape and Start cancel, the
    /// Windows or Command keys and the pad's logo button are never heard, and mouse motion and the wheel are ignored.
    /// The heard input doesn't fire an Action until released. Read the outcome from <see cref="ListenState"/>.
    /// </remarks>
    /// <param name="family">The device family of the slot being bound.</param>
    /// <param name="timeout">Gives up after this long; default 10 s.</param>
    public void Listen(DeviceFamily family, TimeSpan? timeout = null)
    {
        if (!Enum.IsDefined(family))
        {
            throw new ArgumentOutOfRangeException(nameof(family), family, "Use a DeviceFamily value.");
        }

        _listenFamily = family;
        _listenTimeout = timeout ?? TimeSpan.FromSeconds(10);
        _listenStart = null;
        _cancelHeard = false;
        _heardMagnitude = 0f;
        Heard = default;
        ListenState = ListenState.Listening;
        Reroute(suppressAllHeld: true);
    }

    /// <summary>Stops listening, as a Cancel button would, or clears a finished outcome back to <see cref="ListenState.Idle"/>.</summary>
    public void StopListening()
    {
        if (ListenState == ListenState.Listening)
        {
            EndListening(ListenState.Cancelled);
        }

        ListenState = ListenState.Idle;
    }

    /// <summary>The Bindings and Toggles that differ from the defaults, to save with <c>AppSettings</c>.</summary>
    /// <example>
    /// <code>
    /// var section = game.Settings.Section(ActionsJson.Default.ActionSettings);
    /// input.ApplySettings(section.Value);    // at start
    /// section.Value = input.ToSettings();    // after the player rebinds
    /// game.Settings.Save();
    /// </code>
    /// </example>
    public ActionSettings ToSettings()
    {
        var bindings = new List<BindingOverride>();
        var toggles = new List<string>();
        for (var action = 0; action < _actions.Length; action++)
        {
            var defaults = _actions[action].Defaults;
            for (var place = 0; place < SlotsPerAction; place++)
            {
                var binding = _bindings[(action * SlotsPerAction) + place];
                if (binding != defaults[place])
                {
                    bindings.Add(new BindingOverride
                    {
                        Action = _actions[action].ToString(),
                        Family = (DeviceFamily)(place / SlotsPerFamily),
                        Slot = place % SlotsPerFamily,
                        Binding = binding.ToString(),
                        Chain = binding.Chain,
                    });
                }
            }

            if (_states[action].Toggle)
            {
                toggles.Add(_actions[action].ToString());
            }
        }

        return new ActionSettings { Bindings = bindings, Toggles = toggles };
    }

    /// <summary>Starts from the defaults and applies saved <paramref name="settings"/>.</summary>
    /// <remarks>
    /// Entries for Actions or slots that no longer exist, and Bindings that no longer fit, are dropped silently, so a
    /// game can rename or remove Actions. Settings from a newer <see cref="ActionSettings.Version"/> are ignored.
    /// </remarks>
    public void ApplySettings(ActionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        for (var action = 0; action < _actions.Length; action++)
        {
            _actions[action].Defaults.CopyTo(_bindings.AsSpan(action * SlotsPerAction, SlotsPerAction));
            _states[action].Toggle = false;
            _states[action].Latched = false;
        }

        if (settings.Version <= ActionSettings.CurrentVersion)
        {
            // A hand-edited file can hold null lists: drop them like any other entry that doesn't fit.
            foreach (var entry in settings.Bindings ?? [])
            {
                if (entry is not null && FindAction(entry.Action) is { } action && TryBinding(action, entry, out var binding))
                {
                    _bindings[(_firstAction[MapIndex(action.Map)] + action.Index) * SlotsPerAction + ((int)entry.Family * SlotsPerFamily) + entry.Slot] = binding;
                }
            }

            foreach (var name in settings.Toggles ?? [])
            {
                if (FindAction(name) is ButtonAction button)
                {
                    State(button).Toggle = true;
                }
            }
        }

        Reroute(suppressAllHeld: false);
    }

    private static bool TryBinding(InputAction action, BindingOverride entry, out Binding binding)
    {
        binding = default;
        if (!Enum.IsDefined(entry.Family) || entry.Slot is < 0 or >= SlotsPerFamily || !Binding.TryParse(entry.Binding, out binding))
        {
            return false;
        }

        binding = binding with { Chain = binding.IsEmpty ? null : entry.Chain };
        try
        {
            action.CheckBinding(binding, nameof(entry));
        }
        catch (ArgumentException)
        {
            return false;
        }

        return binding.IsEmpty || binding.Family == entry.Family;
    }

    // Settings always name an Action with its Map.
    private InputAction? FindAction(string? name) => name is not null && name.Contains('/', StringComparison.Ordinal) ? FindAction(name.AsSpan()) : null;

    /// <summary>The Action named <paramref name="name"/>, as <c>Map/Action</c> or as the Action's name alone; null when there is none.</summary>
    /// <remarks>A name alone gives the first match, in the order the Maps were given. Prompts find their Actions this way.</remarks>
    /// <example>
    /// <code>
    /// var interact = input.FindAction("Interact") ?? input.FindAction("Gameplay/Interact");
    /// </code>
    /// </example>
    public InputAction? FindAction(ReadOnlySpan<char> name)
    {
        var slash = name.IndexOf('/');
        foreach (var action in _actions)
        {
            if (slash < 0
                ? name.SequenceEqual(action.Name)
                : name[..slash].SequenceEqual(action.Map.Name) && name[(slash + 1)..].SequenceEqual(action.Name))
            {
                return action;
            }
        }

        return null;
    }

    private int SlotIndex(BindingSlot slot)
    {
        var action = ActionIndex(slot.Action);
        // Not Enum.IsDefined: BindingAt runs every Frame for Glyphs, and the runtime rebuilds an enum's value table
        // after a full collection, which allocates.
        if (slot.Family is not (DeviceFamily.KeyboardMouse or DeviceFamily.Gamepad))
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot.Family, "Use a DeviceFamily value.");
        }

        if (slot.Slot is < 0 or >= SlotsPerFamily)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot.Slot, $"Slots run from 0 to {SlotsPerFamily - 1}.");
        }

        return (action * SlotsPerAction) + ((int)slot.Family * SlotsPerFamily) + slot.Slot;
    }

    // Called for each input that changed while listening and wasn't held when listening started.
    private void Hear(DeviceInput input, int source, float2 value, float2 before)
    {
        if ((input.Kind == DeviceInputKind.Key && input.Code == (byte)Key.Escape)
            || (input.Kind == DeviceInputKind.PadButton && input.Code == (byte)PadButton.Start))
        {
            _cancelHeard |= value.X != 0f;
            return;
        }

        if (input.Family != _listenFamily
            || (input.Kind == DeviceInputKind.Key && input.Code is (byte)Key.MetaLeft or (byte)Key.MetaRight)
            || (input.Kind == DeviceInputKind.PadButton && input.Code == (byte)PadButton.Guide))
        {
            return;
        }

        DeviceInput heard;
        float magnitude;
        if (input.Kind == DeviceInputKind.PadStick)
        {
            var stick = (byte)(input.Code * 4);
            (heard, magnitude) = MathF.Abs(value.Y) >= MathF.Abs(value.X)
                ? ((DeviceInput)(PadAxis)(stick + (value.Y >= 0f ? 0 : 1)), MathF.Abs(value.Y))
                : ((DeviceInput)(PadAxis)(stick + (value.X < 0f ? 2 : 3)), MathF.Abs(value.X));
        }
        else
        {
            heard = input;
            magnitude = source < StickSources && before.X != 0f ? 0f : value.X;
        }

        if (magnitude >= PressPoint && magnitude > _heardMagnitude)
        {
            Heard = heard;
            _heardMagnitude = magnitude;
        }
    }

    private void FinishListening(TimeSpan now)
    {
        _listenStart ??= now;
        if (_cancelHeard)
        {
            EndListening(ListenState.Cancelled);
        }
        else if (_heardMagnitude > 0f)
        {
            EndListening(ListenState.Heard);
        }
        else if (now - _listenStart.Value >= _listenTimeout)
        {
            EndListening(ListenState.TimedOut);
        }
    }

    private void EndListening(ListenState outcome)
    {
        ListenState = outcome;
        Array.Clear(_wentDown);
        Reroute(suppressAllHeld: true);
    }
}
