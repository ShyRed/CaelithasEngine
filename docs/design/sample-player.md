# The player in the sample

Status: built (M4, B3) · Code: `PlayerBody`, `PlayerSeat`, `SaddleSeat`, `ControlSettings`, `DawnScene.WalkOnFoot` in the sample's game · Extends [sample-game.md](sample-game.md) · The engine's part: [characters.md](characters.md)

Ground, trunks, rocks, the wall and the tower stop the player. They jump, slide on steep ground, wade, and float in deep water, at home and on other worlds. The mouse looks around.

## Decisions

- **The Ground Camera goes along with the body.** The forest, the grass, the torch, Camera Stops, Walk Marks and the way down from orbit ask that camera where the player is, as before. Whoever puts it elsewhere needn't tell the body: it notices with the next Frame and goes there.
- **A Scripted Run has no body** unless it asks with `--on-foot`, which waits until the player stands. The measuring walk goes through trees as it always did, or old and new numbers wouldn't compare.
- **A Scripted Run never takes the mouse.** It would be that of whoever works at the machine. In play a Screen, Escape and Alt+Tab let go of it.
- **Nobody waits for ground.** Until the exact ground and what stands on it are made, on a new world that takes a while, the player walks as the camera alone does, through everything. Then the body takes over where they are. The same holds while another thread works out what stands in the way and how hard the world pulls, when they start, arrive or change the Graphics Quality.
- **What is in the way is what is drawn.** Trees and rocks come from the Scatter of the player's Graphics Quality, made anew when it changes, as they play alone. Stones on other worlds count from 0.7 m on. Bushes stop nobody.
- **A stone walker stops the player where it is drawn,** by a Moving Body in the player's scene ([characters.md](characters.md)), and takes along whoever it comes at. By the sample's own rule it doesn't come at them: it keeps its distance (`WalkerRules.StopsForPlayer`, `--walkers 3:push` turns that off).
- **Dust is raised by steps on the ground,** as metres walked there: none in a leap, on a slide or in a liquid ([effects.md](effects.md)). On other worlds it goes by the ground's Surface Class: desert, steppe, ash, regolith and a dry shore raise it in their own colour, all other ground none (`WorldGrounds.IsDusty`).
- **Trunks, not limbs:** a limb hidden in leaves would stop a head for no reason one sees.
- **One way to look around:** mouse, stick and arrow keys all go through `EyeCamera.LookBy`.

## From behind

The view goes behind the player by V, a press on the right stick, or Settings, Camera, and the wheel brings it nearer or farther. It is a [Follow Camera](follow-camera.md) on the body's Eye Camera, and what stops the player stops it too. The settings keep both.

