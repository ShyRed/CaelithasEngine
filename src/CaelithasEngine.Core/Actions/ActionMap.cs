using System.Collections.ObjectModel;

namespace CaelithasEngine.Core.Actions;

/// <summary>What an Action Map does with inputs it doesn't bind, for the Maps below it on the context stack.</summary>
public enum MapBlocking : byte
{
    /// <summary>Inputs it doesn't bind reach the Maps below, as for a vehicle over on-foot controls.</summary>
    None,

    /// <summary>No key reaches the Maps below; other unbound inputs do. <see cref="TextEntry"/> uses it.</summary>
    Keyboard,

    /// <summary>Nothing reaches the Maps below, as for a menu over gameplay.</summary>
    All,
}

/// <summary>The set of Actions that are live in one context, such as on foot, in a Vehicle or in a menu.</summary>
/// <remarks>
/// <para>
/// Declare a Map and its Actions once, as static fields in textual order. A <see cref="PlayerInput"/> that knows the
/// Map makes it live with <see cref="PlayerInput.Push"/>. On the context stack the top Map sees each input first and
/// takes every input it binds away from the Maps below; <see cref="Blocking"/> says what happens to the rest.
/// </para>
/// <para>A Map's Actions are fixed once a <see cref="PlayerInput"/> uses it.</para>
/// </remarks>
/// <example>
/// <code>
/// public static class Menu
/// {
///     public static readonly ActionMap Map = new("Menu", MapBlocking.All);
///     public static readonly ButtonAction Confirm = new(Map, "Confirm", Key.Enter, PadButton.South);
///     public static readonly ButtonAction Back = new(Map, "Back", Key.Escape, PadButton.East);
/// }
/// </code>
/// </example>
public sealed class ActionMap
{
    private readonly List<InputAction> _actions = [];
    private readonly ReadOnlyCollection<InputAction> _view;
    private bool _sealed;

    /// <summary>Declares an Action Map.</summary>
    /// <param name="name">Unique among the Maps of a <see cref="PlayerInput"/>; settings store it.</param>
    /// <param name="blocking">What reaches the Maps below it.</param>
    public ActionMap(string name, MapBlocking blocking = MapBlocking.None)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Contains('/', StringComparison.Ordinal))
        {
            throw new ArgumentException($"Map names are stored in settings as Map/Action, so '{name}' can't contain '/'.", nameof(name));
        }

        if (!Enum.IsDefined(blocking))
        {
            throw new ArgumentOutOfRangeException(nameof(blocking), blocking, "Use a MapBlocking value.");
        }

        Name = name;
        Blocking = blocking;
        _view = _actions.AsReadOnly();
    }

    /// <summary>The Map's name.</summary>
    public string Name { get; }

    /// <summary>What reaches the Maps below it on the context stack.</summary>
    public MapBlocking Blocking { get; }

    /// <summary>The Map's Actions in the order they were declared.</summary>
    public IReadOnlyList<InputAction> Actions => _view;

    /// <inheritdoc/>
    public override string ToString() => Name;

    internal int Add(InputAction action)
    {
        if (_sealed)
        {
            throw new InvalidOperationException(
                $"Action Map '{Name}' is already in use by a PlayerInput, so '{action.Name}' can't join it. Declare every Action before creating a PlayerInput.");
        }

        foreach (var existing in _actions)
        {
            if (existing.Name == action.Name)
            {
                throw new ArgumentException($"Action Map '{Name}' already has an Action named '{action.Name}'.", nameof(action));
            }
        }

        _actions.Add(action);
        return _actions.Count - 1;
    }

    internal void Seal() => _sealed = true;
}

/// <summary>The Action Map a focused text field pushes, so typed keys never fire Actions in the Maps below.</summary>
/// <remarks>
/// Its <see cref="MapBlocking.Keyboard"/> blocking stops every key; the mouse and gamepads still reach the Maps below.
/// Typed text comes from <c>Platform</c>'s text stream, never from Actions. Every <see cref="PlayerInput"/> knows this Map.
/// </remarks>
/// <example>
/// <code>
/// input.Push(TextEntry.Map);   // when the text field takes focus
/// if (input.Pressed(TextEntry.Submit)) { /* … */ }
/// input.Pop(TextEntry.Map);    // when it loses focus
/// </code>
/// </example>
public static class TextEntry
{
    /// <summary>The Map.</summary>
    public static readonly ActionMap Map = new("TextEntry", MapBlocking.Keyboard);

    /// <summary>Finishes the text: Enter.</summary>
    public static readonly ButtonAction Submit = new(Map, "Submit", Key.Enter, Key.NumpadEnter);

    /// <summary>Abandons the text: Escape.</summary>
    public static readonly ButtonAction Cancel = new(Map, "Cancel", Key.Escape);
}
