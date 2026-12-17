using System.Globalization;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Rendering;

namespace CaelithasKingdoms.Game;

// The morning's Frame System and its Scripted Run steps. Used before UseRendering(), so the morning moves the camera,
// the light and Universe Time before the renderer draws the Frame.
internal sealed class DawnFeature : Feature
{
    private const long Minute = 60_000_000;

    public DawnScene? Scene { get; private set; }

    public override string UseCall => "Use(new DawnFeature())";

    public override ProcessRoles Roles => ProcessRoles.Client;

    protected override void Start(GameContext game)
    {
        Scene = new DawnScene(game);
        game.Client.Add(Scene);
        var scene = Scene;
        game.ScriptedRun.AddStep("--settle", () => new SettleStep(game, scene));
        game.ScriptedRun.AddStep("--until", value => new UntilStep(scene, value), example: "moonrise+40m");
        game.ScriptedRun.AddStep("--face", value => new FaceStep(scene, value), example: "255");
        game.ScriptedRun.AddStep("--advance", value => new AdvanceStep(scene, value), example: "150");
        game.ScriptedRun.AddStep("--measure", value => new MeasureStep(game, scene, value), example: "60:out/forest-walk.json");
    }

    // --settle: holds Universe Time while the terrain streams and the ground textures, the model, the stars and the
    // forest (its Assets, Impostors and every Node in reach) arrive, then while the exposure closes on what it meters,
    // and lets it run again. Screenshots after it see the same Frame
    // on any machine. Held still, the scene meters one target, which adaptation nears exponentially with a time
    // constant of at most 1.5 s (ExposureMeter.Adapt): a step under 0.0001 EV a Frame leaves the EV within
    // 0.0001 · 1.5 s / Frame time of it, 0.0006 EV at the Scripted Run's 4 Frames a second, however long streaming took.
    // While streaming or the stars hold it, it is Waiting: how many Frames that takes depends on the machine (about 13 s
    // of Generation at a 165 Hz panel's Frame rate on an RTX 3070 laptop), so a test's fixed-step clock stands still
    // and only the exposure's Frames spend the run's --timeout.
    private sealed class SettleStep(GameContext game, DawnScene scene) : IScriptedStep
    {
        private const double StillStep = 0.0001;

        private int _quiet;
        private int _still;
        private double _ev = double.NaN;

        public StepStatus Advance()
        {
            if (!scene.IsActive)
            {
                return StepStatus.Failed("--settle needs the morning: Play first, as in --press Key/Enter.");
            }

            scene.IsHeld = true;
            var terrain = scene.Terrain!;
            _quiet = terrain.Stats is { Requested: 0, Integrated: 0 } && IsResident(scene) && scene.Forest is null or { IsSettled: true } ? _quiet + 1 : 0;
            var ev = game.Rendering.Exposure.Ev100;
            _still = _quiet >= 3 && Math.Abs(ev - _ev) < StillStep ? _still + 1 : 0;
            _ev = ev;
            if (_quiet < 3 || !scene.HasStars)
            {
                return StepStatus.Waiting;
            }

            if (_still < 10)
            {
                return StepStatus.Running;
            }

            scene.IsHeld = false;
            return StepStatus.Done;
        }

        private static bool IsResident(DawnScene scene)
        {
            var material = scene.Terrain!.Material!;
            foreach (var layer in (ReadOnlySpan<CaelithasEngine.Rendering.Terrain.TerrainLayer>)[material.Shore, material.Flat, material.Steep])
            {
                if (!Settled(layer.Colour) || !Settled(layer.Normal))
                {
                    return false;
                }
            }

            var model = scene.ModelMesh;
            return model.HasFailed || (model.IsReady && model.Value.IsResident);
        }

        private static bool Settled(CaelithasEngine.Core.Assets.Handle<CaelithasEngine.Rendering.Streaming.Texture> texture) =>
            texture.HasFailed || (texture.IsReady && texture.Value.ResidentLevel == 0);
    }

    // --face 255: turns the player to face that azimuth, in degrees clockwise from north; 255 faces the forest's hill.
    private sealed class FaceStep : IScriptedStep
    {
        private readonly DawnScene _scene;
        private readonly double _azimuth;

        public FaceStep(DawnScene scene, string value)
        {
            _scene = scene;
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _azimuth) || !double.IsFinite(_azimuth))
            {
                throw new ArgumentException($"--face needs an azimuth in degrees, such as --face 255, not '{value}'.", nameof(value));
            }
        }

        public StepStatus Advance()
        {
            if (!_scene.IsActive)
            {
                return StepStatus.Failed("--face needs the morning: Play first, as in --press Key/Enter.");
            }

            _scene.Face(_azimuth);
            return StepStatus.Done;
        }
    }

    // --advance 150: moves the player that many metres ahead on the ground in one Frame, where a run would take too
    // many Frames, such as on a software renderer.
    private sealed class AdvanceStep : IScriptedStep
    {
        private readonly DawnScene _scene;
        private readonly double _metres;

        public AdvanceStep(DawnScene scene, string value)
        {
            _scene = scene;
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _metres) || !double.IsFinite(_metres))
            {
                throw new ArgumentException($"--advance needs a distance in metres, such as --advance 150, not '{value}'.", nameof(value));
            }
        }

        public StepStatus Advance()
        {
            if (!_scene.IsActive)
            {
                return StepStatus.Failed("--advance needs the morning: Play first, as in --press Key/Enter.");
            }

            _scene.Move(_metres);
            return StepStatus.Done;
        }
    }

    // --until moonrise+40m: runs until Universe Time reaches that many minutes after (or before, with -) the moonrise or
    // sunrise of the morning.
    private sealed class UntilStep : IScriptedStep
    {
        private readonly DawnScene _scene;
        private readonly bool _sunrise;
        private readonly long _offset;

        public UntilStep(DawnScene scene, string value)
        {
            _scene = scene;
            var sign = value.IndexOfAny(['+', '-']);
            var name = sign < 0 ? value : value[..sign];
            var minutes = 0L;
            if (name is not ("moonrise" or "sunrise")
                || (sign >= 0 && !(value.EndsWith('m') && long.TryParse(value[sign..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out minutes))))
            {
                throw new ArgumentException($"--until needs moonrise or sunrise and minutes, such as --until moonrise+40m or --until sunrise-5m, not '{value}'.", nameof(value));
            }

            _sunrise = name == "sunrise";
            _offset = minutes * Minute;
        }

        public StepStatus Advance()
        {
            if (_scene.World is not { } world)
            {
                return StepStatus.Failed("--until needs the morning: Play first, as in --press Key/Enter.");
            }

            var target = (_sunrise ? world.Plan.Sunrise : world.Plan.Moonrise).Microseconds + _offset;
            return _scene.Now.Microseconds >= target ? StepStatus.Done : StepStatus.Running;
        }
    }
}