- **Off by default** until the player's figure walks and runs as a person does. It is a hooded traveller in a [cloak](cloaks.md) ([humans.md](humans.md), `PlayerFigure`), made when somebody first looks from behind, who turns to where they walk.
- **They go by a recorded walk and run** (`StrideClips`, [gaits.md](gaits.md#going-by-clips)), loaded as Assets and fitted to their body on another thread before one first sees them. Where the clips can't be had they go by their calculated walk, and the log says so.
- **They leap, fall and land** by three clips of a jump (`TravellerMoves`, over [body states](body-states.md)). How high and how far is the player's body's alone; only the pose changes. They don't crouch first, or the key would lag. They reach for the ground 0.3 s before they are there, and go into the landing's crouch as fast as they come down, down and up again in one movement: 70 degrees of bend in the knees and 0.35 s after a leap, 105 degrees and 0.9 s after a fall of 2 m. The clip's own end is a half crouch, so the way up is the gait's, whose feet stay where they landed until they are up. Who walks or runs on goes straight into the stride, as the landing's feet stand still and would slide.
- **They slide** down what is too steep to stand on with one side ahead, leaning back, an arm out ([slides-and-swimming.md](slides-and-swimming.md#in-the-sample)).
- **They swim** where the water is too deep to stand in: level and by strokes as they go, upright where they stay ([slides-and-swimming.md](slides-and-swimming.md#in-the-sample)).
- **On a wall, a rock or a bench** their feet stand on what the player's body stands on (`RaisedGround`, [gaits.md](gaits.md#on-what-is-no-surface)). Before, the traveller stood on the ground below, inside the stone.
- **The torch is in the traveller's right hand** while one sees them (`TorchHand`): a pose of the arm over any movement, the fist `HandPose.Grip`, and stick, flame and light where the hand is in that Frame. At the player's own eyes nobody sees a hand, and the torch burns ahead of them on the right.
- **Their hands** hang relaxed up to a walk and are loose fists at a run, by a Pose Layer below the torch arm's that mixes two Hand Poses by speed. In a leap, a fall and a landing it gives way to the clip's own fingers.
- **What asks where the player is** asks the Ground Camera, which stays at their eyes: forest, grass and Camera Stops don't see the difference.
- **While the player has no body,** on a new world or in a run without `--on-foot`, the view stays at their eyes.
- **A Scripted Run** looks from behind with `--behind 3.5`, whatever the settings say, from 60 degrees round to the right with `--behind 3.5:60`, and goes back with `--behind off`.

## On the bench by the fire

Within 2.2 m of the tower's bench the key for using things (E, or the pad's left button) sits the traveller down: they walk before it, turn their back to it with steps, wait until both feet are still, and sit (`BenchSeat`, over the engine's [Seat](seats.md)). The same key, or the keys to walk, gets them up. Who never presses it notices nothing.

- **They sit alive:** breath, a trunk that shifts now and then, glances (`BenchSeat.AtEase`, a `RestPlan`).
- **The cloak lies on plank, logs and ground,** which it is told of while the traveller is near.
- **A torch stays in the right hand,** as its arm is a layer over the Seat; the left hand lies on its thigh.
- **The player's body goes on standing before the bench.** So nobody else can take that place, and the way up is always free. The camera comes down with the hips, at the player's own eyes too, and may look round freely.
- **No hint on the screen:** the sample has none for anything yet.

## On the horse

A chestnut horse waits saddled beside the tower's door (`SaddledHorse`), its side to whoever comes from the start, off the way to the fire. Within 2.4 m of her the key for using things takes the traveller to her stirrup, at the side they are nearer to, and they get on ([seats.md](seats.md#over-a-back)). The same key stops her and gets them off, by the side they came or by the other if something stands there; with no room at all they stay. `SaddleSeat` joins the engine's parts and has the sample's rules: anybody may ride her, and nobody falls off.

- **Keys:** the keys to walk say where to, as seen from the camera. Each tap of the key to run is a gait faster, each tap back one slower; letting go stops her softly, straight on, wherever one looks. On a pad the left stick's tilt picks the gait. She goes 1.5, 3.3 and 4.5 m/s, slower in a sharp bend, and round trees by her own will ([long-bodies.md](long-bodies.md)).
- **Looking around:** while the right mouse button, or the pad's left shoulder, is held, the view turns freely and she keeps her way; the keys to the sides still turn her, from where she faces. On letting go the view comes back behind her at once, and only then does she go where one looks again (`SightSteering`, for anything that is steered by sight).
- **She stands** while somebody gets on or off, and stays where she was left. Who walks into her is stopped.
- **The camera** comes round behind her softly as she goes, once nobody has looked elsewhere for a second and a half. It stands straight behind, 1.5 times as far off as behind a walker, 0.7 m higher, and by her body and not her back, so the picture doesn't jog. Standing 12 to 18 degrees round to a side shows more of her and steers worse, so the sample doesn't; a game may (`FollowCamera.Round`), and a run that looks for faults does (`--behind 3.5:18`). The player's own eyes do the same.
- **The player's body leaves the Physics Scene** while they ride, and comes back where there is room: below the stirrup they came by, below the other one, or up to 1.25 m from there, on top of a rock too. Of 160 places where she was ridden against the tower until she stood, the two stirrups alone had room at 87; with that all had. Meanwhile the forest, the grass and the Camera Stops ask the Ground Camera, which goes along at their eyes. Whoever puts that elsewhere, such as a Camera Stop, takes the player off her.
- **A torch stays in the right hand,** and the left one has both reins.
- **The cloak lies over her rump** and the saddle, which it is told of as rods.
- **The horse itself is the scene's** (`HomeHorses`), for the ride and for whoever else shows one. A `HorseKind` says what makes one: body, coat and hair. Each kind is a `WholeHorse`, made once in the background and shown by any number of bodies (`HorseShown`); textures, materials and the clips they share. It is never seen without its hair. `HorseTack` lays the engine's riding [Tack](tack.md) on this one, in the leather, wool and iron that people's clothes are made of; a grazing horse wears none.

In a Scripted Run she is there only if it asks, with `--on-foot` and `--structures` before it:

- `--ride tower,49:65:1.5,36:61:3.3`: she stands by the tower and is to go to the other places, each a bearing in degrees, metres from the start and a speed in m/s. With a place instead of `tower` she stands there. `--ride go` lets her go, by herself or under the traveller, who then steers her there by her gaits; `--ride over` waits until she has been everywhere.
- `--use saddle` presses the key and waits until the traveller rides; `--use feet` until they stand, `--use bench` until they sit by the fire. `--walk 52:72` walks them to a place.
- `--watch 40:6:1.8` looks at her from 40 degrees round to her left from behind, 6 m off and 1.8 m up, and comes along. `--watch off` goes back to the player.
- In a clip of one take `--tour 0.2:use,6.5:ride,63:to:52:72` does the same at set times.

## On ice

What slips is the engine's ([ground-friction.md](ground-friction.md)). The sample only shows it: who slides on where they no longer want to puts their feet together and glides (`PlayerBody.IsGliding`), without steps or their dust, and after a run braces themself ([slides-and-swimming.md](slides-and-swimming.md#in-the-sample)), and the horse sets its hooves. Who sets off on ice steps as slowly as they get on. A run puts the saddled horse beside the player on any world with `--ride beside`; `--use saddle` then gets on.

## Settings

Under Settings, Camera, and in the `KingdomsControls` section of the settings file: the field of view from bottom to top, 50 to 90 degrees, the mouse's speed, the stick's speed, both inversions, and the view from behind with its distance. A Scripted Run has 65 degrees whatever is set.

## Numbers

Walking 1.4 m/s, running 3.5, swimming 1; a leap of 0.4 m; 45 degrees is the steepest ground to stand on. They are `CharacterSettings`' own. The pull is 9.81 m/s² at home and the world's own elsewhere.

What the body costs the main thread, running 170 m through the sample's forest at High with the RTX 5090, a build with the JIT: about 5 ms in the first Frame, up to 3 ms in two more of the first 40, and at most 0.9 ms after that, when a forest's Surface Chunk leaves. A Frame that took longer had lost its core to another program: its thread had computed for 0.1 ms.

## Known limits

- The field of view doesn't change how far trees are drawn as meshes until the forest is placed again.
- Nobody climbs out of deep water over a bank higher than a step of 0.4 m.
- A walker's legs and arms pass through the player: only its trunk and head are in the way.
