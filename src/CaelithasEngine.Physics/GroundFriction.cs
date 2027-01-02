using System.Collections.Immutable;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Physics;

/// <summary>How much hold the ground gives, by the name of its <see cref="SurfaceClass"/>: what a Character and a Long Body can push off with, brake with and
/// lean into a bend with. Give it to <see cref="GroundColliderOptions.Friction"/>.</summary>
/// <remarks>
/// <para>
/// A number is a coefficient of friction: of somebody's weight, the share that the ground takes up along itself. So on a moon the same mud
/// takes longer to stop on, as less pulls. A class that isn't named holds whatever is asked of it, as all ground does without this. So does what isn't ground, such as a
/// rock or a bridge.
/// </para>
/// <para>It belongs to the scene and not to the body's Recipe: another number makes no ground anew. In a Session everybody needs the same.</para>
/// <para>Immutable: <see cref="With"/> gives a new one.</para>
/// </remarks>
/// <example>
/// <code>
/// var options = new GroundColliderOptions { Friction = GroundFriction.Default.With("salt flat", 0.5) };
/// var kind = new GroundColliderOptions { Friction = GroundFriction.Firm };                            // nothing slips
/// </code>
/// </example>
public sealed class GroundFriction
{
    /// <summary>The least friction there is: ground without any would hold somebody on one spot for ever.</summary>
    public const double Least = 0.01;

    private readonly ImmutableDictionary<string, double> _byName;

    private GroundFriction(ImmutableDictionary<string, double> byName) => _byName = byName;

    /// <summary>All ground holds whatever is asked of it.</summary>
    public static GroundFriction Firm { get; } = new(ImmutableDictionary<string, double>.Empty);

    /// <summary>The loose and slippery ones of the default Surface Classes: "water ice" 0.15, between boots on wet ice and on dry ice, "mud flat" 0.35 and every kind of scree 0.9, both assumed
    /// (docs/research/walking-on-ice.md). Scree lies at up to 40 degrees, and 0.9 holds up to 42: so it is heavy going, up and down, and closes no way.</summary>
    /// <remarks>People need some 0.2 to walk as usual. "ice" and "snow" aren't in it: those are trodden snow, which holds.</remarks>
    public static GroundFriction Default { get; } = Firm.With("water ice", 0.15).With("mud flat", 0.35)
        .With("scree", 0.9).With("wet scree", 0.9).With("ochre scree", 0.9).With("dry scree", 0.9).With("cold scree", 0.9).With("volcano scree", 0.9).With("lava scree", 0.9);

    /// <summary>A class's friction; positive infinity for one without a number of its own.</summary>
    /// <param name="name">Its <see cref="SurfaceClass.Name"/>.</param>
    public double this[string name] => _byName.GetValueOrDefault(name, double.PositiveInfinity);

    /// <summary>The same with a number for one class, in place of the one it had.</summary>
    /// <param name="name">The class's <see cref="SurfaceClass.Name"/>. One the ground doesn't have does nothing.</param>
    /// <param name="friction"><see cref="Least"/> or more; positive infinity for ground that holds whatever is asked.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="friction"/> is less than <see cref="Least"/> or not a number.</exception>
    public GroundFriction With(string name, double friction)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!(friction >= Least))
        {
            throw new ArgumentOutOfRangeException(nameof(friction), friction, $"A friction is {Least} or more.");
        }

        return new GroundFriction(double.IsPositiveInfinity(friction) ? _byName.Remove(name) : _byName.SetItem(name, friction));
    }

    /// <summary>Whether any of a Surface's classes is slippery.</summary>
    internal bool IsAskedBy(IReadOnlyList<SurfaceClass> classes)
    {
        foreach (var row in classes)
        {
            if (_byName.ContainsKey(row.Name))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>How slippery the points of a Surface Chunk are, each as one over its friction: 0 where it holds. So what lies between mud and grass is nearly as
/// slippery as the mud, and blends without a case for ground that holds.</summary>
internal sealed class ChunkSlip
{
    private const int Side = SurfaceChunk.Samples;

    private readonly float[] _slips;

    private ChunkSlip(float[] slips) => _slips = slips;

    /// <summary>Of a built chunk; null where all of it holds.</summary>
    public static ChunkSlip? Of(ISurface surface, SurfaceChunk chunk, GroundFriction friction)
    {
        if (!friction.IsAskedBy(surface.Classes))
        {
            return null;
        }

        chunk.BuildLiquid(surface);
        chunk.BuildClasses(surface);
        Span<float> rows = stackalloc float[SurfaceChunk.NoClass + 1];
        rows.Clear();
        for (var row = 0; row < chunk.ClassTable.Count; row++)
        {
            rows[row] = (float)(1 / friction[chunk.ClassTable[row].Name]);
        }

        float[]? slips = null;
        for (var k = 0; k < Side * Side; k++)
        {
            var (first, second, share) = SurfaceChunk.UnpackClasses(chunk.Classes[SurfaceChunk.IndexOf(k % Side, k / Side)]);
            var slip = float.Lerp(rows[first], rows[second], (float)share);
            if (slip > 0)
            {
                (slips ??= new float[Side * Side])[k] = slip;
            }
        }

        return slips is null ? null : new ChunkSlip(slips);
    }

    /// <summary>Between its points.</summary>
    /// <param name="x">Across the chunk, 0 to 1.</param>
    /// <param name="y">Up the chunk, 0 to 1.</param>
    public double At(double x, double y)
    {
        (x, y) = (Math.Clamp(x, 0, 1) * SurfaceChunk.Quads, Math.Clamp(y, 0, 1) * SurfaceChunk.Quads);
        var (i, j) = (Math.Min((int)x, SurfaceChunk.Quads - 1), Math.Min((int)y, SurfaceChunk.Quads - 1));
        var at = (j * Side) + i;
        return double.Lerp(double.Lerp(_slips[at], _slips[at + 1], x - i), double.Lerp(_slips[at + Side], _slips[at + Side + 1], x - i), y - j);
    }
}
