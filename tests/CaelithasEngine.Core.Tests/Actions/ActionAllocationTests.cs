using Brutal.Numerics;
using CaelithasEngine.Core.Actions;

namespace CaelithasEngine.Core.Tests.Actions;

// Serial: holds an allocation test (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class ActionAllocationTests
{
    [Fact]
    public void UpdateAndRead_SteadyStateFramesWithEveryInputKind_AllocateNothing()
    {
        var input = new PlayerInput(OnFoot.Map, Vehicle.Map, Menu.Map);
        input.Push(OnFoot.Map);
        input.Push(Vehicle.Map);
        input.SetToggle(OnFoot.Sprint, true);
        DeviceEvent[] busy =
        [
            DeviceEvent.KeyDown(Key.W), DeviceEvent.KeyDown(Key.Space), DeviceEvent.MouseButtonDown(MouseButton.Left),
            DeviceEvent.MouseMoved(new float2(4, -2)), DeviceEvent.WheelScrolled(new float2(0, 1)),
            DeviceEvent.PadStickMoved(0, PadStick.Left, new float2(0.3f, 0.8f)), DeviceEvent.PadStickMoved(1, PadStick.Right, new float2(-1, 0)),
            DeviceEvent.PadTriggerMoved(0, PadAxis.LeftTrigger, 0.7f), DeviceEvent.PadButtonDown(0, PadButton.South),
        ];
        DeviceEvent[] quiet = [DeviceEvent.KeyUp(Key.Space), DeviceEvent.PadButtonUp(0, PadButton.South), DeviceEvent.PadTriggerMoved(0, PadAxis.LeftTrigger, 0)];
        var now = TimeSpan.Zero;
        var sink = 0f;

        Allocations.AssertNone(() =>
        {
            now += TimeSpan.FromMilliseconds(16);
            input.Update(busy, now);
            sink += input.Value(OnFoot.Move).X + input.Value(OnFoot.Look).Y + input.Value(Vehicle.Throttle);
            sink += input.Pressed(OnFoot.Jump) || input.Held(OnFoot.Sprint) || input.Released(Vehicle.Exit) ? 1 : 0;
            now += TimeSpan.FromMilliseconds(16);
            input.Update(quiet, now);
            sink += input.Released(OnFoot.Jump) ? 1 : 0;
        });

        Assert.True(sink > 0);
    }
}
