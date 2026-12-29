using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

/// <summary>An Effect a run can show ahead of the player.</summary>
public enum ShownEffect
{
    /// <summary>None.</summary>
    None,

    /// <summary><see cref="EffectRecipes.FootDust"/>.</summary>
    Dust,

    /// <summary><see cref="EffectRecipes.Sparks"/>.</summary>
    Sparks,

    /// <summary>Smoke that fills the whole View, more of it than any Quality draws: what the fill limit costs.</summary>
    Smoke,

    /// <summary><see cref="EffectRecipes.Candle"/>, at the height of a table.</summary>
    Candle,

    /// <summary><see cref="EffectRecipes.Torch"/>, as high as another player would carry one.</summary>
    Torch,
}

// The morning's Effects: dust under the player's feet where the ground is dry or bare, and one a run asks to see (--effect). Owned by
// the main thread.
internal sealed class SampleEffects(Renderer renderer)
{
    // Between two steps, metres, and the speed from which a step raises all it can.
    private const double Stride = 0.75;
    private const double Fastest = 5;

    // Ground less than this over a liquid beside it is damp, metres.
    private const double Damp = 0.3;

    // Between two bursts of the one a run asks for, seconds.
    private const double Every = 0.5;

    // Dust of dry earth, for a run at home.
    private static readonly Vector3 Earth = EffectRecipes.DustOf(new(0.13f, 0.10f, 0.075f));

    // Grey smoke of a wet fire, so wide and thick that the fill limit thins it out at every Quality.
    private static readonly EffectRecipe Smoke = new()
    {
        Parts =
        [
            new("smoke")
            {
                Births = Births.PerSecond(120), From = BirthPlace.Disc(1.5), Life = (3, 6),
                Motion = new() { Speed = (0.2, 1), Spread = 0.8f, Lift = 0.4f, Drag = 0.8f, Wind = 0.2f },
                Width = [(0, 0.8), (1, 3.5)], Color = new(0.55f), Opacity = [(0, 0), (0.15, 0.5), (1, 0)],
            },
        ],
    };

    // The one that goes on, and which it is.
    private Effect? _lasting;
    private ShownEffect _which;
    private EffectRecipe? _dust;
    private GroundByClass? _grounds;
    private double _walked;
    private double _wait;

    public ShownEffect Shown { get; set; }

    // Whether there is something to show or to take away.
    public bool IsShowing => Shown != ShownEffect.None || _lasting is not null;

    // Where it shows, metres ahead of the player.
    public double Ahead { get; set; }

    // One that shows nothing, while the picture is still closed: the first Effect makes what draws them.
    public void Start(FrameId frame) => renderer.TryBurst(EffectRecipes.FootDust, new UniversePosition(frame, default), new() { Strength = 0 });

    // The player came to another world, whose ground looks like this: its dust falls as its weight and air have it.
    public void Arrive(OtherWorld? world, GroundByClass? grounds) =>
        (_dust, _grounds) = world is not null && grounds is not null ? (Of(world.Body.Pressure < DawnScene.LeastAir, world.Pull), grounds) : (null, null);

    // A step each stride, where the last one ended; none that raises dust in a liquid or on its damp rim.
    public void Walk(double metres, double speed, ISurface ground, FrameId frame, double3 up)
    {
        _walked += metres;
        if (_walked >= Stride)
        {
            _walked %= Stride;
            if (_dust is not { } dust || DustAt(ground, up) is not { } colour)
            {
                return;
            }

            var height = ground.Sample(up).Height;
            if (ground.SampleLiquid(up).DepthAt(height - Damp) <= 0)
            {
                renderer.TryBurst(dust, new UniversePosition(frame, up * (ground.Radius + height)), new() { Up = up, Tint = colour, Strength = Math.Clamp(speed / Fastest, 0.3, 1) });
            }
        }
    }

    // The one a run asks for, over and over.
    public void Show(double seconds, ISurface surface, UniversePosition ground, double3 up)
    {
        if (_lasting is not null && _which != Shown)
        {
            renderer.RemoveEffect(_lasting);
            _lasting = null;
        }

        if (_lasting is null && (Shown is ShownEffect.Smoke or ShownEffect.Candle or ShownEffect.Torch))
        {
            var (recipe, height) = Shown switch { ShownEffect.Smoke => (Smoke, 0), ShownEffect.Candle => (EffectRecipes.Candle, 0.9), _ => (EffectRecipes.Torch, 1.5) };
            (_lasting, _which) = (renderer.AddEffect(recipe, new UniversePosition(ground.Frame, ground.Offset + (up * height))), Shown);
            _lasting.Up = up;
        }

        _wait -= seconds;
        if (Shown is ShownEffect.None or ShownEffect.Smoke or ShownEffect.Candle or ShownEffect.Torch || _wait > 0)
        {
            return;
        }

        _wait = Every;
        if (Shown == ShownEffect.Dust)
        {
            renderer.TryBurst(_dust ?? EffectRecipes.FootDust, ground, new() { Up = up, Tint = DustAt(surface, up) ?? Earth });
        }
        else
        {
            renderer.TryBurst(EffectRecipes.Sparks, new UniversePosition(ground.Frame, ground.Offset + (up * 0.9)), new() { Up = up });
        }
    }

    // Of the ground's own colour, where its class is a dusty one; null where grass, snow, rock or damp ground raises none.
    private Vector3? DustAt(ISurface ground, double3 up) =>
        _grounds is { } grounds && ground.SampleClass(up) is { } here && WorldGrounds.IsDusty(here.Name)
            ? EffectRecipes.DustOf(new Vector3(grounds[here.Name].Colour.X, grounds[here.Name].Colour.Y, grounds[here.Name].Colour.Z))
            : null;

    // Without air nothing hangs in it: every grain flies like a stone and comes down again.
    private static EffectRecipe Of(bool airless, double gravity)
    {
        if (!airless)
        {
            return EffectRecipes.FootDust;
        }

        return EffectRecipes.FootDust with
        {
            Parts = [.. EffectRecipes.FootDust.Parts.Select(part => part with { Life = (0.7, 1.4), Height = null, Motion = part.Motion with { Drag = 0, Lift = (float)-gravity, Spread = 0.9f, Speed = (0.5, 1.3) } })],
        };
    }
}
