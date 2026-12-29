using System.Globalization;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.UI;
using CaelithasEngine.Universe;

namespace CaelithasKingdoms.Game;

// The stone walkers of the morning: an Authority moves them (WalkerSystem), and this draws them. Used after DawnFeature, so
// that a Frame reads the player's new place, and before the renderer. Only when there are walkers: a game without them hosts
// no Authority and pays nothing.
internal sealed class WalkerFeature(int count, bool hasStructures, bool stopForPlayer) : Feature
{
    private const string Flag = "--walkers";
    private const string Push = ":push";

    // How many a game without a flag has.
    private const int Usual = 3;

    public override string UseCall => "Use(new WalkerFeature(count, hasStructures, stopForPlayer))";

    public override ProcessRoles Roles => ProcessRoles.Client;

    // --walkers 3, or --walkers 3:push for ones that don't stop for the player. A command line that says nothing of them has none, so that runs that measure, capture or test stay as they
    // are; only a game started without any flag has the usual ones.
    public static (int Count, bool StopForPlayer) Read(IReadOnlyList<string> args)
    {
        var hasFlags = false;
        for (var i = 0; i < args.Count; i++)
        {
            hasFlags |= args[i].StartsWith("--", StringComparison.Ordinal);
            if (args[i] == Flag)
            {
                var value = i + 1 < args.Count ? args[i + 1] : "";
                var pushes = value.EndsWith(Push, StringComparison.Ordinal);
                return int.TryParse(pushes ? value.AsSpan(0, value.Length - Push.Length) : value, NumberStyles.None, CultureInfo.InvariantCulture, out var walkers) && walkers <= WalkerRules.Most
                    ? (walkers, !pushes)
                    : throw new ArgumentException($"{Flag} needs how many walk, 0 to {WalkerRules.Most}, such as {Flag} 3, or {Flag} 3{Push} for ones that don't stop for the player, not '{value}'.", nameof(args));
            }
        }

        return (hasFlags ? 0 : Usual, true);
    }

    protected override void Validate(FeatureCheck check) => check.Require<AuthorityFeature>("UseAuthority()");

    protected override void Start(GameContext game)
    {
        var rules = new WalkerRules(DawnWorld.Generate(DawnRecipe.Sample), count, hasStructures, stopForPlayer);
        game.Authority.Add(new WalkerSystem(game.Authority.World, rules));
        var draw = new WalkerDraw(game, rules);
        game.Client.Add(draw);
        game.Services.Add(draw);
    }
}

internal static class WalkerFeatures
{
    // None leaves the game as it is without them: no Authority, no World and no Tick.
    public static EngineAppBuilder UseWalkers(this EngineAppBuilder builder, int count, bool hasStructures, bool stopForPlayer) =>
        count == 0 ? builder : builder.UseAuthority().Use(new WalkerFeature(count, hasStructures, stopForPlayer));
}

// Owned by the main thread. Allocates nothing in a Frame once every stone has its mesh.
internal sealed class WalkerDraw : IFrameSystem, IDisposable
{
    // The stones' texture: the weathered face of a loose stone, made for one repeat a metre.
    private const float MetresPerTile = 1;
    private const int TextureSize = 1024;

    private readonly GameContext _game;
    private readonly WalkerRules _rules;
    private readonly long _delay;
    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<RockRecipe, MeshBundle> _requests;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _materialRequests;
    private readonly Dictionary<UInt128, MeshBundle> _made = [];
    private MaterialTextures? _maps;
    private Material? _stone;
    private readonly PlayerState[] _player = new PlayerState[1];
    private readonly Drawn[] _walkers;
    private DawnScene? _scene;
    private bool _asked;
    private readonly int _meshesToMake;
    private int _meshes;
    private int _morning;
    private bool _wasPlaying;

    public WalkerDraw(GameContext game, WalkerRules rules)
    {
        (_game, _rules) = (game, rules);

        // Two Ticks ago, so that there is a newer state to blend towards even when a Tick starts late.
        _delay = 2 * game.Time.TimestampFrequency / game.Authority.TicksPerSecond;
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = GenerationBand.Assets, ScratchBytes = 64 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.Walkers"), pool: game.Generation);
        _requests = _scheduler.Add(new StoneGenerator(), new Sink<RockRecipe, MeshBundle>((key, stone) => _made[key] = stone));
        _materialRequests = _scheduler.Add(new MaterialTextureGenerator(), new Sink<MaterialRecipe, MaterialTextures>((_, maps) => _maps = maps), MaterialTextures.Codec);
        _walkers = [.. rules.Bodies.Select(body => new Drawn(body, _requests.Generator))];
        _meshesToMake = _walkers.Sum(static walker => walker.Meshes.Length);
    }

