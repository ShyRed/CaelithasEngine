# Cameras at the eyes and behind

Status: built · Packages: `CaelithasEngine.Rendering` (`EyeCamera`, `FollowCamera`), `CaelithasEngine.Physics` (`PhysicsScene.CastSphere`) · Plan: [m4-person.md](../plans/m4-person.md)

Two cameras for somebody who moves. The **Eye Camera** sits at the eyes of a body. The **Follow Camera** hangs on it and stands behind.

```csharp
var eyes = new EyeCamera(spawn, player.Up, heading);
var behind = new FollowCamera(eyes)
{
    Cast = (in from, way, radius) => scene.CastSphere(from, way, radius) is { } hit
        ? new CameraObstacle(hit.Distance, MayPass: hit.Layers != Layers.Ground) : null,
};
view.Camera = behind.Camera;

// Each Frame:
eyes.LookBy(mouse, stick, seconds);
player.Input = new CharacterInput { Move = eyes.WayOf(move) };
scene.Advance(elapsed);
eyes.Follow(player.ViewPosition, player.Up, player.Footing == Footing.Ground ? player.GroundNormal : null, seconds);
behind.Update(seconds);
```

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| One way to look | The Follow Camera has no mouse, stick or up of its own: it looks where the eyes look | The player's settings hold for both, and `IsBehind` goes from one to the other without a jump |
| What is in the way | A function the game gives | Rendering knows no Physics Scene, and a game says itself what may stop a camera |
| How | A ball of 0.2 m, from 0.15 m below the eyes, first to the side, then back | A thin ray misses edges, and the near plane's corners lie 0.16 m from the camera at 65 degrees. At eye height the ball would touch the lintel of a door of 1.9 m, as the sample's tower has |
| Something thick, or ground | Nearer at once; back out over 0.4 s | Inside a wall one sees through the world |
| Something up to 1 m thick that passes between | The camera stays where it is for 0.3 s, if its own place is free. The far side is found by a second ball, sent back | A trunk one walks past would tug the picture there and back, a known fault of such cameras |
| Close | From 0.6 m on `HidesBody` is set, and off again past 1.1 m for half a second | Nobody wants to see the inside of a head. A game leaves the body out then |
| Looking up | It sinks 0.25 m below that point at most, then comes nearer | Farther down it stands in a meadow's grass and looks through the stalks: seen in pictures at 0.5 m too |
| Coming back behind | `EyeCamera.ComeRound`, which a game calls each Frame with a way, such as where a horse goes: it waits until nobody has turned the view for 1.5 s, then turns along a spring without swinging past | On foot one looks where one goes. On something that is steered the view would stay behind in every bend |
| Leaves and grass | They stop nothing | They aren't in the Physics Scene |

**Tight places,** each held by a test: a wall behind (it comes in to the wall), a doorway (the side shrinks to what there is), looking up (it sinks a little and comes nearer, so one can look straight up).

Start values are judgement, for a grown person: 3.5 m behind, 1.5 to 6 m by the wheel, 0.4 m to the right. Research: [human-movement-and-dress.md](../research/human-movement-and-dress.md#a-camera-behind-somebody).

## Casting a ball

`PhysicsScene.CastSphere` is the first of the scene's [queries](physics.md#queries). It says how far the ball came, where it touched, the way out and the layers it met. Ground has no inside: a ball that starts below it meets it from there. It meets no Character, as those have no body in Jolt. It asks the scene as it is, so a camera asks after `Advance`.

## Known limits

- A View can't leave out one body only, so a game that hides it hides its shadow too.
- Something thin that a player stops behind makes the camera jump in front of it: sliding there would lead through it.
