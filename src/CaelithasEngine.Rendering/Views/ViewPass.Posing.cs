using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Views;

// The posing pass (docs/design/posed-meshes.md): each MeshInstance with a pose has a shape of its own (PosedShape), a mesh
// whose vertices a compute dispatch writes into the mesh buffer whenever its pose or the Detail Levels it needs change
// (posing.slang). It runs before the cull, so the shadows and the Views draw the shape as they draw any mesh. Only the
// pre-pass has pipelines of its own for it, which read each vertex's place in the last Frame for its motion. A renderer
// whose meshes have no bones has none of this, unless RenderingOptions.PosedMeshes asks for it: no pass, no pipeline, no buffer.
internal sealed unsafe partial class ViewPass
{
    public static readonly ShaderRequest PosingShader = new("engine/shaders/posing.slang", "bend");

    private const int PosingGroup = 64;

    // How much nearer than its switch a level already counts as needed: the GPU's picks may round the other way.
    private const float LevelMargin = 0.98f;

    private readonly Ring[] _boneRings = new Ring[Swapchain.FramesInFlight];
    private PipelineShader _posingModule = null!;
    private VkPipelineLayout _posingLayout;
    private VkPipeline _posingPipeline;

    // Whether a mesh with bones was made or asked for: its pipelines exist from then on.
    private bool _hasPosing;

    // The vertices the posing pass bent in the last Frame recorded, for tests and measurements.
    internal long BentVertices { get; private set; }

    public static void RecordPosing(in PassContext pass) => ((ViewPass)pass.State!).RecordPosingInto(pass);

    // Once, for the first mesh with bones or with the first View (RenderingOptions.PosedMeshes).
    public void AddPosing(CompiledShader shader)
    {
        if (_hasPosing)
        {
            return;
        }

        CheckShader(shader, "posing", sizeof(PosingPush), nameof(PosingPush));
        _posingModule = new PipelineShader(_device, shader);
        _posingLayout = CreateComputeLayout(null, 0, sizeof(PosingPush));
        _posingPipeline = CreateComputePipeline(_cache, _posingModule, _posingLayout, "main\0"u8, null);
        _hasPosing = true;
        CreatePrepassPipelines(posed: true);
    }

    // In Prepare, once each View's transforms are known: the levels each shape must hold this Frame.
    [HotPath]
    private void PreparePosing(int views, int groupCount)
    {
        var meshes = _content.Meshes;
        for (var i = 0; i < meshes.Count; i++)
        {
            var instance = meshes[i];
            if (instance.Shape is { } shape)
            {
                shape.Hold(LevelOf(shape, i, views, groupCount));
                if (instance.IsCut)
                {
                    shape.Cut();
                }
            }

            // Every View has placed it by now.
            instance.IsCut = false;
        }
    }

    // The finest level any View picks for it, wherever it looks, or the nearest shadows draw (InstanceCull.Pick). By its
    // sphere at rest, as its row's switch heights are: a pose doesn't change its level.
    [HotPath]
    private int LevelOf(PosedShape shape, int index, int views, int groupCount)
    {
        var levels = shape.Source.DetailLevels;
        var finest = Math.Min(levels.Length - 1, ShadowLevel);
        var sphere = shape.Mesh.Sphere;
        for (var v = 0; v < views && finest > 0; v++)
        {
            ref readonly var group = ref _groupViews[(v * groupCount) + index];
            var centre = group.Turn(new float3(sphere.X, sphere.Y, sphere.Z)) + new float3(group.High.X + group.Low.X, group.High.Y + group.Low.Y, group.High.Z + group.Low.Z);
            var distance = MathF.Sqrt((centre.X * centre.X) + (centre.Y * centre.Y) + (centre.Z * centre.Z));
            var focal = new CameraView(_content.Views[v].Camera, 1).Projection.Y * _content.DetailScale;
            var size = focal * shape.Source.Sphere.W * group.Row0.W;
            for (var level = 0; level < finest; level++)
            {
                if (size >= InstanceCull.SwitchHeight(levels, level, _content.FarSwitchScale) * shape.Mesh.SwitchScale * LevelMargin * distance)
                {
                    finest = level;
                }
            }
        }

        return finest;
    }

