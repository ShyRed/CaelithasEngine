namespace CaelithasEngine.Core.Actions;

/// <summary>Device input written in advance, Frame by Frame: injected input for Scripted Runs, tests and demos.</summary>
/// <remarks>
/// <para>
/// A source the Frame loop polls after <c>Platform</c>, so scripted events follow the real ones of the same Frame. Frames
/// count from the next poll: Frame 0 is the next Frame. Events due in the same Frame keep the order they were added in.
/// </para>
/// <para>
/// Adding allocates while the script grows; polling allocates nothing. Owned by the main thread, like the Frame loop.
/// It is headless, so <c>TestHost</c> drives Actions with it too.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var script = new ScriptedInput();
/// game.Client.AddSource(script);
/// script.Press(Key.Enter);                                  // down next Frame, up the Frame after
/// script.Press(0, PadButton.South, atFrame: 30, holdFrames: 10);
/// script.At(60, DeviceEvent.PadStickMoved(0, PadStick.Left, new float2(0, 1)));
/// </code>
/// </example>
public sealed class ScriptedInput : IDeviceEventSource
{
    private readonly List<Step> _steps = [];
    private long _added;

    /// <summary>How many Frames have polled this script.</summary>
    public long Polls { get; private set; }

    /// <summary>Whether every scripted event has been delivered.</summary>
    public bool IsDone => _steps.Count == 0;

    /// <summary>Delivers <paramref name="deviceEvent"/> <paramref name="frame"/> Frames from now; 0 is the next Frame.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frame"/> is negative.</exception>
    public ScriptedInput At(int frame, in DeviceEvent deviceEvent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        var step = new Step(Polls + frame, _added++, deviceEvent);
        var index = _steps.BinarySearch(step);
        _steps.Insert(~index, step);
        return this;
    }

    /// <summary>Presses <paramref name="key"/> at <paramref name="atFrame"/> and releases it <paramref name="holdFrames"/> Frames later.</summary>
    public ScriptedInput Press(Key key, int atFrame = 0, int holdFrames = 1) =>
        Hold(DeviceEvent.KeyDown(key), DeviceEvent.KeyUp(key), atFrame, holdFrames);

    /// <summary>Presses <paramref name="button"/> at <paramref name="atFrame"/> and releases it <paramref name="holdFrames"/> Frames later.</summary>
    public ScriptedInput Press(MouseButton button, int atFrame = 0, int holdFrames = 1) =>
        Hold(DeviceEvent.MouseButtonDown(button), DeviceEvent.MouseButtonUp(button), atFrame, holdFrames);

    /// <summary>Presses <paramref name="button"/> of gamepad <paramref name="pad"/> and releases it <paramref name="holdFrames"/> Frames later.</summary>
    public ScriptedInput Press(int pad, PadButton button, int atFrame = 0, int holdFrames = 1) =>
        Hold(DeviceEvent.PadButtonDown(pad, button), DeviceEvent.PadButtonUp(pad, button), atFrame, holdFrames);

    /// <inheritdoc/>
    public void Poll(DeviceEventBuffer events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var due = 0;
        while (due < _steps.Count && _steps[due].Frame <= Polls)
        {
            events.Add(_steps[due].Event);
            due++;
        }

        _steps.RemoveRange(0, due);
        Polls++;
    }

    private ScriptedInput Hold(in DeviceEvent down, in DeviceEvent up, int atFrame, int holdFrames)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(holdFrames);
        return At(atFrame, down).At(atFrame + holdFrames, up);
    }

    private readonly record struct Step(long Frame, long Order, DeviceEvent Event) : IComparable<Step>
    {
        public int CompareTo(Step other) => Frame != other.Frame ? Frame.CompareTo(other.Frame) : Order.CompareTo(other.Order);
    }
}
