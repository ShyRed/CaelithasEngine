using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Universe;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Atmospheres;

// The clouds' shadow map (N10b, docs/design/clouds-and-weather-look.md, docs/research/nature-cloud-shadows.md): a Beer
// shadow map (Hillaire 2020) of the low layer along the light that casts the shadows, traced by clouds.slang's
// shadowMain in the clouds pass's first phase, which every lit surface reads (ambient.slang's cloudShadowAt).
// - Its window is a square of texels in the noise's own axes, on the plane of the layer's base, centred where the light
//   casts the first drawing View's camera onto that plane, or the ground under it when the camera is above the base.
//   The noise drifts with the wind, so a texel's column of cloud never changes as it drifts: the wind moves the shadows
//   without a new trace.
// - The window's origin is an index of whole texels, never wrapped (the noise wraps every 38.4 km, which is no multiple
//   of the window's side), and the image is a ring: window texel r lives at (r + origin) mod the side. A window that
//   moves traces only the bands it uncovers, written whole.
// - Every Frame one texel in each 8 x 8 block is traced again and blended in at 1 / min(k + 1, 16) of its visits, so
//   each march's jitter averages out and the light's slow turn is followed. A cut, a new anchor, a change of body,
//   description, Recipe or window size, a light turned half a degree since the last fresh trace, or a jump of half the
//   window traces it afresh. Goldens (CloudsEveryPixel) trace it afresh whenever the light moves at all and skip the
//   refresh, so a still does not depend on the Frame it is taken on.
// - A low light's slant through the layer grows long: its up part is clamped at sin 6 degrees, and below that the map
//   fades to the clouds' transmittance towards the sun from each View's camera (sunMain's, which the glare reads), so
//   a sunrise's light shows or not as the sun disc does, and geometry keeps its long shadows; a casting moon fades to
//   a uniform dimming by the coverage.
// Owned by the main thread; recording allocates nothing.
internal sealed unsafe partial class AtmospherePass
{
    // In the clouds pass, after each View's cloud record: the shadow map's jobs this Frame, in the frame slot's part of
    // the job ring, and every View's rows into the map.
    [HotPath]
    private void PrepareShadowMap(int views, int slot)
    {
        _jobCount = 0;
        var first = -1;
        for (var v = 0; v < views; v++)
        {
            if (_cloudRecords[v].Medium.W > 0)
            {
                first = v;
                break;
            }
        }

        if (first < 0)
        {
            Array.Clear(_shadowRows);
            _shadowWindow = default;
            return;
        }

        ref readonly var record = ref _cloudRecords[first];
        var basis = _shadowBasis[first];
        var body = _bodyOf[first];
        var atmosphere = _content.Atmospheres[body];
        // The flat layer's map reaches as far with a quarter of the side: a sixteenth of the texels to trace.
        var flat = DrawsFlat;
        var texel = flat ? FlatShadowTexel : ShadowTexel;
        var side = Math.Clamp(Math.Min(CloudShadowTexels, flat ? CloudShadowSide / 4 : CloudShadowSide) / 8 * 8, 8, CloudShadowSide);

        // The light in the noise's axes, its up part clamped and the whole turned unit again.
        var lights = _lights[first];
        var local = new double3(record.Light.X, record.Light.Y, record.Light.Z);
        var rise = local.Z;
        var light = new double3(Dot(local, Local(basis.East, lights)), Dot(local, Local(basis.North, lights)), Math.Max(rise, LowestLight));
        light *= 1 / Length(light);
        var layerBase = (double)record.Layer.X;
        // Centred where the light casts the ground near the camera: at the camera's own altitude while it stands below
        // the base, as a player on the ground does, and at the base from above it, where the ground it sees lies under it.
        // The terrain's height under a raised camera is a follow-up.
        var below = layerBase - Math.Clamp(basis.Altitude, 0, layerBase);
        var originU = (long)Math.Floor((basis.U + (light.X / light.Z * below)) / texel) - (side / 2);
        var originV = (long)Math.Floor((basis.V + (light.Y / light.Z * below)) / texel) - (side / 2);

        var last = _shadowWindow;
        var dx = originU - last.OriginU;
        var dy = originV - last.OriginV;
        var fresh = !last.Valid || last.Body != body || last.Atmosphere != atmosphere || last.DescVersion != atmosphere.Version ||
            last.CloudsVersion != atmosphere.CloudsVersion || last.Side != side || last.Flat != flat || _anchored[body] == _cloudFrame ||
            Dot(light, last.Light) < (CloudsEveryPixel ? 1 - 1e-12 : LightTurn) || Math.Abs(dx) >= side / 2 || Math.Abs(dy) >= side / 2;

        var tileTexels = (int)(WeatherTile / texel);
        var ring = new int4(side, (int)Modulo(originU, side), (int)Modulo(originV, side), 0);
        var tile = new int4((int)Modulo(originU, tileTexels), (int)Modulo(originV, tileTexels), tileTexels, 0);
        var lightRow = Narrow(light, texel);
        var medium = new float4(record.Medium.X, 0, 0, 0);
        if (fresh)
        {
            _jobs[_jobCount++] = new ShadowJob(new int4(0, 0, side, side), new int4(1, 0, 0, 1), ring, tile, lightRow, record.Layer, medium);
        }
        else
        {
            // One texel of each 8 x 8 block, all 64 in 64 Frames: across by the bit-reversed index, down by it turned
            // per row, so each row's pass spreads over the block. Goldens skip it, so a still is the same on any Frame. The
            // flat layer takes one Frame in four.
            if (!CloudsEveryPixel && (!flat || (_cloudCycle & 3) == 0))
            {
                var k = (int)((flat ? _cloudCycle >> 2 : _cloudCycle) & 63);
                var at = new int2(Reversed3((k & 7) ^ (k >> 3)), Reversed3(k >> 3));
                _jobs[_jobCount++] = new ShadowJob(new int4(0, 0, side / 8, side / 8), new int4(8, at.X, at.Y, 0), ring, tile, lightRow, record.Layer, medium);
            }

            if (dx != 0)
            {
                var across = (int)Math.Abs(dx);
                _jobs[_jobCount++] = new ShadowJob(new int4(dx > 0 ? side - across : 0, 0, across, side), new int4(1, 0, 0, 1), ring, tile, lightRow, record.Layer, medium);
            }

            if (dy != 0)
            {
                var down = (int)Math.Abs(dy);
                _jobs[_jobCount++] = new ShadowJob(new int4(0, dy > 0 ? side - down : 0, side, down), new int4(1, 0, 0, 1), ring, tile, lightRow, record.Layer, medium);
            }
        }

        var mapped = (ShadowJob*)_shadowJobs.Mapped + (slot * MostShadowJobs);
        for (var j = 0; j < _jobCount; j++)
        {
            mapped[j] = _jobs[j];
        }

        GpuDevice.Check(
            _gpu.Allocator.FlushAllocation(_shadowJobs.Memory, (Brutal.ByteSize)(slot * MostShadowJobs * sizeof(ShadowJob)), (Brutal.ByteSize)(_jobCount * sizeof(ShadowJob))),
            "vmaFlushAllocation");
        _shadowWindow = new ShadowWindow(
            true, originU, originV, fresh ? light : last.Light, body, atmosphere, atmosphere.Version, atmosphere.CloudsVersion, side, flat);

        // Each View's rows: a point p (view axes, from its camera) is at the camera's place in the noise plus p along the
        // noise's axes, in texels from the window's origin; its altitude is the camera's plus p up, less the body's curve.
        var keep = SmoothStep(SetLight, LowestLight, rise);
        var dimmed = 1 - (record.Layer.Z * SetDimming);
        for (var v = 0; v < views; v++)
        {
            if (_cloudRecords[v].Medium.W <= 0 || _bodyOf[v] != body)
            {
                _shadowRows[v] = default;
                continue;
            }

            var at = _shadowBasis[v];
            var camera = new CameraView(at.Camera, 1);
            var east = camera.Direction(FrameTransform.Identity, at.East);
            var north = camera.Direction(FrameTransform.Identity, at.North);
            var up = camera.Direction(FrameTransform.Identity, at.Up);
            var scale = (float)(1 / texel);
            var shown = _cloudRecords[v].Medium.W;
            _shadowRows[v] = new CloudShadowRows
            {
                Cloud0 = new float4(east * scale, (float)((at.U - (originU * texel)) / texel)),
                Cloud1 = new float4(north * scale, (float)((at.V - (originV * texel)) / texel)),
                Cloud2 = new float4(up, (float)at.Altitude),
                Info = new float4(side, ring.Y, ring.Z, (float)(0.5 / at.Radius)),
                Sun = new float4((float)(light.X / light.Z / texel), (float)(light.Y / light.Z / texel), record.Layer.X, (float)(1 / light.Z)),
                Fade = _moonCasts ? new float4((float)keep, (float)((1 - keep) * dimmed), 0, shown) : new float4((float)keep, 0, 1, shown),
                SunThrough = _sunThrough.Address + (ulong)(v * sizeof(float)),
            };
        }
    }

