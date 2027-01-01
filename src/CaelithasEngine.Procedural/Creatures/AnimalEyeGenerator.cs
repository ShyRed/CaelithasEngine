using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>The Generator of an animal's eyes near by (docs/design/animals.md): balls and lids as a mesh on the animal's own bones. All of its output is for looks.</summary>
/// <remarks>The ball sits where the skin is, wherever that lies, and the lids run out onto it, so eyes fit any plan by three numbers.</remarks>
[Deterministic]
public sealed class AnimalEyeGenerator : Generator<AnimalEyeRecipe, MeshBundle>
{
    /// <summary>The material slot of the balls: smooth and wet.</summary>
    public const uint Ball = 0;

    /// <summary>The material slot of the lids: as the coat.</summary>
    public const uint Lids = 1;

    private static readonly DetailBudgets Budgets = new(2_900, 1_000, 360, 200);

    private static ReadOnlySpan<int> Around => [24, 14, 8, 6];

    private static ReadOnlySpan<int> Down => [9, 5, 3, 2];

    private static ReadOnlySpan<float> Switches => [0.25f, 0.1f, 0.04f, 0];

    /// <inheritdoc/>
    public override string Id => "animal-eyes";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    public override int LookRevision => 2;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The animal's plan is broken, a number is out of its range, or there is no skin where the eyes should be.</exception>
    public override MeshBundle Generate(in AnimalEyeRecipe recipe, in GenContext context)
    {
        recipe.Eyes.Validate();
        return Make(recipe, new AnimalGenerator().Generate(recipe.Animal, context), context);
    }

    [VisualOutput]
    private static MeshBundle Make(in AnimalEyeRecipe recipe, Animal animal, in GenContext context)
    {
        var layout = new AnimalLayout(recipe.Animal.Plan);
        var body = AnimalMeshGenerator.ShapeOf(recipe.Animal, layout, eyes: recipe.Eyes);
        var paint = recipe.Coat is { } coat ? new AnimalMeshGenerator.Paint(coat, recipe.Animal, animal.Height, layout, 1) : null;
        AnimalEye[] eyes = [new(recipe, animal, layout, body, paint, 1), new(recipe, animal, layout, body, paint, -1)];
        var levels = new DetailLevel[MeshBundle.LevelCount];
        for (var level = 0; level < levels.Length; level++)
        {
            context.ThrowIfCancelled();
            var mesh = MeshDraft.Take(new GenScratch(8 << 20), 4 * Budgets.Of(0), 6 * Budgets.Of(0));
            mesh.StartPart(Ball);
            foreach (var eye in eyes)
            {
                eye.LayBall(ref mesh, Down[level], Around[level]);
                if (recipe.Eyes.Wet > 0 && level < 2)
                {
                    eye.LayTear(ref mesh, Around[level]);
                }
            }

            mesh.StartPart(Lids);
            foreach (var eye in eyes)
            {
                eye.LayLid(ref mesh, 1, Down[level], Around[level]);
                eye.LayLid(ref mesh, -1, Down[level], Around[level]);
            }

            mesh.Tangents();
            levels[level] = mesh.ToDetailLevel(0.002f * level, Switches[level]);
        }

        // The lids wear the coat's texture as the skin about them does.
        var bundle = MeshBundle.Create(levels, Budgets, PhysicsDescription.None, joints: animal.Skeleton.Joints);
        return recipe.Coat is { MetresPerTile: not 0 } hair ? bundle.WithUvsAlong(body, hair.MetresPerTile) : bundle;
    }
}

// One eye: a frame on the skin, out of the head, along the eye and up across it.
[VisualOutput]
internal sealed class AnimalEye
{
    private readonly AnimalEyes _eyes;
    private readonly ImmutableArray<AnimalPart> _parts;
    private readonly AnimalLayout _layout;
    private readonly ShapeDraft _body;
    private readonly AnimalMeshGenerator.Paint? _paint;
    private readonly BoneWeights _held;
    private readonly float _radius;
    private readonly Vector3 _from;
    private readonly Vector3 _centre;
    private readonly Vector3 _out;
    private readonly Vector3 _along;
    private readonly Vector3 _up;

