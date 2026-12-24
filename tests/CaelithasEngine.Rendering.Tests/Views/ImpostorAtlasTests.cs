using System.Numerics;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Rendering.Views;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

// The Impostor's CPU half, no GPU: the frame grid the bake draws and impostor.slang blends (ImpostorFrames, the mirror
// of impostor-frames.slang), and the finishing of a resolved atlas into its levels and Asset Cache entry (ImpostorAtlas).
public sealed class ImpostorAtlasTests
{
    // A direction the layout covers: the upper hemisphere for hemi-octahedral, any for octahedral.
    private static readonly Gen<(Vector3 Direction, int Views, bool Full)> Views =
        from x in Gen.Float[-1, 1]
        from y in Gen.Float[-1, 1]
        from z in Gen.Float[-1, 1]
        from views in Gen.Int[2, 32]
        from full in Gen.Bool
        where (x * x) + (y * y) + (z * z) > 1e-4f
        select (Vector3.Normalize(new Vector3(x, full ? y : MathF.Abs(y), z)), views, full);

    [Fact]
    public void A_view_blends_the_three_frames_around_its_grid_point_by_weights_that_rebuild_the_point()
    {
        Views.Sample(
            sample =>
            {
                var (d, views, full) = sample;
                var last = views - 1;
                var encoded = ImpostorFrames.Encode(d, full);
                Assert.True(Vector3.Distance(ImpostorFrames.Decode(encoded, full), d) < 1e-4f, $"{d} decodes to {ImpostorFrames.Decode(encoded, full)}.");

                var (c0, c1, c2, w) = ImpostorFrames.Blend(d, views, full);
                foreach (var cell in (ReadOnlySpan<Vector2>)[c0, c1, c2])
                {
                    Assert.InRange(cell.X, 0, last);
                    Assert.InRange(cell.Y, 0, last);
                    // A corner of the cell around d: at most the cell's diagonal away in the square, 2 sqrt 2 / last, which the
                    // octahedral map stretches at most 3 times (|dv| <= sqrt 3 |dp| and |v| >= 1 / sqrt 3 before normalising).
                    var frame = ImpostorFrames.Direction((int)cell.X, (int)cell.Y, views, full);
                    Assert.True(Vector3.Distance(frame, d) <= 6 * MathF.Sqrt(2) / last, $"Frame {cell} of {views} looks from {frame}, far from {d}.");
                }

                Assert.True(w.X >= -1e-5f && w.Y >= -1e-5f && w.Z >= -1e-5f, $"Weights {w}.");
                Assert.Equal(1f, w.X + w.Y + w.Z, 1e-5f);
                var rebuilt = (c0 * w.X) + (c1 * w.Y) + (c2 * w.Z);
                Assert.True(Vector2.Distance(rebuilt, encoded * last) < 1e-3f, $"The weights rebuild {rebuilt}, not {encoded * last}.");
            },
            iter: 20_000);
    }

