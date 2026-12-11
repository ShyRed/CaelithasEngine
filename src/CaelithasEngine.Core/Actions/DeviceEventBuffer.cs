namespace CaelithasEngine.Core.Actions;

/// <summary>Something that reports device changes once per Frame: <c>Platform</c>, its fake, or <see cref="ScriptedInput"/>.</summary>
/// <remarks>The Frame loop polls each source on the main thread, in the order they were added, before Actions update.</remarks>
public interface IDeviceEventSource
{
    /// <summary>Adds the device changes since the last poll to <paramref name="events"/>, in the order they happened.</summary>
    /// <remarks>Called once per Frame on the main thread. Must allocate nothing.</remarks>
    void Poll(DeviceEventBuffer events);
}

/// <summary>One Frame's <see cref="DeviceEvent"/>s, in order. The Frame loop reuses one, so adding allocates nothing once it has grown.</summary>
/// <example>
/// <code>
/// var events = new DeviceEventBuffer();
/// platform.Poll(events);
/// input.Update(events.Events, now);
/// events.Clear();
/// </code>
/// </example>
public sealed class DeviceEventBuffer
{
    private DeviceEvent[] _items = new DeviceEvent[64];

    /// <summary>How many events the buffer holds.</summary>
    public int Count { get; private set; }

    /// <summary>The events added since the last <see cref="Clear"/>, in order. Valid until the buffer changes.</summary>
    public ReadOnlySpan<DeviceEvent> Events => _items.AsSpan(0, Count);

    /// <summary>Adds one event after the others.</summary>
    public void Add(in DeviceEvent deviceEvent)
    {
        if (Count == _items.Length)
        {
            Array.Resize(ref _items, _items.Length * 2);
        }

        _items[Count++] = deviceEvent;
    }

    /// <summary>Removes every event, keeping the memory.</summary>
    public void Clear() => Count = 0;
}
