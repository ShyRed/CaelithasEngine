using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>How finely <see cref="ShapeDraft.ToMesh"/> meshes a Shape.</summary>
/// <example>
/// <code>
/// var fine = new ShapeMeshing { Cell = 0.01f, MaxTriangles = 8_000 };
/// </code>
/// </example>
public readonly record struct ShapeMeshing
{
    /// <summary>The side of the grid's cells, in metres. The thinnest part of the Shape must be two of them thick.</summary>
    public required float Cell { get; init; }

    /// <summary>The most triangles the mesh may have. They go where the Shape bends most.</summary>
    public required int MaxTriangles { get; init; }
}

public sealed partial class ShapeDraft
{
    // Samples of one grid, at 9 bytes each with what goes with them: about 150 MB.
    private const long MostSamples = 1 << 24;

    /// <summary>
    /// Makes a closed, manifold mesh of the Shape: every edge between two triangles, all facing outwards. Its vertices lie on the skin and have
    /// its normals; colours are white, and there are no texture coordinates.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The whole Shape is meshed on one grid, and the triangles are then taken away where they are needed least. So a trunk costs few and a
    /// thin leg keeps its roundness. A small Cell costs time, not triangles.
    /// </para>
    /// <para>
    /// The grid and the raw mesh lie in memory the run shares (<see cref="GenContext.Rent"/>), about 9 bytes a grid point and 400 a raw
    /// triangle, however often it is tried. The draft it returns lies in scratch memory with room to <see cref="MeshDraft.Unweld"/>: about 700 bytes a triangle.
    /// </para>
    /// </remarks>
    /// <param name="meshing">How finely.</param>
    /// <param name="context">The Generator call's.</param>
    /// <returns>The mesh, ready for colours, bones (<see cref="MeshDraft.Weigh"/>) and <see cref="SolidMesh.Levels"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The Cell is too large for a part or a wall, which would leave holes, or too small for the memory. The message names the place and a Cell that would do.
    /// Looked at are Lofts, boxes, drafts within drafts and the walls that cuts leave; how thin a game's own <see cref="IShapeField"/> is, only the
    /// game knows, and a slot narrower than two cells may come out closed.
    /// </exception>
    /// <exception cref="InvalidOperationException">The Shape has no part, its cuts leave nothing of it, or no grid gives it a closed surface.</exception>
    public MeshDraft ToMesh(scoped in ShapeMeshing meshing, scoped in GenContext context)
    {
        var (min, max) = Bounds;
        double cell = meshing.Cell;
        if (!(cell > 0) || !double.IsFinite(cell))
        {
            throw new ArgumentOutOfRangeException(nameof(meshing), meshing.Cell, "Cell is a length above zero, in metres.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(meshing.MaxTriangles, 4);
        var middle = ((min.X + (double)max.X) / 2, (min.Y + (double)max.Y) / 2, (min.Z + (double)max.Z) / 2);
        var room = new SurfaceMesher.Room(middle, (max.X - (double)min.X) / 2, (max.Y - (double)min.Y) / 2, (max.Z - (double)min.Z) / 2);
        var samples = ((2 * room.X / cell) + 7) * ((2 * room.Y / cell) + 7) * ((2 * room.Z / cell) + 7);
        if (!(samples < MostSamples))
        {
            throw new ArgumentOutOfRangeException(nameof(meshing), meshing.Cell, $"A Cell of {Millimetres(cell)} gives a Shape of {max - min} m {samples:0} grid points; at most {MostSamples} fit. Take a larger Cell, or make the Shape of several.");
        }

        RefuseThinParts(meshing, context);
        RefuseThinWalls(meshing, context);

        var raw = Raw(cell, room, context, out var corners);
        raw.Normals();
        var skin = new Skin(this, cell, context);
        var triangles = Math.Min(meshing.MaxTriangles, raw.Triangles);
        var reduced = MeshDraft.Raw(context, raw.MaxVertices, 3 * triangles);
        if (SurfaceMesher.Reduce(raw, ref reduced, triangles, (float)(0.1 * cell), corners, skin, context) < 0)
        {
            throw new InvalidOperationException($"The Shape doesn't stay closed at {meshing.MaxTriangles} triangles or fewer: give it more.");
        }

        context.ThrowIfCancelled();
        skin.Dress(ref reduced, snap: true);
        var mesh = MeshDraft.Take(context.Scratch, 3 * triangles, 3 * triangles);
        foreach (ref readonly var vertex in reduced.Vertices)
        {
            mesh.AddVertex(vertex);
        }

        for (var t = 0; t < reduced.IndexCount; t += 3)
        {
            mesh.AddTriangle((int)reduced.Indices[t], (int)reduced.Indices[t + 1], (int)reduced.Indices[t + 2]);
        }

        return mesh;
    }

    /// <summary>The Shape's volume in cubic metres, or that of what lies deeper than an inset, such as an animal under its coat.</summary>
    /// <param name="cell">The side of the cells it is counted in, in metres; an eighth of the thinnest part gives about a percent.</param>
    /// <param name="inset">How much to take off all round, in metres.</param>
    /// <param name="context">Threads and cancellation.</param>
    /// <exception cref="ArgumentOutOfRangeException">The cell is not above zero, or too small for the Shape's size.</exception>
    public double Volume(float cell, float inset, in GenContext context)
    {
        var (min, max) = Bounds;
        var size = max - min;
        double c = cell;
        if (!(c > 0) || !(size.X / c * (size.Y / c) * (size.Z / c) < 64 * MostSamples))
        {
            throw new ArgumentOutOfRangeException(nameof(cell), cell, $"Give a length above zero that doesn't cut {size} m into over {64 * MostSamples} cells.");
        }

        var (nx, ny, nz) = ((int)Math.Ceiling(size.X / c), (int)Math.Ceiling(size.Y / c), (int)Math.Ceiling(size.Z / c));
        var layers = context.Rent<double>(nz);
        context.For(nz, 1, (from, to) =>
        {
            for (var z = from; z < to; z++)
            {
                var sum = 0.0;
                for (var y = 0; y < ny; y++)
                {
                    for (var x = 0; x < nx; x++)
                    {
                        // A cell counts by how far its middle lies inside. Outside, those within the room around it count nothing.
                        var (px, py, pz) = (min.X + ((x + 0.5) * c), min.Y + ((y + 0.5) * c), min.Z + ((z + 0.5) * c));
                        var d = Distance(px, py, pz) + inset;
                        sum += Math.Clamp(0.5 - (d / c), 0, 1);
                        x += d > 2 * c ? (int)Math.Clamp((ShapeMaths.Clear(this, px, py, pz) / c) - 1, 0, nx - 1 - x) : 0;
                    }
                }

                layers.Span[z] = sum;
            }
        });

        var total = 0.0;
        foreach (var layer in layers.Span)
        {
            total += layer;
        }

        return total * c * c * c;
    }

    // The raw mesh, closed. In a crevice two sheets of skin run through one cell however the grid lies, and then share vertices: they are
    // parted. Another grid is tried only where that doesn't help.
    private MeshDraft Raw(double cell, SurfaceMesher.Room room, scoped in GenContext context, out Span<SurfaceMesher.Corner> corners)
    {
        var memory = new SurfaceMesher.Shared();
        var raw = default(MeshDraft);
        corners = default;
        for (var attempt = 0; attempt < SurfaceMesher.MaxAttempts; attempt++)
        {
            SurfaceMesher.Mesh<Source, ShapeDraft>(new Source(this), room, cell, 0, double.MaxValue, memory, attempt, context, out var positions, out var indices, out corners);
            context.ThrowIfCancelled();
            if (indices.IsEmpty)
            {
                throw new InvalidOperationException("Nothing is left of the Shape: its cuts take all of it away.");
            }

            // Room for the copies that parting makes.
            var most = positions.Length + (positions.Length / 8) + 64;
            if (raw.MaxVertices < most || raw.MaxIndices < indices.Length)
            {
                raw = MeshDraft.Raw(context, most, indices.Length);
            }

            raw.Clear();
            foreach (var position in positions)
            {
                raw.AddVertex(new MeshFileVertex { Position = position, Color = uint.MaxValue });
            }

            for (var t = 0; t < indices.Length; t += 3)
            {
                raw.AddTriangle(indices[t], indices[t + 1], indices[t + 2]);
            }

            if (SurfaceMesher.IsClosed(raw.Indices, corners))
            {
                return raw;
            }

            SurfaceMesher.Unpinch(ref raw, context);
            if (SurfaceMesher.IsClosed(raw.Indices, corners))
            {
                return raw;
            }
        }

        throw new InvalidOperationException($"The Shape did not mesh to a closed surface on {SurfaceMesher.MaxAttempts} grids: it has detail finer than a Cell of {Millimetres(cell)}. Take a smaller one.");
    }

    private static string Millimetres(double metres) => FormattableString.Invariant($"{metres * 1000:0.###} mm");

    // Where a part is thinner than two cells, the grid's points may miss it: its mesh gets holes, or it is gone.
    private void RefuseThinParts(in ShapeMeshing meshing, in GenContext context)
    {
        double cell = meshing.Cell;
        var (part, best, thick, along) = (-1, double.MaxValue, 0.0, 0.0);
        for (var i = 0; i < _parts.Count; i++)
        {
            if (_parts[i].Field is ShapeDraft inner)
            {
                inner.RefuseThinParts(meshing, context);
                inner.RefuseThinWalls(meshing, context);
                continue;
            }

            // An end may taper to a point; there no more than about a cell of it gets lost.
            var here = Thinnest(i, 2 * cell, cell);
            if (here.Thickness < 2 * cell)
            {
                // A smaller cell looks closer to the ends, where it may be thinner still.
                var good = here.Thickness / 2;
                for (var k = 0; k < 4 && good > 0; k++)
                {
                    good = Math.Min(good, Thinnest(i, 2 * good, cell).Thickness / 2);
                }

                (part, best, thick, along) = good < best ? (i, good, here.Thickness, here.Along) : (part, best, thick, along);
            }
        }

        if (part >= 0)
        {
            var where = _parts[part].Field is Loft ? FormattableString.Invariant($" at Station {along:0.##}, counted from 0,") : "";
            if (best < 0.01 * cell)
            {
                throw new ArgumentOutOfRangeException(nameof(meshing), meshing.Cell, $"Part {part} comes to nothing{where} as the noise takes more than its thickness. Make it thicker, or the noise gentler.");
            }

            throw new ArgumentOutOfRangeException(
                nameof(meshing), meshing.Cell, $"Part {part} is {Millimetres(thick)} thick{where} and a Cell of {Millimetres(cell)} needs {Millimetres(2 * cell)}: its mesh would have holes. Take a Cell of {Millimetres(best)} or less, or make it thicker.");
        }
    }

    // With what noise after it adds or takes, looked at along its middle, and left out where that lies deeper than a cell in another part.
    private (double Thickness, double Along) Thinnest(int part, double end, double cell)
    {
        return _parts[part].Field switch
        {
            Loft loft => loft.Thinnest(end, at => Swell(_parts[part].Step, at), IsBuried),
            RoundedBox box when !IsBuried(box.Centre) => (box.Thinnest + Swell(_parts[part].Step, box.Centre), 0),
            _ => (double.MaxValue, 0),
        };

        bool IsBuried(double3 at)
        {
            for (var i = 0; i < _parts.Count; i++)
            {
                if (i != part && _parts[i].Field.Distance(at.X, at.Y, at.Z) < -cell)
                {
                    return true;
                }
            }

            return false;
        }
    }

    // How much thicker the noise after a step makes what lies at a place: it moves the skins on both sides.
    private double Swell(int step, double3 at)
    {
        var sum = 0.0;
        for (var i = step + 1; i < _steps.Count; i++)
        {
            sum += _steps[i].Noise is { } noise ? 2 * noise.Sample(at) : 0;
        }

        return sum;
    }

    // The same for a wall that a cut leaves: a place on the tool's skin that lies in the solid, less than two cells under its old skin, where
    // both run alongside one another. Where they cross, as at a jug's mouth, the solid thins out to an edge, which is fine.
    private void RefuseThinWalls(in ShapeMeshing meshing, in GenContext context)
    {
        double cell = meshing.Cell;
        var (thinnest, place) = (double.MaxValue, (X: 0.0, Y: 0.0, Z: 0.0));
        for (var i = 0; i < _steps.Count; i++)
        {
            if (_steps[i] is not { Kind: StepKind.Cut or StepKind.Keep, Field: { } tool } step)
            {
                continue;
            }

            var before = new Before(this, i);
            var facing = step.Kind == StepKind.Cut ? 1 : -1;
            var (min, max) = (Vector3.Max(step.Bounds.Min, _bounds.Min), Vector3.Min(step.Bounds.Max, _bounds.Max));
            var pace = 2 * cell;
            var most = 2 * cell;
            for (var k = i + 1; k < _steps.Count; k++)
            {
                most += _steps[k].Noise is { } noise ? 2 * noise.Bound : 0;
            }

            for (var z = (double)min.Z; z <= max.Z + pace; z += pace)
            {
                for (var y = (double)min.Y; y <= max.Y + pace; y += pace)
                {
                    context.PausePoint();
                    for (var x = (double)min.X; x <= max.X + pace; x += pace)
                    {
                        var d = tool.Distance(x, y, z);
                        if (Math.Abs(d) > 2 * pace)
                        {
                            x += d > 0 ? pace * Math.Max(Math.Floor(ShapeMaths.Clear(tool, x, y, z) / pace) - 1, 0) : 0;
                            continue;
                        }

                        var (px, py, pz) = SurfaceMesher.Onto(tool, x, y, z, pace);
                        if (Math.Abs(tool.Distance(px, py, pz)) > 0.1 * cell || before.Distance(px, py, pz) is not (< 0 and var deep) || deep < -most)
                        {
                            continue;
                        }

                        var h = 0.25 * cell;
                        var (_, ax, ay, az, _) = SurfaceMesher.Probe(tool, px, py, pz, h);
                        var (_, bx, by, bz, _) = SurfaceMesher.Probe(before, px, py, pz, h);
                        var (a, b) = (Math.Sqrt((ax * ax) + (ay * ay) + (az * az)), Math.Sqrt((bx * bx) + (by * by) + (bz * bz)));
                        if (!(facing * ((ax * bx) + (ay * by) + (az * bz)) > 0.8 * a * b))
                        {
                            continue;
                        }

                        // Later calls may have cut this wall away, or filled it up.
                        var wall = -deep;
                        var (middle, beyond) = (facing * wall / 2 / a, facing * (wall + h) / a);
                        var core = new double3(px + (middle * ax), py + (middle * ay), pz + (middle * az));
                        var swell = Swell(i, core);
                        var thick = Math.Max(wall + swell, 0);
                        if (thick < 2 * cell && Distance(core.X, core.Y, core.Z) < Math.Max(-swell, 0) + h && Distance(px + (beyond * ax), py + (beyond * ay), pz + (beyond * az)) > -Math.Max(swell, 0))
                        {
                            (thinnest, place) = thick < thinnest ? (thick, (px, py, pz)) : (thinnest, place);
                        }
                    }
                }
            }
        }

        if (thinnest < double.MaxValue)
        {
            // Looked at from place to place, so there may be a little less of it in between.
            var where = FormattableString.Invariant($"({place.X:0.###}, {place.Y:0.###}, {place.Z:0.###})");
            if (thinnest < 0.02 * cell)
            {
                throw new ArgumentOutOfRangeException(nameof(meshing), meshing.Cell, $"Hardly anything is left of the wall at {where}: a cut or the noise goes through it. Leave more of it standing.");
            }

            throw new ArgumentOutOfRangeException(
                nameof(meshing), meshing.Cell, $"The wall left at {where} is {Millimetres(thinnest)} thick, and a Cell of {Millimetres(cell)} needs {Millimetres(2 * cell)}: its mesh would have holes. Take a Cell of {Millimetres(0.48 * thinnest)} or less, or leave more of it standing.");
        }
    }

    // The Shape as it was before one of its steps.
    private readonly struct Before(ShapeDraft shape, int steps) : IShapeField
    {
        public (Vector3 Min, Vector3 Max) Bounds => shape.Bounds;

        public double Distance(double x, double y, double z) => shape.DistanceAfter(steps, x, y, z);
    }

    private readonly struct Source(ShapeDraft shape) : IShapeSource<ShapeDraft>
    {
        public ShapeDraft At(int attempt) => shape;
    }

    private readonly struct Skin(ShapeDraft shape, double cell, GenContext context) : IMeshSkin
    {
        public bool IsHullFine => false;

        public void Dress(ref MeshDraft mesh, bool snap)
        {
            var h = cell / 2;
            var vertices = mesh.Vertices;
            for (var v = 0; v < vertices.Length; v++)
            {
                if (v % 256 == 0)
                {
                    context.PausePoint();
                }

                var p = vertices[v].Position;
                var (x, y, z) = ((double)p.X, (double)p.Y, (double)p.Z);
                (x, y, z) = snap ? SurfaceMesher.Onto(shape, x, y, z, h) : (x, y, z);
                var (_, nx, ny, nz, _) = SurfaceMesher.Probe(shape, x, y, z, h);
                var length = Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
                vertices[v] = vertices[v] with
                {
                    Position = new Vector3((float)x, (float)y, (float)z),
                    Normal = length > 0 ? new Vector3((float)(nx / length), (float)(ny / length), (float)(nz / length)) : vertices[v].Normal,
                };
            }
        }
    }
}
