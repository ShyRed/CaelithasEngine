using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>What of a Scatter's layer is in the way.</summary>
/// <param name="Layer">The layer's name in the <see cref="ScatterRecipe"/>, a CPU layer's.</param>
/// <param name="Shapes">Makes the colliders of each of the layer's <see cref="ScatterLayer.Weights"/>, once, on a thread of the
/// Generation pool: such as with a <see cref="Trees.TreeColliderGenerator"/>. Null for one that nobody collides with.</param>
public sealed record ScatterColliderLayer(string Layer, ImmutableArray<Func<GenContext, PhysicsDescription>?> Shapes)
{
    /// <summary>The layers of a Physics Scene its things are on.</summary>
    public LayerMask On { get; init; } = Layers.Solid;

    /// <summary>Only things of at least this scale are in the way, such as stones from 0.7 m on where a stone's scale is its
    /// diameter. 0 for all.</summary>
    public float SmallestScale { get; init; }
}

/// <summary>Puts a Scatter's trees, rocks and bushes in the way, exactly where that Scatter places them: a source for
/// <see cref="GroundColliderOptions.Sources"/>.</summary>
/// <remarks>
/// <para>
/// Placements are Gameplay Output and colliders need no mesh, so it needs nothing of what is drawn, and an Authority can have it. A
/// chunk waits until all the exact ground is there that placing it reads.
/// </para>
/// <para>
/// <b>Which Scatter to give.</b> A game that thins its Scatter by Graphics Quality draws another one at each, and a thinner one isn't
/// simply a part of the full one. Somebody who plays alone gets the one that is drawn, made anew when the Quality changes, so nobody
/// runs into a tree they don't see. In a Session everybody collides with the Authority's, so what is in the way there must be drawn
/// alike at every Quality: put it on layers that no Quality thins, and thin the others.
/// </para>
/// <para>
/// Each shape is made when the first chunk needs it, which takes a tree some 15 ms: a first forest chunk takes as long as the variants it
/// holds. One that can't be made isn't in the way, all others are, and the log says so once: a tree one walks through beats a forest.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var trees = new ScatterColliders(scatter,
/// [
///     new("birches", [.. seeds.Select(seed => (Func&lt;GenContext, PhysicsDescription>)(context => new TreeColliderGenerator().Generate(TreeSpecies.Birch(seed), context)))]),
///     new("boulders", [context => new RockColliderGenerator().Generate(boulder, context)]) { SmallestScale = 0.7f },
/// ]);
/// scene.AddGround(body.Ground, game.Generation, new GroundColliderOptions { Sources = [trees] });
/// </code>
/// </example>
public sealed partial class ScatterColliders : IGroundColliderSource
{
    // As the Generation Scheduler gives a Generator: enough for the default budgets of trees and rocks.
    private const int ScratchBytes = 16 << 20;

    private readonly SurfaceScatter _scatter;
    private readonly Layer[] _layers;
    private readonly ConcurrentBag<Buffers> _free = [];

    /// <summary>Takes some layers of a Scatter.</summary>
    /// <param name="scatter">The Scatter whose things are in the way: see the remarks for which.</param>
    /// <param name="layers">What of it is in the way; layers that aren't named are not.</param>
    /// <param name="logger">Hears of colliders that can't be made; nobody when null.</param>
    /// <exception cref="ArgumentException">A name is no CPU layer of the Recipe, or has another number of shapes than the layer
    /// has weights.</exception>
    public ScatterColliders(SurfaceScatter scatter, ReadOnlySpan<ScatterColliderLayer> layers, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(scatter);
        _scatter = scatter;
        _layers = new Layer[layers.Length];
        for (var i = 0; i < layers.Length; i++)
        {
            var wanted = layers[i];
            var index = -1;
            for (var l = 0; l < scatter.CpuLayers; l++)
            {
                index = scatter.Recipe.Layers[l].Name == wanted.Layer ? l : index;
            }

            if (index < 0)
            {
                throw new ArgumentException($"The Scatter has no CPU layer named '{wanted.Layer}'. Things on GPU layers, such as grass, can't be in the way.", nameof(layers));
            }

            var weights = scatter.Recipe.Layers[index].Weights.Length;
            if (wanted.Shapes.Length != weights)
            {
                throw new ArgumentException($"Layer '{wanted.Layer}' has {weights} weights, but {wanted.Shapes.Length} shapes. Give one for each, null for what is not in the way.", nameof(layers));
            }

            _layers[i] = new Layer(index, wanted, logger ?? NullLogger.Instance);
        }
    }

