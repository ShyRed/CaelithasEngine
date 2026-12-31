using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>Where a surface lies: the place at <paramref name="along"/> and <paramref name="around"/>.</summary>
/// <remarks>
/// It must be pure (ADR 0006): the same place for the same two numbers, without a state, a clock or a chance that isn't the Recipe's Seed. It
/// is asked several times for one vertex, in no promised order, and up to a thousandth of the way past every edge; one that has nothing
/// there gives the edge itself.
/// </remarks>
/// <param name="along">From the first row to the last: Stations of a <see cref="Loft"/>, points of a <see cref="Turned"/> line, or what a game likes.</param>
/// <param name="around">From the first column to the last: radians, or what a game likes.</param>
public delegate Vector3 SheetSurface(float along, float around);

/// <summary>Which side of a <see cref="Sheet"/> a vertex belongs to.</summary>
public enum SheetSide
{
    /// <summary>The one the surface was given for.</summary>
    Outer,

    /// <summary>The one behind it, by the Sheet's thickness.</summary>
    Inner,

    /// <summary>The narrow one along an edge, from the outer to the inner.</summary>
    Hem,
}

/// <summary>Where on a <see cref="Sheet"/> a vertex lies: for its colour and its bones.</summary>
/// <param name="Along">As the surface was asked.</param>
/// <param name="Around">As the surface was asked.</param>
/// <param name="Side">Which side it belongs to.</param>
public readonly record struct SheetSpot(float Along, float Around, SheetSide Side);

/// <summary>A four-cornered opening in a <see cref="Sheet"/>, such as a helm's slit for the eyes.</summary>
/// <param name="AroundFrom">From where round it.</param>
/// <param name="AroundTo">To where, further round.</param>
/// <param name="AlongFrom">From where along; by default from the Sheet's beginning.</param>
/// <param name="AlongTo">To where along; by default to its end.</param>
public readonly record struct SheetOpening(float AroundFrom, float AroundTo, float AlongFrom = float.NegativeInfinity, float AlongTo = float.PositiveInfinity);

/// <summary>
/// Rows and columns laid straight on a surface, for what is thinner than a grid's cells or has to stay sharp: clothes, a banner, a helm, a
/// bucket, a turned leg. <see cref="MeshDraft.Lay"/> makes the mesh.
/// </summary>
/// <remarks>
/// <para>
/// Columns are spread from one edge to the other and rows from one end to the other, so an edge or a hem lies in the same place in every Detail
/// Level; only what is between gets coarser. Make a level by the same Sheet <c>with</c> fewer <see cref="Rows"/> and <see cref="Columns"/>.
/// Normals come from the surface, so every level is shaded alike; where a level is too coarse for what the surface does between two rows, take
/// them from the quads instead (<see cref="HasQuadNormals"/>).
/// </para>
/// <para>
/// The outer side is the one that <c>around × along</c> points to, by the right hand: outwards for a <see cref="Loft"/>'s skin and for a
/// <see cref="Turned"/> line that runs upwards. Its functions must be as pure as a <see cref="SheetSurface"/>, and change evenly.
/// </para>
/// </remarks>
public sealed record Sheet
{
    /// <summary>All the way round, in radians. Where a Sheet's part is as wide, its two edges close.</summary>
    public static (float From, float To) AllRound => (0, MathF.Tau);

    /// <summary>How many rows of quads. They are shared out among the stretches between the kept places, one at least for each.</summary>
    public required int Rows { get; init; }

    /// <summary>How many columns of quads; three at least where it closes, and one at least on each side of an opening's edge.</summary>
    public required int Columns { get; init; }

    /// <summary>From where to where round it reaches, by the way along. By default <see cref="AllRound"/>. Where this becomes narrower, a slit
    /// begins that widens evenly, as in a tunic; what has corners is one of the <see cref="Openings"/>. It runs from −π to π if one of them lies at 0.</summary>
    public Func<float, (float From, float To)>? Part { get; init; }

    /// <summary>Where along it begins, by the way around; 0 by default.</summary>
    public Func<float, float>? Start { get; init; }

    /// <summary>Where along it ends, by the way around; 1 by default. A hem that isn't level is a function here.</summary>
    public Func<float, float>? End { get; init; }

    /// <summary>Places along at which every level has a row: where a slit begins, at a belt, at a corner of a line.</summary>
    public ImmutableArray<float> Keep { get; init; } = [];

    /// <summary>
    /// What is cut out of it. Every level has a row and a column along each edge, so an opening keeps its place and its corners, and its edges
    /// follow the surface. Several that touch make one with more corners. They lie inside the <see cref="Part"/>, off its edges.
    /// </summary>
    public ImmutableArray<SheetOpening> Openings { get; init; } = [];

    /// <summary>
    /// Whether its normals come from the quads as they are laid, each as much as it is large, and not from the surface. For a level whose quads are
    /// wider than the surface's folds: a normal from inside a crease that the quads cut across would darken all of them. Off by default.
    /// </summary>
    public bool HasQuadNormals { get; init; }

    /// <summary>How thick it is, in metres: with an inner side and a hem along every edge. 0 leaves the outer side alone, open at its edges.</summary>
    public float Thickness { get; init; }

    /// <summary>
    /// How far in from the edges the inner side reaches at least, in metres, for what is only seen into from there: a tunic at its hem and its
    /// neck. By default it is everywhere. Without a body inside one sees through the rest.
    /// </summary>
    public float? Lining { get; init; }

    /// <summary>The most vertices <see cref="MeshDraft.Lay"/> makes of it.</summary>
    public int MaxVertices => Thickness > 0 ? (2 * (Rows + 1) * (Columns + 1)) + (4 * (Rows + Columns + 2) * (1 + Openings.Length)) : (Rows + 1) * (Columns + 1);

    /// <summary>The most triangles.</summary>
    public int MaxTriangles => Thickness > 0 ? (4 * Rows * Columns) + (4 * (Rows + Columns) * (1 + Openings.Length)) : 2 * Rows * Columns;
}
