using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;

namespace CaelithasKingdoms.Game;

// One kind of the scene's horses (HomeHorses), whole: body, coat, mane and tail, and eyes. Made once, in the background, and shown as often as one likes (HorseShown). Owned by the main thread.
internal sealed class WholeHorse : IDisposable
{
    // As its open ears and nostrils need.
    private const float Fineness = 1.6f;

    private readonly GameContext _game;
    private readonly HomeHorses _shared;
    private readonly GenerationScheduler _scheduler;
    private MeshBundle? _body;
    private MeshBundle? _eyes;
    private Mesh? _bodyMesh;
    private Mesh? _hairMesh;
    private Mesh? _eyeMesh;

    public WholeHorse(GameContext game, HomeHorses shared, HorseKind kind, double metres)
    {
        (_game, _shared, Kind, Priority) = (game, shared, kind, NearContent.Priority(metres, NearContent.Horse));
        // On several threads: at this fineness its mesh takes one of them 12 seconds, most of it asking how far each point of a grid is from the body.
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = NearContent.Band, Team = true, ScratchBytes = 128 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.Horse"), pool: game.Generation);
        var sink = new Sink(this);
        _scheduler.Add(new AnimalGenerator(), sink).Request(kind.Recipe, Priority, out _);

        // With hair the plan's own tail is only the core of it, and the eyes have their sockets.
        _scheduler.Add(new AnimalMeshGenerator(), sink).Request(new AnimalMeshRecipe(kind.Recipe, kind.Coat) { Fineness = Fineness, Hair = kind.Hair, Eyes = AnimalEyes.Horse }, Priority, out _);
        _scheduler.Add(new HairGenerator(), sink).Request(new HairRecipe(kind.Recipe, kind.Hair, kind.Coat), Priority, out _);
        _scheduler.Add(new AnimalEyeGenerator(), sink).Request(new AnimalEyeRecipe(kind.Recipe, AnimalEyes.Horse, kind.Coat), Priority, out _);
    }

    public HorseKind Kind { get; }

    // In the Generation pool's queue, for what it wears too.
    public float Priority { get; }

    // Null until it is made.
    public Animal? Animal { get; private set; }

    // Its skeleton is what a pose is for: the animal's bones first, and the hair's after them. Null until it is made.
    public HairBundle? Hair { get; private set; }

    // Whether it can be shown.
    public bool IsReady => _bodyMesh is not null;

    // Each Frame until it is ready: takes what is made, and puts it on the GPU once all of it is there, so that no horse is ever seen without its hair.
    public void Make()
    {
        if (IsReady)
        {
            return;
        }

        _shared.Make();
        _scheduler.Integrate();
        if (Animal is null || Hair is not { } hair || _body is not { } body || _eyes is not { } eyes || _shared.Coat is not { } coat || _shared.Strands is not { } strands)
        {
            return;
        }

        var rendering = _game.Rendering;
        _hairMesh = rendering.CreateMesh(hair.Mesh, [strands]);

        // By AnimalEyeGenerator's slots: the wet ball, and lids that wear the coat.
        _eyeMesh = rendering.CreateMesh(eyes, [new Material { Roughness = 0.08f }, coat]);
        _bodyMesh = rendering.CreateMesh(body, [coat]);
    }

    // How one of them swings mane, tail and ears; each with another seed, or they flutter in step. stops: how small on the screen it no longer does.
    public SwingingChains? Swing(Seed seed, float stops = 0) => Animal is { } animal && Hair is { } hair && ChainPlan.Of(animal, hair) is { } plan
        ? new SwingingChains(hair.Skeleton, hair.Names, plan with { SwitchScreenHeight = stops }, seed) : null;

    // How one of them goes by the clips. Null until its hair and the clips are there.
    public Task<GaitDriver>? Drive() => Hair is { } hair ? _shared.Drive(hair) : null;

    // One of them to show.
    public HorseShown Show() => _bodyMesh is { } body && _hairMesh is { } hair && _eyeMesh is { } eyes && Animal is { } animal
        ? new HorseShown(_game.Rendering, body, hair, eyes, animal.Skeleton.Bones.Length) : throw new InvalidOperationException("The horse isn't made yet: wait for IsReady.");

    // After all that show it.
    public void Dispose()
    {
        _bodyMesh?.Dispose();
        _hairMesh?.Dispose();
        _eyeMesh?.Dispose();
        _scheduler.Dispose();
        (_bodyMesh, _hairMesh, _eyeMesh) = (null, null, null);
    }

    private sealed class Sink(WholeHorse horse) : IGenerationSink<AnimalRecipe, Animal>, IGenerationSink<AnimalMeshRecipe, MeshBundle>, IGenerationSink<HairRecipe, HairBundle>,
        IGenerationSink<AnimalEyeRecipe, MeshBundle>
    {
        public void Integrate(UInt128 key, in AnimalRecipe recipe, Animal output) => horse.Animal = output;

        public void Integrate(UInt128 key, in AnimalMeshRecipe recipe, MeshBundle output) => horse._body = output;

        public void Integrate(UInt128 key, in HairRecipe recipe, HairBundle output) => horse.Hair = output;

        public void Integrate(UInt128 key, in AnimalEyeRecipe recipe, MeshBundle output) => horse._eyes = output;
    }
}

// One whole horse in the picture: its three meshes, which one pose moves. It holds no more than that; whose body it is, a ride's or a herd's, is their own affair.
internal sealed class HorseShown(Renderer rendering, Mesh body, Mesh hair, Mesh eyes, int bones) : IDisposable
{
    private readonly MeshInstance?[] _parts = new MeshInstance?[3];

    // Body, hair and eyes as the renderer has them; null until it is put somewhere.
    public ReadOnlySpan<MeshInstance?> Parts => _parts;

    // How much later than the rest of the picture it goes over to coarser Detail Levels (MeshInstance.DetailBias): below 0 is later.
    public float DetailBias { get; set; }

    // Where it is and how it stands. The pose is for the hair's skeleton (WholeHorse.Hair), which begins with the animal's bones.
    [HotPath]
    public void Put(UniversePosition at, Pose pose)
    {
        Put(0, body, at, pose, pose.Bones[..bones]);
        Put(1, hair, at, pose, pose.Bones);
        Put(2, eyes, at, pose, pose.Bones[..bones]);
    }

    public void Dispose()
    {
        foreach (ref var part in _parts.AsSpan())
        {
            if (part is { } shown)
            {
                rendering.RemoveMesh(shown);
                part = null;
            }
        }
    }

    [HotPath]
    private void Put(int part, Mesh mesh, UniversePosition at, Pose pose, ReadOnlySpan<BoneTransform> posed)
    {
        var shown = _parts[part] ??= rendering.AddMesh(mesh, at);
        (shown.Position, shown.Rotation) = (at, pose.Axes);
        shown.DetailBias = DetailBias;
        shown.SetPose(posed);
    }
}
