using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Views;

// The records of the GPU-driven instance path, byte for byte as instances.slang declares them, and the CPU mirror of
// cull.slang's cullOne and mesh.slang's vertex position: the same float operations in the same order, except that the
// GPU's rsqrt and division are within a few ulp where the CPU rounds exactly, and the GPU may fuse multiply-adds. Tests
// run the mirror against double-precision oracles and against the GPU's visible set away from level and frustum
// boundaries (docs/design/rendering.md#gpu-driven-pipeline).

// instances.slang's Instance: 32 bytes in the instance pool, written only when it changes.
[StructLayout(LayoutKind.Sequential, Size = 32)]
internal readonly struct InstanceRecord
{
    // Bits of Mesh that name the mesh's row; the rest are flags.
    public const uint IndexMask = 0xFFFFFF;

    // Mesh's flag for alpha-tested or animated instances (instances.slang's FlagFoliage): culled and drawn after the
    // Hi-Z pyramid is finished, and never written into it.
    public const uint FoliageFlag = 1u << 24;

    public readonly float3 Position;
    public readonly float Scale;
    public readonly uint RotationXY;
    public readonly uint RotationZW;
    public readonly uint Mesh;
    public readonly uint Albedo;

    /// <summary>An instance at <paramref name="position"/> from its group's origin, turned, scaled and coloured.</summary>
    /// <param name="position">Its origin from its group's origin, in the group's axes, metres.</param>
    /// <param name="rotation">The turn from the mesh's axes into the group's; normalised here, then rounded to 1 / 32767.</param>
    /// <param name="scale">Its uniform scale.</param>
    /// <param name="mesh">Its mesh's row in the mesh table, below 2^24.</param>
    /// <param name="albedo">The fraction of light it reflects per channel, stored to 10 bits.</param>
    /// <param name="foliage">Whether it is alpha-tested or animated, so it never feeds the Hi-Z pyramid.</param>
    public InstanceRecord(float3 position, doubleQuat rotation, float scale, int mesh, float3 albedo, bool foliage = false)
    {
        Position = position;
        Scale = scale;
        var length = Math.Sqrt((rotation.X * rotation.X) + (rotation.Y * rotation.Y) + (rotation.Z * rotation.Z) + (rotation.W * rotation.W));
        var inverse = length > 0 ? 1 / length : 0;
        RotationXY = Snorm(rotation.X * inverse) | (Snorm(rotation.Y * inverse) << 16);
        RotationZW = Snorm(rotation.Z * inverse) | ((length > 0 ? Snorm(rotation.W * inverse) : 0x7FFFu) << 16);
        Mesh = ((uint)mesh & IndexMask) | (foliage ? FoliageFlag : 0);
        Albedo = Unorm10(albedo.X) | (Unorm10(albedo.Y) << 10) | (Unorm10(albedo.Z) << 20);
    }

    public int MeshRow => (int)(Mesh & IndexMask);

    public bool IsFoliage => (Mesh & FoliageFlag) != 0;

    // Field by field, without boxing.
    public bool Same(in InstanceRecord other) =>
        Position.X.Equals(other.Position.X) && Position.Y.Equals(other.Position.Y) && Position.Z.Equals(other.Position.Z) && Scale.Equals(other.Scale)
        && RotationXY == other.RotationXY && RotationZW == other.RotationZW && Mesh == other.Mesh && Albedo == other.Albedo;

    // The quaternion as mesh.slang unpacks it: each snorm16 over 32767, then normalised.
    [HotPath]
    public float4 Rotation()
    {
        var q = new float4(Signed(RotationXY), Signed(RotationXY >> 16), Signed(RotationZW), Signed(RotationZW >> 16)) * (1f / 32767f);
        var lengthSquared = (q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z) + (q.W * q.W);
        return q * (1f / MathF.Sqrt(lengthSquared));
    }

    private static uint Snorm(double value) => (uint)(ushort)(short)Math.Round(Math.Clamp(value, -1, 1) * 32767);

    private static uint Unorm10(float value) => (uint)MathF.Round(Math.Clamp(value, 0f, 1f) * 1023f);

    private static float Signed(uint bits) => (short)(ushort)bits;
}

