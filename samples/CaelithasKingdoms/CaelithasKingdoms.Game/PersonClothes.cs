using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Helms;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;

namespace CaelithasKingdoms.Game;

// What people wear and carry, as materials: made once for everybody, the first time somebody asks. Colours come with each one's mesh. Owned by the main thread.
internal sealed class PersonClothes : IDisposable
{
    // The same at every Quality, so that nothing is made anew when it changes: half of it at Low would save about 6 MB.
    private const int ClothSize = 1024;
    private const int MetalSize = 512;

    private readonly GameContext _game;
    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _maps;
    private readonly Cloth _wool;
    private readonly Cloth _leather;
    private readonly Cloth _quilted;
    private readonly Cloth _metal;
    private readonly Cloth _wood;
    private Material? _hangingWool;

    public PersonClothes(GameContext game)
    {
        _game = game;
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = NearContent.Band, CoarseBand = NearContent.FigureBand, ScratchBytes = 16 << 20 }, game.Assets.Cache, logger: game.Logging.CreateLogger("CaelithasKingdoms.Clothes"), pool: game.Generation);
        _maps = _scheduler.Add(new MaterialTextureGenerator(), new Sink(this), MaterialTextures.Codec);

        // By how much each texture's own grey is made up for: what colour a thing is comes with its mesh.
        _wool = new(MaterialRecipe.From(MaterialTemplate.Wool, Seed.From(63), ClothSize), 2.2f);
        _leather = new(MaterialRecipe.From(MaterialTemplate.Leather, Seed.From(64), ClothSize), 1.65f);
        _quilted = new(MaterialRecipe.From(MaterialTemplate.Quilted, Seed.From(65), ClothSize), 1.6f);
        _metal = new(HelmGenerator.Steel(Seed.From(66), MetalSize), 1.15f, isMetal: true);
        _wood = new(MaterialRecipe.From(MaterialTemplate.WornWood, Seed.From(67), MetalSize), 1.45f);
    }

    public Material Eyes { get; } = new() { Roughness = 0.12f };

    // Each null until it is made.
    public Material? Wool => Of(_wool);

    // The same wool on the same textures, for what one sees both sides of, such as a cloak.
    public Material? HangingWool => _hangingWool ??= Wool is { } wool
        ? new Material
        {
            BaseColor = wool.BaseColor, BaseColorTexture = wool.BaseColorTexture, NormalTexture = wool.NormalTexture, MetallicRoughnessTexture = wool.MetallicRoughnessTexture,
            OcclusionTexture = wool.OcclusionTexture, HeightScale = wool.HeightScale, Metallic = wool.Metallic, DoubleSided = true,
        }
        : null;

    public Material? Leather => Of(_leather);

    public Material? Quilted => Of(_quilted);

    public Material? Metal => Of(_metal);

    public Material? Wood => Of(_wood);

    // The materials go with the renderer: they are kept for every Play.
    public void Dispose() => _scheduler.Dispose();

    // Asks for all that somebody wears at once: each texture takes seconds, and who looked at them one by one would wait for all after each other.
    public void AskForPlayer()
    {
        foreach (var cloth in (ReadOnlySpan<Cloth>)[_wool, _leather])
        {
            // A Ladder of one rung goes in the scheduler's higher band, and takes along whoever asked for the same before.
            if (!cloth.IsPlayers && cloth.Maps is null && cloth.Material is null)
            {
                (cloth.IsPlayers, cloth.Key) = (true, _maps.Generator.Key(cloth.Recipe));
                _maps.RequestLadder([cloth.Recipe], NearContent.FigurePriority, out _);
            }
        }
    }

    public void AskForGuard(float priority)
    {
        foreach (var cloth in (ReadOnlySpan<Cloth>)[_wool, _leather, _quilted, _metal, _wood])
        {
            Ask(cloth, priority);
        }
    }

    private void Ask(Cloth cloth, float priority)
    {
        if (cloth.Key == default)
        {
            cloth.Key = _maps.Generator.Key(cloth.Recipe);
            _maps.Request(cloth.Recipe, priority, out _);
        }
    }

    private Material? Of(Cloth cloth)
    {
        if (cloth.Material is not null)
        {
            return cloth.Material;
        }

        Ask(cloth, NearContent.Priority(0));
        _scheduler.Integrate();
        if (cloth.Maps is { } maps)
        {
            var orm = _game.Rendering.CreateTexture(maps.OcclusionRoughnessMetallic);
            cloth.Material = new Material
            {
                BaseColor = new(cloth.Brightness, cloth.Brightness, cloth.Brightness, 1), BaseColorTexture = _game.Rendering.CreateTexture(maps.Albedo), NormalTexture = _game.Rendering.CreateTexture(maps.Normal),
                MetallicRoughnessTexture = orm, OcclusionTexture = orm, HeightScale = 0, Metallic = cloth.IsMetal ? 1 : 0,
            };
            cloth.Maps = null;
        }

        return cloth.Material;
    }

    private sealed class Cloth(MaterialRecipe recipe, float brightness, bool isMetal = false)
    {
        public MaterialRecipe Recipe { get; } = recipe;

        public float Brightness { get; } = brightness;

        public bool IsMetal { get; } = isMetal;

        public UInt128 Key { get; set; }

        public bool IsPlayers { get; set; }

        public MaterialTextures? Maps { get; set; }

        public Material? Material { get; set; }
    }

    private sealed class Sink(PersonClothes clothes) : IGenerationSink<MaterialRecipe, MaterialTextures>
    {
        public void Integrate(UInt128 key, in MaterialRecipe recipe, MaterialTextures output)
        {
            foreach (var cloth in (ReadOnlySpan<Cloth>)[clothes._wool, clothes._leather, clothes._quilted, clothes._metal, clothes._wood])
            {
                cloth.Maps = cloth.Key == key ? output : cloth.Maps;
            }
        }
    }
}
