using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Materials;

// The material table and the bindless textures (engine/shaders/materials.slang): one device-local buffer of 64-byte
// units that the Views pass reads by device address, holding first the DFG table (brdf.slang) and then one
// MaterialRecord per Material in use; and one update-after-bind set of combined image samplers per frame slot, which
// every material's textures share by 16-bit slot. Records reach the GPU only when they change, by copies at the start
// of a Frame; a slot's set is brought up to date before that slot records, so no descriptor changes under a Frame in
// flight. A record names a texture only once it is resident, and slot 0 is a 1 x 1 white image every set holds from
// the start, which the shader samples in place of a missing texture, and which an empty slot goes back to: so no lane, even a masked one on a GPU that runs
// both sides of a branch (llvmpipe), reads an unwritten descriptor or one past the set.
// Owned by the main thread; nothing allocates once the lists have grown and every texture in use has its slot.
internal sealed unsafe class MaterialTable : IDisposable
{
    // At most this many textures, and never more than the device allows one stage; slot 0xFFFF means none.
    public const int MaxTextures = 16384;

    private const long InitialUnits = 1024;
    private static readonly int DfgUnits = Brdf.DfgSize * Brdf.DfgSize * sizeof(float2) / MaterialRecord.Bytes;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly GpuStreaming _streaming;
    private readonly AssetLibrary _assets;
    private readonly GpuArena _arena;
    private readonly VkSampler _sampler;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[Swapchain.FramesInFlight];
    private readonly VkImageView[][] _bound = new VkImageView[Swapchain.FramesInFlight][];
    private readonly Staging[] _staging = new Staging[Swapchain.FramesInFlight];
    private readonly List<Texture?> _textures = [];

    // Slots given back, with the Record they were last named in: free once no Frame in flight reads them.
    private readonly Queue<(int Slot, long Record)> _freed = [];
    private readonly List<long> _changed = [];

    // Each material's row in this table, the record last written there and the Frame it was last used. Per table, not
    // on the Material, because Material.Default and a game's materials outlive any one Renderer.
    private readonly Dictionary<Material, Entry> _rows = new(ReferenceEqualityComparer.Instance);
    private readonly VkImage _white;
    private readonly VkImageView _whiteView;
    private readonly VmaAllocation _whiteMemory;
    private bool _whiteCleared;
    private long _records;
    private byte[] _mirror;
    private VkBufferCopy[] _regions = new VkBufferCopy[16];
    private VkWriteDescriptorSet[] _writes = new VkWriteDescriptorSet[16];
    private VkDescriptorImageInfo[] _images = new VkDescriptorImageInfo[16];
    private bool _disposed;