    public AnimalEye(in AnimalEyeRecipe recipe, Animal animal, AnimalLayout layout, ShapeDraft body, AnimalMeshGenerator.Paint? paint, int side)
    {
        (_eyes, _layout, _body, _paint, _radius) = (recipe.Eyes, layout, body, paint, recipe.Eyes.Radius * animal.Height);
        _parts = recipe.Animal.Plan.Parts;
        _held = BoneWeights.On(animal.Skeleton.Head);
        _out = new Vector3(side * MathF.Cos(_eyes.Forward), 0, MathF.Sin(_eyes.Forward));

        // Along the eye towards its front corner, which lies lower.
        var level = new Vector3(-side * MathF.Sin(_eyes.Forward), 0, MathF.Cos(_eyes.Forward));
        _along = (level * MathF.Cos(_eyes.Tilt)) - (Vector3.UnitY * MathF.Sin(_eyes.Tilt));
        _up = (Vector3.UnitY * MathF.Cos(_eyes.Tilt)) + (level * MathF.Sin(_eyes.Tilt));

        // From inside the head, straight below the place on the skin where the eye is. As deep in it as leaves a little of the ball outside.
        var middle = new Vector3(0, _eyes.Up * animal.Height, _eyes.Ahead * animal.Height);
        middle += Vector3.UnitX * (side * Skin(middle, Vector3.UnitX * side));
        _from = middle - (2 * _radius * _out);
        _centre = _from + (_out * (Skin(0, 0) + (0.3f * _radius) - _radius));
    }

    // Room for the ball in the head's own mesh, which is too coarse to follow the skin to the millimetre and would come out in front of it.
    public Loft Socket => new([Station.Round(_centre, 1.08f * _radius)]);

    public void LayBall(ref MeshDraft mesh, int rows, int columns)
    {
        // From the pole out to where the lids cover it.
        const float Far = 1.25f;
        Lay(ref mesh, rows, columns, (down, round) =>
        {
            var (far, turn) = (down * Far, round * MathF.Tau);
            var (a, b) = (MathF.Sin(far) * MathF.Cos(turn), MathF.Sin(far) * MathF.Sin(turn));
            var normal = (_out * MathF.Cos(far)) + (_along * a) + (_up * b);
            var pupil = MathF.Sqrt((a * a / (_eyes.PupilLong * _eyes.PupilLong)) + (b * b / (_eyes.PupilHigh * _eyes.PupilHigh)));
            var iris = MathF.Sqrt((a * a) + (b * b));

            // A pupil without a sharp edge: in a dark eye it is barely set off.
            var colour = Vector3.Lerp(new Vector3(0.004f), _eyes.Iris * (0.7f + (0.6f * iris)), Smooth((pupil - 0.5f) / 1.2f));
            return (_centre + (_radius * normal), normal, Vector3.Lerp(colour, _eyes.White, Smooth((Math.Abs(a) - 0.76f) / 0.07f)));
        });
    }

    // The wet line where the ball meets the lower lid: a hollow bead, which shows the sky whichever way one looks.
    public void LayTear(ref MeshDraft mesh, int columns) => Lay(ref mesh, 2, columns, (down, round) =>
    {
        var turn = MathF.PI * round;
        var a = _eyes.Opening * MathF.Cos(turn) * _radius;
        var b = -((_eyes.Below * MathF.Pow(MathF.Sin(turn), 0.8f)) - (_eyes.Wet * (1 - down) * MathF.Sin(turn))) * _radius;
        var (ball, lid) = (MathF.Sqrt(Math.Max((_radius * _radius) - (a * a) - (b * b), 0)), MathF.Sqrt(Math.Max((1.44f * _radius * _radius) - (a * a) - (b * b), 0)));
        var (sin, cos) = MathF.SinCos(0.15f + (1.05f * down));

        // It faces the middle of the eye all around, so the sun catches it in one place and not all along.
        var inwards = (_up * MathF.Sin(turn)) - (_along * MathF.Cos(turn));
        return (_centre + (_along * a) + (_up * b) + (_out * (float.Lerp(ball, lid, down * down) + (0.01f * _radius))), (_out * cos) + (inwards * sin), _eyes.Edge * 2);
    });

    // The upper lid for 1, the lower one for -1: from the ball over its edge and out onto the skin.
    public void LayLid(ref MeshDraft mesh, int above, int rows, int columns)
    {
        var (open, reach) = (above > 0 ? _eyes.Above : _eyes.Below, above > 0 ? 1.75f : 1.65f);
        Lay(ref mesh, rows + 1, columns, (down, round) =>
        {
            var turn = MathF.PI * (above > 0 ? 1 - round : round);
            var (cos, sin) = (MathF.Cos(turn), MathF.Sin(turn));
            var row = down * (rows + 1);
            var out1 = Math.Clamp((row - 1) / rows, 0, 1);
            var spread = Smooth(out1);

            // Its edge is an almond on the ball, its other end a wider one on the skin.
            var a = float.Lerp(_eyes.Opening * cos, 1.85f * cos, out1) * _radius;
            var b = float.Lerp(open * MathF.Pow(sin, 0.8f), reach * sin, out1) * above * _radius;
            var ball = MathF.Sqrt(Math.Max((_radius * _radius) - (a * a) - (b * b), 0));
            var lid = MathF.Sqrt(Math.Max((1.44f * _radius * _radius) - (a * a) - (b * b), 0));
            var skin = Skin(a, b) - Vector3.Distance(_centre, _from);
            var height = row < 0.5f ? ball - (0.02f * _radius) : float.Lerp(Math.Max(lid, skin + (0.03f * _radius)), skin - (0.02f * _radius), spread);
            var crease = above > 0 ? MathF.Exp(-MathF.Pow((out1 - 0.5f) / 0.13f, 2)) * sin : 0;
            var at = _centre + (_along * a) + (_up * b) + (_out * (height - (_eyes.Crease * _radius * crease)));
            var coat = _paint is null ? Vector3.One : Coat(at);
            return (at, default, Vector3.Lerp(_eyes.Edge, coat * (1 - (5 * _eyes.Crease * crease)), Smooth(above > 0 ? (out1 - 0.1f) / 0.2f : (out1 - 0.04f) / 0.2f)));
        });
    }

