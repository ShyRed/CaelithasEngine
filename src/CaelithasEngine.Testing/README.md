# CaelithasEngine.Testing

Headless test host, fake clocks, condition waits, allocation assertions and scripted runs.

```csharp
using CaelithasEngine.Core.Time;
using CaelithasEngine.Testing;
using Microsoft.Extensions.Time.Testing;

var time = new FakeTimeProvider();          // fake time advances by call
var clock = new TickClock(time);
time.Advance(TimeSpan.FromMilliseconds(100));
Assert.Equal(3, clock.TakeDueTicks());

Allocations.AssertNone(() => clock.TakeDueTicks());           // hot paths allocate nothing
Eventually.Until(() => worker.IsDone, "the worker finishes"); // wait by condition, never by the clock

builder.SettingsStore = new InMemorySettingsStore { Text = "{ }" };  // settings file in memory, no filesystem

using var host = TestHost.Start(builder => builder.Use(new MovementFeature()));  // headless, fake time
host.Advance(TimeSpan.FromSeconds(1));                                          // runs 30 Ticks on this thread
```

Part of [CaelithasEngine](https://github.com/ShyRed/CaelithasEngine). Design: see the repository's `docs/design/`.
