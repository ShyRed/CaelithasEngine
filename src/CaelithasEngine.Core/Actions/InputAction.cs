namespace CaelithasEngine.Core.Actions;

/// <summary>An Action: something a player can do, declared once in an <see cref="ActionMap"/> with its default Bindings.</summary>
/// <remarks>
/// The kinds are <see cref="ButtonAction"/>, <see cref="AxisAction"/> and <see cref="Axis2DAction"/>. The type is not
/// called <c>Action</c> because <see cref="System.Action"/> has that name. Read values through <see cref="PlayerInput"/>.
/// </remarks>
public abstract class InputAction
{
    private readonly Binding[] _defaults;

    private protected InputAction(ActionMap map, string name, ReadOnlySpan<Binding> defaults)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Contains('/', StringComparison.Ordinal))
        {
            throw new ArgumentException($"Action names are stored in settings as Map/Action, so '{name}' can't contain '/'.", nameof(name));
        }

        Map = map;
        Name = name;
        _defaults = new Binding[PlayerInput.SlotsPerFamily * 2];
        Span<int> used = [0, 0];
        foreach (var binding in defaults)
        {
            CheckBinding(binding, nameof(defaults));
            if (binding.IsEmpty)
            {
                continue;
            }

            var family = (int)binding.Family;
            if (used[family] == PlayerInput.SlotsPerFamily)
            {
                throw new ArgumentException(
                    $"Action '{name}' has more than {PlayerInput.SlotsPerFamily} default Bindings for {binding.Family}.", nameof(defaults));
            }

            _defaults[(family * PlayerInput.SlotsPerFamily) + used[family]++] = binding;
        }

        Index = map.Add(this);
    }

    /// <summary>The Action's name, unique in its Map. Settings store it, so renaming it drops players' rebinds.</summary>
    public string Name { get; }

    /// <summary>The Action Map that holds this Action.</summary>
    public ActionMap Map { get; }

    internal int Index { get; }

    internal ReadOnlySpan<Binding> Defaults => _defaults;

    /// <summary>The Action's name as stored in settings: <c>Map/Action</c>.</summary>
    public override string ToString() => Map.Name + "/" + Name;

    /// <summary>Throws when <paramref name="binding"/> can't feed this kind of Action.</summary>
    internal void CheckBinding(Binding binding, string parameterName)
    {
        if (binding.IsEmpty)
        {
            return;
        }

        binding.Chain?.Validate(parameterName);
        if (!Accepts(binding))
        {
            throw new ArgumentException($"{GetType().Name} '{Name}' can't take the Binding {binding}. {Accepted}", parameterName);
        }
    }

    private protected abstract string Accepted { get; }

    private protected abstract bool Accepts(Binding binding);
}

/// <summary>An Action that is pressed or not, such as Jump. Read it with <see cref="PlayerInput.Pressed"/> and <see cref="PlayerInput.Held"/>.</summary>
/// <remarks>
/// A stick direction or trigger presses it at 0.5 after its axis chain, and releases it below 0.3 (sticks) or 0.4
/// (triggers), so a value near the line doesn't flicker. Each Binding keeps its own state: the Action is held while any is down.
/// </remarks>
/// <example>
/// <code>
/// public static readonly ButtonAction Jump = new(Map, "Jump", Key.Space, PadButton.South);
/// public static readonly ButtonAction Up = new(Map, "Up", Key.Up, PadButton.DPadUp, PadAxis.LeftStickUp) { Repeats = true };
/// </code>
/// </example>
public sealed class ButtonAction : InputAction
{
    /// <summary>Declares a button Action in <paramref name="map"/>.</summary>
    /// <param name="map">The Action Map that holds it.</param>
    /// <param name="name">Unique in the map; settings store it.</param>
    /// <param name="defaults">Default Bindings: single 1D inputs, up to four per device family.</param>
    public ButtonAction(ActionMap map, string name, params ReadOnlySpan<Binding> defaults)
        : base(map, name, defaults)
    {
    }

    /// <summary>Whether holding it reports <see cref="PlayerInput.Pressed"/> again after a delay, at a steady rate, like menu navigation.</summary>
    public bool Repeats { get; init; }

    private protected override string Accepted => "A button takes one key, button, stick direction or trigger.";

    private protected override bool Accepts(Binding binding) => binding.Parts == 1 && !binding.First.Is2D;
}

/// <summary>An Action with a signed value, such as Throttle. Read it with <see cref="PlayerInput.Value(AxisAction)"/>.</summary>
/// <example>
/// <code>
/// public static readonly AxisAction Zoom = new(Map, "Zoom", Binding.Composite(Key.Minus, Key.Equal), Binding.Composite(PadAxis.LeftTrigger, PadAxis.RightTrigger));
/// </code>
/// </example>
public sealed class AxisAction : InputAction
{
    /// <summary>Declares a 1D axis Action in <paramref name="map"/>.</summary>
    /// <param name="map">The Action Map that holds it.</param>
    /// <param name="name">Unique in the map; settings store it.</param>
    /// <param name="defaults">Default Bindings: a 1D input or a pair, up to four per device family.</param>
    public AxisAction(ActionMap map, string name, params ReadOnlySpan<Binding> defaults)
        : base(map, name, defaults)
    {
    }

    private protected override string Accepted => "A 1D axis takes one key, button, stick direction or trigger, or a pair from Binding.Composite.";

    private protected override bool Accepts(Binding binding) => binding.Parts == 2 || (binding.Parts == 1 && !binding.First.Is2D);
}

/// <summary>An Action with a 2D value, such as Move or Look. Read it with <see cref="PlayerInput.Value(Axis2DAction)"/>.</summary>
/// <example>
/// <code>
/// public static readonly Axis2DAction Move = new(Map, "Move", Binding.Wasd, DeviceInput.LeftStick);
/// </code>
/// </example>
public sealed class Axis2DAction : InputAction
{
    /// <summary>Declares a 2D axis Action in <paramref name="map"/>.</summary>
    /// <param name="map">The Action Map that holds it.</param>
    /// <param name="name">Unique in the map; settings store it.</param>
    /// <param name="defaults">Default Bindings: a stick, mouse motion, the wheel or four 1D inputs, up to four per device family.</param>
    public Axis2DAction(ActionMap map, string name, params ReadOnlySpan<Binding> defaults)
        : base(map, name, defaults)
    {
    }

    private protected override string Accepted => "A 2D axis takes a stick, mouse motion, the wheel, or four inputs from Binding.Composite.";

    private protected override bool Accepts(Binding binding) => binding.Parts == 4 || (binding.Parts == 1 && binding.First.Is2D);
}
