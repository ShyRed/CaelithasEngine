using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.SdlApi;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Platform.Sdl3;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Platform.Tests;

// Gpu: opens a real SDL3 window, so it needs a display (Xvfb in the nightly job) and a Vulkan loader. Devices are
// injected as SDL events and SDL virtual gamepads with real vendor and product ids, so the adapter's translation runs.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class SdlPlatformContractTests : PlatformContract
{
    protected override IPlatformDriver Start() => new SdlDriver();

    private sealed unsafe class SdlDriver : IPlatformDriver
    {
        private readonly SdlPlatform _platform = Create();
        private readonly uint _windowId;
        private readonly List<(uint Id, SdlJoystick Joystick)> _pads = [];
        private readonly Dictionary<string, nint> _texts = [];
        private float2 _mouse;

        public SdlDriver()
        {
            Window = _platform.CreateWindow(new WindowOptions { IsHidden = true });
            _windowId = ((SdlPlatformWindow)Window).Id;
        }

        public IPlatform Platform => _platform;

        public IWindow Window { get; }

        public void KeyDown(Key key, bool repeat = false) => Key(key, down: true, repeat);

        public void KeyUp(Key key) => Key(key, down: false, repeat: false);

        public void MouseButton(MouseButton button, bool down)
        {
            SdlEvent e = default;
            e.button.type = down ? SdlEventType.MouseButtonDown : SdlEventType.MouseButtonUp;
            e.button.windowID = _windowId;
            e.button.button = button switch
            {
                Core.Actions.MouseButton.Left => 1,
                Core.Actions.MouseButton.Middle => 2,
                Core.Actions.MouseButton.Right => 3,
                Core.Actions.MouseButton.Back => 4,
                _ => 5,
            };
            e.button.down = down ? (byte)1 : (byte)0;
            e.button.clicks = 1;
            Push(e);
        }

        public void MoveMouse(float2 position)
        {
            SdlEvent e = default;
            e.motion.type = SdlEventType.MouseMotion;
            e.motion.windowID = _windowId;
            e.motion.x = position.X;
            e.motion.y = position.Y;
            e.motion.xrel = position.X - _mouse.X;
            e.motion.yrel = position.Y - _mouse.Y;
            _mouse = position;
            Push(e);
        }

        public void MoveHeldMouse(float2 delta)
        {
            SdlEvent e = default;
            e.motion.type = SdlEventType.MouseMotion;
            e.motion.windowID = _windowId;
            e.motion.x = _mouse.X;
            e.motion.y = _mouse.Y;
            e.motion.xrel = delta.X;
            e.motion.yrel = delta.Y;
            Push(e);
        }

        // Sent flipped ("natural" scrolling), so the adapter's correction is part of the contract.
        public void Wheel(float2 notches)
        {
            SdlEvent e = default;
            e.wheel.type = SdlEventType.MouseWheel;
            e.wheel.windowID = _windowId;
            e.wheel.x = -notches.X;
            e.wheel.y = -notches.Y;
            e.wheel.direction = SdlMouseWheelDirection.Flipped;
            Push(e);
        }

        public void ConnectPad(PadType type)
        {
            var (vendor, product) = type switch
            {
                PadType.PS5 => ((ushort)0x054c, (ushort)0x0ce6),
                PadType.SwitchPro => ((ushort)0x057e, (ushort)0x2009),
                _ => ((ushort)0x045e, (ushort)0x0b12),
            };
            var name = "contract pad\0"u8;
            fixed (byte* n = name)
            {
                var desc = new SdlVirtualJoystickDesc
                {
                    version = (uint)sizeof(SdlVirtualJoystickDesc),
                    type = 1, // SDL_JOYSTICK_TYPE_GAMEPAD
                    vendor_id = vendor,
                    product_id = product,
                    naxes = 6,
                    nbuttons = 15,

                    // The SDL_GamepadButton and SDL_GamepadAxis bits this pad has, so SDL maps joystick input i to them in order.
                    button_mask = (1u << 15) - 1,
                    axis_mask = (1u << 6) - 1,
                    name = n,
                };
                var id = Sdl.Joystick.AttachVirtualJoystick(&desc);
                Assert.True(id != 0, Sdl.PInvoke.GetError());
                _pads.Add((id, Sdl.PInvoke.OpenJoystick(id)));
            }
        }

        public void DisconnectPad(int pad)
        {
            var index = PadIndex(pad);
            var (id, joystick) = _pads[index];
            Sdl.Joystick.CloseJoystick(joystick);
            Sdl.Joystick.DetachVirtualJoystick(id);
            _pads.RemoveAt(index);
        }

        public void PadButton(int pad, PadButton button, bool down)
        {
            var sdlButton = button switch
            {
                Core.Actions.PadButton.South => SdlGamepadButton.South,
                Core.Actions.PadButton.East => SdlGamepadButton.East,
                Core.Actions.PadButton.Start => SdlGamepadButton.Start,
                _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Add the button to the driver's table."),
            };
            Sdl.PInvoke.SetJoystickVirtualButton(Joystick(pad), (int)sdlButton, down ? (byte)1 : (byte)0);
        }

        public void MoveStick(int pad, PadStick stick, float2 position)
        {
            var x = stick == PadStick.Left ? SdlGamepadAxis.Leftx : SdlGamepadAxis.Rightx;
            var joystick = Joystick(pad);
            Sdl.PInvoke.SetJoystickVirtualAxis(joystick, (int)x, (short)(position.X * 32767));
            Sdl.PInvoke.SetJoystickVirtualAxis(joystick, (int)x + 1, (short)(-position.Y * 32767));
        }

        public void PullTrigger(int pad, PadAxis trigger, float value)
        {
            var axis = trigger == PadAxis.LeftTrigger ? SdlGamepadAxis.LeftTrigger : SdlGamepadAxis.RightTrigger;
            // A virtual pad's trigger is a full-range joystick axis that SDL maps onto the gamepad's 0..32767.
            Sdl.PInvoke.SetJoystickVirtualAxis(Joystick(pad), (int)axis, (short)((value * 65535) - 32768));
        }

        public void Type(string text)
        {
            if (!_texts.TryGetValue(text, out var utf8))
            {
                utf8 = Marshal.StringToCoTaskMemUTF8(text);
                _texts.Add(text, utf8);
            }

            SdlEvent e = default;
            e.text.type = SdlEventType.TextInput;
            e.text.windowID = _windowId;
            e.text.text = (byte*)utf8;
            Push(e);
        }

        public void Focus(bool focused) => PushWindow(focused ? SdlEventType.WindowFocusGained : SdlEventType.WindowFocusLost);

        public void Resize(int2 size)
        {
            PushWindow(SdlEventType.WindowResized, size.X, size.Y);
            PushWindow(SdlEventType.WindowPixelSizeChanged, size.X, size.Y);
        }

        public void Minimize(bool minimized) => PushWindow(minimized ? SdlEventType.WindowMinimized : SdlEventType.WindowRestored);

        public void RequestClose()
        {
            PushWindow(SdlEventType.WindowCloseRequested);
            SdlEvent e = default;
            e.type = SdlEventType.Quit;
            Push(e);
        }

        public void ChangeLayout()
        {
            SdlEvent e = default;
            e.type = SdlEventType.KeymapChanged;
            Push(e);
        }

        public void Dispose()
        {
            foreach (var (id, joystick) in _pads)
            {
                Sdl.Joystick.CloseJoystick(joystick);
                Sdl.Joystick.DetachVirtualJoystick(id);
            }

            _platform.Dispose();
            foreach (var utf8 in _texts.Values)
            {
                Marshal.FreeCoTaskMem(utf8);
            }
        }

        private void Key(Key key, bool down, bool repeat)
        {
            SdlEvent e = default;
            e.key.type = down ? SdlEventType.KeyDown : SdlEventType.KeyUp;
            e.key.windowID = _windowId;
            e.key.scancode = SdlKeys.ToScancode(key);
            e.key.key = Sdl.Keyboard.GetKeyFromScancode(e.key.scancode, 0, true);
            e.key.down = down ? (byte)1 : (byte)0;
            e.key.repeat = repeat ? (byte)1 : (byte)0;
            Push(e);
        }

        private void PushWindow(SdlEventType type, int data1 = 0, int data2 = 0)
        {
            SdlEvent e = default;
            e.window.type = type;
            e.window.windowID = _windowId;
            e.window.data1 = data1;
            e.window.data2 = data2;
            Push(e);
        }

        private SdlJoystick Joystick(int pad) => _pads[PadIndex(pad)].Joystick;

        private int PadIndex(int pad)
        {
            var id = _platform.JoystickId(pad);
            for (var i = 0; i < _pads.Count; i++)
            {
                if (_pads[i].Id == id)
                {
                    return i;
                }
            }

            throw new InvalidOperationException($"Pad {pad} is not one of the driver's virtual pads.");
        }

        // The window is hidden and never focused, and SDL3 drops gamepad presses without focus unless told otherwise.
        private static SdlPlatform Create()
        {
            Sdl.PInvoke.SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            return new SdlPlatform(new PlatformSettings(), NullLogger.Instance);
        }

        private static void Push(SdlEvent e)
        {
            if (Sdl.PInvoke.PushEvent(&e) == 0)
            {
                Assert.Fail(Sdl.PInvoke.GetError());
            }
        }
    }
}