    public MaterialTable(GpuDevice gpu, GpuStreaming streaming, AssetLibrary assets)
    {
        _gpu = gpu;
        _device = gpu.Device;
        _streaming = streaming;
        _assets = assets;
        _arena = new GpuArena(gpu, MaterialRecord.Bytes, InitialUnits, VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit);
        // A failed step frees what the earlier ones made: the Renderer owns the table only once this returns.
        try
        {
            _mirror = new byte[InitialUnits * MaterialRecord.Bytes];

            // The DFG table takes the first units, so a material's row is its unit and the table's address the arena's.
            var dfg = _arena.Allocate(DfgUnits);
            MemoryMarshal.AsBytes(Brdf.BuildDfgTable().AsSpan()).CopyTo(_mirror.AsSpan((int)(dfg * MaterialRecord.Bytes)));
            for (var unit = dfg; unit < dfg + DfgUnits; unit++)
            {
                _changed.Add(unit);
            }

            Capacity = DescriptorLimit(gpu);
            ref var table = ref _device.PInvoke;
            var handle = _device.Handle;
            var anisotropic = (gpu.EnabledFeatures & DeviceFeatures.SamplerAnisotropy) != 0;
            var samplerInfo = new VkSamplerCreateInfo
            {
                MagFilter = VkFilter.Linear,
                MinFilter = VkFilter.Linear,
                MipmapMode = VkSamplerMipmapMode.Linear,
                AddressModeU = VkSamplerAddressMode.Repeat,
                AddressModeV = VkSamplerAddressMode.Repeat,
                AddressModeW = VkSamplerAddressMode.Repeat,
                AnisotropyEnable = anisotropic,
                MaxAnisotropy = anisotropic ? 8f : 1f,
                MaxLod = 16f,
            };
            VkSampler sampler;
            GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
            _sampler = sampler;

            var bindingFlags = VkDescriptorBindingFlags.PartiallyBoundBit | VkDescriptorBindingFlags.UpdateAfterBindBit;
            var flagsInfo = new VkDescriptorSetLayoutBindingFlagsCreateInfo { BindingCount = 1, BindingFlags = &bindingFlags };
            var binding = new VkDescriptorSetLayoutBinding
            {
                Binding = 0,
                DescriptorType = VkDescriptorType.CombinedImageSampler,
                DescriptorCount = Capacity,
                StageFlags = VkShaderStageFlags.FragmentBit,
            };
            var setInfo = new VkDescriptorSetLayoutCreateInfo
            {
                Next = &flagsInfo,
                Flags = VkDescriptorSetLayoutCreateFlags.UpdateAfterBindPoolBit,
                BindingCount = 1,
                Bindings = &binding,
            };
            VkDescriptorSetLayout setLayout;
            GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
            SetLayout = setLayout;

            var size = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = Capacity * _sets.Length };
            var poolInfo = new VkDescriptorPoolCreateInfo
            {
                Flags = VkDescriptorPoolCreateFlags.UpdateAfterBindBit, MaxSets = _sets.Length, PoolSizeCount = 1, PoolSizes = &size,
            };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;
            (_white, _whiteView, _whiteMemory) = CreateWhite();
            var white = new VkDescriptorImageInfo { Sampler = sampler, ImageView = _whiteView, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            for (var i = 0; i < _sets.Length; i++)
            {
                var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
                VkDescriptorSet set;
                GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
                _sets[i] = set;
                _bound[i] = [];
                var write = new VkWriteDescriptorSet
                {
                    DstSet = set, DstBinding = 0, DstArrayElement = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = &white,
                };
                table.vkUpdateDescriptorSets.Invoke(handle, 1, &write, 0, null);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // The set layout of the Views pass's set 0.
    public VkDescriptorSetLayout SetLayout { get; }

    // Texture slots each set holds, slot 0 the white image's.
    public int Capacity { get; }

    // The table's device address: the DFG table, then materials by row. Valid after the Frame's Record.
    public ulong Address => _arena.Address;

    // Textures that have a slot.
    public int TextureCount => _textures.Count - _freed.Count;

    // Materials that have a row.
    public int RowCount => _rows.Count;

    // A frame slot's set, current once Record ran for it this Frame.
    public VkDescriptorSet Set(int slot) => _sets[slot];

    // A material's row in this table, or -1 before its first Use.
    public int RowOf(Material material) => _rows.TryGetValue(material, out var entry) ? entry.Row : -1;

    // A material drawn in this Frame: its row, with its record brought up to date and its textures wanted at full
    // detail, once per Frame however many meshes use it.
    [HotPath]
    public int Use(Material material, long frame) => Use(material, frame, height: false);

    // As above; height: the height map is wanted at full detail even when the material's height scale is 0, as terrain
    // blends its layers by height.
    [HotPath]
    public int Use(Material material, long frame, bool height)
    {
        ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(_rows, material, out var known);
        if (known && entry.Frame == frame)
        {
            return entry.Row;
        }

        entry.Frame = frame;
        var record = new MaterialRecord(
            material, Slot(material.BaseColorTexture, want: true), Slot(material.NormalTexture, want: true),
            Slot(material.MetallicRoughnessTexture, want: true), Slot(material.OcclusionTexture, want: true),
            Slot(material.EmissiveTexture, want: true), Slot(material.HeightTexture, want: height || MaterialRecord.HeightScaleOf(material) > 0));
        if (!known)
        {
            entry.Row = (int)_arena.Allocate(1);
            if (_mirror.Length < _arena.Capacity * MaterialRecord.Bytes)
            {
                Array.Resize(ref _mirror, (int)(_arena.Capacity * MaterialRecord.Bytes));
            }
        }
        else if (record.Same(entry.Written))
        {
            return entry.Row;
        }

        MemoryMarshal.Write(_mirror.AsSpan(entry.Row * MaterialRecord.Bytes), in record);
        entry.Written = record;
        _changed.Add(entry.Row);
        return entry.Row;
    }

    // Gives back a material nothing draws any more: its row, the slots of textures no other material here names, and those
    // of these textures that were made in code. Another material that names one of them later brings it back (GpuStreaming.Want).
    // False if there was nothing to give back, as for another renderer's material.
    public bool Remove(Material material)
    {
        var known = _rows.Remove(material, out var entry);
        if (known)
        {
            // Frames in flight may still read the record.
            _arena.Free(entry.Row, 1);
        }

        ReadOnlySpan<MaterialTexture> slots =
        [
            material.BaseColorTexture, material.NormalTexture, material.MetallicRoughnessTexture, material.OcclusionTexture, material.EmissiveTexture, material.HeightTexture,
        ];
        foreach (var slot in slots)
        {
            if (slot.Current is { } texture && texture.Holder == _streaming && !IsNamed(texture))
            {
                known |= slot.Made is { Stay: TextureStay.Held };
                Remove(texture, slot.Made is not null);
            }
        }

        return known;
    }

    // A loaded mesh's glTF materials as Materials, once, on the main thread once it arrived: textures load by name.
    public void Resolve(Mesh mesh)
    {
        var cooked = mesh.Cooked;
        if (cooked is null)
        {
            return;
        }

        mesh.Cooked = null;
        var handles = new Handle<Texture>[cooked.TextureNames.Length];
        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = _assets.Load<Texture>(cooked.TextureNames[i]);
        }

        var made = new Material?[cooked.Materials.Length];
        var slots = mesh.MaterialSlots;
        for (var s = 0; s < slots.Length; s++)
        {
            var index = cooked.SubmeshMaterials[s];
            if (index >= 0)
            {
                slots[s] = made[index] ??= FromCooked(cooked.Materials[index], handles);
            }
        }
    }

    // At the start of a Frame's commands, after streaming has updated: copies changed records, then points the frame
    // slot's set at every texture's most detailed image on the GPU now.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot)
    {
        if (!_whiteCleared)
        {
            ClearWhite(commands);
        }

        _records++;
        _arena.Record(commands);
        UpdateSet(slot);
        if (_changed.Count == 0)
        {
            return;
        }

        var bytes = _changed.Count * (long)MaterialRecord.Bytes;
        ref var staging = ref _staging[slot];
        if (staging.Bytes < bytes)
        {
            // The slot's previous Frame has finished (its fence was waited on before acquire), so its buffer is free.
            Destroy(staging);
            staging = CreateStaging(Math.Max(bytes, staging.Bytes * 2));
        }

        _changed.Sort();
        var count = 0;
        long offset = 0;
        for (var i = 0; i < _changed.Count; i++)
        {
            var first = _changed[i];
            var last = first;
            while (i + 1 < _changed.Count && _changed[i + 1] <= last + 1)
            {
                last = _changed[++i];
            }

            var length = (int)((last - first + 1) * MaterialRecord.Bytes);
            _mirror.AsSpan((int)(first * MaterialRecord.Bytes), length).CopyTo(new Span<byte>(staging.Mapped + offset, length));
            if (count == _regions.Length)
            {
                Array.Resize(ref _regions, count * 2);
            }

            _regions[count++] = new VkBufferCopy
            {
                SrcOffset = (Brutal.ByteSize64)offset,
                DstOffset = (Brutal.ByteSize64)(first * MaterialRecord.Bytes),
                Size = (Brutal.ByteSize64)length,
            };
            offset += length;
        }

        _changed.Clear();
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(staging.Memory, default, (Brutal.ByteSize)offset), "vmaFlushAllocation");

        // After earlier Frames' reads of these rows; then visible to the draws.
        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit,
            VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit);
        fixed (VkBufferCopy* regions = _regions)
        {
            _device.PInvoke.vkCmdCopyBuffer.Invoke(commands, staging.Buffer, _arena.Buffer, count, regions);
        }

        GpuArena.Barrier(
            _device, commands, VkPipelineStageFlags2.CopyBit, VkAccessFlags2.TransferWriteBit,
            VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.FragmentShaderBit, VkAccessFlags2.ShaderStorageReadBit);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var staging in _staging)
        {
            Destroy(staging);
        }

