using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Trees;

namespace CaelithasEngine.Procedural.Grass;

/// <summary>
/// Grows one clump of grass from a <see cref="GrassRecipe"/>: curved blades of 7, 5 and 4 vertices for Levels 0 to
/// 2, then a card, with optional flower heads, and the Wind Word in every vertex. Grass is visual only: GPU Scatter
/// places its instances, and it has no colliders and no Impostor.
/// </summary>
/// <remarks>
/// <para>
/// A blade is a quadratic Bezier from its root through a control point to its tip, tapering to a point. Level 0 has
/// rows at a third and two thirds of it; Level 1 one row at half; Level 2 keeps every second grass blade (and every
/// flower stem) as a straight 2-triangle strip twice as wide, so it covers about as much as Level 0. Level 3 is a
/// card: two crossed upright planes of three spikes each with the blades' area, 6 opaque triangles that need no alpha test
/// (docs/research/small-flora.md). Flower heads are stars of 5, 4, 3 and 1 petals, scaled to keep their area.
/// </para>
/// <para>
/// Submeshes use <see cref="BladeSlot"/> for blades and card and <see cref="HeadSlot"/> for heads; both are drawn
/// two-sided. Each vertex's <see cref="MeshFileVertex.Color"/> is the Wind Word: the lever rises linearly from 0 at
/// the root to 1 at the tip (the shader squares it), the phase varies a little within the clump, the flutter is 1 at
/// a petal's rim, and the size is a blade's length over the tallest. <c>u</c> runs across a blade, <c>v</c> along it.
/// Apart from its output's own arrays, a run allocates nothing; 64 KiB of scratch holds any clump.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var context = new GenContext(new GenScratch(1 &lt;&lt; 16));
/// MeshBundle clump = new GrassGenerator().Generate(GrassSpecies.Flowers(Seed.From(9)), context);
/// </code>
/// </example>
[Deterministic]
public sealed class GrassGenerator : Generator<GrassRecipe, MeshBundle>
{
    /// <summary>The material slot of the blades and the card.</summary>
    public const uint BladeSlot = 0;

    /// <summary>The material slot of the flower heads.</summary>
    public const uint HeadSlot = 1;

    private const int MaxBlades = 64;
    private const int MaxFlowers = 16;
    private const int CardTriangles = 6;

    /// <inheritdoc />
    public override string Id => "grass";

    /// <inheritdoc />
    public override int Version => 1;

    // Petals per head and switch heights per level. Level 3 never hands over: Scatter's distance ends the grass.
    private static ReadOnlySpan<byte> Petals => [5, 4, 3, 1];

    private static float SwitchHeight(int level) => level switch
    {
        0 => 0.12f,
        1 => 0.06f,
        2 => 0.025f,
        _ => 0,
    };

    /// <summary>The triangles a level of a clump of <paramref name="blades"/> blades and <paramref name="flowers"/> heads takes.</summary>
    /// <param name="level">0 to 3.</param>
    /// <param name="blades">Blades, flower stems included.</param>
    /// <param name="flowers">Flower heads.</param>
    /// <returns>The triangles.</returns>
    public static int Triangles(int level, int blades, int flowers) => level switch
    {
        0 => (5 * blades) + (Petals[0] * flowers),
        1 => (3 * blades) + (Petals[1] * flowers),
        2 => (2 * (flowers + ((blades - flowers + 1) / 2))) + (Petals[2] * flowers),
        _ => CardTriangles + (Petals[3] * flowers),
    };

