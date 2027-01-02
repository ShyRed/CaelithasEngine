using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Bark;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Wood;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasKingdoms.Game;

// The morning's cut wood: logs under a campfire, a stack of firewood a run asks for, and the stick of the carried torch. Made on the
// host's Generation pool the first time one is asked for, then a mesh a Frame. Owned by the main thread; once all lies, a Frame
// allocates nothing.
internal sealed class SampleWood : IDisposable
{
    private const int MapSize = 512;
    private const double LogLength = 0.5;
    private const double LogThickness = 0.11;
    private const int Logs = 6;
    private const int Kinds = 24;

    // The stick ends in a head of wound cloth, soaked in tar.
    private const double StickLength = 0.55;
    private const double HeadLength = 0.14;

    // The cloth's maps after those of the wood.
    private const int Cloth = WoodMaterials.Count;
    private const int Ash = Cloth + 1;
    private const int Ashen = Ash + 1;
    private const int Embers = Ashen + 1;
    private const int Maps = Embers + 1;

    // How high the ash lies in a campfire, which its flames stand on.
    public const double BedHeight = 0.05;

    // How far the head stands in its flame. The Effect's light lies above it on the stick's line, so the head shades the stick, as a
    // real one does.
    private const double Licked = 0.08;

    private static readonly Seed Wood = Seed.From(0x40_0D);

    private readonly Renderer _renderer;
    private readonly FrameId _body;
    private readonly int _finestLevel;
    private readonly GenerationScheduler _scheduler;
    private readonly GeneratorRequests<MaterialRecipe, MaterialTextures> _maps;
    private readonly GeneratorRequests<WoodRecipe, MeshBundle> _pieces;
    private readonly GeneratorRequests<WrapRecipe, MeshBundle> _wraps;
    private readonly GeneratorRequests<EmberBedRecipe, MeshBundle> _beds;
    private readonly GenerationRequest[] _mapRequests = new GenerationRequest[Maps];
    private float _mapsPriority;

    // For what was last laid down.
    private float _priority;
    private readonly MaterialTextures?[] _textures = new MaterialTextures?[Maps];
    private readonly Dictionary<UInt128, MeshBundle> _bundles = [];
    private readonly Dictionary<UInt128, Mesh> _meshes = [];
    private readonly List<Piece> _campfire = [];
    private readonly List<Piece> _bed = [];
    private readonly List<Piece> _stack = [];
    private readonly List<Piece> _torch = [];
    private Material[]? _materials;

    // The same with smoother bark: a branch as thin as a torch's stick has hardly any relief.
    private Material[]? _thin;
    private Material[]? _cloth;

    // The bed's, by EmberBedMaterials: only one campfire burns at a time, so they are its own and glow as hot as it is.
    private Material[]? _embers;
    private double _heat;

    public SampleWood(Renderer renderer, AssetCache cache, GenerationPool pool, FrameId body, int finestLevel, ILogger logger)
    {
        (_renderer, _body, _finestLevel) = (renderer, body, finestLevel);
        _scheduler = new GenerationScheduler(
            new GenerationOptions { Band = NearContent.Band, ScratchBytes = 16 << 20, IntegrationBudget = TimeSpan.FromMilliseconds(1) }, cache, logger: logger, pool: pool);
        _maps = _scheduler.Add(new MaterialTextureGenerator(), new Sink<MaterialRecipe, MaterialTextures>((key, maps) =>
        {
            for (var i = 0; i < Maps; i++)
            {
                _textures[i] = key == _mapRequests[i].Key ? maps : _textures[i];
            }
        }), MaterialTextures.Codec);
        _pieces = _scheduler.Add(new WoodGenerator(), new Sink<WoodRecipe, MeshBundle>((key, mesh) => _bundles[key] = mesh));
        _wraps = _scheduler.Add(new WrapGenerator(), new Sink<WrapRecipe, MeshBundle>((key, mesh) => _bundles[key] = mesh));
        _beds = _scheduler.Add(new EmberBedGenerator(), new Sink<EmberBedRecipe, MeshBundle>((key, mesh) => _bundles[key] = mesh));
    }

    // Changes with every pile that is laid or taken away, for who keeps their colliders.
    public int Version { get; private set; }

    // How hot the campfire's coals are, 0 to 1: they glow by it, with a flame over them or without.
    public double Heat
    {
        get => _heat;
        set
        {
            _heat = value;
            _embers?[EmberBedMaterials.Glow].Emissive = new float3(EmberBedMaterials.GlowOf(value));
        }
    }

    // Whether all that was asked for is drawn, or can't be.
    public bool IsWhole { get; private set; } = true;

    public int Lying => _campfire.Count + _stack.Count;

