using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Helms;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Staffs;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// The guard before the ruined tower (HomeGuard): breathes, shifts their weight, looks round, and at the player who comes near. Their helm is a mesh of its own on the head's bone, the right hand holds a spear
// that stands beside them (StaffHand), and a comrade's hat lies on the bench. Made on the host's Generation pool. Owned by the main thread; once they stand, a Frame allocates nothing.
internal sealed class TowerGuard : IDisposable
{
    // From how near they look at the player, and until how far, in metres.
    private const double Near = 7;
    private const double Leaves = 9;

    // Posed every Frame up to here and every fourth one up to there; beyond they stand as they are, a few pixels tall, and their shadow rests too.
    private const double Close = 25;
    private const double Far = 90;
    private const int Skipped = 4;

    // They stand by the tower.
    private static readonly float Priority = NearContent.Priority(HomeTower.Sample.Ahead, NearContent.Person);

    // About as wide as a boot.
    private const float FootRadius = 0.12f;

    // They breathe, stand on one leg and then on the other, and now and then look round to one side or the other, seldom twice the same way.
    private static readonly RestPlan Watch = new()
    {
        Breath = new RestBreath(),
        Weight = new RestWeight { Feet = (0.025f, 0.05f, 0.2f) },
        Movements =
        [
            new([HumanoidBones.Neck], [Glance(0.8f, 0.05f), Glance(-0.8f, 0.02f), Glance(0.45f, 0), Glance(-0.5f, 0.08f), Glance(0.6f, -0.05f), Glance(-0.35f, -0.03f)], Every: (5, 14)) { Hold = (1, 3), Back = 0.8f },
        ],
    };

    private readonly GameContext _game;
    private readonly PersonClothes _clothes;
    private readonly FrameId _body;
    private readonly HomeGuard _place;
    private readonly ISurface _ground;
    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<HumanMeshRecipe, MeshBundle> _bodies;
    private readonly GeneratorRequests<HelmRecipe, MeshBundle> _helms;
    private readonly UInt128 _hatKey;
    private readonly List<Mesh> _meshes = [];
    private readonly List<MeshInstance> _shown = [];
    private Human? _human;
    private MeshBundle? _made;
    private MeshBundle? _helm;
    private MeshBundle? _hat;
    private MeshBundle? _spear;
    private StaffHand? _hand;
    private GaitDriver? _stands;
    private RestMovements? _rest;
    private PoseLayers? _layers;
    private (int Bone, Vector3 Offset) _on;
    private bool _hasAsked;
    private bool _hasStood;
    private bool _looks;
    private bool _visible = true;
    private int _level;
    private int _frame;
    private double _owed;

    public TowerGuard(GameContext game, PersonClothes clothes, FrameId body, HomeGuard place, ISurface ground)
    {
        (_game, _clothes, _body, _place, _ground) = (game, clothes, body, place, ground);
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = NearContent.Band, ScratchBytes = 64 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.Guard"), pool: game.Generation);
        var sink = new Sink(this);
        _bodies = _scheduler.Add(new HumanMeshGenerator(), sink);
        _helms = _scheduler.Add(new HelmGenerator(), sink);
        _hatKey = _helms.Generator.Key(HomeGuard.Hat);
        _helms.Request(HomeGuard.Hat, Priority, out _);
        _scheduler.Add(new StaffGenerator(), sink).Request(HomeGuard.Spear, Priority, out _);
        _scheduler.Add(new HumanGenerator(), sink).Request(HomeGuard.Person, Priority, out _);
    }

    // The place the player can't walk through: a body as wide as shoulders.
    public UniversePosition Place => new(_body, _place.Feet);

    // Whether they stand there, or nobody is to see them.
    public bool IsWhole => _shown.Count > 0 || !_visible || _level >= MeshBundle.LevelCount;

    // Off while the player is on another world.
    public bool Visible
    {
        get => _visible;
        set
        {
            _visible = value;
            if (!value)
            {
                Take();
            }
        }
    }

