using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Shapes;

namespace CaelithasEngine.Procedural.Wood;

/// <summary>
/// Sawn timber: a board with rounded, chipped edges and two sawn ends, in four Detail Levels, with one box and its mass (docs/design/wood.md).
/// </summary>
/// <remarks>
/// It lies along +X, its middle at (0, 0, 0). Two materials: <see cref="Grain"/> for its faces, whose map has the grain along v and one tile
/// of <see cref="WoodMaterials.TileMetres"/>, such as <see cref="WoodMaterials.Weathered"/>, and <see cref="End"/> for its ends, such as <see cref="WoodMaterials.SawnWood"/>.
/// </remarks>
/// <example>
/// <code>
/// MeshBundle seat = new BoardGenerator().Generate(new BoardRecipe(seed) { Length = 1.3, Width = 0.28, Thickness = 0.07, Worn = 0.012 }, context);
/// Material[] materials = [weathered, sawn];
/// </code>
/// </example>
[Deterministic]
public sealed class BoardGenerator : Generator<BoardRecipe, MeshBundle>
{
    /// <summary>The faces' place among the materials.</summary>
    public const int Grain = 0;

    /// <summary>The sawn ends'.</summary>
    public const int End = 1;

    // Kilograms per cubic metre, as other cut wood.
    private const double Density = 600;

    private static readonly DetailBudgets Budgets = new(2_800, 1_000, 260, 130);

    // Rows along it and columns round it: four, two and one for each rounded edge and each face.
    private static ReadOnlySpan<int> Rows => [38, 22, 7, 3];

    private static ReadOnlySpan<int> Columns => [32, 16, 8, 8];

    // How far each level may lie off, as a share of how far the board is worn.
    private static ReadOnlySpan<float> Errors => [0.03f, 0.3f, 0.7f, 1.1f];

    /// <inheritdoc/>
    public override string Id => "board";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public override MeshBundle Generate(in BoardRecipe recipe, in GenContext context)
    {
        recipe.Validate();
        var form = new Form(recipe);
        var levels = new DetailLevel[MeshBundle.LevelCount];
        var spots = new SheetSpot[Budgets.Of(0)];
        for (var n = 0; n < levels.Length; n++)
        {
            context.ThrowIfCancelled();
            var mesh = MeshDraft.Take(context.Scratch, 2 * Budgets.Of(0), 3 * Budgets.Of(0));

            // From the middle of one end over its edge, along the board, and to the middle of the other: three Sheets that share their edges.
            var body = new Sheet { Rows = Rows[n], Columns = Columns[n], End = static _ => 3, Keep = n == levels.Length - 1 ? [] : [1, 2] };
            mesh.StartPart(Grain);
            mesh.Lay(body, form.Skin, spots);
            form.Paint(ref mesh, 0, spots);
            mesh.StartPart(End);
            foreach (var isFar in (ReadOnlySpan<bool>)[false, true])
            {
                var first = mesh.Lay(new Sheet { Rows = n == 0 ? 2 : 1, Columns = Columns[n] }, isFar ? form.FarEnd : form.NearEnd);
                form.PaintEnd(ref mesh, first, isFar);
            }

            var longest = (float)recipe.Length;
            levels[n] = mesh.ToDetailLevel((float)recipe.Worn * Errors[n], n + 1 < levels.Length ? longest / ((float)recipe.Worn * Errors[n + 1] * 1080) : 0);
        }

        return MeshBundle.Create(levels, Budgets, PhysicsOf(recipe));
    }

    /// <summary>The mass and the collider alone, for who never draws it: a box as large as the board, as high as its middle hangs.</summary>
    /// <param name="recipe">The board.</param>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public static PhysicsDescription PhysicsOf(in BoardRecipe recipe)
    {
        recipe.Validate();
        var half = new Vector3((float)(recipe.Length / 2), (float)(recipe.Thickness / 2), (float)(recipe.Width / 2));
        return new PhysicsDescription(
            (float)(recipe.Length * recipe.Width * recipe.Thickness * Density), Vector3.Zero, boxes: [new BoxCollider(new Vector3(0, (float)(-recipe.Sag / 3), 0), Quaternion.Identity, half)]);
    }