// instances.slang's GroupView: an Instance Group seen from one View. M turns and scales group axes into the camera
// frame's axes; Row0.W is its largest scale. The offset is the hi/lo pair CameraView.Relative narrows.
[StructLayout(LayoutKind.Sequential)]
internal readonly struct GroupView(in CameraRelative relative, float scale, byte arrival = 0)
{
    public readonly float4 Row0 = new(relative.Row0, scale);

    // W: a fading-in group's arrival threshold (InstanceGroup.Arrival), 0 when whole.
    public readonly float4 Row1 = new(relative.Row1, arrival);
    public readonly float4 Row2 = new(relative.Row2, 0);
    public readonly float4 High = new(relative.OffsetHigh, 0);
    public readonly float4 Low = new(relative.OffsetLow, 0);

    [HotPath]
    public float3 Turn(float3 v) => new(Dot(Row0, v), Dot(Row1, v), Dot(Row2, v));

    // A mesh-local point of an instance relative to the camera, in the camera frame's axes, as mesh.slang sums it.
    [HotPath]
    public float3 Place(in InstanceRecord instance, float3 local)
    {
        var q = instance.Rotation();
        var placed = Turn(instance.Position);
        var turned = Turn(InstanceCull.Rotate(q, local * instance.Scale));
        return ((new float3(High.X, High.Y, High.Z) + placed) + turned) + new float3(Low.X, Low.Y, Low.Z);
    }

    private static float Dot(float4 row, float3 v) => (row.X * v.X) + (row.Y * v.Y) + (row.Z * v.Z);
}

// instances.slang's MeshRow: a mesh's bounds and Detail Levels. Impostor is the word of its ready Impostor
// (ImpostorFrames.Word), which draws past the mesh levels with one command after theirs; 0 while it has none.
// ImpostorSphere is its frames' and card's sphere, Level 0's, tighter than Sphere.
[StructLayout(LayoutKind.Sequential)]
internal struct MeshRow
{
    public float4 Sphere;
    public float4 SwitchHeight;
    public uint FirstCommand;
    public uint Levels;
    public uint Submeshes;
    public uint Impostor;
    public float4 ImpostorSphere;

    // A Foliage mesh's wind: x 1 over its stiffness, y its top, z the Frame's FoliageWind.Margin; 0 for a Static mesh.
    public float4 Wind;

    // A CPU Scatter variant slot fading in to this mesh (InstanceCull.ArrivalThreshold): the share of pixels it keeps,
    // 0 for none; the row of the mesh it replaces plus 1, 0 for none.
    public uint Arrival;
    public uint ArrivalPrevious;

    // Its Caster Level's command (Mesh.HasCaster), from FirstCommand, plus 1; 0 for none: only the cached cascades draw it.
    public uint Caster;

    // Where its vertices' radii start in the mesh buffer (Mesh.RadiiStart), which limit its Anime outline; 0 for none. A
    // PosedShape's: how many vertices on, signed, each one's place in the last Frame lies (PosedShape.Back).
    public uint Radii;
}

// One View's side of the cull: its view rotation, projection and side planes, as cull.slang reads them.
internal readonly struct CullView
{
    public readonly float3 ViewRow0;
    public readonly float3 ViewRow1;
    public readonly float3 ViewRow2;
    public readonly float4 Projection;

    // Right and left planes (+-x, z) . (Planes.X, Planes.Y); top and bottom (+-y, z) . (Planes.Z, Planes.W).
    public readonly float4 Planes;

    // RenderingSettings.DetailBias as the factor on every switch distance (instances.slang's scatter.w).
    public readonly float Detail;

    [HotPath]
    public CullView(in CameraView camera, float detail = 1)
    {
        Detail = detail;
        ViewRow0 = camera.ViewRow0;
        ViewRow1 = camera.ViewRow1;
        ViewRow2 = camera.ViewRow2;
        Projection = camera.Projection;
        double x = camera.Projection.X;
        double y = camera.Projection.Y;
        var lengthX = Math.Sqrt((x * x) + 1);
        var lengthY = Math.Sqrt((y * y) + 1);
        Planes = new float4((float)(x / lengthX), (float)(1 / lengthX), (float)(y / lengthY), (float)(1 / lengthY));
    }
}

// What the cull picks for one instance (cull.slang's Pick): its Detail Level, or -1 when it draws in none; its fade
// (0, or the threshold of a fade into the next level, which it then also draws in with the coarser side); and its
// bounding sphere in view axes, which the Hi-Z test projects.
internal readonly struct CullPick(int level, byte fade, float3 centre, float radius)
{
    public readonly int Level = level;
    public readonly byte Fade = fade;
    public readonly float3 Centre = centre;
    public readonly float Radius = radius;
}