    /// <inheritdoc />
    /// <exception cref="ArgumentOutOfRangeException">A Recipe field is out of its range, or the clump does not fit a level's budget; the message names it.</exception>
    public override MeshBundle Generate(in GrassRecipe recipe, in GenContext context)
    {
        Validate(recipe);
        var (blades, flowers) = (recipe.Blades, recipe.Flowers);
        var mesh = MeshDraft.Take(context.Scratch, (7 * blades) + (11 * flowers) + 18, 3 * Math.Max(Triangles(0, blades, flowers), Triangles(3, blades, flowers)), maxParts: 2);
        var shapes = context.Scratch.Take<Blade>(blades);
        var tallest = recipe.BladeHeight * (flowers > 0 ? 1.15f : 1);
        var bladeSeeds = recipe.Seed.Derive("blades");
        for (var i = 0; i < blades; i++)
        {
            shapes[i] = Shape(recipe, bladeSeeds.At((ulong)i), stem: i < flowers, tallest);
        }

        var levels = new DetailLevel[MeshBundle.LevelCount];
        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            context.ThrowIfCancelled();
            mesh.Clear();
            mesh.StartPart(BladeSlot);
            if (level < 3)
            {
                for (var i = 0; i < blades; i++)
                {
                    var stem = i < flowers;
                    if (level < 2 || stem || ((i - flowers) & 1) == 0)
                    {
                        AddBlade(ref mesh, shapes[i], level, widen: level == 2 && !stem ? 2 : 1);
                    }
                }
            }
            else
            {
                AddCard(ref mesh, recipe, shapes, tallest);
            }

            if (flowers > 0)
            {
                mesh.StartPart(HeadSlot);
                for (var i = 0; i < flowers; i++)
                {
                    AddHead(ref mesh, shapes[i], recipe.HeadRadius, Petals[level]);
                }
            }

            levels[level] = mesh.ToDetailLevel(error: 0, switchScreenHeight: SwitchHeight(level));
        }

