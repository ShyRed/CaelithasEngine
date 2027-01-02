# Bodies that slide and swim

Status: sliding built (`SlideStance`, `SlidePlan`, `BodyStates.AddPosed`); swimming is next · Package: `CaelithasEngine.Animation` · Over [body-states.md](body-states.md) · What the ground holds: [ground-friction.md](ground-friction.md)

Physics says what carries a body: ground, a slope too steep to stand on, a liquid. This is how the body looks then. Where it goes stays the physics' alone.

```csharp
var slide = new SlideStance(human.Skeleton, human.Names, SlidePlan.OnTwoLegs with { Arms = armsOut });
var slides = states.AddPosed("slides", isCarried: true);
goes.To(slides, static (in Walker now) => now.IsSliding, fade: 0.3);
slides.To(goes, static (in Walker now) => !now.IsSliding, fade: 0.35);
```

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| A pose that is worked out | A Body State of its own kind (`AddPosed`), beside a clip's and a gait's | Steepness, speed and side change all the time, and no clip has them. Standing, a stride, a fall and a landing go over into it and out of it as into any state |
| When | The game's rule, from what its physics says | The engine knows no footing in Animation, and a game may want it on a sledge |
| Without it | A game adds no such state | Nothing is paid, and what it had stays the same to the bit |
| Slope and ice | One stance: the slope comes from the ground, all the rest from the speed | On ice the slope is 0 |
| Body | Numbers of a `SlidePlan`, as shares of a leg and radians | `OnTwoLegs` turns one side ahead, `OnFourLegs` faces the slide with its haunches low |
| Arms | An optional clip from "right side ahead" over "straight ahead" to "left side ahead" | They are what differs most from body to body, and a clip fits any that has those bones |
| Feet | Each on the ground where it is, tilted with it; along a steep slope closer together | With the same way between them one leg would be straight and the other folded up |
| Knees | They take up what the body does at once, over a spring, and never sit down | The foot of a slope takes 7 m/s from a body within a step |
| Which way it faces | `SlideStance.Faces`, to the side it was nearer to, kept until the slide is over | Else it would turn round in every small bend |

## Numbers

- **How people do it:** sliding down snow on foot is taught as a stance like a skier's, with softly bent knees ([REI](https://www.rei.com/learn/expert-advice/snow-travel-techniques-for-mountaineering.html)). Who slips raises both arms, and most of all the one opposite the foot that slips ([slip recovery](https://www.sciencedirect.com/science/article/abs/pii/S002192902300307X)). Nobody gives angles for a slide that lasts, so the plan's are judgement, by pictures.
- **All of it from 2.5 m/s on,** less below that.
- **At a sharp foot of a 52-degree slope,** run down at 7 m/s: the hips slow down by up to 2.7 m/s from one Frame to the next, where without the knees it was all 7.

## A game's own

Climbing, standing on a board or lying on a slope are built the same way, by a game alone: a state from `AddPosed`, and each Frame a pose written into `Pose.Writable`. `Reach` puts hands somewhere, `FeetOnGround` puts feet on the ground or, one by one with `Put`, on a hold. A lean belongs into the first bone and not into `Pose.Axes`, as changes carry over bones and height only; which way the body faces the game eases itself. `OwnStanceTests` in the sample's tests climbs a wall with nothing but what is public.

## In the sample

The traveller braces themself after 0.1 s on what is steeper than 45 degrees, from 0.6 m/s on, and after 0.25 s of gliding over level ground at more than 1.5 m/s: after a run onto ice or mud, but not at a stop on scree, nor after a walk, where they put their feet together as before. They stand again a quarter of a second after the ground carries them, and who stops there comes round to where they slid within half a second, with steps. On a rock that is too steep the plane their feet stand on tilts with it, up to 72 degrees.

## Limits

- A [cloak](cloaks.md) doesn't know the slope behind its wearer and goes into it a little.
- Who slides steers nothing: physics ignores the keys there.
- No dust or stones come off a slope, and no sound.
- Horses on ice only set their hooves ([ground-friction.md](ground-friction.md#a-slide-looks-like-one)).

## Tests

`SlideStanceTests`: a person, a Stone Walker on four legs and a hind, from standing into a slide, a stop and back. `TravellerMovesTests`: the sample's player by the real physics, over an edge, out of a leap, down a rock and off it, on ice and on stones.