        _arena.Dispose();
        if (!_whiteView.IsNull())
        {
            _device.DestroyImageView(_whiteView, null);
        }

        if (!_white.IsNull())
        {
            _gpu.Allocator.DestroyImage(_white, _whiteMemory);
        }
        ref var table = ref _device.PInvoke;
        table.vkDestroyDescriptorPool.Invoke(_device.Handle, _pool, null);
        table.vkDestroyDescriptorSetLayout.Invoke(_device.Handle, SetLayout, null);
        table.vkDestroySampler.Invoke(_device.Handle, _sampler, null);
    }

    // A slot's bindless index once its texture is resident, else NoTexture; the texture gets its slot on first use.
    [HotPath]
    private uint Slot(MaterialTexture slot, bool want)
    {
        var texture = slot.Current;
        if (texture is null || texture.ArrayLayers != 1 || texture.Header.Faces != 1)
        {
            return MaterialRecord.NoTexture;
        }

        if (want)
        {
            _streaming.Want(texture, Math.Max(texture.Width, texture.Height));
        }
        else
        {
            _streaming.Keep(texture);
        }

        if (texture.BindlessSlot < 0)
        {
            if (_freed.TryPeek(out var freed) && _records - freed.Record > Swapchain.FramesInFlight)
            {
                _freed.Dequeue();
                _textures[freed.Slot - 1] = texture;
                texture.BindlessSlot = freed.Slot;
            }
            else if (_textures.Count + 1 == Capacity)
            {
                return MaterialRecord.NoTexture;
            }
            else
            {
                _textures.Add(texture);
                texture.BindlessSlot = _textures.Count;
            }
        }

        return texture.IsResident ? (uint)texture.BindlessSlot : MaterialRecord.NoTexture;
    }

    private bool IsNamed(Texture texture)
    {
        foreach (var material in _rows.Keys)
        {
            if (material.Names(texture))
            {
                return true;
            }
        }

        return false;
    }

    private void Remove(Texture texture, bool isMade)
    {
        if (texture.BindlessSlot > 0)
        {
            _textures[texture.BindlessSlot - 1] = null;
            _freed.Enqueue((texture.BindlessSlot, _records));
            texture.BindlessSlot = -1;
        }

        if (isMade)
        {
            _streaming.Remove(texture);
        }
    }

    [HotPath]
    private void UpdateSet(int slot)
    {
        ref var bound = ref _bound[slot];
        if (bound.Length < _textures.Count)
        {
            Array.Resize(ref bound, Math.Max(_textures.Count, bound.Length * 2));
        }

        var count = 0;
        for (var i = 0; i < _textures.Count; i++)
        {
            var image = _textures[i] is { } texture ? (texture.Streamed.Exists ? texture.Streamed : texture.Tail) : default;
            if (!image.Exists && Same(bound[i], default))
            {
                continue;
            }

            // A slot whose image goes turns back to the white one before that: the driver may give the freed view's handle again.
            var view = image.Exists ? image.View : _whiteView;
            if (Same(view, bound[i]))
            {
                continue;
            }

            bound[i] = view;
            if (count == _writes.Length)
            {
                Array.Resize(ref _writes, count * 2);
                Array.Resize(ref _images, count * 2);
            }

            _images[count] = new VkDescriptorImageInfo { Sampler = _sampler, ImageView = view, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            _writes[count++] = new VkWriteDescriptorSet
            {
                DstSet = _sets[slot],
                DstBinding = 0,
                DstArrayElement = i + 1,
                DescriptorCount = 1,
                DescriptorType = VkDescriptorType.CombinedImageSampler,
            };
        }

        if (count == 0)
        {
            return;
        }

        fixed (VkDescriptorImageInfo* images = _images)
        fixed (VkWriteDescriptorSet* writes = _writes)
        {
            for (var i = 0; i < count; i++)
            {
                writes[i].ImageInfo = images + i;
            }

            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, count, writes, 0, null);
        }
    }

    // The white image: 1 x 1 RGBA8, cleared by the first Record before any draw reads it.
    private (VkImage Image, VkImageView View, VmaAllocation Memory) CreateWhite()
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = VkFormat.R8G8B8A8UNorm,
            Extent = new VkExtent3D(1, 1, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        var view = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = VkFormat.R8G8B8A8UNorm,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        return (image, view, memory);
    }

    private void ClearWhite(VkCommandBuffer commands)
    {
        _whiteCleared = true;
        ref var table = ref _device.PInvoke;
        var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };
        var barrier = new VkImageMemoryBarrier2
        {
            DstStageMask = VkPipelineStageFlags2.ClearBit,
            DstAccessMask = VkAccessFlags2.TransferWriteBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.TransferDstOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _white,
            SubresourceRange = range,
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        var white = default(VkClearColorValue);
        white.Float32[0] = 1;
        white.Float32[1] = 1;
        white.Float32[2] = 1;
        white.Float32[3] = 1;
        table.vkCmdClearColorImage.Invoke(commands, _white, VkImageLayout.TransferDstOptimal, &white, 1, &range);
        barrier = barrier with
        {
            SrcStageMask = VkPipelineStageFlags2.ClearBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.TransferDstOptimal,
            NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
        };
        dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private static bool Same(VkImageView a, VkImageView b) =>
        System.Runtime.CompilerServices.Unsafe.BitCast<VkImageView, ulong>(a) == System.Runtime.CompilerServices.Unsafe.BitCast<VkImageView, ulong>(b);

    private static Material FromCooked(in MeshFileMaterial m, Handle<Texture>[] textures)
    {
        MaterialTexture Of(in MeshFileTextureSlot slot) => slot.Texture >= 0 && slot.Texture < textures.Length ? textures[slot.Texture] : default;

        var scale = m.BaseColorTexture.Texture >= 0 ? m.BaseColorTexture.Scale : System.Numerics.Vector2.One;
        return new Material
        {
            BaseColor = new float4(m.BaseColor.X, m.BaseColor.Y, m.BaseColor.Z, m.BaseColor.W),
            Emissive = new float3(m.Emissive.X, m.Emissive.Y, m.Emissive.Z) * m.Emissive.W,
            Metallic = m.Metallic,
            Roughness = m.Roughness,
            NormalScale = m.NormalScale,
            OcclusionStrength = m.OcclusionStrength,

            // No blending pass yet: a blended material draws as a cut-out at its cutoff.
            AlphaMode = m.AlphaMode == MeshFileAlphaMode.Opaque ? AlphaMode.Opaque : AlphaMode.Mask,
            AlphaCutoff = m.AlphaCutoff,
            DoubleSided = m.DoubleSided != 0,
            BaseColorTexture = Of(m.BaseColorTexture),
            MetallicRoughnessTexture = Of(m.MetallicRoughnessTexture),
            OcclusionTexture = Of(m.OcclusionTexture),
            NormalTexture = Of(m.NormalTexture),
            EmissiveTexture = Of(m.EmissiveTexture),
            TextureScale = new float2(scale.X, scale.Y),
        };
    }

    // The texture slots a set holds: MaxTextures, within the device's update-after-bind limits for one stage and one set.
    // Vulkan's limits are uint32, which the bindings expose as signed ints, and a driver may report 0xFFFFFFFF for "no
    // limit" (AMD's Windows driver does): read as -1, the table asked for -1 slots and the pool failed. So they are
    // compared as unsigned.
    internal static int TextureCapacity(uint perStageSampledImages, uint perStageSamplers, uint setSampledImages, uint setSamplers) =>
        (int)Math.Min(
            Math.Min(Math.Min(perStageSampledImages, perStageSamplers), Math.Min(setSampledImages, setSamplers)),
            Math.Min((uint)MaxTextures, MaterialRecord.NoTexture));

    private static int DescriptorLimit(GpuDevice gpu)
    {
        var v12 = new VkPhysicalDeviceVulkan12Properties();
        var properties = new VkPhysicalDeviceProperties2 { Next = &v12 };
        gpu.Physical.PInvoke.vkGetPhysicalDeviceProperties2.Invoke(gpu.Physical.Handle, &properties);
        return TextureCapacity(
            (uint)v12.MaxPerStageDescriptorUpdateAfterBindSampledImages, (uint)v12.MaxPerStageDescriptorUpdateAfterBindSamplers,
            (uint)v12.MaxDescriptorSetUpdateAfterBindSampledImages, (uint)v12.MaxDescriptorSetUpdateAfterBindSamplers);
    }

    private Staging CreateStaging(long bytes)
    {
        var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferSrcBit, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        return new Staging(buffer, memory, (byte*)allocated.PMappedData, bytes);
    }

    private void Destroy(in Staging staging)
    {
        if (staging.Bytes > 0)
        {
            _gpu.Allocator.DestroyBuffer(staging.Buffer, staging.Memory);
        }
    }

    private readonly struct Staging(VkBuffer buffer, VmaAllocation memory, byte* mapped, long bytes)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public long Bytes { get; } = bytes;
    }

    private struct Entry
    {
        public int Row;
        public long Frame;
        public MaterialRecord Written;
    }
}