        return MeshBundle.Create(levels, recipe.Details, PhysicsDescription.None);
    }

    // One blade's curve, width, heading and wind, from its own Seed.
    private static Blade Shape(in GrassRecipe recipe, Seed seed, bool stem, float tallest)
    {
        var more = seed.Derive("more");
        var radius = recipe.ClumpRadius * MathF.Sqrt(Unit(seed, 0));
        var around = 2 * Math.PI * Unit(seed, 1);
        var root = new Vector3(radius * (float)DetMath.Cos(around), 0, radius * (float)DetMath.Sin(around));

        // Blades head outwards from the clump's middle, give or take most of a half turn.
        var heading = around + (0.8 * Math.PI * TreeMaths.Signed(seed, 2));
        var direction = new Vector3((float)DetMath.Cos(heading), 0, (float)DetMath.Sin(heading));
        var across = new Vector3(-direction.Z, 0, direction.X);
        var height = stem ? tallest : recipe.BladeHeight * (1 - (recipe.HeightJitter * Unit(more, 0)));
        var lean = Math.Min(recipe.Lean * (0.5f + Unit(more, 1)) * (stem ? 0.4f : 1), 1.5f); // never below the ground
        var (sin, cos) = ((float)DetMath.Sin(lean), (float)DetMath.Cos(lean));
        var tip = TreeMaths.Add(root, new Vector3(height * sin * direction.X, height * cos, height * sin * direction.Z));
        var arch = TreeMaths.Lerp(TreeMaths.Lerp(root, tip, 0.5f), new Vector3(root.X, height * cos, root.Z), recipe.Bend * (stem ? 0.3f : 1));
        var width = recipe.BladeWidth * (0.8f + (0.4f * Unit(more, 2))) * (stem ? 0.5f : 1);
        var phase = 0.15f * TreeMaths.Unit(seed.Derive("phase"));
        return new Blade(root, arch, tip, across, width, phase, Math.Min(1, height / tallest), TreeMaths.Unit(seed.Derive("head")));
    }

    // Level 0: rows at 0, 1/3 and 2/3 and the tip; Level 1: rows at 0 and 1/2 and the tip; Level 2: a straight strip
    // from the root to a narrow top. Widths follow 1 - t², so Levels 0 and 1 cover nearly alike.
    private static void AddBlade(ref MeshDraft mesh, in Blade blade, int level, float widen)
    {
        var rows = level == 0 ? 3 : level == 1 ? 2 : 1;
        var first = mesh.VertexCount;
        for (var row = 0; row < rows; row++)
        {
            var t = level == 2 ? 0 : (float)row / rows;
            AddPair(ref mesh, blade, t, blade.Width * widen * (1 - (t * t)));
        }

        if (level == 2)
        {
            AddPair(ref mesh, blade, 1, 0.3f * blade.Width * widen);
            mesh.AddTriangle(first, first + 1, first + 3);
            mesh.AddTriangle(first, first + 3, first + 2);
            return;
        }

        var (position, normal) = blade.At(1);
        var tip = mesh.AddVertex(new MeshFileVertex
        {
            Position = position,
            Normal = normal,
            Tangent = new Vector4(blade.Across, 1),
            TexCoord0 = new Vector2(0.5f, 1),
            Color = TreeMesher.WindWord(1, blade.Phase, 0, blade.Size),
        });
        for (var row = 0; row < rows; row++)
        {
            var (left, right) = (first + (2 * row), first + (2 * row) + 1);
            if (row + 1 < rows)
            {
                mesh.AddTriangle(left, right, right + 2);
                mesh.AddTriangle(left, right + 2, left + 2);
            }
            else
            {
                mesh.AddTriangle(left, right, tip);
            }
        }
    }

    // The left and right vertices of a row t along the blade, `width` apart.
    private static void AddPair(ref MeshDraft mesh, in Blade blade, float t, float width)
    {
        var (centre, normal) = blade.At(t);
        var word = TreeMesher.WindWord(t, blade.Phase, 0, blade.Size);
        var tangent = new Vector4(blade.Across, 1);
        mesh.AddVertex(new MeshFileVertex { Position = TreeMaths.AddScaled(centre, blade.Across, -0.5f * width), Normal = normal, Tangent = tangent, TexCoord0 = new Vector2(0, t), Color = word });
        mesh.AddVertex(new MeshFileVertex { Position = TreeMaths.AddScaled(centre, blade.Across, 0.5f * width), Normal = normal, Tangent = tangent, TexCoord0 = new Vector2(1, t), Color = word });
    }

    // Two crossed upright planes through the clump's middle, as wide as its tips reach and as tall as its blades on
    // average, each holding three spikes rooted on the ground. The six spikes together have the blades' one-sided area,
    // so the card covers about what the blades do.
    private static void AddCard(ref MeshDraft mesh, in GrassRecipe recipe, ReadOnlySpan<Blade> shapes, float tallest)
    {
        var (reach, height, area) = (0f, 0f, 0f);
        foreach (var blade in shapes)
        {
            reach = Math.Max(reach, MathF.Sqrt((blade.Tip.X * blade.Tip.X) + (blade.Tip.Z * blade.Tip.Z)));
            height += blade.Tip.Y;
            area += 0.65f * blade.Width * TreeMaths.Distance(blade.Root, blade.Tip);
        }

        height = Math.Max(height / shapes.Length, 1e-3f);
        var half = Math.Max(0.8f * reach, 1e-3f);
        var spike = Math.Min(2 * half / 3, area / (3 * height));
        var card = recipe.Seed.Derive("card");
        var turn = Math.PI * TreeMaths.Unit(card);
        for (var plane = 0; plane < 2; plane++)
        {
            var angle = turn + (0.5 * Math.PI * plane);
            var along = new Vector3((float)DetMath.Cos(angle), 0, (float)DetMath.Sin(angle));
            var normal = TreeMaths.Cross(along, Vector3.UnitY);
            var tangent = new Vector4(along, 1);
            var foot = TreeMesher.WindWord(0, 0, 0, height / tallest);
            for (var k = 0; k < 3; k++)
            {
                var x = (-half) + (2 * half * (k + 0.5f) / 3);
                var y = height * (0.85f + (0.3f * TreeMaths.Unit(card.At((ulong)((3 * plane) + k)))));
                var phase = 0.15f * TreeMaths.Unit(card.Derive("phase").At((ulong)((3 * plane) + k)));
                var u = (k + 0.5f) / 3;
                var left = mesh.AddVertex(new MeshFileVertex { Position = TreeMaths.Scale(along, x - (0.5f * spike)), Normal = normal, Tangent = tangent, TexCoord0 = new Vector2(u - (0.5f * spike / (2 * half)), 0), Color = foot });
                var right = mesh.AddVertex(new MeshFileVertex { Position = TreeMaths.Scale(along, x + (0.5f * spike)), Normal = normal, Tangent = tangent, TexCoord0 = new Vector2(u + (0.5f * spike / (2 * half)), 0), Color = foot });
                var tip = mesh.AddVertex(new MeshFileVertex
                {
                    Position = TreeMaths.AddScaled(TreeMaths.Scale(along, x), Vector3.UnitY, y),
                    Normal = normal,
                    Tangent = tangent,
                    TexCoord0 = new Vector2(u, 1),
                    Color = TreeMesher.WindWord(1, phase, 0, height / tallest),
                });
                mesh.AddTriangle(left, right, tip);
            }
        }
    }

    // A star of petals at a stem's tip, facing along the stem; fewer petals are wider and longer, so the head keeps
    // its area. One petal is a triangle around the centre.
    private static void AddHead(ref MeshDraft mesh, in Blade stem, float radius, int petals)
    {
        var (centre, _) = stem.At(1);
        var facing = TreeMaths.Normalize(TreeMaths.Sub(stem.Tip, stem.Arch), Vector3.UnitY);
        var a = TreeMaths.Perpendicular(facing);
        var b = TreeMaths.Cross(facing, a);
        var tangent = new Vector4(a, 1);
        var spin = 2 * Math.PI * stem.Turn;
        if (petals == 1)
        {
            var r = 0.8f * radius * HeadScale(1);
            var start = mesh.VertexCount;
            for (var k = 0; k < 3; k++)
            {
                AddRim(ref mesh, centre, a, b, facing, tangent, r, spin + (2 * Math.PI * k / 3), stem);
            }

            mesh.AddTriangle(start, start + 1, start + 2);
            return;
        }

        var middle = mesh.AddVertex(new MeshFileVertex
        {
            Position = centre,
            Normal = facing,
            Tangent = tangent,
            TexCoord0 = new Vector2(0.5f, 0.5f),
            Color = TreeMesher.WindWord(1, stem.Phase, 0, stem.Size),
        });
        var width = 0.55 * Math.PI / petals;
        var petal = radius * HeadScale(petals);
        for (var k = 0; k < petals; k++)
        {
            var angle = spin + (2 * Math.PI * k / petals);
            var left = AddRim(ref mesh, centre, a, b, facing, tangent, petal, angle - width, stem);
            var right = AddRim(ref mesh, centre, a, b, facing, tangent, petal, angle + width, stem);
            mesh.AddTriangle(middle, left, right);
        }
    }

    private static int AddRim(ref MeshDraft mesh, Vector3 centre, Vector3 a, Vector3 b, Vector3 facing, Vector4 tangent, float radius, double angle, in Blade stem)
    {
        var (c, s) = ((float)DetMath.Cos(angle), (float)DetMath.Sin(angle));
        return mesh.AddVertex(new MeshFileVertex
        {
            Position = TreeMaths.AddScaled(TreeMaths.AddScaled(centre, a, radius * c), b, radius * s),
            Normal = facing,
            Tangent = tangent,
            TexCoord0 = new Vector2(0.5f + (0.5f * c), 0.5f + (0.5f * s)),
            Color = TreeMesher.WindWord(1, stem.Phase, 1, stem.Size),
        });
    }

    // How much a head of `petals` petals grows to keep a five-petal head's area.
    private static float HeadScale(int petals)
    {
        static double Area(int p) => p == 1 ? 0.75 * Math.Sqrt(3) * 0.64 : 0.5 * p * DetMath.Sin(1.1 * Math.PI / p);
        return (float)Math.Sqrt(Area(5) / Area(petals));
    }

    private static float Unit(Seed seed, int part) => 0.5f * (TreeMaths.Signed(seed, part) + 1);

    private static void Validate(in GrassRecipe recipe)
    {
        Count(recipe.Blades, 1, MaxBlades, nameof(GrassRecipe.Blades));
        Count(recipe.Flowers, 0, Math.Min(MaxFlowers, recipe.Blades), nameof(GrassRecipe.Flowers));
        Range(recipe.ClumpRadius, 0, 2, nameof(GrassRecipe.ClumpRadius));
        Range(recipe.BladeHeight, 0.005f, 4, nameof(GrassRecipe.BladeHeight));
        Range(recipe.HeightJitter, 0, 0.9f, nameof(GrassRecipe.HeightJitter));
        Range(recipe.BladeWidth, 0.0005f, 0.5f, nameof(GrassRecipe.BladeWidth));
        Range(recipe.Lean, 0, 1.4f, nameof(GrassRecipe.Lean));
        Range(recipe.Bend, 0, 1, nameof(GrassRecipe.Bend));
        Range(recipe.HeadRadius, 0.001f, 0.5f, nameof(GrassRecipe.HeadRadius));
        if (recipe.Details.LowPoly)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), "Grass has no low-poly variant: its blades are already a few triangles each. Use DetailBudgets.Grass.");
        }

        for (var level = 0; level < MeshBundle.LevelCount; level++)
        {
            var needs = Triangles(level, recipe.Blades, recipe.Flowers);
            if (level > 0 && recipe.Details.Of(level) > recipe.Details.Of(level - 1))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(recipe),
                    recipe.Details,
                    $"A clump's budgets must not rise from one level to the next, but Level {level}'s {recipe.Details.Of(level)} is over Level {level - 1}'s {recipe.Details.Of(level - 1)}.");
            }

            if (needs > recipe.Details.Of(level))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(recipe),
                    recipe.Details,
                    $"A clump of {recipe.Blades} blades and {recipe.Flowers} flowers needs {needs} triangles at Level {level}, over its budget of {recipe.Details.Of(level)}: raise the budget or use fewer blades.");
            }

            // The card is a fixed six triangles, so a clump of a few bare blades would cost more far away than near.
            if (level > 0 && needs >= Triangles(level - 1, recipe.Blades, recipe.Flowers))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(recipe),
                    $"A clump of {recipe.Blades} blades and {recipe.Flowers} flowers costs no less at Level {level} ({needs} triangles) than at Level {level - 1}: use more blades (7 bare blades are enough) or add flowers.");
            }
        }

        if (recipe.BladeMaterial.Graph is null || (recipe.Flowers > 0 && recipe.HeadMaterial.Graph is null))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), "A clump needs its BladeMaterial, and HeadMaterial when it has flowers, such as GrassMaterials.Blade(seed).");
        }

        static void Range(float value, float min, float max, string name)
        {
            if (!(value >= min && value <= max))
            {
                throw new ArgumentOutOfRangeException(name, value, $"GrassRecipe.{name} must be from {min} to {max}.");
            }
        }

        static void Count(int value, int min, int max, string name)
        {
            if (value < min || value > max)
            {
                throw new ArgumentOutOfRangeException(name, value, $"GrassRecipe.{name} must be from {min} to {max}.");
            }
        }
    }

    // A blade's quadratic Bezier from Root through Arch to Tip, its width axis and its wind.
    private readonly record struct Blade(Vector3 Root, Vector3 Arch, Vector3 Tip, Vector3 Across, float Width, float Phase, float Size, float Turn)
    {
        // The point t along the blade and the face's normal there, at right angles to the width axis.
        public (Vector3 Position, Vector3 Normal) At(float t)
        {
            var s = 1 - t;
            var position = TreeMaths.Add(TreeMaths.Add(TreeMaths.Scale(Root, s * s), TreeMaths.Scale(Arch, 2 * s * t)), TreeMaths.Scale(Tip, t * t));
            var along = TreeMaths.Add(TreeMaths.Scale(TreeMaths.Sub(Arch, Root), 2 * s), TreeMaths.Scale(TreeMaths.Sub(Tip, Arch), 2 * t));
            return (position, TreeMaths.Normalize(TreeMaths.Cross(Across, along), Vector3.UnitY));
        }
    }
}
