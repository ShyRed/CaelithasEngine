using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

// The wind on a Foliage vertex (FoliageWind, the CPU mirror of wind.slang): slice 17's bars in
// docs/plans/m3-slices-rendering.md, that the displacement is bounded by the stiffness weights and continuous in time.
public sealed class FoliageWindTests
{
    // Any vertex inside a mesh of any height, any Wind Word and normal, any wind, time, phase and stiffness.
    private static readonly Gen<Sway> Sways = Gen.Select(
        Gen.Float[-1, 1].Array[3], Gen.Float[-1, 1].Array[3], Gen.Float[0, 1].Array[4], Gen.Float[0, 6.2831853f],
        Gen.Select(Gen.Float[0, 40], Gen.Float[0, 1], Gen.Float[0, FoliageWind.Period], Gen.Float[0, 1], Gen.Float[0, 10], Gen.Float[0.1f, 40]),
        (p, n, word, angle, wind) =>
        {
            var height = wind.Item6;
            return new Sway(
                new float3(p[0] * height, (p[1] + 1) * 0.5f * height, p[2] * height),
                Normalize(new float3(n[0], n[1], n[2] + 1e-3f)),
                new float4(word[0], word[1], word[2], word[3]),
                new float3(MathF.Cos(angle), 0, MathF.Sin(angle)),
                FoliageWind.Strength(wind.Item1),
                wind.Item2,
                wind.Item3,
                wind.Item4,
                FoliageWind.Response(wind.Item5),
                height);
        });

    // No vertex moves further than the margin the cull grows a Foliage mesh's sphere by, so the frustum and the pyramid
    // never drop a swaying leaf that shows.
    [Fact]
    public void The_wind_moves_a_vertex_no_further_than_the_cull_margin_its_mesh_grows_by()
    {
        Sways.Sample(
            sway =>
            {
                var moved = Length(sway.At(sway.Time) - sway.Position);
                var margin = FoliageWind.Margin(sway.Strength, sway.Gusts, sway.Response, sway.Height);
                Assert.True(moved <= (margin * 1.0001f) + 1e-5f, $"Moved {moved} m with a margin of {margin} m.");
            },
            iter: 20_000);
    }

    // A vertex moves no faster than its fastest wave allows, across the period's wrap too, where the shader's clock
    // starts again: every wave's frequency is a whole number of cycles per period.
    [Fact]
    public void The_wind_moves_a_vertex_continuously_in_time_and_across_the_wrap_of_its_clock()
    {
        const float Step = 1e-3f;
        Sways.Sample(
            sway =>
            {
                var margin = FoliageWind.Margin(sway.Strength, sway.Gusts, sway.Response, sway.Height);

                // The flutter's 224 cycles a period is the fastest wave; a product of two waves at most doubles it.
                var speed = 4 * MathF.PI * (224 / FoliageWind.Period) * margin;
                var next = (sway.Time + Step) % FoliageWind.Period;
                var moved = Length(sway.At(next) - sway.At(sway.Time));
                Assert.True(moved <= (speed * Step * 1.01f) + 1e-4f, $"Moved {moved} m in {Step} s at t = {sway.Time}, a bound of {speed * Step} m.");

                var wrap = Length(sway.At(FoliageWind.Period - (Step / 2)) - sway.At(Step / 2));
                Assert.True(wrap <= (speed * Step * 1.01f) + 1e-4f, $"Moved {wrap} m across the wrap, a bound of {speed * Step} m.");
            },
            iter: 20_000);
    }

    // The grass's travelling gusts (GrassWind, grass.slang's gust field): a gust moves downwind at GrassWind.Speed times
    // the wind's speed, the field stays between 0 and 1, and neither the wind clock's wrap nor the field's own makes a
    // blade's gust jump, as a blade samples the field at its root less the integrated offset.
    // The trees' one wind follows the weather's: as far in one Frame as in sixty, the short way round, and through a calm into a wind that blows against it.
    [Theory]
    [InlineData(8, 80)]
    [InlineData(8, 179)]
    [InlineData(5, 180)]
    [InlineData(0, 0)]
    public void The_wind_goes_over_into_another_by_the_short_way_at_any_Frame_rate(float speed, double turn)
    {
        var (sin, cos) = Math.SinCos(turn * Math.PI / 180);
        var (from, goal) = (new Wind(default, new double3(3, 0, 0), 5, 0.3f), new Wind(default, new double3(cos, sin, 0), speed, 0.6f));
        var (once, often, side) = (from.Towards(goal, 2), from, 0.0);
        for (var frame = 0; frame < 120; frame++)
        {
            often = often.Towards(goal, 1 / 60.0);
            side = Math.Min(side, often.Direction.Y);
        }

        Assert.True((once.Direction - often.Direction).Length() < 1e-5 && Math.Abs(once.Speed - often.Speed) < 1e-4 && Math.Abs(once.Gusts - often.Gusts) < 1e-4, $"{once} in one step, {often} in 120.");
        Assert.InRange(side, -1e-9, 0);
        Assert.Equal((goal, goal), (from.Towards(goal, 1_000).Towards(goal, 0), from.Towards(goal, 0, settles: 0)));
        Assert.InRange(Wind.Still.Towards(goal, 1).Speed, speed * 0.2f, speed * 0.25f);
    }

    [Fact]
    public void Grass_gusts_travel_downwind_and_never_jump_at_the_clock_or_the_field_wrapping()
    {
        Gen.Select(Gen.Float[-500, 500], Gen.Float[-500, 500], Gen.Double[0, GrassWind.Period], Gen.Double[0, 20], Gen.Double[0, FoliageWind.Period])
            .Sample(
                (x, y, offset, speed, clock) =>
                {
                    var point = new float2(x, y);
                    var gust = GrassWind.Gust(point - new float2((float)offset, 0));
                    Assert.InRange(GrassWind.Factor(0.5f, gust), 0.5f, 1.5f);
                    Assert.InRange(gust, 0f, 1f);

                    // A short step later, across the clock's wrap or not, the offset has moved by the wind's distance.
                    const double Step = 0.01;
                    var later = (clock + Step) % FoliageWind.Period;
                    var step = GrassWind.Step(clock, later);
                    Assert.Equal(Step, step, 1e-9);
                    var moved = GrassWind.Advance(offset, speed, step);
                    var expected = speed * GrassWind.Speed * Step / GrassWind.Cell;
                    var travelled = (moved - offset + GrassWind.Period) % GrassWind.Period;
                    Assert.Equal(expected, travelled, 1e-9);

                    // The gust the offset carried there is the one that stood a field's travel upwind, and a whole
                    // period of offset, as the wrap leaves, changes nothing.
                    var carried = GrassWind.Gust(point + new float2((float)travelled, 0) - new float2((float)(offset + travelled), 0));
                    Assert.Equal(gust, carried, 1e-3f);
                    var wrapped = GrassWind.Gust(point - new float2((float)(offset - GrassWind.Period), 0));
                    Assert.Equal(gust, wrapped, 1e-3f);
                },
                iter: 20_000);
    }

    private static float3 Normalize(float3 v) => v * (1 / Length(v));

    private static float Length(float3 v) => MathF.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));

    private readonly record struct Sway(
        float3 Position, float3 Normal, float4 Word, float3 Direction, float Strength, float Gusts, float Time, float Phase, float Response, float Height)
    {
        public float3 At(float time) =>
            FoliageWind.Displaced(Position, Normal, Word, Direction, Strength, Gusts, time, Phase, Response, Height);
    }
}
