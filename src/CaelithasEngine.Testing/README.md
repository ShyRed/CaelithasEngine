# CaelithasEngine.Testing

Headless test host, fake clocks, condition waits, allocation assertions, scripted runs, Generator goldens and a perceptual image comparer (FLIP).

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

GoldenTest.Check(generator, recipe, version: 2, hash: "3f0c…", (output, h) => h.Add(output.Points));  // Gameplay Output
GoldenTest.CheckPure(generator, recipe, (output, h) => h.Add(output.Vertices));                       // Visual Output
var map = Flip.Compare(before, after, width, height);   // per-pixel perceptual error, 0 to 1 (FLIP, BSD-3-Clause)
Assert.True(FlipBound.Drift.Holds(map), FlipBound.Drift.Describe(map));  // the Drift Bound
```

Part of [CaelithasEngine](https://github.com/ShyRed/CaelithasEngine). Design: see the repository's `docs/design/`.
