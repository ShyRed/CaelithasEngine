using Brutal.Numerics;
using CaelithasEngine.Rendering.Lights;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Tests.Lights;

/// <summary>Which local lights cast shadows and which faces of their cubes draw (LocalShadows), Frame by Frame without a GPU.</summary>
public sealed class LocalShadowsTests
{
    private const double Frame = 1.0 / 60;

    private readonly LocalShadows _shadows = new();
    private readonly List<LocalLight> _lights = [];
    private readonly List<LightPlace> _places = [];

    // Two torches carried past each other before the camera, with room for one: each lights more than the other in turn, a
    // little more for a while. The shadow changes hands once, only after it has faded out, and never jumps.
    [Fact]
    public void Lights_that_pass_each_other_hand_the_shadow_over_once_and_without_a_jump()
    {
        var settings = LocalShadowSettings.Of(LocalShadowQuality.Medium, ShadowQuality.High, software: false);
        Add(new double3(3, 0, 0), 1);
        Add(new double3(9, 0, 0), 0.1);
        var changes = 0;
        var last = (Slot: -1, Share: 0f);
        for (var f = 0; f < 900; f++)
        {
            // The nearer one's share of the light falls as the other's rises, wavering as hands do.
            var t = f / 900.0;
            var waver = 0.1 * Math.Sin(f * 0.7);
            _places[0] = new LightPlace(new double3(3 + (6 * t), 0, 0), 1 - (0.9 * t) + waver);
            _places[1] = new LightPlace(new double3(9 - (6 * t), 0, 0), 0.1 + (0.9 * t) - waver);
            Step(settings);
            var now = _lights[0].ShadowSlot >= 0 ? 0 : _lights[1].ShadowSlot >= 0 ? 1 : last.Slot;
            var share = now < 0 ? 0 : _lights[now].ShadowShare;
            if (now != last.Slot)
            {
                changes++;
                Assert.Equal(0f, share);
                Assert.InRange(last.Share, 0f, 0.1f);
            }
            else
            {
                Assert.InRange(Math.Abs(share - last.Share), 0f, 0.1f);
            }

            last = (now, share);
        }

        Assert.Equal(2, changes);
        Assert.Equal((1, 1f), last);
    }

    // A fire that stands draws each side once and then nothing, however it flickers, until something near it moves: then
    // only the sides it is on. A torch that is carried draws anew every Frame, and at Low, where only what stands casts,
    // it has no shadow until it is put down.
    [Fact]
    public void A_standing_light_draws_again_only_the_sides_where_something_moved()
    {
        var settings = LocalShadowSettings.Of(LocalShadowQuality.Low, ShadowQuality.Low, software: false);
        Add(new double3(0, 0, 0), 1);
        var drawn = 0;
        for (var f = 0; f < 120; f++)
        {
            _places[0] = new LightPlace(new double3(0.02 * Math.Sin(f), 0.02 * Math.Cos(f), 0), 1);
            var faces = Step(settings);
            Assert.InRange(faces, 0, settings.Faces);
            drawn += faces;
        }

        Assert.Equal(LocalShadows.Faces, drawn);
        Assert.Equal(1f, _lights[0].ShadowShare);

        _shadows.Touch(new double3(5, 0, 0), 0.5);
        _shadows.Touch(new double3(0, 60, 0), 1);
        Assert.Equal(1, Enumerable.Range(0, 10).Sum(_ => Step(settings)));
        _shadows.Touch(new double3(4, 4, 0), 0.5);
        Assert.Equal(2, Enumerable.Range(0, 10).Sum(_ => Step(settings)));

        for (var f = 0; f < 60; f++)
        {
            _places[0] = new LightPlace(new double3(0.1 * f, 0, 0), 1);
            Step(settings);
        }

        Assert.Equal(-1, _lights[0].ShadowSlot);
        for (var f = 0; f < 120; f++)
        {
            Step(settings);
        }

        Assert.Equal((0, 1f), (_lights[0].ShadowSlot, _lights[0].ShadowShare));
    }

    // More lights carried than one Frame can draw: each gets its shadow all the same, and at a walk no side in view is
    // drawn from farther behind than the receivers' slack covers. A light just lit that stands gets its turn, too.
    [Theory]
    [InlineData(4, 0)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    public void Every_light_gets_its_shadow_however_many_are_carried(int carried, int standing)
    {
        const double WalkStep = 1.4 * Frame;
        var settings = LocalShadowSettings.Of(LocalShadowQuality.Ultra, ShadowQuality.High, software: false);
        for (var i = 0; i < carried + standing; i++)
        {
            Add(new double3(0, 10 * i, 0), 1);
        }

        var drawnAt = new double3[LocalShadows.MostLights * LocalShadows.Faces];
        for (var f = 0; f < 120; f++)
        {
            for (var i = 0; i < carried; i++)
            {
                _places[i] = new LightPlace(new double3(WalkStep * f, 10 * i, 0), 1);
            }

            Step(settings, face => drawnAt[(face.Slot * LocalShadows.Faces) + face.Face] = _shadows.CentreOf(face.Slot));
            for (var i = 0; f > 60 && i < _lights.Count; i++)
            {
                for (var face = 0; face < LocalShadows.Faces; face++)
                {
                    var behind = (drawnAt[(_lights[i].ShadowSlot * LocalShadows.Faces) + face] - _places[i].Centre).Length();
                    Assert.True(behind < 0.06, $"Frame {f}: side {face} of light {i} was drawn {behind * 100:0.0} cm away.");
                }
            }
        }

        Assert.All(_lights, light => Assert.Equal(1f, light.ShadowShare));
    }

    private void Add(double3 at, double weight)
    {
        _lights.Add(new LocalLight(new UniversePosition(default, at)) { Reach = 25 });
        _places.Add(new LightPlace(at, weight));
    }

    // One Frame in which a View sees every side; how many faces it drew.
    private int Step(in LocalShadowSettings settings, Action<LightFace>? drawn = null)
    {
        _shadows.Choose(settings, _lights, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_places), Frame);
        for (var s = 0; s < LocalShadows.MostLights; s++)
        {
            for (var face = 0; face < LocalShadows.Faces && _shadows.Holds(s); face++)
            {
                _shadows.See(s, face);
            }
        }

        _shadows.Plan();
        var faces = _shadows.Drawn.Length;
        foreach (var face in _shadows.Drawn)
        {
            drawn?.Invoke(face);
        }

        _shadows.Recorded();
        return faces;
    }
}
