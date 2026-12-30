using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>
/// The Generator of cut wood: a <see cref="WoodRecipe"/>'s log, post or stick as a <see cref="MeshBundle"/>, with one convex hull and
/// a mass (docs/design/wood.md).
/// </summary>
/// <remarks>
/// <para>
/// Each Detail Level is laid out anew by rule: rings along the piece, an arc of bark, two split faces where it is a wedge, and an end at
/// each side. Its Submeshes take four materials, in the order of <see cref="WoodMaterials"/>: bark, split wood, sawn wood and char. What
/// burnt is a part of its own; the wood before it darkens to the char's black, so no edge shows between them. The vertex colour is
/// what the material is multiplied by, linear.
/// </para>
/// <para>The hull holds the piece but for its bumps and splinters, and for a thirtieth of its bend where that is great. The mass is of dry wood, 600 kg/m³.</para>
/// </remarks>
/// <example>
/// <code>
/// MeshBundle log = new WoodGenerator().Generate(WoodRecipe.Firewood(Seed.From(3)), context);
/// Mesh mesh = renderer.CreateMesh(log, [bark, split, sawn, charred]);
/// </code>
/// </example>
[Deterministic]
public sealed class WoodGenerator : Generator<WoodRecipe, MeshBundle>
{
    /// <summary>Dry wood, in kilograms per cubic metre.</summary>
    public const double Density = 600;

    // The most corners the hull has around a ring, the trunk's middle not counted.
    private const int HullSides = 10;

    /// <inheritdoc/>
    public override string Id => "wood";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public override MeshBundle Generate(in WoodRecipe recipe, in GenContext context)
    {
        recipe.Validate();
        return WoodMesher.Build(recipe, PhysicsOf(recipe), context);
    }

    /// <summary>The mass and the collider alone, for who never draws it: the same as <see cref="Generate"/>'s, to the bit.</summary>
    /// <param name="recipe">The piece.</param>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public static PhysicsDescription PhysicsOf(in WoodRecipe recipe)
    {
        recipe.Validate();
        var shape = new WoodShape(recipe);

        // The more it bends for its thickness, the more rings, and the fewer corners each: between two rings a bend lies outside by
        // its height over the square of their number.
        var rings = 1 + Math.Clamp((int)Math.Ceiling(Math.Sqrt(recipe.Crook * recipe.Length / (0.05 * recipe.Thickness))), 1, 8);
        var sides = Math.Min(HullSides, (PhysicsDescription.MaxHullPoints / rings) - 1);
        Span<Vector3> hull = stackalloc Vector3[PhysicsDescription.MaxHullPoints];
        var count = 0;
        for (var ring = 0; ring < rings; ring++)
        {
            var t = ring / (double)(rings - 1);
            var radius = shape.RadiusAt(t);
            for (var side = 0; side < sides; side++)
            {
                // As wide as the circle's corners need to hold it.
                var angle = shape.Split == 1 ? 2 * Math.PI * side / sides : shape.HalfAngle * ((2.0 * side / (sides - 1)) - 1);
                var out_ = radius / DetMath.Cos(shape.Split == 1 ? Math.PI / sides : shape.HalfAngle / (sides - 1));
                hull[count++] = shape.At(t, DetMath.Cos(angle) * out_, DetMath.Sin(angle) * out_);
            }

            if (shape.Split > 1)
            {
                hull[count++] = shape.At(t, 0, 0);
            }
        }

        // A frustum's volume, by the share of the circle that is left.
        var (a, b) = (shape.RadiusAt(0), shape.RadiusAt(1));
        var volume = Math.PI * recipe.Length * ((a * a) + (a * b) + (b * b)) / 3 / shape.Split;
        return new PhysicsDescription((float)(volume * Density), Vector3.Zero, hulls: [new HullCollider(hull[..count])]);
    }
}

// The piece before its bumps: how thick it is and where its axis runs, in exact arithmetic for the collider.
[Deterministic]
internal readonly struct WoodShape
{
    private readonly double _length;
    private readonly double _radius;
    private readonly double _taper;
    private readonly double _bow;
    private readonly double _sway;
    private readonly (double Sin, double Cos) _bent;

    // How far a wedge's middle lies from the trunk's, as a share of the radius.
    private readonly double _middle;

    public WoodShape(in WoodRecipe recipe)
    {
        (Split, _length, _taper) = (recipe.Split, recipe.Length, recipe.Taper);
        HalfAngle = Math.PI / Split;

        // As thick as asked where it is widest: across a trunk, a half or a third; along the split for a narrow wedge.
        _radius = recipe.Thickness / (Split <= 2 ? 2 : Math.Max(1, 2 * DetMath.Sin(HalfAngle)));
        _middle = Split == 1 ? 0 : 2 * DetMath.Sin(HalfAngle) / (3 * HalfAngle);
        _bow = recipe.Crook * recipe.Length;
        _sway = 0.4 * _bow * ((2 * recipe.Seed.At(11).ToUnitDouble()) - 1);
        var turn = 2 * Math.PI * recipe.Seed.At(10).ToUnitDouble();
        _bent = (DetMath.Sin(turn), DetMath.Cos(turn));
    }

    public int Split { get; }

    public double HalfAngle { get; }

    public double RadiusAt(double t) => _radius * (1 - (_taper * t));

    // How far the middle of what is left lies from the trunk's, towards the middle of the bark.
    public double MiddleAt(double t) => _middle * RadiusAt(t);

    // A point of the cross-section at t, 0 to 1 along it: towards the middle of the bark, and across that.
    public Vector3 At(double t, double out_, double across)
    {
        var bow = _bow * ((4 * t * (1 - t)) - (2.0 / 3));
        var sway = _sway * DetMath.Sin(2 * Math.PI * t);
        return new Vector3(
            (float)((t - 0.5) * _length),
            (float)(out_ - MiddleAt(t) + (bow * _bent.Cos) - (sway * _bent.Sin)),
            (float)(across + (bow * _bent.Sin) + (sway * _bent.Cos)));
    }
}