    // The board's skin as a function of the way along and around, with its wear.
    private sealed class Form
    {
        private const double Rounder = 1.25;

        private readonly BoardRecipe _recipe;
        private readonly Fbm _chips;
        private readonly Fbm _bow;
        private readonly Fbm _tones;
        private readonly Vector2 _grain;

        public Form(in BoardRecipe recipe)
        {
            _recipe = recipe;
            _chips = new Fbm(recipe.Seed.Derive("chips"), octaves: 4, frequency: 0.25 / recipe.Worn, amplitude: 1);
            _bow = new Fbm(recipe.Seed.Derive("bow"), octaves: 2, frequency: 1.3 / recipe.Length, amplitude: 0.004 * recipe.Length);
            _tones = new Fbm(recipe.Seed.Derive("tones"), octaves: 3, frequency: 3, amplitude: 1);
            _grain = new Vector2((float)recipe.Seed.At(0).ToUnitDouble(), (float)recipe.Seed.At(1).ToUnitDouble());
        }

        // Along: 0 to 1 over the edge of the end at -X, to 2 along the board, to 3 over the other edge.
        public Vector3 Skin(float along, float around)
        {
            var r = _recipe.Worn;
            var turn = Math.Clamp(along <= 1 ? along : along >= 2 ? 3 - along : 1, 0, 1) * (Math.PI / 2);
            var (inset, in_) = (r * (1 - DetMath.Sin(turn)), r * (1 - DetMath.Cos(turn)));
            var x = along <= 1 ? (-_recipe.Length / 2) + in_ : along >= 2 ? (_recipe.Length / 2) - in_ : (-_recipe.Length / 2) + r + ((along - 1) * (_recipe.Length - (2 * r)));
            var (y, z, edge) = Section(around, inset);

            // Chips where two faces meet, up to as deep again as it is worn.
            var chip = edge * r * Smooth((_chips.Sample(new double3(x * 0.35, y, z)) * 1.6) - 0.15);
            var (wide, high) = ((_recipe.Width / 2) - r, (_recipe.Thickness / 2) - r);
            y -= Math.Sign(y) * chip * Smooth((Math.Abs(y) - high) / r);
            z -= Math.Sign(z) * chip * Smooth((Math.Abs(z) - wide) / r);
            var middle = 2 * x / _recipe.Length;
            y += (_recipe.Sag * ((middle * middle) - (1.0 / 3))) + (_bow.Sample(new double3(x, 0, 0)) * (1 - (middle * middle)));
            return new Vector3((float)x, (float)y, (float)z);
        }

        // From the middle to the edge, and from the edge to the middle.
        public Vector3 NearEnd(float along, float around) => OnEnd(0, along, around);

        public Vector3 FarEnd(float along, float around) => OnEnd(3, 1 - along, around);

        private Vector3 OnEnd(float end, float share, float around)
        {
            var rim = Skin(end, around);
            var middle = (Skin(end, MathF.PI / 2) + Skin(end, 3 * MathF.PI / 2)) / 2;
            return share >= 1 ? rim : new Vector3(rim.X, middle.Y + ((rim.Y - middle.Y) * Math.Max(share, 0)), middle.Z + ((rim.Z - middle.Z) * Math.Max(share, 0)));
        }