internal static class InstanceCull
{
    /// <summary>The most Detail Levels a mesh has: MeshRow holds four switch heights.</summary>
    public const int MaxLevels = 4;

    // Bytes of one entry in a View's visible list (instances.slang's Visible).
    public const int VisibleBytes = 8;

    // How far above a switch height the fade band reaches, as a fraction of it (instances.slang's FadeBand): inside it
    // an instance draws in both levels with complementary dither (docs/design/rendering-scene.md#detail-levels-and-impostors).
    public const float FadeBand = 0.1f;

    // instances.slang's Visible.group fade: bits 0 to 6 the threshold, bit 7 the coarser side.
    public const int FadeShift = 24;
    public const byte FadeCoarser = 128;

    // The screen height level switches at with every switch past Level 0's farScale times as high
    // (RenderingSettings.FarDetailBias), so that no two Fade Bands overlap at Level 0's: a level that would switch inside
    // a band's width of it switches with it, and so never shows (ShownLevel), and the last level's stops short of it, so
    // that one always shows between Level 0 and the Impostor.
    [HotPath]
    public static float SwitchHeight(ReadOnlySpan<MeshDetailLevel> levels, int level, float farScale)
    {
        var height = levels[level].SwitchScreenHeight;
        if (level == 0 || farScale <= 1)
        {
            return height;
        }

        var raised = height * farScale;
        var first = levels[0].SwitchScreenHeight;
        var free = first / (1 + FadeBand);
        return level == levels.Length - 1 ? Math.Max(height, Math.Min(raised, free))
            : raised > free ? Math.Max(raised, first)
            : raised;
    }

    // The factor on all of an instance's switch heights for its own bias (MeshInstance.DetailBias) over the picture's, which the View's
    // Detail holds already: the sum of both counts from -4 to 3.
    public static float SwitchScale(float pictures, float own) => own == 0 ? 1 : MathF.Pow(2, Math.Clamp(pictures + own, -4, 3) - pictures);

    // The level whose mesh level draws: itself, or the next one that shows if it switches no lower than Level 0.
    [HotPath]
    public static int ShownLevel(ReadOnlySpan<MeshDetailLevel> levels, int level, float farScale)
    {
        while (level > 0 && level < levels.Length - 1 && farScale > 1 && SwitchHeight(levels, level, farScale) >= levels[0].SwitchScreenHeight)
        {
            level++;
        }

        return level;
    }

    // cull.slang's pick: the Detail Level the instance draws in (mesh.Levels for its Impostor), its fade, and its sphere
    // in view axes.
    [HotPath]
    public static CullPick Pick(in CullView view, in GroupView group, in InstanceRecord instance, in MeshRow mesh)
    {
        // The sphere's centre placed as the mesh places a vertex: the instance's origin first meets the group's offset,
        // which cancels most of it, so a sphere 1 m from the camera is not off by a rounding of the origin's metres.
        var relative = group.Place(instance, new float3(mesh.Sphere.X, mesh.Sphere.Y, mesh.Sphere.Z));
        // The frustum sees the sphere grown by the most the wind moves a vertex; the Detail Level does not.
        var size = instance.Scale * group.Row0.W;
        var radius = (mesh.Sphere.W + mesh.Wind.Z) * size;
        var v = new float3(Dot(view.ViewRow0, relative), Dot(view.ViewRow1, relative), Dot(view.ViewRow2, relative));
        var planes = view.Planes;
        if (v.Z - radius >= -view.Projection.Z
            || (v.X * planes.X) + (v.Z * planes.Y) > radius
            || (-v.X * planes.X) + (v.Z * planes.Y) > radius
            || (v.Y * planes.Z) + (v.Z * planes.W) > radius
            || (-v.Y * planes.Z) + (v.Z * planes.W) > radius)
        {
            return new CullPick(-1, 0, v, radius);
        }

        var focal = view.Projection.Y * view.Detail * (mesh.Sphere.W * size);
        var near2 = focal * focal;
        var distance2 = Dot(relative, relative);
        for (var level = 0; level < mesh.Levels; level++)
        {
            var s = Component(mesh.SwitchHeight, level);
            var s2d2 = (s * s) * distance2;
            if (near2 >= s2d2)
            {
                var top = s * (1 + FadeBand);
                if (near2 >= (top * top) * distance2)
                {
                    return new CullPick(level, 0, v, radius);
                }

                // Inside the band: t runs from 0 at the switch to 1 at its top, and the finer level keeps that share.
                var t = (MathF.Sqrt(near2 / s2d2) - 1) / FadeBand;
                return new CullPick(level, (byte)(1 + Math.Min((uint)Math.Max(t * 127f, 0f), 126u)), v, radius);
            }
        }

        // Smaller than the last mesh level's switch: the Impostor, if the mesh has one ready, at any size.
        return new CullPick(mesh.Impostor != 0 ? (int)mesh.Levels : -1, 0, v, radius);
    }

