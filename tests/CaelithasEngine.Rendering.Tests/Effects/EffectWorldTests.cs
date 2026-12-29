using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Rendering.Effects;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CsCheck;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Rendering.Tests.Effects;

// What a View draws of all the Effects that go on, without a GPU.
public sealed class EffectWorldTests
{
    private static readonly EffectRecipe Smoke = new()
    {
        Parts =
        [
            new("smoke")
            {
                Births = Births.PerSecond(60), Life = (3, 5), From = BirthPlace.Disc(0.5), Width = [(0, 0.6), (1, 3)], Opacity = 0.5,
                Motion = new() { Speed = (0.5, 1.5), Spread = 0.4f, Lift = 0.8f },
            },
        ],
    };

    // Wherever the camera stands, in the middle of the smoke too, and however many fires smoke: at no place do the puffs lie over one
    // another more than two and a half times as often as the Quality allows, where the few that are left happen to crowd (2.1 at most
    // over 40,000 places of a model). And where the limit leaves some out, it is a tenth to six tenths of what is allowed on the mean:
    // 21 runs had 0.18 to 0.40, as much of the smoke lies outside the View. From afar nothing is left out.
    [Fact]
    public void No_place_of_the_camera_breaks_the_fill_limit()
    {
        List<double> places = [], thinned = [];
        Gen.Select(Gen.Int[1, 12], Gen.Double[0, 12], Gen.Double[0, 6], Gen.Double[-3, 3], Gen.Int[0, 3]).Sample((count, away, up, across, which) =>
        {
            var quality = (EffectQuality)which;
            var (content, time) = Content();
            var world = new EffectWorld(content);
            for (var i = 0; i < count; i++)
            {
                world.Add(Smoke, new UniversePosition(default, new double3(1.5 * (i % 4), 0, -1.5 * (i / 4))));
            }

            Play(world, time, 6);
            places.Add(Screens(world, new double3(across, up, away), quality) / EffectWorld.Of(quality).Screens);
            Assert.InRange(places[^1], 0, 2.5);
            if (IsThinned(world, new double3(across, up, away), quality))
            {
                thinned.Add(places[^1]);
            }
        }, iter: 60, threads: 1);
        TestContext.Current.TestOutputHelper?.WriteLine($"thinned at {thinned.Count} of {places.Count}, {thinned.Average():0.00} of the limit there");
        Assert.InRange(thinned.Average(), 0.1, 0.6);

        // Nor does it leave much less than it allows, however much there is: twelve fires' smoke cut down to a hundredth.
        var (crowded, minutes) = Content();
        var crowd = new EffectWorld(crowded);
        for (var i = 0; i < 12; i++)
        {
            crowd.Add(Smoke, new UniversePosition(default, new double3(1.5 * ((i % 4) - 1.5), 0, -1.5 * (i / 4))));
        }

        Play(crowd, minutes, 6);
        Assert.InRange(Screens(crowd, new double3(0, 2, 5), EffectQuality.Low), 0.2, 2.5);

        var (still, clock) = Content();
        var one = new EffectWorld(still);
        one.Add(Smoke, default);
        Play(one, clock, 6);
        Assert.Equal(60.0 * 4, Living(one, EffectQuality.High), 25.0);
        Assert.Equal(0.4 * Living(one, EffectQuality.High), Living(one, EffectQuality.Low), 25.0);

        static double Living(EffectWorld world, EffectQuality quality)
        {
            var shown = 0.0;
            Each(world, new double3(0, 2, 60), quality, (_, particle, _) => shown += particle.Fade);
            return shown;
        }
    }

