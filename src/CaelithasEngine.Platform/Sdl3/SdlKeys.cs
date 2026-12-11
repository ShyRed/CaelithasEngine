using Brutal.SdlApi;
using CaelithasEngine.Core.Actions;

namespace CaelithasEngine.Platform.Sdl3;

// SDL3 scancodes (USB HID usage ids, physical positions) to Key (W3C code names) and back.
internal static class SdlKeys
{
    private static readonly Key[] s_toKey = new Key[(int)SdlScancode.Rgui + 1];
    private static readonly SdlScancode[] s_toScancode = new SdlScancode[128];

    static SdlKeys()
    {
        for (var i = 0; i < 26; i++)
        {
            Map((Key)((int)Key.A + i), SdlScancode.A + (uint)i);
        }

        Map(Key.Digit0, SdlScancode.N0);
        for (var i = 0; i < 9; i++)
        {
            Map((Key)((int)Key.Digit1 + i), SdlScancode.N1 + (uint)i);
        }

        for (var i = 0; i < 12; i++)
        {
            Map((Key)((int)Key.F1 + i), SdlScancode.F1 + (uint)i);
            Map((Key)((int)Key.F13 + i), SdlScancode.F13 + (uint)i);
        }

        Map(Key.Numpad0, SdlScancode.Kp0);
        for (var i = 0; i < 9; i++)
        {
            Map((Key)((int)Key.Numpad1 + i), SdlScancode.Kp1 + (uint)i);
        }

        Map(Key.Escape, SdlScancode.Escape);
        Map(Key.Enter, SdlScancode.Return);
        Map(Key.Tab, SdlScancode.Tab);
        Map(Key.Backspace, SdlScancode.Backspace);
        Map(Key.Space, SdlScancode.Space);
        Map(Key.Insert, SdlScancode.Insert);
        Map(Key.Delete, SdlScancode.Delete);
        Map(Key.Home, SdlScancode.Home);
        Map(Key.End, SdlScancode.End);
        Map(Key.PageUp, SdlScancode.Pageup);
        Map(Key.PageDown, SdlScancode.Pagedown);
        Map(Key.Up, SdlScancode.Up);
        Map(Key.Down, SdlScancode.Down);
        Map(Key.Left, SdlScancode.Left);
        Map(Key.Right, SdlScancode.Right);
        Map(Key.CapsLock, SdlScancode.Capslock);
        Map(Key.ScrollLock, SdlScancode.Scrolllock);
        Map(Key.NumLock, SdlScancode.Numlockclear);
        Map(Key.PrintScreen, SdlScancode.Printscreen);
        Map(Key.Pause, SdlScancode.Pause);
        Map(Key.ContextMenu, SdlScancode.Application);
        Map(Key.Backquote, SdlScancode.Grave);
        Map(Key.Minus, SdlScancode.Minus);
        Map(Key.Equal, SdlScancode.Equals);
        Map(Key.BracketLeft, SdlScancode.Leftbracket);
        Map(Key.BracketRight, SdlScancode.Rightbracket);
        Map(Key.Backslash, SdlScancode.Backslash);
        Map(Key.Semicolon, SdlScancode.Semicolon);
        Map(Key.Quote, SdlScancode.Apostrophe);
        Map(Key.Comma, SdlScancode.Comma);
        Map(Key.Period, SdlScancode.Period);
        Map(Key.Slash, SdlScancode.Slash);
        Map(Key.IntlBackslash, SdlScancode.Nonusbackslash);
        Map(Key.NumpadDecimal, SdlScancode.KpPeriod);
        Map(Key.NumpadDivide, SdlScancode.KpDivide);
        Map(Key.NumpadMultiply, SdlScancode.KpMultiply);
        Map(Key.NumpadSubtract, SdlScancode.KpMinus);
        Map(Key.NumpadAdd, SdlScancode.KpPlus);
        Map(Key.NumpadEnter, SdlScancode.KpEnter);
        Map(Key.NumpadEqual, SdlScancode.KpEquals);
        Map(Key.ShiftLeft, SdlScancode.Lshift);
        Map(Key.ControlLeft, SdlScancode.Lctrl);
        Map(Key.AltLeft, SdlScancode.Lalt);
        Map(Key.MetaLeft, SdlScancode.Lgui);
        Map(Key.ShiftRight, SdlScancode.Rshift);
        Map(Key.ControlRight, SdlScancode.Rctrl);
        Map(Key.AltRight, SdlScancode.Ralt);
        Map(Key.MetaRight, SdlScancode.Rgui);

        // ISO keyboards report the key left of Enter as "non-US hash"; it is Backslash's position (W3C).
        s_toKey[(int)SdlScancode.Nonushash] = Key.Backslash;
    }

    // The Key at a scancode, or Key.None for scancodes the engine doesn't bind (media keys, system keys).
    public static Key ToKey(SdlScancode scancode) => (uint)scancode < (uint)s_toKey.Length ? s_toKey[(int)scancode] : Key.None;

    public static SdlScancode ToScancode(Key key) => (uint)key < (uint)s_toScancode.Length ? s_toScancode[(int)key] : SdlScancode.Unknown;

    private static void Map(Key key, SdlScancode scancode)
    {
        s_toKey[(int)scancode] = key;
        s_toScancode[(int)key] = scancode;
    }
}
