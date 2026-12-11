using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CsCheck;

namespace CaelithasEngine.Core.Tests.Actions;

public sealed class AxisChainProperties
{
    private static readonly ActionMap Map = new("Chain");
    private static readonly Axis2DAction Stick = new(Map, "Stick", DeviceInput.LeftStick);

    private static readonly Gen<AxisChain> Chains = Gen.Select(
        Gen.Float[0f, 0.5f],
        Gen.Float[0.05f, 0.5f],
        Gen.Enum<ResponseCurve>(),
        Gen.Float[0.1f, 3f],
        Gen.Bool,
        Gen.Bool,
        (deadZone, width, curve, scale, invertX, invertY) =>
            new AxisChain(deadZone, deadZone + width, curve, scale) { InvertX = invertX, InvertY = invertY });

    // A stick position, and a push further along the same direction.
    private static readonly Gen<(float2 Position, float Further)> Pushes = Gen.Select(
        Gen.Float[-1f, 1f],
        Gen.Float[-1f, 1f],
        Gen.Float[1f, 3f],
        (x, y, further) => (new float2(x, y), further));

    [Fact]
    public void Value_AnyChainAndStickPush_ZeroInsideDeadZoneFullPastOuterMonotonicAndKeepsDirection()
    {
        Gen.Select(Chains, Pushes).Sample((chain, push) =>
        {
            var input = new PlayerInput(Map);
            input.Rebind(new BindingSlot(Stick, DeviceFamily.Gamepad, 0), new Binding(DeviceInput.LeftStick) { Chain = chain });
            input.Push(Map);
            var near = Read(input, push.Position);
            var far = Read(input, new float2(push.Position.X * push.Further, push.Position.Y * push.Further));

            var length = Length(push.Position);
            var nearLength = Length(near);
            Assert.True(nearLength <= chain.Scale * 1.0001f, "never above the scale");
            Assert.True(Length(far) >= nearLength - 1e-5f, "pushing further never reads less");
            if (length <= chain.DeadZone)
            {
                Assert.Equal(0f, nearLength);
            }
            else if (length >= chain.OuterZone)
            {
                Assert.Equal(chain.Scale, nearLength, chain.Scale * 1e-4f);
            }

            if (nearLength > 0f)
            {
                var expected = new float2(chain.InvertX ? -push.Position.X : push.Position.X, chain.InvertY ? -push.Position.Y : push.Position.Y);
                Assert.Equal(expected.X / length, near.X / nearLength, 1e-4f);
                Assert.Equal(expected.Y / length, near.Y / nearLength, 1e-4f);
            }
        });
    }

    private static float2 Read(PlayerInput input, float2 position)
    {
        input.Update([DeviceEvent.PadStickMoved(0, PadStick.Left, position)], TimeSpan.Zero);
        return input.Value(Stick);
    }

    private static float Length(float2 value) => (float)Math.Sqrt(((double)value.X * value.X) + ((double)value.Y * value.Y));
}