    // A 64-texel atlas of 5 x 5 frames of 12 texels and a 4-texel border: random discs in most frames, none in one.
    [Fact]
    public void Finishing_fills_every_empty_texel_from_its_own_frame_keeps_each_levels_coverage_and_reads_back_from_its_cache_entry()
    {
        const int Side = 64;
        const int FrameViews = 5;
        var request = new ImpostorRequest(ImpostorLayout.HemiOctahedral, FrameViews, Side, ImpostorChannels.AlbedoCoverage | ImpostorChannels.NormalDepth, default);
        var cell = ImpostorFrames.CellSize(request);
        var random = new Random(7);
        var albedo = new byte[Side * Side * 4];
        var normal = new byte[Side * Side * 4];
        var frameColour = new byte[FrameViews * FrameViews][];
        for (var frame = 1; frame < FrameViews * FrameViews; frame++)
        {
            frameColour[frame] = [(byte)random.Next(40, 255), (byte)random.Next(40, 255), (byte)random.Next(40, 255)];
            var (cx, cy, r) = (random.Next(3, cell - 3), random.Next(3, cell - 3), random.Next(1, 6));
            for (var y = 0; y < cell; y++)
            {
                for (var x = 0; x < cell; x++)
                {
                    if (((x - cx) * (x - cx)) + ((y - cy) * (y - cy)) <= r * r)
                    {
                        var i = ((((frame / FrameViews * cell) + y) * Side) + (frame % FrameViews * cell) + x) * 4;
                        albedo[i] = frameColour[frame][0];
                        albedo[i + 1] = frameColour[frame][1];
                        albedo[i + 2] = frameColour[frame][2];
                        albedo[i + 3] = (byte)random.Next(64, 256);
                        // Its own place, so what an empty texel took says where from.
                        normal[i] = (byte)((frame % FrameViews * cell) + x);
                        normal[i + 1] = (byte)((frame / FrameViews * cell) + y);
                        normal[i + 2] = 128;
                        normal[i + 3] = 200;
                    }
                }
            }
        }

        var (levels, normals) = ImpostorAtlas.FinishRgba(albedo, normal, Side, cell, FrameViews);
        Assert.Equal(7, levels.Length);
        Assert.Equal(7, normals.Length);

        // Level 0: covered texels as resolved; empty ones inside a frame take its colour, with no coverage, from its
        // nearest covered texel, or one less than a texel farther, as jump flooding may miss the nearest. The border takes
        // from any frame.
        for (var y = 0; y < Side; y++)
        {
            for (var x = 0; x < Side; x++)
            {
                var border = x >= FrameViews * cell || y >= FrameViews * cell;
                var frame = border ? -1 : (y / cell * FrameViews) + (x / cell);
                var i = ((y * Side) + x) * 4;
                if (frame != 0)
                {
                    var (fromX, fromY) = (normals[0][i], normals[0][i + 1]);
                    var nearest = double.MaxValue;
                    for (var c = 0; c < Side * Side; c++)
                    {
                        if (albedo[(c * 4) + 3] > 0 && (border || ((c / Side / cell * FrameViews) + (c % Side / cell) == frame && c % Side < FrameViews * cell)))
                        {
                            nearest = Math.Min(nearest, double.Hypot((c % Side) - x, (c / Side) - y));
                        }
                    }

                    Assert.True(albedo[(((fromY * Side) + fromX) * 4) + 3] > 0, $"Texel ({x}, {y}) took from ({fromX}, {fromY}), which is empty.");
                    Assert.True(double.Hypot(fromX - x, fromY - y) < nearest + 1, $"Texel ({x}, {y}) took from ({fromX}, {fromY}), but one is {nearest:F1} away.");
                }

                if (border || frame == 0)
                {
                    continue;
                }

                Assert.True(
                    Math.Abs(levels[0][i] - frameColour[frame][0]) <= 1 && Math.Abs(levels[0][i + 1] - frameColour[frame][1]) <= 1,
                    $"Texel ({x}, {y}) of frame {frame} is ({levels[0][i]}, {levels[0][i + 1]}), not its frame's colour.");
                Assert.Equal(albedo[i + 3] == 0 ? 0 : albedo[i + 3], levels[0][i + 3]);
            }
        }

        // Each level down to 8 x 8 passes the threshold over the same share of its texels as level 0, to a texel.
        var share = Passing(levels[0]);
        for (var level = 1; level <= 3; level++)
        {
            var texels = levels[level].Length / 4;
            Assert.True(
                Math.Abs(Passing(levels[level]) - share) <= 1.0 / texels + 0.02,
                $"Level {level} passes {Passing(levels[level]):P1} of its texels, level 0 {share:P1}.");
        }

        var atlas = ImpostorAtlas.Encode(Side, levels, normals);
        var entry = ImpostorAtlas.Write(atlas);
        Assert.True(ImpostorAtlas.TryRead(entry, Side, out var read));
        Assert.Equal(atlas.Albedo.Length, read.Albedo.Length);
        for (var level = 0; level < atlas.Albedo.Length; level++)
        {
            Assert.Equal(atlas.Albedo[level], read.Albedo[level]);
            Assert.Equal(atlas.NormalDepth[level], read.NormalDepth[level]);
        }

        Assert.False(ImpostorAtlas.TryRead(entry.AsSpan(0, entry.Length - 1), Side, out _));
        Assert.False(ImpostorAtlas.TryRead(entry, Side * 2, out _));
    }

    private static double Passing(byte[] rgba)
    {
        var passing = 0;
        for (var i = 3; i < rgba.Length; i += 4)
        {
            passing += rgba[i] >= 128 ? 1 : 0;
        }

        return passing / (rgba.Length / 4.0);
    }
}