    private Vector3 Coat(Vector3 at)
    {
        Span<PartShare> shares = stackalloc PartShare[ShapeDraft.MaxParts];
        var count = _body.At(at, shares);

        // The skin around the eye, not the dark of the part that stands for it.
        var kept = 0;
        for (var i = 0; i < count; i++)
        {
            if (_parts[_layout.Limbs[shares[i].Part].Part].Name != _eyes.Part)
            {
                shares[kept++] = shares[i];
            }
        }

        return kept == 0 ? _eyes.Edge : _paint!.ColourAt(_layout, shares[..kept], at);
    }

    // How far out the skin lies there, along the way the eye looks.
    private float Skin(float a, float b) => Skin(_from + (_along * a) + (_up * b), _out);

    private float Skin(Vector3 from, Vector3 way)
    {
        var (inside, outside) = (0f, 20 * _radius);
        for (var i = 0; i < 24; i++)
        {
            var middle = (inside + outside) / 2;
            var at = from + (way * middle);
            (inside, outside) = _body.Distance(at.X, at.Y, at.Z) < 0 ? (middle, outside) : (inside, middle);
        }

        return inside;
    }

    private void Lay(ref MeshDraft mesh, int rows, int columns, Func<float, float, (Vector3 At, Vector3 Normal, Vector3 Colour)> surface)
    {
        const float Near = 0.004f;
        var first = mesh.VertexCount;
        for (var r = 0; r <= rows; r++)
        {
            for (var c = 0; c <= columns; c++)
            {
                var (down, round) = (r / (float)rows, c / (float)columns);
                var (at, normal, colour) = surface(down, round);
                if (normal == default)
                {
                    var along = surface(Math.Min(down + Near, 1), round).At - surface(Math.Max(down - Near, 0), round).At;
                    var across = surface(down, Math.Min(round + Near, 1)).At - surface(down, Math.Max(round - Near, 0)).At;
                    normal = Vector3.Cross(across, along);
                    normal *= Vector3.Dot(normal, _out) < 0 ? -1 : 1;
                    normal = normal.LengthSquared() > 1e-18f ? Vector3.Normalize(normal) : _out;
                }

                var vertex = mesh.AddVertex(new MeshFileVertex(at, normal, default, new Vector2(round, down) * 0.1f, default, AnimalMeshGenerator.Paint.Rgba(colour), 0));
                mesh.Weigh(vertex, _held);
                if (r > 0 && c > 0)
                {
                    var (a, b, d) = (vertex - columns - 2, vertex - columns - 1, vertex - 1);
                    Quad(ref mesh, a, b, vertex, d);
                }
            }
        }
    }

    // Both triangles face the way their normals do.
    private static void Quad(ref MeshDraft mesh, int a, int b, int c, int d)
    {
        var way = Vector3.Cross(mesh.Vertices[b].Position - mesh.Vertices[a].Position, mesh.Vertices[d].Position - mesh.Vertices[a].Position)
            + Vector3.Cross(mesh.Vertices[d].Position - mesh.Vertices[c].Position, mesh.Vertices[b].Position - mesh.Vertices[c].Position);
        var turned = Vector3.Dot(way, mesh.Vertices[a].Normal + mesh.Vertices[b].Normal + mesh.Vertices[c].Normal + mesh.Vertices[d].Normal) < 0;
        Triangle(ref mesh, a, turned ? c : b, turned ? b : c);
        Triangle(ref mesh, a, turned ? d : c, turned ? c : d);
    }

    private static void Triangle(ref MeshDraft mesh, int a, int b, int c)
    {
        var (p, q, r) = (mesh.Vertices[a].Position, mesh.Vertices[b].Position, mesh.Vertices[c].Position);
        if (Vector3.Cross(q - p, r - p).LengthSquared() > 1e-20f)
        {
            mesh.AddTriangle(a, b, c);
        }
    }

    private static float Smooth(float x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }
}