        // A cross-section moved in by an inset: eight stretches of the way round, a face and a rounded edge in turn, from the middle of the
        // underside. And whether a place is on an edge, 1, or in the middle of a face, 0.
        private (double Y, double Z, double Edge) Section(float around, double inset)
        {
            var way = around / MathF.Tau * 8.0;
            way -= Math.Floor(way / 8) * 8;

            // The underside is cut in half by the seam, so half a stretch on.
            var at = (way + 0.5) % 8;
            var (side, share) = ((int)(at / 2), at % 2);

            // Rounded a little more than it is worn, so that some of it is left at the very end, where the inset is the wear.
            var (wide, high, round) = ((_recipe.Width / 2) - (Rounder * _recipe.Worn), (_recipe.Thickness / 2) - (Rounder * _recipe.Worn), (Rounder * _recipe.Worn) - inset);
            var (half, out_) = (side % 2 == 0 ? wide : high, (side % 2 == 0 ? high : wide) + round);
            double u, v;
            if (share < 1)
            {
                (u, v) = (half * ((2 * share) - 1), out_);
            }
            else
            {
                var angle = (share - 1) * (Math.PI / 2);
                (u, v) = (half + (round * DetMath.Sin(angle)), out_ - (round * (1 - DetMath.Cos(angle))));
            }

            var edge = share < 1 ? Smooth((Math.Abs((2 * share) - 1) - 0.8) / 0.2) : 1;

            // Underneath to -Z, up the side there, over the top to +Z and down again: so that around × along points out.
            return side switch { 0 => (-v, -u, edge), 1 => (u, -v, edge), 2 => (v, u, edge), _ => (-u, v, edge) };
        }

        // Paler where it is worn, darker underneath, and in broad patches as it weathered.
        public void Paint(ref MeshDraft mesh, int first, ReadOnlySpan<SheetSpot> spots)
        {
            for (var i = first; i < mesh.VertexCount; i++)
            {
                ref var vertex = ref mesh.Vertices[i];
                var p = vertex.Position;
                var (_, _, edge) = Section(spots[i - first].Around, 0);
                var light = 0.8 + (0.35 * _tones.Sample(new double3(p.X, 0.5 * p.Y, 2 * p.Z))) + (0.2 * edge) - (0.3 * Smooth(-vertex.Normal.Y));
                vertex = vertex with { Color = Colour(_recipe.Tint * (float)light), TexCoord0 = (vertex.TexCoord0 / WoodMaterials.TileMetres) + _grain };
            }
        }

        // The year rings lie about the heart of the trunk, which was somewhere below the board or above it.
        public void PaintEnd(ref MeshDraft mesh, int first, bool isFar)
        {
            var heart = new Vector2((float)((0.3 * _grain.X) - 0.15) * (float)_recipe.Width, (float)(0.6 * _recipe.Thickness) * (_grain.Y > 0.5f ? 1 : -1));
            for (var i = first; i < mesh.VertexCount; i++)
            {
                ref var vertex = ref mesh.Vertices[i];
                var (y, z) = (vertex.Position.Y, vertex.Position.Z);
                var rim = Math.Max(Math.Abs(z) / (0.5 * _recipe.Width), Math.Abs(y) / (0.5 * _recipe.Thickness));
                var light = 1 - (0.3 * Smooth((rim - 0.6) / 0.4)) + (0.3 * _tones.Sample(new double3(isFar ? 7 : -7, 4 * y, 4 * z)));
                vertex = vertex with { Color = Colour(_recipe.EndTint * (float)light), TexCoord0 = new Vector2(0.5f, 0.5f) + ((new Vector2(isFar ? -z : z, -y) + heart) / WoodMaterials.TileMetres) };
            }
        }

        private static uint Colour(Vector3 c)
        {
            return Byte(c.X) | (Byte(c.Y) << 8) | (Byte(c.Z) << 16) | 0xFF00_0000u;

            static uint Byte(float value) => (uint)Math.Clamp(MathF.Floor((value * 255) + 0.5f), 0, 255);
        }

        private static double Smooth(double x)
        {
            x = Math.Clamp(x, 0, 1);
            return x * x * (3 - (2 * x));
        }
    }
}