    // The shadow map's jobs, in the clouds pass's first phase: each waits on the one before, as two may name a texel.
    [HotPath]
    private void RecordShadowJobs(VkCommandBuffer commands, int slot, ulong ring, ulong cloudRing, VkShaderStageFlags stages)
    {
        if (_jobCount == 0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudShadowTrace);
        for (var j = 0; j < _jobCount; j++)
        {
            if (j > 0)
            {
                Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
            }

            var push = _noPush with { Atmosphere = ring, Views = ring, View = (uint)((slot * MostShadowJobs) + j), ViewCount = 1, Clouds = cloudRing };
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _layout, stages, 0, sizeof(Push), &push);
            var rect = _jobs[j].Rect;
            table.vkCmdDispatch.Invoke(commands, (rect.Z + 7) / 8, (rect.W + 7) / 8, 1);
        }
    }

    private static long Modulo(long value, long by)
    {
        var rest = value % by;
        return rest < 0 ? rest + by : rest;
    }

    // The three low bits of k in reverse order.
    private static int Reversed3(int k) => ((k & 1) << 2) | (k & 2) | ((k >> 2) & 1);

    private static double SmoothStep(double low, double high, double x)
    {
        var t = Math.Clamp((x - low) / (high - low), 0, 1);
        return t * t * (3 - (2 * t));
    }

    // instances.slang's ViewConstants cloud0 to cloudFade: View v's rows into the shadow map (ambient.slang's
    // cloudShadowAt); all 0 where no cloud shadows fall.
    [StructLayout(LayoutKind.Sequential)]
    internal struct CloudShadowRows
    {
        public float4 Cloud0;
        public float4 Cloud1;
        public float4 Cloud2;
        public float4 Info;
        public float4 Sun;
        public float4 Fade;
        public ulong SunThrough;

        // Not the clouds': the View's terrains' liquid (TerrainWater), in what would be padding, so the constants stay as
        // large.
        public ulong TerrainWater;
    }

    // clouds.slang's ShadowJob, byte for byte.
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ShadowJob(int4 rect, int4 step, int4 ring, int4 tile, float4 light, float4 layer, float4 medium)
    {
        public readonly int4 Rect = rect;
        public readonly int4 Step = step;
        public readonly int4 Ring = ring;
        public readonly int4 Tile = tile;
        public readonly float4 Light = light;
        public readonly float4 Layer = layer;
        public readonly float4 Medium = medium;
    }

    // Where the shadow map's window was last Frame, and what its texels were traced for.
    private readonly record struct ShadowWindow(
        bool Valid, long OriginU, long OriginV, double3 Light, int Body, AtmosphereInstance? Atmosphere, int DescVersion, int CloudsVersion, int Side, bool Flat);

    // A View's camera in the noise's axes this Frame: its place along them, never wrapped, the axes and up in its camera
    // frame, its altitude and the body's radius.
    private readonly record struct ShadowBasis(double U, double V, double3 East, double3 North, double3 Up, double Altitude, double Radius, Camera Camera);
}
