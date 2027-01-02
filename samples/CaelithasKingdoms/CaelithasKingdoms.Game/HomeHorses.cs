using CaelithasEngine.Animation;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;

namespace CaelithasKingdoms.Game;

// What makes one horse: its body, its coat and its hair.
internal sealed record HorseKind(AnimalRecipe Recipe, AnimalCoat Coat, HairPlan Hair)
{
    // The one that waits saddled by the tower.
    public static HorseKind Ridden { get; } = new(HomeHorse.Ridden, Itself(AnimalCoat.ChestnutPaleLegs), HairPlan.BlackForestHorse);

    // The one that grazes in the meadow, of the same breed.
    // Nearly black, with a mane that falls to the left and dark hair on its forelegs.
    public static HorseKind Grazing { get; } = new(
        HomeHorse.Grazing, Itself(AnimalCoat.DarkChestnut), HairPlan.BlackForestHorse.Mirrored().Coloured("foreleg", root: new(0.03f, 0.017f, 0.012f), tip: new(0.1f, 0.06f, 0.038f)));

    // At its withers, in metres.
    public float Height => Recipe.Height;

    private static AnimalCoat Itself(AnimalCoat coat) => coat with { Variety = 0, Other = System.Numerics.Vector3.One };
}

// The scene's horses, each made when somebody first wants it, and what they share: their hair's and coat's textures, and the clips they go by. Owned by the main thread.
internal sealed class HomeHorses : IDisposable
{
    private const int TextureSize = 1024;

    // The speeds the clips are played at as they are, in m/s.
    private const float Walk = 1.5f;
    private const float Trot = 3.3f;
    private const float Canter = 4.5f;

    private readonly GameContext _game;
    private readonly GenerationScheduler _scheduler;
    private readonly UInt128 _strandsKey;
    private readonly Handle<ClipFile>[] _clips;
    private MaterialTextures? _fur;
    private MaterialTextures? _strands;
    private WholeHorse? _ridden;
    private WholeHorse? _grazing;

    public HomeHorses(GameContext game)
    {
        _game = game;
        _clips =
        [
            game.Assets.Load<ClipFile>("animals/horse-walk.easy.clip"), game.Assets.Load<ClipFile>("animals/horse-trot.easy.clip"), game.Assets.Load<ClipFile>("animals/horse-canter.easy.clip"),
        ];
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = NearContent.Band, ScratchBytes = 64 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.Horses"), pool: game.Generation);
        var priority = NearContent.Priority(HindPlace.Horses.Metres, NearContent.Horse);
        var textures = _scheduler.Add(new MaterialTextureGenerator(), new Sink(this), MaterialTextures.Codec);
        textures.Request(MaterialRecipe.From(MaterialTemplate.SleekFur, Seed.From(62), TextureSize), priority, out _);
        textures.Request(MaterialRecipe.From(MaterialTemplate.Hair, Seed.From(63), TextureSize), priority, out var strands);
        _strandsKey = strands.Key;
    }

    // The one that waits saddled to be ridden. metres: how far from the player it stands when it is first asked for, as for the other.
    public WholeHorse Ridden(double metres) => _ridden ??= new WholeHorse(_game, this, HorseKind.Ridden, metres);

    public WholeHorse Grazing(double metres) => _grazing ??= new WholeHorse(_game, this, HorseKind.Grazing, metres);

    // What a coat is made of, and long hair. Null until their textures are made.
    public Material? Coat { get; private set; }

    public Material? Strands { get; private set; }

    // Each Frame until both are there.
    public void Make()
    {
        if (Coat is not null && Strands is not null)
        {
            return;
        }

        _scheduler.Integrate();
        var rendering = _game.Rendering;
        if (Coat is null && _fur is { } fur)
        {
            // What colour a place is comes with the mesh; the texture's own grey is made up for.
            var surface = rendering.CreateTexture(fur.OcclusionRoughnessMetallic);
            Coat = new Material
            {
                BaseColor = new(1.4f, 1.4f, 1.4f, 1),
                BaseColorTexture = rendering.CreateTexture(fur.Albedo),
                NormalTexture = rendering.CreateTexture(fur.Normal),
                MetallicRoughnessTexture = surface,
                OcclusionTexture = surface,
                HeightScale = 0,
            };
        }

        if (Strands is null && _strands is { } strands)
        {
            var surface = rendering.CreateTexture(strands.OcclusionRoughnessMetallic);
            Strands = new Material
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
            };
        }
    }

    // How a horse of that body goes by the clips, which takes longer to work out than a Frame has to spare. Null until the clips are there.
    public Task<GaitDriver>? Drive(HairBundle hair) => Array.TrueForAll(_clips, static clip => clip.IsReady)
        ? Task.Run(() => new GaitDriver(hair.Skeleton, new StrideClips(hair.Skeleton, hair.Names).Add(Walk, _clips[0].Value).Add(Trot, _clips[1].Value).Add(Canter, _clips[2].Value))) : null;

    // After all that show one.
    public void Dispose()
    {
        _ridden?.Dispose();
        _grazing?.Dispose();
        _scheduler.Dispose();
    }

    private sealed class Sink(HomeHorses horses) : IGenerationSink<MaterialRecipe, MaterialTextures>
    {
        public void Integrate(UInt128 key, in MaterialRecipe recipe, MaterialTextures output)
        {
            if (key == horses._strandsKey)
            {
                horses._strands = output;
            }
            else
            {
                horses._fur = output;
            }
        }
    }
}
