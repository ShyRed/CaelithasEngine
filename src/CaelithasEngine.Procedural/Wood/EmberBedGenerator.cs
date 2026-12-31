using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>
/// The Generator of what lies under a fire: an <see cref="EmberBedRecipe"/>'s ash with coals in it and on it, as one
/// <see cref="MeshBundle"/> (docs/design/wood.md, "The bed").
/// </summary>
/// <remarks>
/// <para>
/// It lies on level ground at height 0 with its middle on the origin, Y up, and its rim goes a little below, so it meets ground that is not
/// quite even. The coals are short pieces of burnt wood, the <see cref="WoodGenerator"/>'s. Its Submeshes take four materials, in the
/// order of <see cref="EmberBedMaterials"/>: ash, black coals, coals under a coat of ash, and what glows, which is what lies deep
/// between the coals. A level has only those that show.
/// </para>
/// <para>
/// Only a look: it stops nobody, so its <see cref="PhysicsDescription"/> is empty. Of scratch memory it takes about 2 MB and 0.15 MB for
/// each coal, so 16 MB are enough for 90.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// MeshBundle bed = new EmberBedGenerator().Generate(new EmberBedRecipe(Seed.From(3)), context);
/// Mesh mesh = renderer.CreateMesh(bed, [ash, coal, ashen, glow]);
/// </code>
/// </example>
[VisualOutput]
public sealed class EmberBedGenerator : Generator<EmberBedRecipe, MeshBundle>
{
    // How far the rim goes below the ground, as a share of the ash's height, and at least so many metres.
    private const float Sunk = 0.5f;
    private const float LeastSunk = 0.015f;

    // The mound's rings and sides, and the level of each coal's own mesh and how many of the coals are left, at each Detail Level.
    private static ReadOnlySpan<int> Rings => [12, 11, 5, 2];

    private static ReadOnlySpan<int> Around => [48, 44, 20, 9];

    private static ReadOnlySpan<int> CoalLevels => [1, 2, 3, 3];

    private static ReadOnlySpan<float> Kept => [1, 1, 0.7f, 0];

    // What a coal of each level takes at most.
    private static ReadOnlySpan<int> CoalTriangles => [280, 100, 56, 56];

    // How hot the ash has to be to glow, over what each Recipe needs: from afar no coals hide it, so less of it glows.
    private static ReadOnlySpan<float> Cooler => [0, 0, 0.05f, 0.3f];

    // All coals are drawn this thick on the mean and then scaled, so that small ones are as fine as large ones.
    private const double DrawnSize = 0.045;

    // How thick a coal shows, as a share of the picture's height, where the next level takes over: the wood's own limits.
    private static ReadOnlySpan<float> Switches => [0.0145f, 0.0058f, 0.0022f, 0];

