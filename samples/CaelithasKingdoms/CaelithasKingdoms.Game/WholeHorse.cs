using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;

namespace CaelithasKingdoms.Game;

// The game's horse, whole: body, coat, mane and tail, eyes, and what they are made of. Made once, in the background, and shown as often as one likes (HorseShown), so that the meadow, a ride and a saddle all have the
// same one. A sturdy horse as the maintainer chose it from the stills (2027-01-01), without what makes one differ from the next. Owned by the main thread.
internal sealed class WholeHorse : IDisposable
{
    public const float Height = 1.5f;

    public static readonly AnimalRecipe Recipe = AnimalRecipe.From(AnimalPlan.BlackForestHorse, Height, Seed.From(5)) with { Variety = 0, GirthVariety = 0 };
    public static readonly AnimalCoat Coat = AnimalCoat.ChestnutPaleLegs with { Variety = 0, Other = System.Numerics.Vector3.One };

    // As fine as its open ears and nostrils need. With hair the plan's own tail is only the core of it, and the eyes have their sockets.
    private static readonly AnimalMeshRecipe Body = new(Recipe, Coat) { Fineness = 1.6f, Hair = HairPlan.BlackForestHorse, Eyes = AnimalEyes.Horse };

    private const int TextureSize = 1024;

    private readonly GameContext _game;
    private readonly GenerationScheduler _scheduler;
    private readonly UInt128 _strandsKey;
    private MeshBundle? _body;
    private MeshBundle? _eyes;
    private MaterialTextures? _fur;
    private MaterialTextures? _strands;
    private Mesh? _bodyMesh;
    private Mesh? _hairMesh;
    private Mesh? _eyeMesh;

    public WholeHorse(GameContext game)
    {
        _game = game;
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = GenerationBand.Assets, ScratchBytes = 128 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.Horse"), pool: game.Generation);
        var sink = new Sink(this);
        _scheduler.Add(new AnimalGenerator(), sink).Request(Recipe, 0, out _);
        _scheduler.Add(new AnimalMeshGenerator(), sink).Request(Body, 0, out _);
        _scheduler.Add(new HairGenerator(), sink).Request(new HairRecipe(Recipe, HairPlan.BlackForestHorse, Coat), 0, out _);
        _scheduler.Add(new AnimalEyeGenerator(), sink).Request(new AnimalEyeRecipe(Recipe, AnimalEyes.Horse, Coat), 0, out _);
        var textures = _scheduler.Add(new MaterialTextureGenerator(), sink, MaterialTextures.Codec);
        textures.Request(Fur, 0, out _);
        textures.Request(Strands, 0, out var strands);
        _strandsKey = strands.Key;
    }

    private static MaterialRecipe Fur => MaterialRecipe.From(MaterialTemplate.SleekFur, Seed.From(62), TextureSize);

    private static MaterialRecipe Strands => MaterialRecipe.From(MaterialTemplate.Hair, Seed.From(63), TextureSize);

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

        _scheduler.Integrate();
        if (Animal is null || Hair is not { } hair || _body is not { } body || _eyes is not { } eyes || _fur is not { } fur || _strands is not { } strands)
        {
            return;
        }

        // What colour a place is comes with the mesh; the texture's own grey is made up for.
        var rendering = _game.Rendering;
        var orm = rendering.CreateTexture(fur.OcclusionRoughnessMetallic);
        var coat = new Material
        {
            BaseColor = new(1.4f, 1.4f, 1.4f, 1),
            BaseColorTexture = rendering.CreateTexture(fur.Albedo),
            NormalTexture = rendering.CreateTexture(fur.Normal),
            MetallicRoughnessTexture = orm,
            OcclusionTexture = orm,
            HeightScale = 0,
        };
        var surface = rendering.CreateTexture(strands.OcclusionRoughnessMetallic);
        _hairMesh = rendering.CreateMesh(hair.Mesh, [new Material
        {
            BaseColorTexture = rendering.CreateTexture(strands.Albedo),
            NormalTexture = rendering.CreateTexture(strands.Normal),
            MetallicRoughnessTexture = surface,
            OcclusionTexture = surface,
            HeightScale = 0,
            AlphaMode = AlphaMode.Mask,
            DoubleSided = true,
            Foliage = true,
            Thin = true,
        }]);

        // By AnimalEyeGenerator's slots: the wet ball, and lids that wear the coat.
        _eyeMesh = rendering.CreateMesh(eyes, [new Material { Roughness = 0.08f }, coat]);
        _bodyMesh = rendering.CreateMesh(body, [coat]);
    }

    // How one of them swings mane, tail and ears; each with another seed, or they flutter in step.
    public SwingingChains? Swing(Seed seed) => Animal is { } animal && Hair is { } hair && ChainPlan.Of(animal, hair) is { } plan ? new SwingingChains(hair.Skeleton, hair.Names, plan, seed) : null;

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
        IGenerationSink<AnimalEyeRecipe, MeshBundle>, IGenerationSink<MaterialRecipe, MaterialTextures>
    {
        public void Integrate(UInt128 key, in AnimalRecipe recipe, Animal output) => horse.Animal = output;

        public void Integrate(UInt128 key, in AnimalMeshRecipe recipe, MeshBundle output) => horse._body = output;

        public void Integrate(UInt128 key, in HairRecipe recipe, HairBundle output) => horse.Hair = output;

        public void Integrate(UInt128 key, in AnimalEyeRecipe recipe, MeshBundle output) => horse._eyes = output;

        public void Integrate(UInt128 key, in MaterialRecipe recipe, MaterialTextures output)
        {
            if (key == horse._strandsKey)
            {
                horse._strands = output;
            }
            else
            {
                horse._fur = output;
            }
        }
    }
}

// One whole horse in the picture: its three meshes, which one pose moves. It holds no more than that; whose body it is, a ride's or a herd's, is their own affair.
internal sealed class HorseShown(Renderer rendering, Mesh body, Mesh hair, Mesh eyes, int bones) : IDisposable
{
    private MeshInstance? _body;
    private MeshInstance? _hair;
    private MeshInstance? _eyes;

    // Where it is and how it stands. The pose is for the hair's skeleton (WholeHorse.Hair), which begins with the animal's bones.
    [HotPath]
    public void Put(UniversePosition at, Pose pose)
    {
        (_body ??= rendering.AddMesh(body, at)).Position = at;
        (_hair ??= rendering.AddMesh(hair, at)).Position = at;
        (_eyes ??= rendering.AddMesh(eyes, at)).Position = at;
        _body.Rotation = _hair.Rotation = _eyes.Rotation = pose.Axes;
        _body.SetPose(pose.Bones[..bones]);
        _hair.SetPose(pose.Bones);
        _eyes.SetPose(pose.Bones[..bones]);
    }

    public void Dispose()
    {
        if (_body is { } body && _hair is { } hair && _eyes is { } eyes)
        {
            rendering.RemoveMesh(body);
            rendering.RemoveMesh(hair);
            rendering.RemoveMesh(eyes);
        }

        (_body, _hair, _eyes) = (null, null, null);
    }
}
