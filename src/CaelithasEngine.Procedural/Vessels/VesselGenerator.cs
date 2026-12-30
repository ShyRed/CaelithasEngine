using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Shapes;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Vessels;

/// <summary>
/// A clay vessel: a turned body with a real hollow, handles that flow into it, uneven and dented as clay is, in four Detail Levels, with one
/// convex hull and its mass (docs/design/vessels.md).
/// </summary>
/// <remarks>
/// It stands on y = 0, its axis along +Y. It has one material, <see cref="Clay"/>, by box coordinates, whose lines from the wheel run round it.
/// The vertices carry the clay's colours. The collider and the mass are Gameplay Output.
/// </remarks>
/// <example>
/// <code>
/// MeshBundle jug = new VesselGenerator().Generate(VesselRecipe.Jug(seed), context);
/// Material clay = renderer.CreateMaterial(maps.Generate(VesselGenerator.Clay(seed, 512), context));
/// </code>
/// </example>
[Deterministic]
public sealed class VesselGenerator : Generator<VesselRecipe, MeshBundle>
{
    /// <summary>The size of one tile of <see cref="Clay"/>, in metres.</summary>
    public const float TileMetres = 0.3f;

    // Kilograms per cubic metre of fired earthenware.
    private const double Density = 1_900;

    /// <summary>The most triangles of a vessel's Detail Levels.</summary>
    public static DetailBudgets Budgets => new(9_000, 3_000, 1_000, 360);

    /// <inheritdoc/>
    public override string Id => "vessel";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <summary>The map of fired clay: fine lines all round from the wheel, pores, and flakes where its skin has come off. The colour comes from the vertices.</summary>
    /// <param name="seed">Picks its pattern.</param>
    /// <param name="size">Texels along a side, a power of two.</param>
    public static MaterialRecipe Clay(Seed seed, int size) => MaterialRecipe.From(MaterialTemplate.Clay, seed, size);

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">A value is out of its range, or the wall leaves no hollow.</exception>
    public override MeshBundle Generate(in VesselRecipe recipe, in GenContext context)
    {
        recipe.Validate();
        var thinnest = recipe.Wall;
        foreach (var handle in recipe.Handles)
        {
            thinnest = Math.Min(thinnest, Math.Min(handle.Thickness, handle.Width));
        }

        // Two cells across at least, and some to spare for where the wall turns into the floor.
        var mesh = ShapeOf(recipe).ToMesh(new ShapeMeshing { Cell = thinnest / 2.7f, MaxTriangles = Budgets.Of(0) }, context);
        Warp(recipe, ref mesh);
        mesh.Normals();
        Paint(recipe, ref mesh);
        var physics = SolidMesh.Physics(mesh, Density, context.Scratch);
        return SolidMesh.Levels(ref mesh, Budgets, physics, context).WithBoxUvs(TileMetres);
    }

    // The body, its handles, and what the potter's fingers left out, as far as the rim and beyond.
    private static ShapeDraft ShapeOf(in VesselRecipe recipe)
    {
        var line = recipe.Line;
        var shape = new ShapeDraft();
        Span<Station> stations = stackalloc Station[line.Length + 2];
        for (var i = 0; i < line.Length; i++)
        {
            stations[i] = Station.Round(new(0, line[i].Height, 0), line[i].Radius);
        }

        var body = shape.Add(new Loft(stations[..line.Length], LoftEnds.Flat, LoftLine.Flowing, edge: 0.35f * recipe.Wall));
        foreach (var handle in recipe.Handles)
        {
            var (sin, cos) = ((float)DetMath.Sin(handle.Turn), (float)DetMath.Cos(handle.Turn));
            var (from, to) = (RadiusAt(line, handle.High) - (0.5f * recipe.Wall), RadiusAt(line, handle.Low) - (0.5f * recipe.Wall));
            shape.Loft(
                [Grip(from, handle.High), Grip(Mix(from, handle.Reach, 0.2f), Mix(handle.High, handle.Top, 0.7f)), Grip(Mix(from, handle.Reach, 0.55f), handle.Top), Grip(Mix(from, handle.Reach, 0.88f), Mix(handle.High, handle.Top, 0.6f)), Grip(handle.Reach, Mix(handle.High, handle.Low, 0.2f)), Grip(Mix(handle.Reach, to, 0.1f), Mix(handle.High, handle.Low, 0.6f)), Grip(to, handle.Low)],
                onto: body, blend: 1.2f * handle.Thickness);

            Station Grip(float out_, float up) => new(new(out_ * cos, up, -out_ * sin), new(sin, 0, cos), 0.5f * handle.Width, 0.5f * handle.Width, 0.5f * handle.Thickness);
        }

        // Inside, the line runs a wall's thickness square to the outer one.
        var count = 0;
        for (var i = 0; i < line.Length; i++)
        {
            var (a, b) = (line[Math.Max(i - 1, 0)], line[Math.Min(i + 1, line.Length - 1)]);
            var (up, out_) = (b.Height - a.Height, b.Radius - a.Radius);
            var length = MathF.Sqrt((up * up) + (out_ * out_));
            var at = new VesselPoint(line[i].Height + (recipe.Wall * out_ / length), line[i].Radius - (recipe.Wall * up / length));
            if (at.Height <= recipe.Floor || at.Radius < 0.25f * recipe.Wall || (count > 0 && at.Height <= stations[count - 1].Centre.Y))
            {
                continue;
            }

            if (count == 0)
            {
                // The floor ends inside a foot that is narrower than what rises from it.
                stations[count++] = Station.Round(new(0, recipe.Floor, 0), Math.Max(Math.Min(at.Radius * 0.9f, RadiusAt(line, recipe.Floor) - (1.5f * recipe.Wall)), 0.5f * recipe.Wall));
                if (at.Height < recipe.Floor + (0.5f * recipe.Wall))
                {
                    continue;
                }
            }

            stations[count++] = Station.Round(new(0, at.Height, 0), at.Radius);
        }

        if (count < 3)
        {
            throw new ArgumentException($"A Wall of {recipe.Wall} m leaves this vessel no hollow. Make it thinner, or the vessel wider.");
        }

        // On past the rim as it opens.
        var (last, before) = (stations[count - 1], stations[count - 2]);
        var beyond = 3 * recipe.Wall;
        stations[count++] = Station.Round(new(0, Math.Max(last.Centre.Y, line[^1].Height) + beyond, 0), Math.Max(last.Side + ((last.Side - before.Side) / (last.Centre.Y - before.Centre.Y) * beyond), last.Side));
        shape.Cut(new Loft(stations[..count], LoftEnds.Flat, LoftLine.Flowing, edge: 0.5f * recipe.Wall), blend: 0.35f * recipe.Wall);
        return shape;

        static float Mix(float a, float b, float share) => a + ((b - a) * share);
    }