    // The finest level that shadows draw this Frame.
    private int ShadowLevel => ShadowSettingsNow is { Cascades: > 0 } settings ? settings.NearLevel : ShadowSettings.LastLevel;

    private ShadowSettings ShadowSettingsNow => ShadowOverride ?? ShadowSettings.Of(_content.Shadows, _gpu.Info.Kind == DeviceKind.Cpu);

    // Bends every shape whose pose or levels changed, then hands them to the draws.
    [HotPath]
    private void RecordPosingInto(in PassContext pass)
    {
        BentVertices = 0;
        var meshes = _content.Meshes;
        var bytes = 0L;
        for (var i = 0; i < meshes.Count; i++)
        {
            bytes += IsToBend(meshes[i]) ? meshes[i].Shape!.Rows.Length * (long)sizeof(float4) : 0;
        }

        if (bytes == 0)
        {
            return;
        }

        ref var ring = ref _boneRings[pass.Slot];
        if (ring.Bytes < bytes)
        {
            DestroyRing(ring);
            ring = CreateRing(Math.Max(bytes, ring.Bytes * 2));
        }

        // The last Frame's draws may still read the copy that is written now, and its posing wrote the one they read.
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.VertexAttributeInputBit | VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            VkAccessFlags2.ShaderStorageWriteBit, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _posingPipeline);
        var at = 0L;
        for (var i = 0; i < meshes.Count; i++)
        {
            if (!IsToBend(meshes[i]))
            {
                continue;
            }

            var shape = meshes[i].Shape!;
            var source = shape.Source;
            var (first, count) = shape.Run;
            shape.Rows.CopyTo(new Span<float4>(ring.Mapped + at, shape.Rows.Length));
            var push = new PosingPush
            {
                Data = _meshes.Address,
                Bones = ring.Address + (ulong)at,
                Source = (uint)(source.Placement.Start + first),
                Weights = (uint)((source.ExtraStart * (MeshBuffer.UnitBytes / Mesh.WeightBytes)) + first),
                Target = (uint)shape.Bend(),
                Count = (uint)count,
            };
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _posingLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(PosingPush), &push);
            table.vkCmdDispatch.Invoke(commands, (count + PosingGroup - 1) / PosingGroup, 1, 1);
            at += shape.Rows.Length * (long)sizeof(float4);
            BentVertices += count;
        }

        GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)bytes), "vmaFlushAllocation");
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
            VkPipelineStageFlags2.VertexAttributeInputBit | VkPipelineStageFlags2.VertexShaderBit, VkAccessFlags2.VertexAttributeReadBit | VkAccessFlags2.ShaderStorageReadBit);
    }

    // A shape waits while its source mesh isn't on the GPU.
    private static bool IsToBend(MeshInstance instance) => instance.Shape is { IsStale: true } shape && shape.Mesh.IsResident;

    private void DisposePosing()
    {
        ref var table = ref _device.PInvoke;
        table.vkDestroyPipeline.Invoke(_device.Handle, _posingPipeline, null);
        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _posingLayout, null);
        foreach (var ring in _boneRings)
        {
            DestroyRing(ring);
        }
    }

    // posing.slang's push constants, cbuffer Bend.
    [StructLayout(LayoutKind.Sequential)]
    private struct PosingPush : IAddressRecord
    {
        public ulong Data;
        public ulong Bones;
        public uint Source;
        public uint Weights;
        public uint Target;
        public uint Count;

        public readonly string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(Data) || Data == zeros ? nameof(Data) :
            GpuDevice.IsNull(Bones) ? nameof(Bones) : null;
    }
}
