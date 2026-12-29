using Brutal.Numerics;
using CaelithasEngine.Core.Actions;

namespace CaelithasEngine.Platform.Tests;

// Serial: the allocation test needs a quiet process.
[Collection(SerialTests.Name)]
public sealed class FakePlatformContractTests : PlatformContract
{
    protected override IPlatformDriver Start() => new FakeDriver();

    private sealed class FakeDriver : IPlatformDriver
    {
        private readonly FakePlatform _platform = new();

        public FakeDriver() => Window = _platform.CreateWindow(new WindowOptions { IsHidden = true });

        public IPlatform Platform => _platform;

        public IWindow Window { get; }

        public void KeyDown(Key key, bool repeat = false) => _platform.KeyDown(key, repeat);

        public void KeyUp(Key key) => _platform.KeyUp(key);

        public void MouseButton(MouseButton button, bool down) => _platform.MouseButton(button, down);

        public void MoveMouse(float2 position) => _platform.MoveMouse(Window, position);

        public void MoveHeldMouse(float2 delta) => _platform.MoveHeldMouse(Window, delta);

        public void Wheel(float2 notches) => _platform.Wheel(notches);

        public void ConnectPad(PadType type) => _platform.ConnectPad(type);

        public void DisconnectPad(int pad) => _platform.DisconnectPad(pad);

        public void PadButton(int pad, PadButton button, bool down) => _platform.PadButton(pad, button, down);

        public void MoveStick(int pad, PadStick stick, float2 position) => _platform.MoveStick(pad, stick, position);

        public void PullTrigger(int pad, PadAxis trigger, float value) => _platform.PullTrigger(pad, trigger, value);

        public void Type(string text) => _platform.Type(Window, text);

        public void Focus(bool focused) => _platform.Focus(Window, focused);

        public void Resize(int2 size) => _platform.Resize(Window, size);

        public void Minimize(bool minimized) => _platform.Minimize(Window, minimized);

        public void RequestClose() => _platform.RequestClose(Window);

        public void ChangeLayout() => _platform.ChangeLayout([(Key.Q, "A"), (Key.A, "Q")]);

        public void Dispose() => _platform.Dispose();
    }
}