    private static float RadiusAt(System.Collections.Immutable.ImmutableArray<VesselPoint> line, float height)
    {
        var i = 1;
        while (i < line.Length - 1 && line[i].Height < height)
        {
            i++;
        }

        var share = (height - line[i - 1].Height) / (line[i].Height - line[i - 1].Height);
        return line[i - 1].Radius + ((line[i].Radius - line[i - 1].Radius) * share);
    }

    // No vessel is truly round. The whole of it is moved by a slow noise, and pushed in at one place, both sides of the wall alike, so that it
    // stays as thick as it was.
    private static void Warp(in VesselRecipe recipe, ref MeshDraft mesh)
    {
        double widest = recipe.Widest;
        var top = recipe.Line[^1].Height;
        var sway = new Fbm(recipe.Seed.Derive("sway"), octaves: 2, frequency: 0.35 / widest, amplitude: 1);
        var turn = 2 * Math.PI * recipe.Seed.At(0).ToUnitDouble();
        var (sin, cos) = (DetMath.Sin(turn), DetMath.Cos(turn));

        // At the height where the vessel is widest, or somewhat above.
        var belly = 0.0;
        foreach (var point in recipe.Line)
        {
            belly = point.Radius >= widest ? point.Height : belly;
        }

        belly += 0.25 * (top - belly) * recipe.Seed.At(1).ToUnitDouble();
        var (dentX, dentZ, wide) = (widest * cos, widest * sin, 0.75 * widest);
        foreach (ref var vertex in mesh.Vertices)
        {
            var (x, y, z) = ((double)vertex.Position.X, (double)vertex.Position.Y, (double)vertex.Position.Z);

            // Nothing where it stands, more up to the belly: it stood on a wheel.
            var free = Smooth(y / Math.Max(belly, 1e-3)) * recipe.Uneven * widest;
            var at = new double3(x, y, z);
            var (dx, dy, dz) = (free * sway.Sample(at + new double3(17 * widest, 0, 0)), 0.5 * free * sway.Sample(at + new double3(0, 31 * widest, 0)), free * sway.Sample(at + new double3(0, 0, 23 * widest)));
            var away = Math.Sqrt(((x - dentX) * (x - dentX)) + ((y - belly) * (y - belly)) + ((z - dentZ) * (z - dentZ)));
            var push = recipe.Dent * Smooth(1 - (away / wide)) * Smooth(y / Math.Max(0.5 * belly, 1e-3));
            vertex = vertex with { Position = new Vector3((float)(x + dx - (push * cos)), (float)(y + dy), (float)(z + dz - (push * sin))) };
        }
    }

    // Clay, pale where it faces up and where a noise says, darker at the foot and inside.
    private static void Paint(in VesselRecipe recipe, ref MeshDraft mesh)
    {
        double widest = recipe.Widest;
        var patches = new Fbm(recipe.Seed.Derive("bloom"), octaves: 6, frequency: 1.1 / widest, amplitude: 1);
        var fired = new Fbm(recipe.Seed.Derive("fire"), octaves: 2, frequency: 0.5 / widest, amplitude: 1);
        foreach (ref var vertex in mesh.Vertices)
        {
            var (p, n) = (vertex.Position, vertex.Normal);
            var at = new double3(p.X, p.Y, p.Z);
            var isInside = (n.X * p.X) + (n.Z * p.Z) < 0 && p.Y > recipe.Floor * 0.9f && (p.X * p.X) + (p.Z * p.Z) < widest * widest;
            var pale = Smooth((patches.Sample(at) * 3.2) + (0.8 * n.Y) + (2 * recipe.Bloomed) - 0.55) * (isInside ? 0.3 : 1);

            // The fire was hotter on one side than on the other.
            var light = 1 + (0.6 * fired.Sample(at));

            // Dirty and damp where it stands. That also sets it on the ground where nothing darkens the ground itself, as at Low.
            light *= isInside ? 0.7 : (1 - (0.3 * (1 - Smooth(p.Y / (0.12 * recipe.Line[^1].Height))))) * (1 - (0.55 * (1 - Smooth(p.Y / 0.02))));
            var colour = Vector3.Lerp(recipe.Clay, recipe.Bloom, (float)pale) * (float)light;
            vertex = vertex with { Color = Byte(colour.X) | (Byte(colour.Y) << 8) | (Byte(colour.Z) << 16) | 0xFF00_0000u };
        }

        static uint Byte(float value) => (uint)Math.Clamp(MathF.Floor((value * 255) + 0.5f), 0, 255);
    }

    private static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }
}