    // Whether they are drawn: a measurement's segment compares the walk without (Walkers=false). They go on unseen.
    public bool IsShown { get; set; } = true;

    // How many walkers are drawn.
    public int CountShown => IsShown ? _walkers.Length : 0;

    // Whether every stone has its mesh.
    public bool IsMade => _meshes == _meshesToMake;

    // A walker's stones as the renderer has them; null is one that isn't drawn.
    public ReadOnlySpan<MeshInstance?> StonesOf(int walker) => _walkers[walker].Stones;

    [HotPath]
    public void Frame(in FrameContext frame)
    {
        _scene ??= _game.Services.TryGet<DawnScene>(out var found) ? found : null;
        var scene = _scene!;
        var isPlaying = scene is { IsActive: true, IsOnBody: false };
        _morning += isPlaying && !_wasPlaying ? 1 : 0;
        _wasPlaying = isPlaying;
        Tell(scene, isPlaying, frame.Timestamp);
        if (!isPlaying || !scene.IsAtHome)
        {
            Clear();
            return;
        }

        Make();
        if (!IsShown)
        {
            Clear();
            return;
        }

        // Until the Authority has begun this morning its rows are the last one's: the walkers stand where that ended.
        var seen = _rules.Walkers.Read(frame.Timestamp - _delay);
        if (seen.Epoch != _morning)
        {
            return;
        }

        foreach (ref readonly var to in seen.To)
        {
            var from = to;
            foreach (ref readonly var row in seen.From)
            {
                if (row.Walker.Id == to.Walker.Id)
                {
                    from = row;
                    break;
                }
            }

            Draw(_walkers[to.Walker.Id], WalkerState.Between(from, to, seen.Part), scene);
        }
    }

    public void Dispose()
    {
        Clear();
        _scheduler.Dispose();
    }

    private void Tell(DawnScene scene, bool isPlaying, long timestamp)
    {
        double3 feet = default;
        if (isPlaying && scene.IsAtHome)
        {
            var direction = scene.MarkWalk().Direction;
            feet = direction * (_rules.World.Ground.Radius + _rules.World.Ground.Sample(direction).Height);
        }

        _player[0] = new PlayerState(feet, isPlaying ? _morning : 0, !scene.IsAtHome || scene.IsHeld || _game.Ui.Current is not null);
        _rules.Player.Write(timestamp, _player);
    }

    // Asks for the stones once the morning is on, and makes one mesh a Frame of those that have come.
    private void Make()
    {
        if (!_asked)
        {
            _asked = true;
            _materialRequests.Request(MaterialRecipe.From(MaterialTemplate.FieldStone, Seed.From(61), TextureSize), 0, out _);
            foreach (var body in _rules.Bodies)
            {
                foreach (var rock in body.Rocks)
                {
                    _requests.Request(rock, -1, out _);
                }
            }
        }

        if (IsMade)
        {
            return;
        }

        _scheduler.Integrate();
        if (_maps is null)
        {
            return;
        }

        _stone ??= _game.Rendering.CreateMaterial(_maps);
        foreach (var walker in _walkers)
        {
            for (var i = 0; i < walker.Meshes.Length; i++)
            {
                if (walker.Meshes[i] is null && _made.TryGetValue(walker.Keys[i], out var bundle))
                {
                    walker.Meshes[i] = _game.Rendering.CreateMesh(bundle, [_stone]);
                    _meshes++;
                    return;
                }
            }
        }
    }

