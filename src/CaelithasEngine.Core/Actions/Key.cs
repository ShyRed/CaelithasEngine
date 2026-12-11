namespace CaelithasEngine.Core.Actions;

/// <summary>A physical key, named by its position on a US keyboard whatever the player's layout.</summary>
/// <remarks>
/// Bindings store these positions, so WASD stays under the left hand on AZERTY. The names follow the W3C
/// <c>KeyboardEvent.code</c> values. <c>Platform</c> gives the label for the player's layout. Values are below 128.
/// </remarks>
public enum Key : byte
{
    /// <summary>No key.</summary>
    None,
#pragma warning disable CS1591 // The names are the documentation: one per physical key.
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    Digit0, Digit1, Digit2, Digit3, Digit4, Digit5, Digit6, Digit7, Digit8, Digit9,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12, F13, F14, F15, F16, F17, F18, F19, F20, F21, F22, F23, F24,
    Escape, Enter, Tab, Backspace, Space, Insert, Delete, Home, End, PageUp, PageDown,
    Up, Down, Left, Right,
    CapsLock, ScrollLock, NumLock, PrintScreen, Pause, ContextMenu,
    Backquote, Minus, Equal, BracketLeft, BracketRight, Backslash, Semicolon, Quote, Comma, Period, Slash,
    IntlBackslash,
    Numpad0, Numpad1, Numpad2, Numpad3, Numpad4, Numpad5, Numpad6, Numpad7, Numpad8, Numpad9,
    NumpadDecimal, NumpadDivide, NumpadMultiply, NumpadSubtract, NumpadAdd, NumpadEnter, NumpadEqual,
    ShiftLeft, ControlLeft, AltLeft, MetaLeft, ShiftRight, ControlRight, AltRight, MetaRight,
#pragma warning restore CS1591
}