    /// <inheritdoc/>
    public GroundState StateOf(NodeId node, IExactGround ground) => _scatter.StateOf(ground, node);

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The Node is of another level than the Scatter's.</exception>
    public bool TryCollect(NodeId node, IExactGround ground, ChunkColliders into)
    {
        ArgumentNullException.ThrowIfNull(into);
        if (!_free.TryTake(out var buffers))
        {
            buffers = new Buffers(_scatter);
        }

        try
        {
            if (!buffers.Ground.TryBuild(ground, node, _scatter))
            {
                return false;
            }

            var chunk = buffers.Chunk;
            _scatter.Place(buffers.Ground, chunk);

            // From the mesh's axes to the chunk's: x east, y up, z the third.
            var (x, y) = (ToVector(chunk.East), ToVector(chunk.Up));
            var z = Vector3.Cross(x, y);
            var stand = Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
            foreach (var layer in _layers)
            {
                foreach (ref readonly var instance in chunk.Layer(layer.Index))
                {
                    if (instance.Scale >= layer.Wanted.SmallestScale && layer.ShapeOf(instance.Variant, buffers) is { } shape)
                    {
                        var turn = stand * Quaternion.CreateFromAxisAngle(Vector3.UnitY, instance.Turn * MathF.Tau);
                        var at = instance.Position;
                        into.Add(shape, chunk.Origin + new double3(at.X, at.Y, at.Z), new floatQuat(turn.X, turn.Y, turn.Z, turn.W), instance.Scale, layer.Wanted.On);
                    }
                }
            }

            return true;
        }
        finally
        {
            _free.Add(buffers);
        }
    }

    private static Vector3 ToVector(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    // One worker's at a time; as many as ever worked at once.
    private sealed class Buffers(SurfaceScatter scatter)
    {
        private GenScratch? _scratch;

        public ScatterGround Ground { get; } = new();

        public ScatterChunk Chunk { get; } = new(scatter);

        public GenContext Context()
        {
            (_scratch ??= new GenScratch(ScratchBytes)).Reset();
            return new GenContext(_scratch);
        }

        // 16 MB that nobody needs once the shapes are made.
        public void LetScratchGo() => _scratch = null;
    }

    [LoggerMessage(1, LogLevel.Error, "Variant {Variant} of the Scatter's layer '{Layer}' has no colliders, as making them failed: one walks through it")]
    private static partial void LogFailed(ILogger logger, Exception exception, int variant, string layer);

    private sealed class Layer(int index, ScatterColliderLayer wanted, ILogger logger)
    {
        private readonly PhysicsDescription?[] _made = new PhysicsDescription?[wanted.Shapes.Length];
        private readonly Lock[] _locks = [.. wanted.Shapes.Select(_ => new Lock())];

        public int Index => index;

        public ScatterColliderLayer Wanted => wanted;

        // Made once, also if that fails; whoever needs the same one meanwhile waits for it.
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A game's own maker that fails must not take the rest of the forest along.")]
        public PhysicsDescription? ShapeOf(int variant, Buffers buffers)
        {
            if (wanted.Shapes[variant] is not { } make)
            {
                return null;
            }

            if (Volatile.Read(ref _made[variant]) is { } known)
            {
                return known;
            }

            lock (_locks[variant])
            {
                if (_made[variant] is null)
                {
                    PhysicsDescription made;
                    try
                    {
                        made = make(buffers.Context());
                    }
                    catch (Exception exception)
                    {
                        made = PhysicsDescription.None;
                        LogFailed(logger, exception, variant, wanted.Layer);
                    }

                    Volatile.Write(ref _made[variant], made);
                    buffers.LetScratchGo();
                }

                return _made[variant];
            }
        }
    }
}