    // The colliders of what lies, once it is made; null before.
    public (PhysicsDescription Colliders, double3 At, doubleQuat Turn)? CollidersOf(int piece)
    {
        var lies = piece < _campfire.Count ? _campfire[piece] : _stack[piece - _campfire.Count];
        return _bundles.TryGetValue(lies.Key, out var bundle) ? (bundle.Physics, lies.At, lies.Turn) : null;
    }

    // Logs in a star around a fire's place on the ground, burnt from the middle, each another one, on a bed of ash and coals.
    // metres: how far from the player.
    public void LayCampfire(double3 ground, ISurface surface, double metres)
    {
        TakeCampfire();
        _priority = NearContent.Priority(metres);
        AskMaps(_priority);
        if (_beds.Request(new EmberBedRecipe(Wood.Derive("bed")) { Height = BedHeight }, _priority, out var bed))
        {
            var (x, up, z) = Axes(ground, surface);
            _bed.Add(new Piece(bed.Key) { Kind = PieceKind.Bed, At = On(ground, surface), Turn = Turn(x, up, z, Quaternion.Identity) });
            IsWhole = false;
        }

        var places = WoodPile.Star(Wood.Derive("campfire"), Logs, LogLength, LogThickness);
        for (var i = 0; i < places.Length; i++)
        {
            var own = Wood.Derive("log").At((ulong)i);
            Lay(_campfire, WoodRecipe.Firewood(own) with { Burnt = 0.4 + (0.35 * own.At(9).ToUnitDouble()) }, places[i], ground, surface);
        }
    }

    public void TakeCampfire()
    {
        Take(_campfire);
        Take(_bed);
    }

    // A stack of firewood across the way to it: eight kinds, over and over.
    public void LayStack(double3 ground, double3 across, ISurface surface, double metres)
    {
        _priority = NearContent.Priority(metres);
        Take(_stack);
        var places = WoodPile.Stack(Wood.Derive("stack"), columns: 14, rows: 6, LogLength, LogThickness);
        for (var i = 0; i < places.Length; i++)
        {
            var own = Wood.Derive("firewood").At((ulong)(i % Kinds));
            Lay(_stack, WoodRecipe.Firewood(own) with { Thickness = LogThickness * (0.75 + (0.45 * own.At(7).ToUnitDouble())) }, places[i], ground, surface, across);
        }
    }

    // The way a carried torch points: up, and leaning a little ahead.
    public static double3 TorchWay(double3 up, double3 ahead)
    {
        var way = up + (ahead * 0.22);
        return way * (1 / way.Length());
    }

    // The torch's stick with its flame's foot at this place, pointing this way; null for none. Once a Frame while it is carried.
    public void Carry(double3? foot, double3 way, double3 ahead)
    {
        if (foot is not { } at)
        {
            Take(_torch);
            return;
        }

        if (_torch.Count == 0)
        {
            Ask(_torch, new WoodRecipe(Wood.Derive("stick")) { Length = StickLength, Thickness = 0.03, Taper = 0.15, Crook = 0.02, From = WoodEnd.Broken, Burnt = 0.12, BurntFrom = 1 });
            if (_wraps.Request(new WrapRecipe(Wood.Derive("head")) { Length = HeadLength, Thickness = 0.053, Taper = 0.4, Strip = 0.02, Lumps = 0.6, Burnt = 0.6 }, 0, out var head))
            {
                _torch.Add(new Piece(head.Key) { Kind = PieceKind.Cloth });
            }
        }

        var turn = Along(way, ahead);
        for (var i = 0; i < _torch.Count; i++)
        {
            var piece = _torch[i];
            (piece.At, piece.Turn) = (at + (way * (Licked - (piece.Kind == PieceKind.Wood ? (0.5 * StickLength) + (0.3 * HeadLength) : 0.5 * HeadLength))), turn);
            if (piece.Instance is { } instance)
            {
                (instance.Position, instance.Rotation) = (new UniversePosition(_body, piece.At), piece.Turn);
            }
        }
    }

    // Once a Frame, before the renderer draws.
    public void Frame()
    {
        if (IsWhole)
        {
            return;
        }

        _scheduler.Integrate();
        if (!HasMaterials())
        {
            return;
        }

        IsWhole = Place(_bed) && Place(_campfire) && Place(_stack) && Place(_torch);
    }

    public void Dispose()
    {
        TakeCampfire();
        Take(_stack);
        Take(_torch);
        _scheduler.Dispose();
        foreach (var mesh in _meshes.Values)
        {
            mesh.Dispose();
        }

        _meshes.Clear();
        foreach (var material in (_materials ?? []).Union(_thin ?? []).Union(_cloth ?? []).Union(_embers ?? []))
        {
            _renderer.RemoveMaterial(material);
        }

        (_materials, _thin, _cloth, _embers) = (null, null, null, null);
    }

