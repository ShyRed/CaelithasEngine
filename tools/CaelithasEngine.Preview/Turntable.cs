using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Preview;

/// <summary>
/// A small CPU rasteriser for reviewing meshes: integer edge functions, a depth buffer and flat Lambert shading from
/// vertex colours, so a picture is bit-exact on every OS and its pixels can be hashed (docs/research/preview-tool.md,
/// section 2). It is a review aid, not the renderer: no textures or shadows, and alpha only as a <see cref="Cutout"/>.
/// </summary>
/// <remarks>
/// Positions are quantised once, to 1/4096 of the bounding sphere's radius; everything after that is integer.
/// The view is orthographic, so nothing is clipped at a near plane. Edges are inclusive and the depth test keeps the
/// first triangle on a tie, in index order. Each picture is drawn at twice its size and box-filtered down.
/// </remarks>
internal static class Turntable
{
    /// <summary>The cell size of turntables and sheet thumbnails.</summary>
    public const int Cell = 256;

    private const int Unit = 4096;          // a sphere radius in quantised units
    private const int AngleOne = 1 << 14;   // fixed-point 1 for sines and cosines
    private const int SubPixel = 256;       // 8 fractional bits
    private const int PitchDegrees = 20;
    private const int ThumbnailYaw = 35;
    private const int UvOne = 1 << 16;      // fixed-point 1 for texture coordinates

    /// <summary>The view a sheet cell shows: Level 0 from the front and a little to the side.</summary>
    public static RgbaImage Thumbnail(MeshBundle mesh, Cutout? cutout = null) => Render(mesh, 0, ThumbnailYaw, Cell, cutout);

    /// <summary>
    /// A 4 x 2 sheet of 256 px views: Level 0 from four sides on top, Levels 0 to 3 from one side below.
    /// </summary>
    public static RgbaImage Sheet(MeshBundle mesh, Cutout? cutout = null)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var sheet = new RgbaImage(Cell * 4, Cell * 2);
        for (var i = 0; i < 4; i++)
        {
            sheet.Blit(Render(mesh, 0, i * 90, Cell, cutout), i * Cell, 0);
            sheet.Blit(Render(mesh, Math.Min(i, mesh.Levels.Length - 1), ThumbnailYaw, Cell, cutout), i * Cell, Cell);
        }