    // Once a Frame, before the renderer draws. eye: the player's, from the body's centre. level: the finest Detail Level of people to draw; past the last, none.
    [HotPath]
    public void Frame(double3 eye, int level, double seconds)
    {
        if (level != _level)
        {
            Take();
            DisposeMeshes();
            _level = level;
        }

        if (!_visible || level >= MeshBundle.LevelCount || !Make())
        {
            return;
        }

        foreach (var foot in _stands!.Pose.Skeleton.Legs)
        {
            _game.Rendering.GrassContacts.TryAdd(new GrassContact(new UniversePosition(_body, _stands.Pose.Place(foot.Foot, default, Quaternion.Identity).Position), default, FootRadius));
        }

        var distance = (eye - _place.Feet).Length();
        var looked = _looks;
        _looks = distance < (_looks ? Leaves : Near);
        if (_looks && !looked)
        {
            _rest!.Stop();
        }

        _owed += seconds;
        if (distance > Far || (distance > Close && ++_frame % Skipped != 0))
        {
            _owed = Math.Min(_owed, 1);
            return;
        }

        Stand(_looks ? eye : null, _owed);
        _owed = 0;
    }

    public void Dispose()
    {
        Take();
        _scheduler.Dispose();
        DisposeMeshes();
    }

    private void Stand(double3? lookAt, double seconds)
    {
        _stands!.Advance(_ground, new CreatureMotion(_place.Feet, _place.Heading, Speed: 0, LookAt: lookAt), seconds);
        var pose = _stands.Pose;

        // Watchful, on both legs, while somebody is near.
        var often = lookAt is null ? 1 : 0;
        _rest!.Stand(pose, seconds, often);
        _rest.Apply(pose, seconds, often);
        _layers!.Apply(pose, seconds);
        _hand!.Apply(pose, seconds);
        var (guard, helm) = (_shown[0], _shown[1]);
        guard.SetPose(pose.Bones);
        var (at, turn) = pose.Place(_on.Bone, _on.Offset, Quaternion.Identity);
        (helm.Position, helm.Rotation) = (new UniversePosition(_body, at), turn);
        _shown[3].Rotation = _hand.Staff.Turn;
    }

    // Whether all of it is there; hands it to the renderer once it is.
    private bool Make()
    {
        if (_shown.Count > 0)
        {
            return true;
        }

        var known = _human;
        _scheduler.Integrate();
        if (_stands is null && known is { } human)
        {
            // Each in a Frame of its own after the one their bones came in, which has other things arriving.
            if (_hasAsked)
            {
                Rig(human);
            }
            else
            {
                Ask(human);
            }

            return false;
        }

        if (_stands is null || _made is null || _helm is null || _hat is null || _spear is null || _clothes.Wool is not { } wool || _clothes.Leather is not { } leather || _clothes.Quilted is not { } quilted || _clothes.Metal is not { } metal || _clothes.Wood is not { } wood)
        {
            return false;
        }

        // One mesh a Frame, as each is packed on the main thread; but all at once for another Graphics Quality, or they would be gone meanwhile.
        var renderer = _game.Rendering;
        while (_meshes.Count < 4)
        {
            _meshes.Add(_meshes.Count switch
            {
                // By HumanMeshGenerator's slots and the collar's own.
                0 => renderer.CreateMesh(_made, [wool, _clothes.Eyes, leather, quilted], finestLevel: _level),
                1 => renderer.CreateMesh(_helm, [metal], finestLevel: _level),
                2 => renderer.CreateMesh(_hat, [metal], finestLevel: _level),

                // By StaffGenerator's slots.
                _ => renderer.CreateMesh(_spear, [metal, wood], finestLevel: _level),
            });
            if (!_hasStood)
            {
                return false;
            }
        }

        _stands!.Advance(_ground, new CreatureMotion(_place.Feet, _place.Heading, Speed: 0), 0);
        _shown.Add(renderer.AddMesh(_meshes[0], Place));
        _shown[0].Rotation = _stands.Pose.Axes;
        _shown.Add(renderer.AddMesh(_meshes[1], Place));
        var hat = _place.HatAt;
        _shown.Add(renderer.AddMesh(_meshes[2], new UniversePosition(_body, hat.Origin)));

        // As somebody put it down: turned a little.
        _shown[2].Rotation = CaelithasEngine.Universe.Rotation.Compose(Turn(hat), CaelithasEngine.Universe.Rotation.About(new double3(0, 1, 0), 0.9));
        _hand!.Stand(_stands.Pose, _place.Heading, _ground);
        _shown.Add(renderer.AddMesh(_meshes[3], new UniversePosition(_body, _hand.Staff.Foot)));
        _shown[3].Rotation = _hand.Staff.Turn;
        Stand(null, 0);
        _hasStood = true;
        return true;
    }