    /// <summary>How long an arrival fades (cull.slang's arrive): a fourth of a second, as Unreal's dithered Detail Level fade.</summary>
    public const double ArrivalSeconds = 0.25;

    // Shadow cascades never fade: an arrival casts the mesh it replaced below this threshold, and its own from it on.
    public const byte ArrivalShadowSwap = 64;

    // cull.slang's castCached for one instance whose sphere's centre lies at v in a cached cascade's light axes, metres
    // from its centre, with its radius: over one of the dirty rects (x0, y0, x1, y1) and inside the cascade's depth
    // (planes.y away from the sun, planes.z towards it), it casts its ready Impostor where impostors is set, else its
    // Caster Level's command, else its last level's commands. Returns the first command, from the mesh's first, and how
    // many; (-1, 0) when it casts nothing.
    public static (int First, int Count) CastCached(float3 v, float radius, ReadOnlySpan<float4> rects, float4 planes, in MeshRow mesh, bool impostors)
    {
        if (mesh.Levels == 0 || v.Z + radius < -planes.Y || v.Z - radius > planes.Z)
        {
            return (-1, 0);
        }

        var over = false;
        foreach (var rect in rects)
        {
            over |= v.X + radius > rect.X && v.X - radius < rect.Z && v.Y + radius > rect.Y && v.Y - radius < rect.W;
        }

        if (!over)
        {
            return (-1, 0);
        }

        if (impostors && mesh.Impostor != 0)
        {
            return ((int)(mesh.Levels * mesh.Submeshes), 1);
        }

        return mesh.Caster != 0 ? ((int)mesh.Caster - 1, 1) : ((int)((mesh.Levels - 1) * mesh.Submeshes), (int)mesh.Submeshes);
    }

    // The fade threshold of a mesh that arrived elapsed ago (cull.slang's arrive): the share of 127 pixels it keeps,
    // from 1 at its arrival up to 127, the same threshold the Fade Band uses; 0 once ArrivalSeconds have passed and it
    // draws whole. The mesh it replaced keeps the other side of the same dither.
    [HotPath]
    public static byte ArrivalThreshold(TimeSpan elapsed)
    {
        var t = elapsed.TotalSeconds / ArrivalSeconds;
        return t >= 1 ? (byte)0 : (byte)(1 + Math.Min(126, (int)(Math.Max(t, 0) * 127)));
    }

    // instances.slang's keeps: whether a pixel of an instance drawn with this fade shows, under the View's fade offset
    // this Frame (TemporalAa.FadeOffset, 0 without TAA).
    public static bool Keeps(uint x, uint y, byte fade, uint offset = 0) =>
        fade == 0 || ((Dither(x, y, offset) < (fade & 127u)) != ((fade & FadeCoarser) != 0));

    // instances.slang's dither: Roberts' R2 sequence in 32-bit fixed point, moved by the offset in 1/128ths, 0 to 127.
    public static uint Dither(uint x, uint y, uint offset = 0) => unchecked((x * 3242174889u) + (y * 2447445414u) + (offset << 25)) >> 25;

    // instances.slang's rotate: v + 2w (u x v) + 2 u x (u x v).
    [HotPath]
    public static float3 Rotate(float4 q, float3 v)
    {
        var u = new float3(q.X, q.Y, q.Z);
        var t = Cross(u, v) * 2f;
        return (v + (t * q.W)) + Cross(u, t);
    }

    private static float Component(float4 v, int i) => i switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };

    private static float3 Cross(float3 a, float3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static float Dot(float3 a, float3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
}