    // Puts what is made into the renderer, one new mesh a Frame. True once all of them are in it or failed.
    private bool Place(List<Piece> pieces)
    {
        var isWhole = true;
        foreach (var piece in pieces)
        {
            if (piece.Instance is not null || HasFailed(piece))
            {
                continue;
            }

            if (!_meshes.TryGetValue(piece.Key, out var mesh))
            {
                if (!_bundles.TryGetValue(piece.Key, out var bundle))
                {
                    isWhole = false;
                    continue;
                }

                _meshes[piece.Key] = _renderer.CreateMesh(bundle, piece.Kind switch { PieceKind.Cloth => _cloth!, PieceKind.Bed => _embers!, _ => pieces == _torch ? _thin! : _materials! }, finestLevel: pieces == _torch ? 0 : _finestLevel); // A torch is at arm's length.
                return false;
            }

            piece.Instance = _renderer.AddMesh(mesh, new UniversePosition(_body, piece.At));
            piece.Instance.Rotation = piece.Turn;
        }

        return isWhole;
    }

    private bool HasFailed(Piece piece) => piece.Kind switch
    {
        PieceKind.Cloth => _wraps.HasFailed(piece.Key),
        PieceKind.Bed => _beds.HasFailed(piece.Key),
        _ => _pieces.HasFailed(piece.Key),
    };

    // One piece of a pile on the ground there, which may slope: the pile leans with it, and each piece sinks in a little.
    private void Lay(List<Piece> pile, in WoodRecipe recipe, in MeshTransform place, double3 ground, ISurface surface, double3 ahead = default)
    {
        var (x, up, z) = Axes(ground, surface, ahead);

        // The lowest corner of its hull, turned as it lies.
        var lowest = 0f;
        foreach (var point in WoodGenerator.PhysicsOf(recipe).Hulls[0].Points)
        {
            lowest = Math.Min(lowest, Vector3.Transform(point, place.Rotation).Y);
        }

        var isLowest = place.Translation.Y < 0.6 * LogThickness;
        var piece = Ask(pile, recipe);
        var at = place.Translation;
        piece.At = On(ground, surface) + (x * at.X) + (up * (isLowest ? -lowest - 0.01 : at.Y)) + (z * at.Z);
        piece.Turn = Turn(x, up, z, place.Rotation);
    }

    // Along the ground, off it and across, as it slopes there.
    private static (double3 X, double3 Up, double3 Z) Axes(double3 ground, ISurface surface, double3 ahead = default)
    {
        const double Around = 0.4;
        var up = ground * (1 / ground.Length());
        var x = ahead == default ? Across(up) : ahead - (up * double3.Dot(ahead, up));
        x *= 1 / x.Length();
        var z = double3.Cross(x, up);
        var alongX = On(ground + (x * Around), surface) - On(ground - (x * Around), surface);
        var alongZ = On(ground + (z * Around), surface) - On(ground - (z * Around), surface);
        up = double3.Cross(alongZ, alongX);
        up *= 1 / up.Length();
        x = alongX * (1 / alongX.Length());
        return (x, up, double3.Cross(x, up));
    }

    private static double3 On(double3 near, ISurface surface)
    {
        var direction = near * (1 / near.Length());
        return direction * (surface.Radius + surface.Sample(direction).Height);
    }

    private Piece Ask(List<Piece> pieces, in WoodRecipe recipe)
    {
        // A torch is in the player's hand.
        var priority = pieces == _torch ? NearContent.Priority(0) : _priority;
        AskMaps(priority);

        // What failed before isn't made again, and is left out.
        var isAsked = _pieces.Request(recipe, priority, out var request);
        var piece = new Piece(request.Key);
        if (!isAsked)
        {
            return piece;
        }

        pieces.Add(piece);
        (IsWhole, Version) = (false, Version + (pieces == _torch ? 0 : 1));
        return piece;
    }

    private void AskMaps(float priority)
    {
        if (_mapRequests[0].Key == default)
        {
            var bark = BarkSpecies.Conifer(Wood.Derive("bark")) with { Size = MapSize, TileMetres = WoodMaterials.TileMetres };
            ReadOnlySpan<MaterialRecipe> maps = [BarkMaterials.Tile(bark), WoodMaterials.SplitWood(Wood, MapSize), WoodMaterials.SawnWood(Wood, MapSize), WoodMaterials.Charred(Wood, MapSize), WoodMaterials.Cloth(Wood, MapSize), EmberBedMaterials.AshOf(Wood, MapSize), EmberBedMaterials.AshenOf(Wood, MapSize), EmberBedMaterials.Glowing(Wood, MapSize)];
            for (var i = 0; i < maps.Length; i++)
            {
                _maps.Request(maps[i], priority, out _mapRequests[i]);
            }

            _mapsPriority = priority;
        }
        else if (priority > _mapsPriority)
        {
            // Somebody nearer needs them too.
            _mapsPriority = priority;
            foreach (var request in _mapRequests)
            {
                _maps.SetPriority(request, priority);
            }
        }
    }