    // The farthest is drawn first, each with its parts in the Recipe's order; when there is no more room the farthest are left out;
    // a burst is over by itself, a stopped Effect when its last puff is gone, and both give their room back.
    [Fact]
    public void The_nearest_are_drawn_last_and_what_is_over_makes_room()
    {
        var (content, time) = Content();
        var world = new EffectWorld(content);
        var pair = new EffectRecipe
        {
            Parts = [new("first") { Births = Births.Once(4_000), Life = 1, Width = 0.01 }, new("second") { Births = Births.Once(1), Life = 1, Width = 0.01 }],
        };
        for (var i = 0; i < 12; i++)
        {
            Assert.True(world.TryBurst(pair, new UniversePosition(default, new double3(0, 0, -10 - i)), default));
        }

        var smoke = world.Add(Smoke, new UniversePosition(default, new double3(0, 0, -5)));
        Play(world, time, 0.1);
        var order = new List<(double Distance, uint Part)>();
        Each(world, default, EffectQuality.High, (draw, _, distance) =>
        {
            if (order.Count == 0 || order[^1] != (distance, draw.Part))
            {
                order.Add((distance, draw.Part));
            }
        });
        Assert.Equal(8 * 2, order.Count(o => o.Distance >= 10));
        Assert.Equal(17, order.Max(o => o.Distance));
        Assert.Equal(order, order.OrderByDescending(o => o.Distance).ThenBy(o => o.Part));
        Assert.Equal(5, order[^1].Distance);

        Play(world, time, 1.1);
        Assert.Equal(1, world.Count);
        smoke.Stop();
        Play(world, time, 4);
        Assert.False(smoke.IsOver);
        Play(world, time, 1.2);
        Assert.True(smoke.IsOver);
        Assert.Equal(0, world.Count);

        // What goes on has no end of its own, so it is no burst; and a full world says no instead of throwing one out.
        Assert.Throws<ArgumentException>(() => world.TryBurst(Smoke, default, default));

        // One colour that is no number would spread over the whole picture, so none gets that far.
        var bad = new Vector3(0.5f, float.NaN, 0.5f);
        Assert.Throws<ArgumentException>(() => world.Add(Smoke with { Parts = [Smoke.Parts[0] with { Color = bad }] }, default));
        Assert.Throws<ArgumentException>(() => world.Add(Smoke with { Parts = [Smoke.Parts[0] with { Glow = Glow.Of(new(-1, 0, 0), 5) }] }, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EffectBurst { Tint = bad });
        Assert.Throws<ArgumentOutOfRangeException>(() => smoke.Tint = bad);
        for (var i = 0; i < EffectWorld.MaxEffects; i++)
        {
            Assert.True(world.TryBurst(EffectRecipes.FootDust, default, default));
        }

        Assert.False(world.TryBurst(EffectRecipes.FootDust, default, default));
    }

    // Shelter: the wind carries the smoke of a fire that half of it reaches half as far.
    [Fact]
    public void An_Effect_takes_its_share_of_the_wind()
    {
        Assert.Equal(0, Drifted(0), 0.1);
        Assert.Equal(0.5, Drifted(0.5) / Drifted(1), 0.05);
        Assert.InRange(Drifted(1), 3, 20);

        static double Drifted(double share)
        {
            var (content, time) = Content();
            content.Wind = new Wind(default, double3.UnitX, 5, 0);
            var world = new EffectWorld(content);
            world.Add(Smoke, default).Wind = share;
            Play(world, time, 6);
            var (sum, count) = (0.0, 0);
            Each(world, new double3(0, 2, 60), EffectQuality.High, (_, particle, _) => (sum, count) = (sum + particle.Place.X, count + 1));
            return sum / count;
        }
    }

    private static (ViewContent, FakeTimeProvider) Content()
    {
        var time = new FakeTimeProvider();
        return (new ViewContent { Time = time }, time);
    }

    // Whether the limit leaves out some of what the Quality would show.
    private static bool IsThinned(EffectWorld world, double3 eye, EffectQuality quality)
    {
        var share = 1f;
        Each(world, eye, quality, (draw, _, _) => share = draw.Draw.Share);
        return share < 0.99f * EffectWorld.Of(quality).Share;
    }

    private static void Play(EffectWorld world, FakeTimeProvider time, double seconds)
    {
        for (var t = 0.0; t < seconds; t += 0.05)
        {
            world.Advance(0);
            time.Advance(TimeSpan.FromSeconds(0.05));
        }

        world.Advance(0);
    }

    // How many screens its particles cover together, as the shader fades those near the eye.
    private static double Screens(EffectWorld world, double3 eye, EffectQuality quality)
    {
        var screens = 0.0;
        var projection = ViewOf(eye).Projection;
        Each(world, eye, quality, (_, particle, _) =>
        {
            var depth = -(double)particle.Place.Z;
            if (depth > 0.2 && Math.Abs(particle.Place.X) * projection.X < depth && Math.Abs(particle.Place.Y) * projection.Y < depth)
            {
                var near = Math.Clamp((depth - 0.2 - (0.6 * particle.Width)) / ((0.8 * particle.Width) + 0.05), 0, 1);
                screens += particle.Fade * near * Math.Min(particle.Width * particle.Height * projection.X * projection.Y / (4 * depth * depth), 1);
            }
        });
        return screens;
    }

    // Every particle that shows, in the order drawn and with its Effect's distance, in the axes of a camera that looks along -z.
    private static void Each(EffectWorld world, double3 eye, EffectQuality quality, Action<EffectDrawRecord, EffectParticle, double> each)
    {
        var parts = new EffectPartRecord[EffectWorld.MaxParts];
        foreach (var known in world.Recipes)
        {
            for (var i = 0; i < known.Rows.Length; i++)
            {
                parts[known.Rows[i]] = new EffectPartRecord(known.Recipe.Parts[i]);
            }
        }

        var lists = new EffectLists(new EffectDrawRecord[EffectWorld.MaxDraws], new EffectMoment[EffectWorld.MaxMoments], new EffectJob[EffectWorld.MaxJobs]);
        var view = world.Draw(0, ViewOf(eye), 1080, quality, 1, ref lists);
        Assert.Equal(lists.ParticleCount, view.Particles);
        var next = 0u;
        foreach (var draw in lists.Draws[..lists.DrawCount])
        {
            Assert.Equal(next, draw.FirstParticle);
            next += draw.Draw.Slots;
            var moments = lists.Moments.Slice((int)draw.FirstMoment, (int)draw.Draw.Moments);
            var distance = Math.Round((double)moments[^1].Place.Length());
            for (uint slot = 0; slot < draw.Draw.Slots; slot++)
            {
                var particle = EffectParticles.At(parts[draw.Part], draw.Draw, moments, slot);
                if (particle.Fade > 0)
                {
                    each(draw, particle, distance);
                }
            }
        }
    }

    private static CameraView ViewOf(double3 eye) => new(new Camera { Position = new UniversePosition(default, eye) }, 16.0 / 9);
}
