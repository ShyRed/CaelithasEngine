using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Animation.Tests;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Physics.Tests;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using CaelithasKingdoms.Game;

namespace CaelithasKingdoms.Tests;

/// <summary>How the traveller leaps, falls and lands, by what their body does.</summary>
public sealed class TravellerMovesTests
{
    private const double Radius = 6_371_000;
    private const double Frame = 1.0 / 60;

    // On the spot, at a walk and at a run, at home and where the world pulls by a third, and off a wall of 2 m, on low hills: they go through what a viewer expects, no sole gets into the ground, the hips never change their speed at
    // once but for the leap itself, who lands on the spot goes down and up again in one movement, and who runs on doesn't stop for a landing.
    [Theory]
    [InlineData("on the spot", 0, 9.81, "goes leaps falls reaches lands goes")]
    [InlineData("at a walk", 1.4, 9.81, "goes leaps falls reaches goes")]
    [InlineData("at a run", 3.5, 9.81, "goes leaps falls reaches goes")]
    [InlineData("where the world pulls less", 0, 3.7, "goes leaps falls reaches lands goes")]
    [InlineData("off a wall", 1.4, 9.81, "goes falls reaches goes")]
    [InlineData("off a wall, and stops", 1.4, 9.81, "goes falls reaches lands goes")]
    [InlineData("down a step", 1.4, 9.81, "goes")]
    [InlineData("without the clips", 3.5, 9.81, "goes")]
    public void A_leap_is_seen_from_the_ground_to_the_ground(string what, double speed, double pull, string expected)
    {
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)) with { Male = 0.8f }, new GenContext(new GenScratch(0)));
        var (skeleton, names) = (human.Skeleton, human.Names);
        var driver = new GaitDriver(skeleton, new StrideClips(skeleton, names).Add(1.4f, Clip("strides", "walk")).Add(3, Clip("strides", "run")));
        var has = what != "without the clips";
        var moves = new TravellerMoves(skeleton, names, driver, has ? Clip("leap", "leap") : null, has ? Clip("leap", "fall") : null, has ? Clip("leap", "land") : null);

        // A wall is no Surface: their body stands so high over it, and walks off after two seconds.
        var ledge = what switch { "off a wall" or "off a wall, and stops" => 2.0, "down a step" => 0.1, _ => 0 };
        var ground = new HillySurface(Radius, height: 0.1, length: 24);
        var (up, ahead) = (new double3(0, 1, 0), new double3(0, 0, 1));
        var (over, rises, isInAir, leaves, seen) = (Height(), 0.0, false, 1000, new List<string>());
        var heights = new List<double>();
        var (hips, went, deepest, jerk, lands, bend) = (0.0, 0.0, 0.0, (Most: 0.0, At: 0.0), 0.0, 0f);
        for (var frame = 0; frame < 4 / Frame; frame++)
        {
            var goes = what == "off a wall, and stops" && frame > 140 ? 0 : speed;
            up += ahead * (goes * Frame / Radius);
            up /= up.Length();
            ahead -= up * double3.Dot(ahead, up);
            ahead /= ahead.Length();

            // As the player's body does it: a leap of 0.4 m, wherever it is, or on over an edge.
            if (frame == 120 && ledge == 0)
            {
                (isInAir, rises) = (true, Math.Sqrt(2 * 9.81 * 0.4) * Math.Sqrt(pull / 9.81));
            }
            else if (isInAir || over > Height() + 0.05)
            {
                isInAir = true;
                rises -= pull * Frame;
                over += rises * Frame;
                isInAir = over > Height();
            }

            leaves = isInAir ? Math.Min(leaves, frame) : leaves;
            (over, rises) = isInAir ? (over, rises) : (Height(), 0);
            lands = !isInAir && lands == 0 && frame > leaves ? frame * Frame : lands;
            moves.Frame(ground, new CreatureMotion(up, ahead, goes), new FootPlace(up * (Radius + over), up, !isInAir), rises, isInAir, Frame);
            if (seen.Count == 0 || seen[^1] != moves.State)
            {
                seen.Add(moves.State);
            }

            var pose = moves.Pose;
            var now = pose.Place(0, default, Quaternion.Identity).Position.Length() - Radius;
            var step = (now - hips) / Frame;
            if (frame > 60)
            {
                // The leap itself is the body's doing.
                jerk = (frame - leaves) is not (0 or 1) && Math.Abs(step - went) > jerk.Most ? (Math.Abs(step - went), frame * Frame) : jerk;
                foreach (var leg in skeleton.Legs)
                {
                    var sole = pose.Place(leg.Foot, leg.Sole - skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position;
                    deepest = Math.Max(deepest, Radius + (isInAir ? ground.Sample(up).Height : Height()) - sole.Length() - (ledge > 0 ? 0 : Height() - ground.Sample(sole / sole.Length()).Height));
                    var bones = pose.Bones;
                    var (thigh, shank) = (bones[leg.Lower].Position - bones[leg.Upper].Position, bones[leg.Foot].Position - bones[leg.Lower].Position);
                    bend = lands > 0 && (frame * Frame) - lands < 0.5 ? MathF.Max(bend, MathF.Atan2(Vector3.Cross(thigh, shank).Length(), Vector3.Dot(thigh, shank)) * 180 / MathF.PI) : bend;
                }
            }

            (hips, went) = (now, step);
            if (lands > 0)
            {
                heights.Add(pose.Place(skeleton.Head, default, Quaternion.Identity).Position.Length() - Radius);
            }
        }

        Assert.Equal(expected, string.Join(" ", seen));

        // A step lower than 15 cm is still the Surface to their feet.
        Assert.True(what == "down a step" || deepest < 0.03, $"A sole is {deepest * 100:F1} cm in what carries them.");

        // In metres a second, from one Frame to the next: after a leap of 0.4 m they come down by 2.8, by 1.7 where the world pulls less, and from the wall by 6.
        Assert.True(jerk.Most < (ledge > 1 ? 3.5 : 1.5), $"The hips go by {jerk.Most:F2} m/s faster or slower at once, at {jerk.At:F2} s.");

        // The harder they come down, the deeper they crouch; who goes on bends their knees no further than for a step.
        var (least, most) = what switch { "on the spot" => (60, 90), "where the world pulls less" => (40, 65), "off a wall, and stops" => (90, 120), _ => (0, 90) };
        Assert.True(bend >= least && bend < most, $"The knees bend by {bend:F0} degrees after a landing, and should by {least} to {most}.");

        // Their head goes down and up without a stop between, and is up again the later the harder they came down.
        var (soonest, latest) = what switch { "on the spot" => (0.3, 0.45), "where the world pulls less" => (0.2, 0.45), "off a wall, and stops" => (0.7, 1), _ => (0.0, 0.0) };
        if (latest > 0)
        {
            var lowest = heights.IndexOf(heights.Min());
            var (pushes, isUp) = (Reaches(0.1), Reaches(0.95));
            var slowest = Enumerable.Range(pushes + 1, isUp - pushes - 1).Min(at => (heights[at] - heights[at - 1]) / Frame);
            Assert.True((pushes - lowest) * Frame < 0.2, $"They stay down for {(pushes - lowest) * Frame:F2} s.");
            Assert.True(slowest > 0.1, $"On their way up the head slows down to {slowest:F2} m/s.");
            Assert.InRange(isUp * Frame, soonest, latest);
            int Reaches(double part) => heights.FindIndex(lowest, height => height > heights[lowest] + (part * (heights[^1] - heights[lowest])));
        }

        // What carries their body.
        double Height() => ground.Sample(up).Height + (Math.Atan2(up.Z, up.Y) * Radius < speed * 2.004 ? ledge : 0);
    }

    // Over an edge and down a slope too steep to stand on, by the player's own physics, to level ground at its foot: they brace themselves, their soles stay on the slope, their knees take up the foot of
    // the slope, and they walk, run or stand again. They come down onto it from a leap, and off the end of a rock they fall. A step that is steep for a moment doesn't make them slide.
    [Theory]
    [InlineData("at a run, and on", 52, 7, true, "goes slides goes")]
    [InlineData("at a walk, and stops", 50, 7, false, "goes slides goes")]
    [InlineData("a steeper one", 62, 5, true, "goes slides goes")]
    [InlineData("one they can stand on", 40, 7, true, "goes")]
    [InlineData("a step", 50, 0.15, false, "goes")]
    [InlineData("a leap onto it", 50, 14, true, "goes leaps falls reaches slides goes")]
    [InlineData("a rock, and off it", 50, 4, false, "goes slides falls reaches goes")]
    public void A_slide_is_seen_from_the_edge_to_the_ground_below(string what, double degrees, double length, bool runs, string expected)
    {
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)) with { Male = 0.8f }, new GenContext(new GenScratch(0)));
        var (skeleton, names) = (human.Skeleton, human.Names);
        var driver = new GaitDriver(skeleton, new StrideClips(skeleton, names).Add(1.4f, Clip("strides", "walk")).Add(3, Clip("strides", "run")));
        var moves = new TravellerMoves(skeleton, names, driver, Clip("leap", "leap"), Clip("leap", "fall"), Clip("leap", "land"));
        var slope = new SlopeSurface(Radius, degrees, length);
        var middle = new double3(0, Radius, 0);
        using var scene = new PhysicsScene(new UniversePosition(default, middle), Gravity.Uniform(new double3(0, -9.81, 0)));
        var turn = (float)(degrees * Math.PI / 180);
        var (down, end) = ((float)(length * Math.Sin(turn)), (float)slope.End);
        Slab(new Vector3(0, -1, -20), 0, 20);
        Slab(new Vector3(0, -down / 2, end / 2) + Vector3.Transform(new Vector3(0, -1, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, turn)), turn, (float)length / 2);

        // A rock is no Surface: the ground goes on level below it, and 2 m below its end.
        var isRock = what == "a rock, and off it";
        var drop = isRock ? 2 : 0;
        ISurface ground = isRock ? new HillySurface(Radius, height: 0, length: 24, above: -down - drop) : slope;
        Slab(new Vector3(0, -1 - down - drop, end + 20), 0, 20);
        var body = scene.AddCharacter(new UniversePosition(default, middle + new double3(0, 0.01, -4)));

        scene.Advance(TimeSpan.FromSeconds(0.2));
        var (heading, hips, went, seen) = (new double3(0, 0, 1), 0.0, 0.0, new List<string>());
        var (jerk, deepest, bend, braced, rose, hits) = ((Most: 0.0, At: 0.0), 0.0, 180f, 0, 0.0, 0.0);
        for (var frame = 0; frame < 8 / Frame; frame++)
        {
            var along = body.ViewPosition.Offset.Z;
            var stops = what switch { "at a walk, and stops" => along > end - 0.5, _ => along > end + 4 };
            body.Input = new CharacterInput { Move = stops ? default : new double3(0, 0, 1), Run = runs, Jump = what == "a leap onto it" && along is > -0.4 and < 0 };
            scene.Advance(TimeSpan.FromSeconds(Frame));
            var (velocity, slides) = (body.Velocity, Slide.Of(body));
            var place = body.ViewPosition.Offset;
            var (up, isInAir) = (place / place.Length(), body.Footing == Footing.Air);
            var level = velocity - (up * double3.Dot(velocity, up));
            (rose, hits) = (velocity.Y, frame > 30 ? Math.Max(hits, Math.Abs(velocity.Y - rose)) : 0);
            heading += ((moves.Faces(up, heading, level)) - heading) * (6 * Frame);
            heading /= heading.Length();
            moves.Frame(
                ground, new CreatureMotion(up, heading, double3.Dot(level, heading)), new FootPlace(place, body.GroundNormal, !isInAir), double3.Dot(velocity, up), isInAir, Frame, slides);
            if (seen.Count == 0 || seen[^1] != moves.State)
            {
                seen.Add(moves.State);
                braced = 0;
            }

            var pose = moves.Pose;
            var now = pose.Place(0, default, Quaternion.Identity).Position.Length() - Radius;
            var step = (now - hips) / Frame;
            jerk = frame > 30 && Math.Abs(step - went) > jerk.Most ? (Math.Abs(step - went), frame * Frame) : jerk;
            (hips, went, braced) = (now, step, braced + 1);
            // Where the slope begins and ends one foot is on other ground than the body.
            if (!moves.IsSliding || braced < 30 || slides == default || (length > 1 && (along < 1 || along > end - 1)))
            {
                continue;
            }

            foreach (var leg in skeleton.Legs)
            {
                var sole = pose.Place(leg.Foot, leg.Sole - skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position;
                deepest = Math.Max(deepest, Math.Abs(sole.Length() - Radius - slope.Sample(sole / sole.Length()).Height));
                var (thigh, shank) = (pose.Bones[leg.Lower].Position - pose.Bones[leg.Upper].Position, pose.Bones[leg.Foot].Position - pose.Bones[leg.Lower].Position);
                bend = MathF.Min(bend, MathF.Atan2(Vector3.Cross(thigh, shank).Length(), Vector3.Dot(thigh, shank)) * 180 / MathF.PI);
            }
        }

        Assert.Equal(expected, string.Join(" ", seen));
        Assert.True(deepest < (isRock ? 0.04 : 0.02), $"A sole is {deepest * 100:F1} cm off the slope.");
        Assert.True(bend > 25, $"A knee is bent by {bend:F0} degrees only.");

        // In metres a second, from one Frame to the next: their body comes to the foot of the slope at up to 9 m/s down and has none of that a Frame later.
        Assert.True(jerk.Most < Math.Max(1.5, 0.65 * hits), $"The hips go by {jerk.Most:F2} m/s faster or slower at once, at {jerk.At:F2} s.");

        void Slab(Vector3 centre, float tilt, float half) => scene.AddStatic(
            new PhysicsDescription(0, default, boxes: [new BoxCollider(centre, Quaternion.CreateFromAxisAngle(Vector3.UnitX, tilt), new Vector3(20, 1, half))]), new UniversePosition(default, middle));
    }

    // On ice and on loose stones, by the friction the engine has for them: who stops or turns round at a run braces themself once, whatever the keys say meanwhile, and doesn't change to and fro. Who walks, turns aside or only stops on
    // stones goes on by their steps. Once they stand they come round to where they slid, with steps and not like a statue; who is put elsewhere meanwhile stays as they are.
    [Theory]
    [InlineData("water ice", "runs and stops", "goes slides goes")]
    [InlineData("water ice", "runs, stops and runs on", "goes slides goes")]
    [InlineData("water ice", "runs, stops and is put elsewhere", "goes slides goes")]
    [InlineData("water ice", "runs and turns round", "goes slides goes")]
    [InlineData("water ice", "runs and turns aside", "goes")]
    [InlineData("water ice", "walks and stops", "goes")]
    [InlineData("scree", "runs and stops", "goes")]
    public void On_slippery_ground_a_slide_comes_once_and_ends_to_the_front(string ground, string what, string expected)
    {
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)) with { Male = 0.8f }, new GenContext(new GenScratch(0)));
        var (skeleton, names) = (human.Skeleton, human.Names);
        var driver = new GaitDriver(skeleton, new StrideClips(skeleton, names).Add(1.4f, Clip("strides", "walk")).Add(3, Clip("strides", "run")));
        var moves = new TravellerMoves(skeleton, names, driver, Clip("leap", "leap"), Clip("leap", "fall"), Clip("leap", "land"));
        var (surface, middle) = (new TestGround(Radius, static _ => 0, of: ground), new double3(0, Radius, 0));
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 2 });
        using var scene = new PhysicsScene(new UniversePosition(default, middle), Gravity.OnSurface(Radius, 9.81));
        var colliders = scene.AddGround(surface, pool, new GroundColliderOptions { Friction = GroundFriction.Default });
        var body = scene.AddCharacter(new UniversePosition(default, middle + new double3(0, 0.02, 0)));
        Eventually.Until(
            () =>
            {
                scene.Advance(TimeSpan.Zero);
                return colliders.Readiness == Readiness.Placed;
            },
            "the ground around them");
        scene.Advance(TimeSpan.FromSeconds(0.2));

        var (heading, seen, stood, steps, hips, went, jerk, off) = (new double3(0, 0, 1), new List<string>(), -1, 0, 0.0, 0.0, 0.0, 0.0);
        for (var frame = 0; frame < 12 / Frame; frame++)
        {
            // Up to speed on ice takes some three seconds.
            var time = frame * Frame;
            var move = time < 5 ? new double3(0, 0, 1) : what switch
            {
                "runs and turns round" => new double3(0, 0, -1),
                "runs and turns aside" => new double3(1, 0, 0),
                "runs, stops and runs on" when time > 5.8 => new double3(0, 0, 1),
                _ => default,
            };
            body.Input = new CharacterInput { Move = move, Run = what != "walks and stops" };
            scene.Advance(TimeSpan.FromSeconds(Frame));
            var place = body.ViewPosition.Offset;
            var (up, velocity, isGliding) = (place / place.Length(), body.Velocity, Slide.IsGliding(body));
            var level = velocity - (up * double3.Dot(velocity, up));

            var turning = moves.Turn(ref heading, up, moves.Faces(up, heading, level), null, Frame) / Frame;
            moves.Frame(
                surface, new CreatureMotion(up, heading, isGliding ? 0 : double3.Dot(level, heading), turning) { Slides = isGliding ? velocity : default }, new FootPlace(place, body.GroundNormal, true), 0, false, Frame, Slide.Of(body));
            if (seen.Count == 0 || seen[^1] != moves.State)
            {
                seen.Add(moves.State);
                stood = frame;
            }

            var now = moves.Pose.Place(0, default, Quaternion.Identity).Position.Length() - Radius;
            var step = (now - hips) / Frame;
            jerk = frame > 30 ? Math.Max(jerk, Math.Abs(step - went)) : 0;
            (hips, went) = (now, step);
            foreach (var leg in skeleton.Legs)
            {
                var sole = moves.Pose.Place(leg.Foot, leg.Sole - skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position.Length() - Radius;
                off = moves.IsSliding && frame > stood + 24 ? Math.Max(off, Math.Abs(sole)) : off;
            }

            if (what == "runs, stops and is put elsewhere" && seen.Count == 3 && frame == stood + 3)
            {
                body.Teleport(new UniversePosition(default, middle + new double3(8, 0.02, 0)));
            }

            steps += seen.Count == 3 && moves.Feet.ToArray().Any(static foot => !foot.IsDown) ? 1 : 0;
            if (what == "runs and stops" && seen.Count == 3 && frame == stood + (int)(0.6 / Frame))
            {
                Assert.True(heading.Z > 0.98, $"0.6 s after the slide they still look {Math.Acos(heading.Z) * 180 / Math.PI:F0} degrees to the side.");
                Assert.True(steps > 10, "They turned without a step.");
            }
        }

        Assert.Equal(expected, string.Join(" ", seen));
        Assert.True(jerk < 0.8 || what == "runs, stops and is put elsewhere", $"The hips go by {jerk:F2} m/s faster or slower at once.");
        Assert.True(off < 0.01, $"A sole is {off * 100:F1} cm off the ice.");
        if (what == "runs, stops and is put elsewhere")
        {
            Assert.True(heading.Z < 0.8, $"They turn to where they slid at another place: {heading}.");
            return;
        }

        Assert.True(Math.Abs(what switch { "runs and turns round" => -heading.Z, "runs and turns aside" => heading.X, _ => heading.Z }) > 0.95, $"In the end they face {heading}.");
    }

    // Into water deeper than they can stand in and out again on the other side, by the player's own physics and the recorded strokes: from a flat shore, off a steep bank, and across a river that carries them along. They lie in the
    // water while they swim and tread it where they wait, their head stays out of it once they float, and nothing about it is more abrupt than a walk or a fall. Who is put ashore from the middle of it stands there at once. Against a bank too steep
    // to stand on they stay afloat, and who floats no more there slides down it without standing up first.
    [Theory]
    [InlineData("a flat shore", 0)]
    [InlineData("a steep bank", 0)]
    [InlineData("a river", 1.5)]
    [InlineData("put ashore", 0)]
    [InlineData("a steep way out", 0)]
    public void A_swim_is_seen_from_shore_to_shore(string what, double flow)
    {
        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)) with { Male = 0.8f }, new GenContext(new GenScratch(0)));
        var (skeleton, names) = (human.Skeleton, human.Names);
        var driver = new GaitDriver(skeleton, new StrideClips(skeleton, names).Add(1.4f, Clip("strides", "walk")).Add(3, Clip("strides", "run")));
        var moves = new TravellerMoves(skeleton, names, driver, Clip("leap", "leap"), Clip("leap", "fall"), Clip("leap", "land"), Clip("swim", "ahead"), Clip("swim", "still"));

        // Water up to 3.5 m deep and 24 m wide at a height of 0, and a shore 0.3 m over it.
        var liquid = new LiquidSample(LiquidKind.Water, 0, new double3(flow, 0, 0));
        var ground = new TestGround(Radius, direction => 0.3 - Bed(direction.Z / direction.Y * Radius), liquid);
        var middle = new double3(0, Radius, 0);
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 2 });
        using var scene = new PhysicsScene(new UniversePosition(default, middle), Gravity.OnSurface(Radius, 9.81));
        var colliders = scene.AddGround(ground, pool);
        var body = scene.AddCharacter(new UniversePosition(default, middle + new double3(0, 0.32, -1)));
        Eventually.Until(
            () =>
            {
                scene.Advance(TimeSpan.Zero);
                return colliders.Readiness == Readiness.Placed;
            },
            "the ground around them");

        var (heading, hips, went, seen, waits) = (new double3(0, 0, 1), default(double3), default(double3), new List<string>(), 0);
        var (put, against) = (100_000, 0);
        var (jerk, least, levels) = ((Most: 0.0, At: 0.0), 1.0, (Ahead: 1.0, Still: 1.0));
        for (var frame = 0; frame < 45 / Frame && body.ViewPosition.Offset.Z < 28; frame++)
        {
            against += what == "a steep way out" && body.ViewPosition.Offset.Z > 22 ? 1 : 0;
            body.Settings = against == 120 ? body.Settings with { FloatDepth = float.PositiveInfinity } : body.Settings;
            var isWaiting = body.ViewPosition.Offset.Z > 14 && waits < 180;
            waits += isWaiting ? 1 : 0;
            body.Input = new CharacterInput { Move = isWaiting || against > 120 ? default : new double3(0, 0, 1) };
            scene.Advance(TimeSpan.FromSeconds(Frame));
            var (place, velocity, isInAir) = (body.ViewPosition.Offset, body.Velocity, body.Footing == Footing.Air);
            var up = place / place.Length();
            var swims = Swim.Of(ground, place, velocity, body.Footing == Footing.Liquid);
            var level = swims.Through - (up * double3.Dot(swims.Through, up));
            var turning = moves.Turn(ref heading, up, moves.Faces(up, heading, level), null, Frame) / Frame;
            moves.Frame(
                ground, new CreatureMotion(up, heading, double3.Dot(level, heading), turning), new FootPlace(place, body.GroundNormal, body.Footing is Footing.Ground or Footing.Steep), double3.Dot(velocity, up), isInAir, Frame,
                Slide.Of(body), swims);
            if (seen.Count == 0 || seen[^1] != moves.State)
            {
                seen.Add(moves.State);
            }

            // As it is seen from the body, which the river takes along.
            var pose = moves.Pose;
            var now = pose.Place(0, default, Quaternion.Identity).Position;
            var step = (now - hips) / Frame;
            jerk = frame > 30 && Math.Abs(double3.Dot(step - went, up)) is var faster && faster > jerk.Most ? (faster, frame * Frame) : jerk;
            (hips, went) = (now, step);
            if (what == "put ashore" && waits == 120)
            {
                body.Teleport(new UniversePosition(default, middle + new double3(0, 0.35, 27)));
                (waits, put) = (1_000, frame);
            }

            var over = now.Length() - Radius - ground.Sample(up).Height;
            Assert.True(what != "put ashore" || over > 0.3 || body.Footing == Footing.Liquid, $"{frame * Frame:F2} s: their hips are {over:F2} m over the ground.");
            if (frame > put && frame < put + 30)
            {
                jerk = (0, 0);
            }

            // Who went under with their body comes up upright, though the key is held.
            Assert.True(!moves.IsSwimming || swims.Depth < 1.6 || double3.Dot(pose.Place(0, Vector3.UnitY, Quaternion.Identity).Position - now, up) > 0.7, $"{frame * Frame:F2} s: they lie down {swims.Depth:F1} m deep.");
            if (!moves.IsSwimming || body.ViewPosition.Offset.Z is < 8 or > 20)
            {
                continue;
            }

            least = Math.Min(least, pose.Place(skeleton.Head, new Vector3(0, 0.1f, 0), Quaternion.Identity).Position.Length() - Radius);
            var trunk = double3.Dot(pose.Place(0, Vector3.UnitY, Quaternion.Identity).Position - now, up);
            levels = place.Z is > 11 and < 13.5 ? (Math.Min(levels.Ahead, trunk), levels.Still) : waits is > 120 and < 180 ? (levels.Ahead, Math.Min(levels.Still, trunk)) : levels;
        }

        Assert.Equal(what switch { "a steep bank" => "goes slides swims goes", "a steep way out" => "goes swims slides goes", _ => "goes swims goes" }, string.Join(" ", seen));
        Assert.True(least > 0, $"Their face is {-least * 100:F0} cm under water.");
        Assert.True(levels.Ahead < 0.45, $"As they swim their trunk is upright by {levels.Ahead:F2}.");
        Assert.True(levels.Still > 0.9, $"As they tread water their trunk is upright by {levels.Still:F2}.");
        Assert.True(jerk.Most < 1.5, $"The hips go by {jerk.Most:F2} m/s faster or slower at once, at {jerk.At:F2} s.");

        double Bed(double along) => Math.Clamp(what == "a steep bank" && along < 8 ? (along - 1) * 1.4 : Math.Min((along - 1) * 0.3, (25 - along) * (what == "a steep way out" ? 1.4 : 0.3)), 0, 3.8);
    }

    internal static ClipFile Clip(string folder, string name) =>
        ClipFile.TryRead(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", folder, name + ".clip")), out var clip, out var problem) ? clip : throw new InvalidDataException(problem);
}