    /// <inheritdoc/>
    public override string Id => "ember-bed";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public override MeshBundle Generate(in EmberBedRecipe recipe, in GenContext context)
    {
        recipe.Validate();
        var budgets = new DetailBudgets(Most(recipe, 0), Most(recipe, 1), Most(recipe, 2), Most(recipe, 3));
        var bed = new Bed(recipe);
        var levels = new DetailLevel[MeshBundle.LevelCount];
        var work = new WoodMesher.Workspace(context.Scratch);

        // One coal at a time, and all of them side by side until each triangle has its material.
        var coal = MeshDraft.Take(context.Scratch, 3 * CoalTriangles[0], 3 * CoalTriangles[0]);
        var from = context.Scratch.Take<MeshFileVertex>(2 * recipe.Coals * CoalTriangles[0]);
        var corners = context.Scratch.Take<int>(3 * recipe.Coals * CoalTriangles[0]);
        var made = context.Scratch.Take<int>(from.Length);
        var mesh = MeshDraft.Take(context.Scratch, (6 * Rings[0] * Around[0]) + (2 * recipe.Coals * CoalTriangles[0]), 3 * Most(recipe, 0));
        for (var level = 0; level < levels.Length; level++)
        {
            context.ThrowIfCancelled();
            mesh.Clear();
            var (vertices, count) = (0, 0);
            for (var i = 0; i < (int)(Kept[level] * recipe.Coals); i++)
            {
                coal.Clear();
                WoodMesher.Draw(ref coal, bed.CoalOf(i, out var place, out var isAshen), CoalLevels[level], work);
                foreach (var corner in coal.Indices)
                {
                    corners[count++] = vertices + (int)corner;
                }

                foreach (ref readonly var vertex in coal.Vertices)
                {
                    from[vertices++] = vertex with
                    {
                        Position = (Vector3.Transform(vertex.Position, place.Rotation) * place.Scale) + place.Translation,
                        Normal = Vector3.Transform(vertex.Normal, place.Rotation),
                        Tangent = new Vector4(Vector3.Transform(new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z), place.Rotation), vertex.Tangent.W),

                        // Until it is copied: which of the two a coal is.
                        Color = isAshen ? 1u : 0,
                    };
                }
            }

            for (var material = 0; material < EmberBedMaterials.Count; material++)
            {
                mesh.StartPart((uint)material);
                bed.AddMound(ref mesh, Rings[level], Around[level], Cooler[level], material);
                made[..vertices].Fill(-1);
                for (var t = 0; t < count; t += 3)
                {
                    var (a, b, c) = (corners[t], corners[t + 1], corners[t + 2]);
                    if ((bed.IsHot(from[a].Position, from[b].Position, from[c].Position) ? EmberBedMaterials.Glow : from[a].Color != 0 ? EmberBedMaterials.Ashen : EmberBedMaterials.Coal) == material)
                    {
                        mesh.AddTriangle(Copy(ref mesh, from, made, a), Copy(ref mesh, from, made, b), Copy(ref mesh, from, made, c));
                    }
                }
            }

            levels[level] = mesh.ToDetailLevel((float)recipe.CoalSize * 0.02f * (1 << level), Switches[level] * (float)(recipe.Width / recipe.CoalSize));
        }

        return MeshBundle.Create(levels, budgets, PhysicsDescription.None);

