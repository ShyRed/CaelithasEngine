using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Rendering.Effects;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Effects;

// An Effect's particles without a GPU: the formula the vertex shader runs, fed by the memory a running Effect keeps.
public sealed class EffectParticlesTests
{
    private const double Step = 1.0 / 60;

    private static readonly double3 Up = new(0, 1, 0);

    // Whatever happens to an Effect, nothing that lives jumps: it is carried about, stops and turns, the wind gusts and changes at
    // once, and its strength is set anew at any moment. A particle moves no farther in a Frame than its own speed and the wind's take
    // it, but for what the memory's lines leave out, and never grows brighter, thicker or more solid for a new strength. The seed is a
    // weak Effect whose particles once lost a quarter of their fade at once; it comes first, and new cases after it.
    [Fact]
    public void Nothing_that_lives_jumps_when_wind_strength_or_the_path_change()
    {
        var parts = Gen.Select(
            Gen.Double[0, 1], Gen.Double[0.2, 5], Gen.Double[0, 4], Gen.Double[0, 1], Gen.Double[-3, 3], Gen.Int[0, 1],
            (follow, life, drag, wind, lift, way) => new EffectPart("part")
            {
                Births = Births.PerSecond(12), From = BirthPlace.Disc(0.2), Life = (0.5 * life, life), Width = 0.3, Opacity = 0.5,
                Motion = new() { Speed = (0.2, 1), Spread = 0.5f, Way = (BirthWay)way, Follow = (float)follow, Drag = (float)drag, Wind = (float)wind, Lift = (float)lift, Swirl = 0.05f },
            });
        Gen.Select(parts, Gen.Int[0, 100_000]).Sample((part, seed) =>
        {
            var random = new Random(seed);
            var record = new EffectPartRecord(part);
            var (place, velocity, wind, strength) = (default(double3), default(double3), new double3(2, 0, 1), 1.0);
            var run = Run(part, seed, place, wind, strength);
            Span<EffectMoment> moments = stackalloc EffectMoment[EffectMemory.MaxMoments];
            var before = new Dictionary<uint, EffectParticle>();
            var after = new Dictionary<uint, EffectParticle>();
            for (var frame = 0; frame < 600; frame++)
            {
                if (random.Next(40) == 0)
                {
                    wind = new double3(random.NextDouble() - 0.5, 0, random.NextDouble() - 0.5) * 12;
                }

                if (random.Next(40) == 0)
                {
                    strength = random.NextDouble();
                }

                // A hand that swings: up to 25 m/s², at most 3 m/s.
                velocity += new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5) * (50 * Step);
                velocity *= Math.Min(1, 3 / Math.Max(velocity.Length(), 1e-9));
                place += velocity * Step;
                run.Advance(Step, place, Up, Up, wind, strength);
                var draw = run.Draw(0, 1, default, moments);
                Assert.InRange(draw.Moments, 2u, (uint)EffectMemory.MaxMoments);
                after.Clear();
                for (uint slot = 0; slot < draw.Slots; slot++)
                {
                    var particle = EffectParticles.At(record, draw, moments[..(int)draw.Moments], slot);
                    if (particle.Fade <= 0)
                    {
                        continue;
                    }

                    var index = draw.Newest - slot;
                    after[index] = particle;
                    if (before.TryGetValue(index, out var was))
                    {
                        // What it may move by itself: its set-out and lift, the wind it has met (at most 8.5 m/s), its share of the
                        // hand's way, and its wandering.
                        var own = (Math.Max(1, (float)was.Velocity.Length()) + (8.5 * part.Motion.Wind) + (3 * part.Motion.Follow) + 0.5) * Step;
                        var moved = Vector3.Distance(particle.Place, was.Place);
                        Assert.True(moved <= own + 0.06, $"Particle {index} of {part} moved {moved} m in a Frame at {frame}; {own} is its own.");
                        Assert.Equal(was.Fade, particle.Fade, 0.2f);
                        Assert.Equal(was.Width, particle.Width, 0.01f);
                    }
                }

                (before, after) = (after, before);
            }
        }, seed: "5117xpqQlNP8", iter: 60);
    }

    // The formula is the motion itself: added up in small steps, with drag, lift and a wind that changes all the time and once at a
    // stroke, a particle comes out where the formula puts it. In a vacuum, without drag, it flies as a stone does.
    [Theory]
    [InlineData(0.0, -9.8, 2.0)]
    [InlineData(0.05, 0.5, 2.0)]
    [InlineData(0.5, 0.5, 5.0)]
    [InlineData(3.0, 1.2, 5.0)]
    public void The_formula_is_the_motion_added_up(double drag, double lift, double seconds)
    {
        var part = new EffectPart("part")
        {
            Births = Births.Once(20), Life = seconds + 1, Opacity = 1,
            Motion = new() { Speed = (1, 4), Spread = 1, Drag = (float)drag, Lift = (float)lift },
        };
        var record = new EffectPartRecord(part);
        var run = Run(part, 3, default, Blowing(0), 1);
        Span<EffectMoment> moments = stackalloc EffectMoment[EffectMemory.MaxMoments];
        var places = new double3[20];
        var velocities = new double3[20];
        var start = run.Draw(0, 1, default, moments);
        for (uint i = 0; i < places.Length; i++)
        {
            var born = EffectParticles.At(record, start, moments[..(int)start.Moments], i);
            (places[i], velocities[i]) = (Double(born.Place), Double(born.Velocity));
        }

        const double Fine = 1.0 / 2_400;
        for (var t = 0.0; t < seconds - (Fine / 2); t += Fine)
        {
            var wind = Blowing(t + (Fine / 2));
            run.Advance(Fine, default, Up, Up, wind, 1);
            for (var i = 0; i < places.Length; i++)
            {
                var half = velocities[i] + (((Up * lift) + ((wind - velocities[i]) * drag)) * (Fine / 2));
                places[i] += half * Fine;
                velocities[i] += ((Up * lift) + ((wind - half) * drag)) * Fine;
            }
        }

        var end = run.Draw(0, 1, default, moments);
        for (uint i = 0; i < places.Length; i++)
        {
            var now = EffectParticles.At(record, end, moments[..(int)end.Moments], i);
            Assert.True((Double(now.Place) - places[i]).Length() < 0.003, $"Particle {i} is at {now.Place}, not {places[i]}.");
            Assert.True((Double(now.Velocity) - velocities[i]).Length() < 0.003, $"Particle {i} goes {now.Velocity}, not {velocities[i]}.");
        }

        static double3 Blowing(double t) => new(2 + Math.Sin(3 * t), 0, t < 1.3 ? -1 : 4);
    }

    // An Effect carried along a line: what follows stays at the thing and leans back against its way, and what doesn't stays where it
    // was born. Lasting particles always stay at the thing, and a wind leans them too.
    [Theory]
    [InlineData(BirthKind.PerSecond, 1f)]
    [InlineData(BirthKind.PerSecond, 0f)]
    [InlineData(BirthKind.Lasting, 1f)]
    public void What_follows_stays_at_the_thing_and_the_rest_where_it_was_born(BirthKind kind, float follow)
    {
        var part = new EffectPart("part") { Births = new(kind, 10), Opacity = 1, Motion = new() { Speed = 0.5, Follow = follow, Wind = 0.5f, Drag = 100 } };
        var record = new EffectPartRecord(part);
        var run = Run(part, 1, default, default, 1);
        Span<EffectMoment> moments = stackalloc EffectMoment[EffectMemory.MaxMoments];
        for (var frame = 1; frame <= 180; frame++)
        {
            run.Advance(Step, new double3(2 * frame * Step, 0, 0), Up, Up, new double3(0, 0, 1), 1);
        }

        var draw = run.Draw(0, 1, default, moments);
        var seen = 0;
        for (uint slot = 0; slot < draw.Slots; slot++)
        {
            var particle = EffectParticles.At(record, draw, moments[..(int)draw.Moments], slot);
            if (particle.Fade > 0)
            {
                seen++;
                var age = kind == BirthKind.Lasting ? 0 : particle.Life;
                Assert.Equal(6 - (2 * age * (1 - follow)), particle.Place.X, 0.02f);
                Assert.Equal(-2 * follow, particle.Velocity.X, 0.02f);
                Assert.Equal(0.5f, particle.Velocity.Z, 0.02f);
            }
        }

        Assert.InRange(seen, 9, 11);
    }

    // Fewer are a part of the same ones: a smaller share, as at Low or far away, only leaves particles out and moves none, a tenth
    // of the share is a tenth of the particles, and the last of what lasts, such as a candle's one flame, goes last.
    [Fact]
    public void A_smaller_share_leaves_out_and_changes_nothing_else()
    {
        Gen.Select(Gen.Double[0, 1], Gen.Double[0, 1], Gen.Int[1, 200], Gen.Int[0, 2], Gen.Int[0, 1_000]).Sample((a, b, number, which, seed) =>
        {
            var kind = (BirthKind)which;
            var (less, more) = (Math.Min(a, b), Math.Max(a, b));
            var part = new EffectPart("part") { Births = new(kind, number), Life = 2, Opacity = 1, Motion = new() { Speed = 1 } };
            var record = new EffectPartRecord(part);
            var run = Run(part, seed, default, default, 1);
            Span<EffectMoment> moments = stackalloc EffectMoment[EffectMemory.MaxMoments];
            for (var frame = 0; frame < 60; frame++)
            {
                run.Advance(Step, default, Up, Up, default, 1);
            }

            var few = run.Draw(0, less, default, moments);
            var many = run.Draw(0, more, default, moments);
            var (shown, all) = (0.0, 0.0);
            for (uint slot = 0; slot < few.Slots; slot++)
            {
                var small = EffectParticles.At(record, few, moments[..(int)few.Moments], slot);
                var large = EffectParticles.At(record, many, moments[..(int)many.Moments], slot);
                var full = EffectParticles.At(record, many with { Share = 1 }, moments[..(int)many.Moments], slot);
                Assert.InRange(small.Fade, 0, large.Fade);
                Assert.True(small.Fade == 0 || small with { Fade = large.Fade } == large);
                (shown, all) = (shown + small.Fade, all + full.Fade);
            }

            Assert.InRange(shown, (less * all) - (0.06 * all) - 1.5, (less * all) + (0.06 * all) + 1.5);
            Assert.True(kind != BirthKind.Lasting || less < 0.001 || EffectParticles.At(record, few, moments[..(int)few.Moments], 0).Fade > 0);
        }, iter: 400);
    }

    // Flames on a ring stand all around what is in it: each on the rim, leaning in, the first before it as the eye sees it, and no gap
    // much wider than they'd have if set by hand.
    [Theory]
    [InlineData(5)]
    [InlineData(9)]
    public void A_ring_has_no_large_gap_leans_in_and_starts_before_the_eye(int count)
    {
        var part = new EffectPart("part") { Births = Births.Lasting(count), From = BirthPlace.Ring(0.5) with { FacesEye = true }, Opacity = 1, Motion = new() { Speed = 1, Spread = -0.5f } };
        Span<EffectMoment> moments = stackalloc EffectMoment[EffectMemory.MaxMoments];
        for (var seed = 0; seed < 20; seed++)
        {
            var eye = new double3(3 * Math.Cos(seed), 2, 3 * Math.Sin(seed));
            var draw = Run(part, seed, default, default, 1).Draw(0, 1, eye, moments);
            var around = new List<double>();
            for (uint i = 0; i < count; i++)
            {
                var (place, velocity, _, _, _, _, _, _) = EffectParticles.At(new EffectPartRecord(part), draw, moments[..(int)draw.Moments], i);
                place += new Vector3((float)eye.X, (float)eye.Y, (float)eye.Z);
                Assert.True(i > 0 || ((place.X * eye.X) + (place.Z * eye.Z)) / (0.5 * 3) > 0.94);
                Assert.True((place.X * velocity.X) + (place.Z * velocity.Z) <= 0 && velocity.Y > 0.8f);
                Assert.Equal(0.5, new Vector2(place.X, place.Z).Length(), 1e-4);
                around.Add(Math.Atan2(place.Z, place.X) / (2 * Math.PI));
            }

            around.Sort();
            Assert.InRange(around.Zip([.. around.Skip(1), around[0] + 1], (a, b) => b - a).Max(), 0, 2.0 / count);
        }
    }

    // What flickers stays within a tenth of its brightness and 2 cm of its place, whatever a Recipe asks for: more could harm a player, or
    // draw a light's shadow maps anew each Frame. It wavers without a jump, in the first second as after a year, and the same for all
    // who ask with one Seed.
    [Fact]
    public void A_flicker_stays_within_its_bounds_and_never_jumps()
    {
        Gen.Select(Gen.Double[0, 6], Gen.Double[0, 5], Gen.Double[0, 5], Gen.Double[0, 40_000_000], Gen.Int[0, 1_000]).Sample((rate, depth, shift, from, seed) =>
        {
            var flicker = new Flicker((float)rate, (float)depth, (float)shift);
            var (low, high, before) = (float.MaxValue, float.MinValue, flicker.At(Seed.From((ulong)seed), from));
            for (var i = 1; i <= 300; i++)
            {
                var seconds = from + (i * Step);
                var now = flicker.At(Seed.From((ulong)seed), seconds);
                (low, high) = (Math.Min(low, now), Math.Max(high, now));
                Assert.InRange(MathF.Abs(now - before), 0, 0.045f);
                Assert.InRange(flicker.ShiftAt(Seed.From((ulong)seed), seconds).Length(), 0, Flicker.MaxShift);
                before = now;
            }

            Assert.InRange(high - low, 0, Flicker.MaxDepth + 1e-5f);
        }, iter: 300);
    }

    // Every starting Recipe can be drawn, goes on without allocating, and is over when it says so.
    [Fact]
    public void Starting_Recipes_run_without_allocating_and_end()
    {
        foreach (var recipe in (EffectRecipe[])[EffectRecipes.FootDust, EffectRecipes.Sparks, EffectRecipes.Candle, EffectRecipes.Torch, EffectRecipes.Campfire()])
        {
            Assert.All(recipe.Lights, light => light.Validate());
            var strength = 1.0;
            var records = recipe.Parts.Select(p => new EffectPartRecord(p)).ToArray();
            var run = new EffectRun(recipe);
            run.Start(Seed.From(5), default, Up, Up, new double3(1, 0, 0), 1);
            Assert.InRange(Alive(), 1, 200);
            Allocations.AssertNone(() => Alive(), runs: 100);

            // Stopped: nothing is born any more, what lives goes on to its end, and what lasts fades.
            strength = 0;
            for (var frame = 0; frame < 240; frame++)
            {
                Alive();
            }

            Assert.Equal(0, Alive());
            Assert.True(run.IsOver);

            int Alive()
            {
                Span<EffectMoment> moments = stackalloc EffectMoment[EffectMemory.MaxMoments];
                run.Advance(Step, default, Up, Up, new double3(3, 0, 0), strength);
                var alive = 0;
                for (var i = 0; i < run.Parts; i++)
                {
                    var draw = run.Draw(i, 1, default, moments);
                    for (uint slot = 0; slot < draw.Slots; slot++)
                    {
                        alive += EffectParticles.At(records[i], draw, moments[..(int)draw.Moments], slot).Fade > 0 ? 1 : 0;
                    }
                }

                return alive;
            }
        }
    }

    private static EffectRun Run(EffectPart part, int seed, double3 place, double3 wind, double strength)
    {
        var run = new EffectRun(new EffectRecipe { Parts = [part] });
        run.Start(Seed.From((ulong)seed), place, Up, Up, wind, strength);
        return run;
    }

    private static double3 Double(Vector3 v) => new(v.X, v.Y, v.Z);
}