    private void Take(List<Piece> pieces)
    {
        foreach (var piece in pieces)
        {
            if (piece.Instance is { } instance)
            {
                _renderer.RemoveMesh(instance);
            }
        }

        Version += pieces.Count > 0 && pieces != _torch && pieces != _bed ? 1 : 0;
        pieces.Clear();
    }

    // Once all are there, or have failed and get a plain colour.
    private bool HasMaterials()
    {
        if (_materials is not null)
        {
            return true;
        }

        for (var i = 0; i < Maps; i++)
        {
            if (_textures[i] is null && !_maps.HasFailed(_mapRequests[i].Key))
            {
                return false;
            }
        }

        Material[] all = [.. _textures.Select((maps, i) => maps is null || i == Embers ? new Material { BaseColor = i == WoodMaterials.Charcoal ? new float4(0.02f, 0.02f, 0.02f, 1) : new float4(0.2f, 0.13f, 0.07f, 1), Roughness = 0.9f } : _renderer.CreateMaterial(maps))];
        (_materials, _cloth) = (all[..WoodMaterials.Count], [all[Cloth]]);
        var glow = _textures[Embers] is { } embers ? (MaterialTexture)_renderer.CreateTexture(embers.Albedo) : default;
        _embers = [all[Ash], all[WoodMaterials.Charcoal], all[Ashen], Glowing(all[WoodMaterials.Charcoal], glow)];
        Heat = _heat;
        var bark = _materials[WoodMaterials.Bark];
        _thin = [.. _materials];
        _thin[WoodMaterials.Bark] = new Material
        {
            BaseColor = bark.BaseColor * new float4(0.7f, 0.66f, 0.6f, 1), Metallic = bark.Metallic, Roughness = bark.Roughness, NormalScale = 0.25f, BaseColorTexture = bark.BaseColorTexture,
            NormalTexture = bark.NormalTexture, MetallicRoughnessTexture = bark.MetallicRoughnessTexture, OcclusionTexture = bark.OcclusionTexture,
        };
        return true;
    }

    // Charcoal that can glow.
    private static Material Glowing(Material coal, MaterialTexture glow) => new()
    {
        BaseColor = coal.BaseColor, Metallic = coal.Metallic, Roughness = coal.Roughness, BaseColorTexture = coal.BaseColorTexture, NormalTexture = coal.NormalTexture,
        MetallicRoughnessTexture = coal.MetallicRoughnessTexture, OcclusionTexture = coal.OcclusionTexture, EmissiveTexture = glow,
    };

    private static double3 Across(double3 up) => double3.Cross(up, Math.Abs(up.Y) < 0.9 ? double3.UnitY : double3.UnitX);

    // Turned so that X runs along a way.
    private static doubleQuat Along(double3 way, double3 ahead)
    {
        var z = double3.Cross(way, ahead);
        z *= 1 / z.Length();
        return Turn(way, double3.Cross(z, way), z, Quaternion.Identity);
    }

    private static doubleQuat Turn(double3 x, double3 y, double3 z, Quaternion first)
    {
        var axes = new Matrix4x4((float)x.X, (float)x.Y, (float)x.Z, 0, (float)y.X, (float)y.Y, (float)y.Z, 0, (float)z.X, (float)z.Y, (float)z.Z, 0, 0, 0, 0, 1);
        var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(axes) * first);
        return new doubleQuat(turn.X, turn.Y, turn.Z, turn.W);
    }

    private sealed class Piece(UInt128 key)
    {
        public UInt128 Key { get; } = key;

        public double3 At { get; set; }

        public doubleQuat Turn { get; set; } = doubleQuat.Identity;

        public MeshInstance? Instance { get; set; }

        public PieceKind Kind { get; init; }
    }

    private enum PieceKind
    {
        Wood, Cloth, Bed,
    }

    private sealed class Sink<TRecipe, TOutput>(Action<UInt128, TOutput> take) : IGenerationSink<TRecipe, TOutput>
        where TRecipe : IRecipe
    {
        public void Integrate(UInt128 key, in TRecipe recipe, TOutput output) => take(key, output);
    }
}