    [HotPath]
    private void Draw(Drawn walker, in WalkerState now, DawnScene scene)
    {
        var (at, heading, speed, turnRate) = (now.Walker.Direction, now.Walker.Heading, now.Walker.Speed, now.Walker.TurnRate);
        var motion = new CreatureMotion(at / at.Length(), heading, speed, turnRate, now.Looks ? now.LookAt : null);

        // By the walkers' own time, which stands still when they do.
        walker.Driver.Advance(_rules.World.Ground, motion, Math.Max(0, now.Age - walker.Age));
        walker.Age = now.Age;
        var frame = scene.View!.Camera.Position.Frame;
        for (var i = 0; i < walker.Body.Stones.Length; i++)
        {
            var stone = walker.Body.Stones[i];
            if (walker.Meshes[stone.Rock] is not { } mesh)
            {
                continue;
            }

            var (position, rotation) = walker.Driver.Pose.Place(stone.Bone, stone.Offset, stone.Turn);
            var place = new UniversePosition(frame, position);
            if (walker.Stones[i] is not { } instance)
            {
                instance = walker.Stones[i] = _game.Rendering.AddMesh(mesh, place);
                instance.Scale = stone.Scale;
            }

            (instance.Position, instance.Rotation) = (place, rotation);
        }

        // It is in the player's way where it is seen.
        scene.Player.PutWalker(now.Walker.Id, walker.Body.Physics, new UniversePosition(frame, walker.Driver.Pose.Origin), walker.Driver.Pose.Axes);
        foreach (ref readonly var foot in walker.Driver.Feet)
        {
            if (foot.IsDown)
            {
                _game.Rendering.GrassContacts.TryAdd(new GrassContact(new UniversePosition(frame, foot.Position), default, walker.FootRadius));
            }
        }
    }

    // Takes the stones out of the renderer and out of the player's way; their meshes stay for the next morning.
    private void Clear()
    {
        _scene?.Player.TakeWalkers();
        foreach (var walker in _walkers)
        {
            for (var i = 0; i < walker.Stones.Length; i++)
            {
                if (walker.Stones[i] is { } instance)
                {
                    _game.Rendering.RemoveMesh(instance);
                    walker.Stones[i] = null;
                }
            }
        }
    }

    private sealed class Drawn
    {
        public Drawn(StoneWalker body, Generator<RockRecipe, MeshBundle> generator)
        {
            Body = body;
            Driver = new GaitDriver(body.Skeleton, body.Gait);
            Meshes = new Mesh?[body.Rocks.Length];
            Keys = [.. body.Rocks.Select(rock => generator.Key(rock))];
            Stones = new MeshInstance?[body.Stones.Length];

            // About as wide as a foot of its size.
            FootRadius = 0.24f * body.Skeleton.Bones[0].Position.Y;
        }

        public StoneWalker Body { get; }

        public GaitDriver Driver { get; }

        public Mesh?[] Meshes { get; }

        public UInt128[] Keys { get; }

        public MeshInstance?[] Stones { get; }

        public float FootRadius { get; }

        public double Age { get; set; }
    }

    // A walker's stone: a rock with texture coordinates, its masks turned into what its Material's colour is multiplied by.
    private sealed class StoneGenerator : Generator<RockRecipe, MeshBundle>
    {
        private static readonly Vector3 Moss = new(0.3f, 0.5f, 0.16f);
        private readonly RockGenerator _rocks = new();

        public override string Id => "kingdoms-walker-stone";

        public override int Version => _rocks.Version;

        public override MeshBundle Generate(in RockRecipe recipe, in GenContext context)
        {
            // Each stone from a place of its own: some lighter, some darker, some warmer.
            var (light, warm) = ((float)recipe.Seed.At(101).ToUnitDouble(), (float)recipe.Seed.At(102).ToUnitDouble());
            var stone = new Vector3(1, 0.97f - (0.05f * warm), 0.94f - (0.16f * warm)) * (0.62f + (0.38f * light));
            return _rocks.Generate(recipe, context).WithBoxUvs(MetresPerTile).Recolour(vertex => Paint(vertex.Color, stone));
        }

        // Mossy where it faces up at rest, darker in cavities and on alternate strata.
        private static uint Paint(uint masks, Vector3 stone)
        {
            var (up, cavity, layer) = ((masks & 0xFF) / 255f, ((masks >> 8) & 0xFF) / 255f, (masks >> 16) & 1);
            var colour = Vector3.Lerp(stone, Moss, Math.Clamp((up - 0.88f) / 0.12f, 0, 1) * 0.8f) * (1 - (cavity * 0.6f) - (layer * 0.1f));
            return Byte(colour.X) | (Byte(colour.Y) << 8) | (Byte(colour.Z) << 16) | 0xFF00_0000u;

            static uint Byte(float value) => (uint)Math.Clamp(MathF.Round(value * 255), 0, 255);
        }
    }

    private sealed class Sink<TRecipe, TOutput>(Action<UInt128, TOutput> take) : IGenerationSink<TRecipe, TOutput>
        where TRecipe : struct, IRecipe
    {
        public void Integrate(UInt128 key, in TRecipe recipe, TOutput output) => take(key, output);
    }
}
