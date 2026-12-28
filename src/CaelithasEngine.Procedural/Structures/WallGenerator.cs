using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>
/// The wall Generator: lays a <see cref="WallRecipe"/>'s dry stone wall stone by stone and returns it in stretches, each
/// a <see cref="MeshBundle"/> with box colliders (docs/design/structures.md).
/// </summary>
/// <remarks>
/// <para>
/// One layout holds for the whole wall, so stretches meet without a joint. Its stones are <see cref="RockGenerator"/>'s:
/// a few dozen flat ones and a dozen for the cope, each scaled to the place it fits best. Levels 0 to 2 show the stones
/// themselves at falling budgets, without the triangles nobody can see from outside; Level 3 shows one flat piece per stone from the
/// same layout. Behind them a dark core closes the joints.
/// </para>
/// <para>
/// Every vertex has texture coordinates in metres, projected on each stone's own sides and shifted per stone, and
/// tangents. The colour word holds masks: R faces up (moss), G is cavity and the depth in a joint, B is the stone's tint
/// and A the height as a share of the wall's.
/// </para>
/// <para>Colliders follow the line and the Recipe's sizes, never the stones: they are Gameplay Output.</para>
/// </remarks>
/// <example>
/// <code>
/// WallBundle wall = new WallGenerator().Generate(new WallRecipe(Seed.From(3), line), context);
/// foreach (var stretch in wall.Stretches)
/// {
///     // Draw stretch.Mesh at stretch.Origin.
/// }
/// </code>
/// </example>
[Deterministic]
public sealed class WallGenerator : Generator<WallRecipe, WallBundle>
{
    // Below this share the wall is rubble one can step over: it has no collider and no core.
    private const float LeastStanding = 0.15f;

    /// <inheritdoc/>
    public override string Id => "wall";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The line has fewer than two points, or two of them lie too near or too far apart.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A size is outside its range.</exception>
    public override WallBundle Generate(in WallRecipe recipe, in GenContext context)
    {
        Validate(recipe);
        var line = new WallLine(recipe);
        var stones = WallLayout.Lay(recipe, line);
        context.ThrowIfCancelled();
        var mason = new WallMason(recipe, line, stones, context);
        var most = recipe.Details.Of(0);
        var draft = MeshDraft.Take(context.Scratch, most, most * 3);
        var count = (int)MathF.Ceiling(line.Length / recipe.Stretch);
        var stretches = ImmutableArray.CreateBuilder<WallStretch>(count);
        for (var i = 0; i < count; i++)
        {
            context.ThrowIfCancelled();
            var (from, to) = (line.Length * i / count, line.Length * (i + 1) / count);

            // The line alone says which stretches there are and where, never the stones that happen to lie there.
            if (line.Stands(from, to))
            {
                var origin = line.At((from + to) * 0.5f).Ground;
                stretches.Add(new WallStretch(origin, mason.Build(ref draft, from, to, origin, i == count - 1, Colliders(recipe, line, from, to, origin))));
            }
        }

        return new WallBundle(stretches.ToImmutable(), stones);
    }

    // A box about every metre: as wide as the wall is at the ground, as high as it stands, turned along the line and its grade.
    private static PhysicsDescription Colliders(in WallRecipe recipe, WallLine line, float from, float to, Vector3 origin)
    {
        var count = Math.Max(1, (int)(to - from + 0.5f));
        var boxes = new List<BoxCollider>(count);
        for (var i = 0; i < count; i++)
        {
            var (a, b) = (line.At(from + ((to - from) * i / count)), line.At(from + ((to - from) * (i + 1) / count)));
            var standing = (a.Standing + b.Standing) * 0.5f;
            if (standing < LeastStanding)
            {
                continue;
            }

            var along = b.Ground - a.Ground;
            var flat = MathF.Sqrt((along.X * along.X) + (along.Z * along.Z));
            var length = MathF.Sqrt((flat * flat) + (along.Y * along.Y));
            var top = (recipe.Height * standing) + (standing > 0.985f ? recipe.Cope : 0);

            // About +Y onto the line, after about +Z onto its grade; the product is written out, as a library's may round apart.
            var (yaw, pitch) = (Half(along.X / flat, -along.Z / flat), Half(flat / length, along.Y / length));
            var turn = new Quaternion(yaw.Sin * pitch.Sin, yaw.Sin * pitch.Cos, yaw.Cos * pitch.Sin, yaw.Cos * pitch.Cos);
            boxes.Add(new BoxCollider(
                ((a.Ground + b.Ground) * 0.5f) + new Vector3(0, (top - recipe.Footing) * 0.5f, 0) - origin, turn,
                new Vector3(length * 0.5f, (top + recipe.Footing) * 0.5f, recipe.BaseWidth * 0.5f)));
        }

        return new PhysicsDescription(0, Vector3.Zero, boxes: [.. boxes]);
    }

    // The sine and cosine of half the angle of this cosine and sine, by square roots alone.
    internal static (float Sin, float Cos) Half(float cos, float sin)
    {
        var half = MathF.Sqrt(Math.Max(0, (1 - cos) * 0.5f));
        return (sin < 0 ? -half : half, MathF.Sqrt(Math.Max(0, (1 + cos) * 0.5f)));
    }

    private static void Validate(in WallRecipe recipe)
    {
        if (recipe.Line.IsDefault || recipe.Line.Length < 2)
        {
            throw new ArgumentException("A wall's line has at least two points.", nameof(recipe));
        }

        var total = 0f;
        var before = Vector3.Zero;
        for (var i = 0; i < recipe.Line.Length; i++)
        {
            var point = recipe.Line[i];
            if (!(point.Standing is >= 0 and <= 1) || !float.IsFinite(point.Across))
            {
                throw new ArgumentException($"Point {i} of the line has {point.Standing} of the wall standing and rises {point.Across} m across; keep Standing 0 to 1 and Across finite.", nameof(recipe));
            }

            if (i == 0)
            {
                continue;
            }

            var step = point.Position - recipe.Line[i - 1].Position;
            var length = MathF.Sqrt((step.X * step.X) + (step.Z * step.Z));
            if (!(length is >= 0.2f and <= 2) || !float.IsFinite(step.Y))
            {
                throw new ArgumentException($"Points {i - 1} and {i} of the line lie {length} m apart; keep 0.2 to 2 m between two points, with finite heights.", nameof(recipe));
            }

            var way = new Vector3(step.X, 0, step.Z) / length;
            if ((way.X * before.X) + (way.Z * before.Z) < -0.5f)
            {
                throw new ArgumentException($"The line turns back on itself at point {i - 1}; keep its turns under 120 degrees.", nameof(recipe));
            }

            (total, before) = (total + length, way);
        }

        if (total < 1)
        {
            throw new ArgumentException($"The line is {total} m long; a wall needs at least 1 m.", nameof(recipe));
        }

        if (!(recipe.Height is >= 0.4f and <= 2.5f && recipe.Cope is >= 0.1f and <= 0.4f && recipe.BaseWidth is >= 0.4f and <= 2
            && recipe.TopWidth >= 0.25f && recipe.TopWidth <= recipe.BaseWidth && recipe.StoneHeight is >= 0.12f and <= 0.4f
            && recipe.Footing is >= 0 and <= 1 && recipe.Stretch is >= 2 and <= 8))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), "A size is outside its range; WallRecipe's properties name each.");
        }

        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            if (recipe.Details.Of(level) < 100 * recipe.Stretch)
            {
                throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Details, "Every Detail Level needs at least 100 triangles for a metre of WallRecipe.Stretch.");
            }
        }
    }
}
