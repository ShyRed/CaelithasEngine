# CaelithasEngine.Universe

Universe Positions, Reference Frames, Zones, Rails, Galaxies, Star Systems, Orbital Bodies, and the Surface and Atmosphere seams.

```csharp
var clock = new UniverseClock(UniverseTime.Epoch, ticksPerSecond: 30);
var frames = new ReferenceFrames();
var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(new long3(10, -3, 2), default));
var home = frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(new double3(1.5e11, 0, 0)));
var surface = frames.AddBodyFixed(home, Spin.FromPole(0, Math.PI / 2, 0, 86_164_090_500, UniverseTime.Epoch));
var zones = new Zones(frames, ticksPerSecond: 30);
var zone = zones.Add(playerId, new UniversePosition(surface, new double3(6.4e6, 0, 0)), isPlayer: true);

// Each Tick, on the Authority thread:
clock.Tick();
frames.Update(clock.Now);
zones.Move(playerId, physicsLocalPosition);
var changes = zones.Update();                     // and zones.RetiredMembers, to save
var toSurface = frames.Between(zone, surface);   // once per Tick, then per entity:
var where = toSurface.Apply(physicsLocalPosition);
```

Part of [CaelithasEngine](https://github.com/ShyRed/CaelithasEngine). Design: see the repository's `docs/design/universe.md` and `docs/design/universe-frames.md`.
