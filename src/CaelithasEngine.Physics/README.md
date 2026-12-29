# CaelithasEngine.Physics

Jolt physics per Zone: characters, Vehicles, flight model, Mounts and Seats, buoyancy and queries. Built so far: Characters, and the ground and fixed things they meet.

```csharp
using var scene = new PhysicsScene(spawn, Gravity.OnSurface(radius: 6_371_000, acceleration: 9.81));
scene.AddGround(surface, game.Generation);
scene.AddStatic(rock.Physics, rockPosition);
var player = scene.AddCharacter(spawn, new CharacterSettings { JumpHeight = 0.6f });

// Each Frame:
player.Input = new CharacterInput { Move = ahead, Run = isRunning, Jump = wasPressed };
scene.Advance(elapsed);
Show(player.ViewPosition);
```

Part of [CaelithasEngine](https://github.com/ShyRed/CaelithasEngine). Design: see the repository's `docs/design/`.