        static int Copy(ref MeshDraft mesh, ReadOnlySpan<MeshFileVertex> from, Span<int> made, int at) => made[at] >= 0 ? made[at] : made[at] = mesh.AddVertex(from[at] with { Color = uint.MaxValue });
    }

    private static int Most(in EmberBedRecipe recipe, int level) =>
        (2 * Rings[level] * Around[level]) + ((int)(Kept[level] * recipe.Coals) * CoalTriangles[level]);

    [VisualOutput]
    private sealed class Bed
    {
        private readonly EmberBedRecipe _recipe;
        private readonly NoiseKey _noise;
        private readonly float _radius;
        private readonly float _core;
        private readonly float _height;
        private readonly float _size;
        private readonly float _ash;

        public Bed(in EmberBedRecipe recipe)
        {
            (_recipe, _noise) = (recipe, NoiseKey.From(recipe.Seed.At(1)));
            (_radius, _core, _height, _size, _ash) = (0.5f * (float)recipe.Width, 0.5f * (float)(recipe.Width * recipe.Core), (float)recipe.Height, (float)recipe.CoalSize, (float)recipe.Ash);
        }

        // A coal and where it lies: closer together towards the middle, where they also lie on one another.
        public WoodRecipe CoalOf(int index, out MeshTransform place, out bool isAshen)
        {
            var own = _recipe.Seed.At(2).At((ulong)index);

            // A few large ones among many small.
            var u = own.At(0).ToUnitDouble();
            var share = 0.4 + (1.2 * u * u);
            var thickness = _recipe.CoalSize * share;
            var out_ = 0.9f * _core * MathF.Pow((index + 0.5f) / _recipe.Coals, 0.62f);
            var way = (index * 2.3999632f) + (0.9f * own.At(1).ToUnitSingle());
            var (x, z) = (out_ * MathF.Cos(way), out_ * MathF.Sin(way));
            var middle = 1 - (out_ / _core);
            var buried = 0.05f + (0.5f * _ash * own.At(2).ToUnitSingle());
            var on = middle * middle * 1.1f * own.At(3).ToUnitSingle();
            place = new MeshTransform(
                new Vector3(x, GroundAt(x, z) + ((float)thickness * (0.42f - buried + on)), z),
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, 2 * MathF.PI * own.At(4).ToUnitSingle())
                    * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.45f * Side(own.At(5)))
                    * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 2 * MathF.PI * own.At(6).ToUnitSingle()),
                (float)(_recipe.CoalSize / DrawnSize));
            isAshen = own.At(12).ToUnitDouble() < _ash;
            return new WoodRecipe(own.At(8))
            {
                Length = DrawnSize * share * (1 + (0.7 * own.At(9).ToUnitDouble())), Thickness = DrawnSize * share, Taper = 0.2 * own.At(10).ToUnitDouble(), Crook = 0.02,
                Split = (int)(own.At(11).Value % 6) switch { 0 or 1 => 1, 2 or 3 => 2, 4 => 3, _ => 4 },
                From = own.At(13).ToUnitDouble() < 0.3 ? WoodEnd.Broken : WoodEnd.Sawn, To = own.At(14).ToUnitDouble() < 0.3 ? WoodEnd.Broken : WoodEnd.Sawn, Burnt = 1,
            };

            static float Side(Seed seed) => (2 * seed.ToUnitSingle()) - 1;
        }

        // Coal glows where others lie around it, and cools where the air comes to it. So by where the triangle's middle lies over the bed,
        // for a coal's size, and by which way it looks.
        public bool IsHot(Vector3 a, Vector3 b, Vector3 c)
        {
            var middle = (a + b + c) / 3;
            var normal = Vector3.Cross(b - a, c - a);
            var up = normal.LengthSquared() > 0 ? normal.Y / normal.Length() : 0;
            var over = (middle.Y - GroundAt(middle.X, middle.Z)) / _size;
            var heat = HeatAt(middle.X, middle.Z);
            return heat > 0 && over < (0.75f * heat) - (0.35f * MathF.Max(up, 0));
        }

        // The ash, or what glows between the coals in its middle: one grid, of which each material takes its cells.
        public void AddMound(ref MeshDraft mesh, int rings, int around, float cooler, int material)
        {
            if (material is EmberBedMaterials.Coal or EmberBedMaterials.Ashen)
            {
                return;
            }

            for (var ring = 0; ring < rings; ring++)
            {
                for (var side = 0; side < around; side++)
                {
                    var (p, q, r, s) = (At(ring, side), At(ring, side + 1), At(ring + 1, side), At(ring + 1, side + 1));
                    var middle = (p + q + r + s) / 4;
                    var isHot = _recipe.Coals > 0 && HeatAt(middle.X, middle.Z) > 0.45f + (0.3f * _ash) + cooler;
                    if (isHot != (material == EmberBedMaterials.Glow))
                    {
                        continue;
                    }

                    var (vr, vs) = (Vertex(ref mesh, r), Vertex(ref mesh, s));
                    if (ring > 0)
                    {
                        mesh.AddTriangle(Vertex(ref mesh, p), Vertex(ref mesh, q), vr);
                        mesh.AddTriangle(Vertex(ref mesh, q), vs, vr);
                    }
                    else
                    {
                        mesh.AddTriangle(Vertex(ref mesh, p), vs, vr);
                    }
                }
            }

            Vector3 At(int ring, int side)
            {
                var (sin, cos) = MathF.SinCos(2 * MathF.PI * (side % around) / around);
                var out_ = ring / (float)rings * RimAt(cos, sin);
                return new Vector3(out_ * cos, GroundAt(out_ * cos, out_ * sin), out_ * sin);
            }

            int Vertex(ref MeshDraft mesh, Vector3 at)
            {
                const float Step = 0.004f;
                var normal = Vector3.Normalize(new Vector3(
                    GroundAt(at.X - Step, at.Z) - GroundAt(at.X + Step, at.Z), 2 * Step, GroundAt(at.X, at.Z - Step) - GroundAt(at.X, at.Z + Step)));
                var tile = material == EmberBedMaterials.Ash ? EmberBedMaterials.AshMetres : 4 * _size;
                return mesh.AddVertex(new MeshFileVertex
                {
                    Position = at, Normal = normal, Tangent = new Vector4(Vector3.Normalize(Vector3.UnitX - (normal * normal.X)), 1),
                    TexCoord0 = new Vector2(at.X, at.Z) / tile, Color = material == EmberBedMaterials.Ash ? ToneAt(at) : uint.MaxValue,
                });
            }
        }

        // Where the rim is, on this side.
        private float RimAt(float cos, float sin) =>
            _radius * (1 - (0.3f * (float)_recipe.Ragged * (0.5f + (0.5f * Noise(new Vector3(cos * 1.6f, 0, sin * 1.6f), 0)) + (0.3f * Noise(new Vector3(cos * 5, 0, sin * 5), 10)) + (0.25f * Noise(new Vector3(cos * 14, 0, sin * 14), 12)))));

        // The ash's height: a low mound with heaps, which goes below the ground at its rim.
        private float GroundAt(float x, float z)
        {
            var away = MathF.Sqrt((x * x) + (z * z));
            var rim = away > 1e-6f ? RimAt(x / away, z / away) : _radius;
            var share = MathF.Min(away / rim, 1);
            var heaps = 1 + (0.45f * Noise(new Vector3(x, 0, z) / (0.12f + (0.1f * _radius)), 20)) + (0.2f * Noise(new Vector3(x, 0, z) / 0.03f, 25));
            var sunk = MathF.Max(Sunk * _height, LeastSunk);

            // Thin where only the ground is burnt, and below it only at the very rim.
            var thin = 1 - (share * share);
            var rimmed = Math.Clamp((share - 0.88f) / 0.12f, 0, 1);
            return (_height * ((0.92f * thin * MathF.Max(heaps, 0.3f)) + 0.08f)) - (rimmed * rimmed * (sunk + (0.08f * _height)));
        }

        // How hot the bed is here, 1 in the middle and below 0 towards the rim, in patches.
        private float HeatAt(float x, float z)
        {
            var away = MathF.Sqrt((x * x) + (z * z)) / (0.95f * _core);
            return 1 - (away * away) + (0.45f * Noise(new Vector3(x, 0, z) / (0.25f * _core), 30));
        }

        // Pale ash, in the outer half what burnt there, by day two stops darker than the ash, and at the very rim the ground's brown.
        private uint ToneAt(Vector3 at)
        {
            var away = MathF.Sqrt((at.X * at.X) + (at.Z * at.Z));
            var share = away > 1e-6f ? away / RimAt(at.X / away, at.Z / away) : 0;
            var burnt = Math.Clamp((share - 0.52f + (0.3f * Noise(at / 0.09f, 50))) / 0.22f, 0, 1);
            var brown = Math.Clamp((share - 0.8f + (0.25f * Noise(at / 0.05f, 55))) / 0.18f, 0, 1);
            var heap = 0.78f + (0.3f * Noise(at / 0.11f, 60));
            var colour = Vector3.Clamp(Vector3.Lerp(new Vector3(heap), Vector3.Lerp(new Vector3(0.16f, 0.14f, 0.125f), new Vector3(0.5f, 0.4f, 0.3f), brown), burnt), Vector3.Zero, Vector3.One) * 255;
            return (uint)MathF.Round(colour.X) | ((uint)MathF.Round(colour.Y) << 8) | ((uint)MathF.Round(colour.Z) << 16) | 0xFF00_0000u;
        }

        private float Noise(Vector3 at, float apart) => FloatNoise.Gradient(_noise, new float3(at.X + apart, at.Y + 0.37f, at.Z), out _);
    }
}