        return sheet;
    }

    /// <summary>Draws one Detail Level turned <paramref name="yawDegrees"/> about +Y, seen from a little above, cutting out its <paramref name="cutout"/>'s slot where the mask is clear.</summary>
    public static RgbaImage Render(MeshBundle mesh, int level, int yawDegrees, int size, Cutout? cutout = null)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var detail = mesh.Levels[level];
        var target = size * 2;
        var image = new RgbaImage(target, target);
        image.Fill(0, 0, target, target, Rgba.Background);
        var depth = new int[target * target];
        Array.Fill(depth, int.MinValue);

        var (cosYaw, sinYaw) = Angle(yawDegrees);
        var (cosPitch, sinPitch) = Angle(PitchDegrees);
        var sphere = mesh.Sphere;
        var radius = Math.Max((double)sphere.W, 1e-9);

        var vertices = detail.Vertices;
        var x = new long[vertices.Length];
        var y = new long[vertices.Length];
        var z = new long[vertices.Length];
        var colours = new Rgba[vertices.Length];
        var us = new long[vertices.Length];
        var vs = new long[vertices.Length];
        var scale = (long)(0.46 * target * SubPixel); // the sphere's radius on screen, in sub-pixels
        var centre = (long)target * SubPixel / 2;
        for (var i = 0; i < vertices.Length; i++)
        {
            var p = vertices[i].Position;
            long px = Quantise(p.X - sphere.X, radius), py = Quantise(p.Y - sphere.Y, radius), pz = Quantise(p.Z - sphere.Z, radius);

            // Yaw about +Y, then pitch about +X so the top tips towards the viewer, who looks down -Z.
            var yx = ((px * cosYaw) + (pz * sinYaw)) >> 14;
            var yz = ((pz * cosYaw) - (px * sinYaw)) >> 14;
            var ry = ((py * cosPitch) - (yz * sinPitch)) >> 14;
            var rz = ((py * sinPitch) + (yz * cosPitch)) >> 14;
            x[i] = centre + ((yx * scale) >> 12);
            y[i] = centre + ((ry * scale) >> 12);
            z[i] = rz;
            colours[i] = Colour(vertices[i].Color);
            us[i] = (long)Math.Round(vertices[i].TexCoord0.X * UvOne, MidpointRounding.ToEven);
            vs[i] = (long)Math.Round(vertices[i].TexCoord0.Y * UvOne, MidpointRounding.ToEven);
        }

        // Which triangles the cut-out's mask applies to: those of its slot's Submeshes.
        var cut = new bool[detail.Indices.Length / 3];
        foreach (var submesh in detail.Submeshes)
        {
            for (var t = (int)submesh.FirstIndex / 3; cutout is not null && submesh.Material == cutout.Slot && t < (submesh.FirstIndex + submesh.IndexCount) / 3; t++)
            {
                cut[t] = true;
            }
        }

        var light = Light();
        var indices = detail.Indices;
        for (var t = 0; t + 2 < indices.Length; t += 3)
        {
            int a = (int)indices[t], b = (int)indices[t + 1], c = (int)indices[t + 2];
            var area = Orient(x[a], y[a], x[b], y[b], x[c], y[c]);
            if (area <= 0)
            {
                continue; // back-facing (front faces wind anticlockwise, y up) or degenerate
            }

            var shade = Shade(x, y, z, a, b, c, scale, light);
            var colour = Mix(colours[a], colours[b], colours[c], shade);
            var minX = Math.Max(0, (int)(Math.Min(x[a], Math.Min(x[b], x[c])) / SubPixel));
            var maxX = Math.Min(target - 1, (int)(Math.Max(x[a], Math.Max(x[b], x[c])) / SubPixel));
            var minY = Math.Max(0, (int)(Math.Min(y[a], Math.Min(y[b], y[c])) / SubPixel));
            var maxY = Math.Min(target - 1, (int)(Math.Max(y[a], Math.Max(y[b], y[c])) / SubPixel));
            for (var py = minY; py <= maxY; py++)
            {
                var sy = ((long)py * SubPixel) + (SubPixel / 2);
                for (var px = minX; px <= maxX; px++)
                {
                    var sx = ((long)px * SubPixel) + (SubPixel / 2);
                    var w0 = Orient(x[b], y[b], x[c], y[c], sx, sy);
                    var w1 = Orient(x[c], y[c], x[a], y[a], sx, sy);
                    var w2 = Orient(x[a], y[a], x[b], y[b], sx, sy);
                    if (w0 < 0 || w1 < 0 || w2 < 0)
                    {
                        continue;
                    }

                    if (cut[t / 3] && !cutout!.Covers(((w0 * us[a]) + (w1 * us[b]) + (w2 * us[c])) / area, ((w0 * vs[a]) + (w1 * vs[b]) + (w2 * vs[c])) / area))
                    {
                        continue;
                    }

                    var d = (int)(((w0 * z[a]) + (w1 * z[b]) + (w2 * z[c])) / area);
                    var row = target - 1 - py; // y up on screen, rows down in the picture
                    ref var stored = ref depth[(row * target) + px];
                    if (d > stored)
                    {
                        stored = d;
                        image.Set(px, row, colour);
                    }
                }
            }
        }

        return image.Shrink(2);
    }

    private static long Quantise(float offset, double radius) => (long)Math.Round(offset / radius * Unit, MidpointRounding.ToEven);

    private static (long Cos, long Sin) Angle(int degrees)
    {
        var radians = degrees * (Math.PI / 180);
        return ((long)Math.Round(DetMath.Cos(radians) * AngleOne), (long)Math.Round(DetMath.Sin(radians) * AngleOne));
    }

    private static long Orient(long ax, long ay, long bx, long by, long cx, long cy) => ((bx - ax) * (cy - ay)) - ((by - ay) * (cx - ax));

    // The light comes from the upper left, in front: a unit vector in units of 4096.
    private static (long X, long Y, long Z) Light()
    {
        const double lx = -0.45, ly = 0.7, lz = 0.55;
        var length = Math.Sqrt((lx * lx) + (ly * ly) + (lz * lz));
        return ((long)Math.Round(lx / length * Unit), (long)Math.Round(ly / length * Unit), (long)Math.Round(lz / length * Unit));
    }

    // Brightness from 0 to 256: a quarter ambient, the rest Lambert from the face normal in screen space.
    private static int Shade(long[] x, long[] y, long[] z, int a, int b, int c, long scale, (long X, long Y, long Z) light)
    {
        // Back to quantised units, so x, y and z share one scale before the cross product.
        long ax = (x[b] - x[a]) * Unit / scale, ay = (y[b] - y[a]) * Unit / scale, az = z[b] - z[a];
        long bx = (x[c] - x[a]) * Unit / scale, by = (y[c] - y[a]) * Unit / scale, bz = z[c] - z[a];
        var nx = (ay * bz) - (az * by);
        var ny = (az * bx) - (ax * bz);
        var nz = (ax * by) - (ay * bx);
        var length = SquareRoot((ulong)((nx * nx) + (ny * ny) + (nz * nz)));
        if (length == 0)
        {
            return 64;
        }

        var lambert = ((nx * light.X) + (ny * light.Y) + (nz * light.Z)) / (long)length; // in units of 4096
        return 64 + (int)(Math.Max(0, lambert) * 192 / Unit);
    }

    private static Rgba Mix(Rgba a, Rgba b, Rgba c, int shade) => new(
        (byte)Math.Min(255, (a.R + b.R + c.R) * shade / (3 * 256)),
        (byte)Math.Min(255, (a.G + b.G + c.G) * shade / (3 * 256)),
        (byte)Math.Min(255, (a.B + b.B + c.B) * shade / (3 * 256)));

    // Vertex colours are linear RGBA8; the picture is sRGB. A vertex without colour is light grey.
    private static Rgba Colour(uint linear) =>
        (linear >> 24) == 0
            ? new Rgba(200, 200, 200)
            : new Rgba(ToSrgb(linear & 0xFF), ToSrgb((linear >> 8) & 0xFF), ToSrgb((linear >> 16) & 0xFF));

    private static byte ToSrgb(uint linear) => Srgb.FromLinear(linear / 255f);

    // The integer square root: the largest r with r * r <= n.
    private static ulong SquareRoot(ulong n)
    {
        if (n < 2)
        {
            return n;
        }

        var r = (ulong)Math.Sqrt(n);
        while (r * r > n)
        {
            r--;
        }

        while ((r + 1) * (r + 1) <= n)
        {
            r++;
        }

        return r;
    }
}

/// <summary>
/// An alpha-tested material for <see cref="Turntable"/>: a texel mask, true where the texture's alpha passes its cut-off,
/// sampled at the nearest texel and wrapped, for the triangles of one material slot.
/// </summary>
/// <param name="Slot">The material slot it applies to.</param>
/// <param name="Size">Texels along a side, a power of two.</param>
/// <param name="Mask">Size² texels, rows down from <c>v</c> = 0.</param>
internal sealed record Cutout(uint Slot, int Size, bool[] Mask)
{
    /// <summary>Whether the texel at texture coordinates in units of 1/65,536 is solid.</summary>
    public bool Covers(long u, long v)
    {
        var x = (int)((u * Size) >> 16) & (Size - 1);
        var y = (int)((v * Size) >> 16) & (Size - 1);
        return Mask[(y * Size) + x];
    }
}