    private static doubleQuat Turn(in HomeSite site)
    {
        var axes = new Matrix4x4(
            (float)site.X.X, (float)site.X.Y, (float)site.X.Z, 0, (float)site.Y.X, (float)site.Y.Y, (float)site.Y.Z, 0,
            (float)site.Z.X, (float)site.Z.Y, (float)site.Z.Z, 0, 0, 0, 0, 1);
        var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(axes));
        return new doubleQuat(turn.X, turn.Y, turn.Z, turn.W);
    }

    private void Take()
    {
        foreach (var instance in _shown)
        {
            _game.Rendering.RemoveMesh(instance);
        }

        _shown.Clear();
    }

    private void DisposeMeshes()
    {
        foreach (var mesh in _meshes)
        {
            mesh.Dispose();
        }

        _meshes.Clear();
    }

    // Neck and head share the turn: to the left, and down, in radians.
    private static Clip Glance(float turn, float down)
    {
        var seconds = 0.35 + (0.4 * Math.Abs(turn));
        return new ClipDraft("glance", seconds)
            .Turn(HumanoidBones.Neck, 0, Quaternion.Identity).Turn(HumanoidBones.Neck, seconds, To(0.4f))
            .Turn(HumanoidBones.Head, 0, Quaternion.Identity).Turn(HumanoidBones.Head, seconds, To(0.6f)).Build();

        Quaternion To(float share) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, share * turn) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, share * down);
    }

    // The left arm off the skirt and a little bent, as nobody's hangs straight, and its hand at ease.
    private static Clip Hanging(Human human)
    {
        var draft = new ClipDraft("at ease", seconds: 1);
        draft.Turn(HumanoidBones.LeftUpperArm, 0, About(Vector3.UnitZ, 0.13f) * About(Vector3.UnitX, 0.06f));
        draft.Turn(HumanoidBones.LeftLowerArm, 0, About(Vector3.UnitX, -0.28f));
        return HandPose.Relaxed.AddTo(draft, 0, human.Skeleton, human.Names, isLeft: true).Build();

        static Quaternion About(Vector3 axis, float angle) => Quaternion.CreateFromAxisAngle(axis, angle);
    }

    // By their bones, what they wear: the helm has their head's size.
    private void Ask(Human human)
    {
        _hasAsked = true;
        _clothes.AskForGuard(Priority);
        var look = HomeGuard.Look(human);
        _on = look.Helm!.Value.On(human.Skeleton, human.Names);
        _bodies.Request(new HumanMeshRecipe(HomeGuard.Person, look), Priority, out _);
        _helms.Request(look.Helm.Value, Priority, out _);
    }

    // What moves those bones.
    private void Rig(Human human)
    {
        _stands = new GaitDriver(human.Skeleton, human.Gait);
        _rest = new RestMovements(human.Skeleton, human.Names, Watch, HomeGuard.Person.Seed);
        _layers = new PoseLayers(human.Skeleton, human.Names);
        _layers.Add(HumanoidBones.LeftUpperArm).Play(Hanging(human), fade: 0);
        _hand = new StaffHand(human, StaffHand.RadiusOf(HomeGuard.Spear, human));
        _layers.Add(HumanoidBones.RightUpperArm).Play(_hand.Arm, fade: 0);
    }

    private sealed class Sink(TowerGuard guard) : IGenerationSink<HumanRecipe, Human>, IGenerationSink<HumanMeshRecipe, MeshBundle>, IGenerationSink<HelmRecipe, MeshBundle>, IGenerationSink<StaffRecipe, MeshBundle>
    {
        public void Integrate(UInt128 key, in HumanRecipe recipe, Human output) => guard._human = output;

        public void Integrate(UInt128 key, in HumanMeshRecipe recipe, MeshBundle output) => guard._made = output;

        public void Integrate(UInt128 key, in HelmRecipe recipe, MeshBundle output) => (guard._helm, guard._hat) = key == guard._hatKey ? (guard._helm, output) : (output, guard._hat);

        public void Integrate(UInt128 key, in StaffRecipe recipe, MeshBundle output) => guard._spear = output;
    }
}
