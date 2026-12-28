using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Structures;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// The old field wall in the home's meadow (HomeWall) in the renderer: made on the host's Generation pool behind the
// forest's nearest Nodes, then handed over a stretch a Frame, so that no Frame uploads it whole. It shows once its stone's
// maps are there. Owned by the main thread; once it stands, a Frame allocates nothing.
internal sealed class FieldWall : IDisposable
{
    private const int MapSize = 1024;

    private readonly Renderer _renderer;
    private readonly HomeWallPlace _place;
    private readonly FrameId _body;
    private readonly GenerationScheduler _scheduler;
    private readonly List<Mesh> _meshes = [];
    private readonly List<MeshInstance> _instances = [];
    private readonly doubleQuat _turn;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _maps;
    private readonly GeneratorRequests<WallRecipe, WallBundle> _walls;
    private readonly GenerationRequest _map;
    private readonly GenerationRequest[] _asked;
    private Material? _stone;
    private readonly List<WallStretch> _stretches = [];
    private int _pieces;
    private bool _visible = true;

    // logger: hears of a Generator that failed; the wall then never shows.
    public FieldWall(Renderer renderer, AssetCache cache, GenerationPool pool, HomeWallPlace place, FrameId body, ILogger logger)
    {
        (_renderer, _place, _body) = (renderer, place, body);
        var axes = new Matrix4x4(
            (float)place.X.X, (float)place.X.Y, (float)place.X.Z, 0, (float)place.Y.X, (float)place.Y.Y, (float)place.Y.Z, 0,
            (float)place.Z.X, (float)place.Z.Y, (float)place.Z.Z, 0, 0, 0, 0, 1);
        var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(axes));
        _turn = new doubleQuat(turn.X, turn.Y, turn.Z, turn.W);
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = GenerationBand.Placement, ScratchBytes = 16 << 20, IntegrationBudget = TimeSpan.FromMilliseconds(1) }, cache, logger: logger, pool: pool);
        _maps = _scheduler.Add(new MaterialTextureGenerator(), new Sink<MaterialRecipe, MaterialTextures>(m => _stone = renderer.CreateMaterial(m)), MaterialTextures.Codec);
        _walls = _scheduler.Add(new PaintedWall(), new Sink<WallRecipe, WallBundle>(w =>
        {
            _stretches.AddRange(w.Stretches);
            _pieces++;
        }));
        _maps.Request(MaterialRecipe.From(MaterialTemplate.FieldStone, place.Pieces[0].Seed.Derive("field stone"), MapSize), Priority, out _map);
        _asked = new GenerationRequest[place.Pieces.Length];
        for (var i = 0; i < _asked.Length; i++)
        {
            _walls.Request(place.Pieces[i], Priority, out _asked[i]);
        }
    }

    // Behind what the forest needs to be seen at all.
    private const float Priority = 0.25f;

    // Whether every stretch is handed over, or none is still to come: a Generator that failed was logged, and what is missing
    // stays missing.
    public bool IsWhole => _stone is null
        ? _maps.HasFailed(_map.Key)
        : _pieces + Failed() == _asked.Length && _instances.Count == _stretches.Count;

    private int Failed()
    {
        var count = 0;
        foreach (var asked in _asked)
        {
            count += _walls.HasFailed(asked.Key) ? 1 : 0;
        }

        return count;
    }

    // Hidden while the player is on another world.
    public bool Visible
    {
        get => _visible;
        set
        {
            if (_visible == value)
            {
                return;
            }

            _visible = value;
            foreach (var instance in _instances)
            {
                _renderer.RemoveMesh(instance);
            }

            _instances.Clear();
        }
    }

    // Once a Frame, before the renderer draws.
    public void Frame()
    {
        _scheduler.Integrate();
        if (!_visible || _stone is null || _instances.Count == _stretches.Count)
        {
            return;
        }

        var stretch = _stretches[_instances.Count];
        if (_meshes.Count == _instances.Count)
        {
            _meshes.Add(_renderer.CreateMesh(stretch.Mesh, [_stone]));
        }

        var at = stretch.Origin;
        var instance = _renderer.AddMesh(_meshes[_instances.Count], new UniversePosition(_body, _place.Origin + (_place.X * at.X) + (_place.Y * at.Y) + (_place.Z * at.Z)));
        instance.Rotation = _turn;
        _instances.Add(instance);
    }

    public void Dispose()
    {
        Visible = false;
        _scheduler.Dispose();
        foreach (var mesh in _meshes)
        {
            mesh.Dispose();
        }

        _meshes.Clear();

        // After the meshes, which hold it: a wall makes its own at every Play.
        if (_stone is not null)
        {
            _renderer.RemoveMaterial(_stone);
            _stone = null;
        }
    }

    private sealed class Sink<TRecipe, TOutput>(Action<TOutput> take) : IGenerationSink<TRecipe, TOutput>
        where TRecipe : IRecipe
    {
        public void Integrate(UInt128 key, in TRecipe recipe, TOutput output) => take(output);
    }

    // The wall Generator with its masks turned into the sample's colours on the worker, so the main thread only hands over.
    private sealed class PaintedWall : Generator<WallRecipe, WallBundle>
    {
        // Linear RGB of the moss on what faces up, multiplied with the stone's maps.
        private static readonly Vector3 Moss = new(0.16f, 0.24f, 0.05f);
        private static readonly WallGenerator Wall = new();

        public override string Id => "painted-wall";

        public override int Version => Wall.Version;

        public override int LookRevision => Wall.LookRevision;

        public override WallBundle Generate(in WallRecipe recipe, in GenContext context)
        {
            var wall = Wall.Generate(recipe, context);
            return wall with { Stretches = [.. wall.Stretches.Select(static s => s with { Mesh = s.Mesh.Recolour(static v => Paint(v.Color)) })] };
        }

        // A vertex's colour from the wall's masks: a tint of its own for every stone, moss on what faces up, dark in the joints,
        // damp and dirty at the foot, pale with lichen on the cope.
        private static uint Paint(uint masks)
        {
            var up = (masks & 0xFF) / 255f;
            var cavity = ((masks >> 8) & 0xFF) / 255f;
            var tint = (masks >> 16) & 0xFF;
            var high = (masks >> 24) / 255f;
            var damp = Math.Clamp(1 - (high / 0.22f), 0, 1);
            var lichen = Math.Clamp((high - 0.78f) * 5, 0, 1) * (tint * 53 % 256) / 255f;
            var light = 0.42f + (0.55f * (tint * 37 % 256) / 255f);
            var warm = -0.09f + (0.2f * (tint * 91 % 256) / 255f);
            var moss = Math.Clamp((up - 0.72f + (0.25f * (tint * 13 % 256) / 255f)) * 3, 0, 0.85f);
            var stone = Vector3.Lerp(new Vector3(light * (0.92f + warm), light * 0.92f, light * (0.92f - warm)), new Vector3(0.95f, 0.97f, 0.86f), 0.6f * lichen);
            var colour = Vector3.Lerp(stone, Moss, moss) * (1 - (0.7f * cavity)) * Vector3.Lerp(Vector3.One, new Vector3(0.62f, 0.58f, 0.5f), damp);
            return Byte(colour.X) | (Byte(colour.Y) << 8) | (Byte(colour.Z) << 16) | 0xFF00_0000u;

            static uint Byte(float value) => (uint)Math.Clamp(MathF.Round(value * 255), 0, 255);
        }
    }
}
