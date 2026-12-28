using System.Collections.Concurrent;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Streaming;

/// <summary>The device-local memory each kind of resource may hold: the split of <c>rendering.md</c>.</summary>
/// <param name="Textures">60% of the total: texture mips above their tails.</param>
/// <param name="Meshes">15%: loaded meshes' vertices and indices.</param>
/// <param name="Targets">25%: render targets, which the renderer does not evict; headroom the others leave.</param>
public readonly record struct ResidencyBudget(long Textures, long Meshes, long Targets)
{
    /// <summary>Splits <paramref name="total"/> bytes 60% textures, 15% meshes and 25% targets.</summary>
    public static ResidencyBudget Split(long total)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        var textures = (long)((UInt128)total * 60 / 100);
        var meshes = (long)((UInt128)total * 15 / 100);
        return new ResidencyBudget(textures, meshes, total - textures - meshes);
    }

    /// <summary>The split of what <paramref name="memory"/> lets the renderer fill (<see cref="GpuMemoryBudget.Share"/> of its budget), capped at <paramref name="cap"/> bytes when above zero.</summary>
    public static ResidencyBudget From(GpuMemoryBudget memory, long cap)
    {
        var limit = (long)Math.Min((ulong)long.MaxValue, (ulong)((UInt128)memory.BudgetBytes * GpuMemoryBudget.Share / 100));
        return Split(cap > 0 ? Math.Min(cap, limit) : limit);
    }
}

/// <summary>What <see cref="GpuStreaming"/> holds and did, for a Debug View, tests and Scripted Runs.</summary>
/// <param name="Budget">The budget eviction keeps to now.</param>
/// <param name="TextureBytes">Device-local bytes of loaded textures, tails included.</param>
/// <param name="MeshBytes">Device-local bytes of loaded meshes.</param>
/// <param name="Textures">Loaded textures.</param>
/// <param name="Meshes">Loaded meshes.</param>
/// <param name="Requests">Reads queued or running on the Streaming threads, or waiting for upload.</param>
/// <param name="StreamedIn">Texture images and meshes that finished uploading, tails included.</param>
/// <param name="Evicted">Texture images and meshes freed to keep within the budget.</param>
/// <param name="Failed">Textures and meshes that failed to stream and stay as they are.</param>
/// <param name="Uploads">What the Staging Ring uploaded.</param>
public readonly record struct GpuStreamingStats(
    ResidencyBudget Budget, long TextureBytes, long MeshBytes, int Textures, int Meshes, int Requests, long StreamedIn, long Evicted, int Failed, UploadStats Uploads);

/// <summary>Texture and mesh residency: <c>game.Rendering.Streaming</c>. Streams what the Frame wants and evicts what it least needs.</summary>
/// <remarks>
/// <para>
/// Loading a <see cref="Texture"/> or a <see cref="Mesh"/> through <c>game.Assets</c> hands it here. A texture's tail
/// uploads at once and stays; a loaded mesh uploads whole. Each Frame, before the renderer records:
/// </para>
/// <list type="number">
/// <item>resources retired <see cref="Swapchain.FramesInFlight"/> Frames ago are freed;</item>
/// <item>when a kind is over its share of the <see cref="ResidencyBudget"/>, the images and meshes no one wanted
/// this Frame go first, least recently wanted first: a texture drops to its tail, a mesh to not resident;</item>
/// <item>each texture wanted more detailed than it is, and each mesh drawn but not resident, is queued on the Streaming
/// threads, the largest on screen first, if it fits the budget after eviction (else the next level down);</item>
/// <item>finished reads go through the <see cref="UploadStats">Staging Ring</see> within its per-Frame budget, and an
/// image or mesh replaces the old one only once it has fully uploaded.</item>
/// </list>
/// <para>
/// Want textures with <see cref="Want(Texture, float)"/> in the Frame, on the main thread, which owns everything here.
/// Views want the meshes they draw. A Frame in which nothing streams allocates nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var rock = game.Assets.Load&lt;Texture&gt;("terrain/rock.ktx2");
/// game.Rendering.Streaming.Want(rock.Value, screenTexels: 512);
/// var stats = game.Rendering.Streaming.Stats; // bytes per kind against the budget
/// </code>
/// </example>
public sealed unsafe partial class GpuStreaming : IDisposable
{
    // Reads queued at once at most, so a burst of wants doesn't queue every texture's mips ahead of better ones later.
    private const int MaxRequests = 32;

    // The budget is read from VK_EXT_memory_budget this often, in Frames.
    private const int BudgetInterval = 30;

    // A read nothing wanted for this many Frames is cancelled, so a camera sweep doesn't upload what it passed.
    private const int StaleFrames = 30;

    // After the GPU had no memory for an image or buffer, its texture or mesh waits this many Frames to try again.
    private const int RetryFrames = 60;

    // Meshes stream ahead of textures: missing geometry is worse than a blurred texture.
    private const float MeshPriority = 1e9f;

    private static readonly int BcFormats = Ktx2Format.Bc7Srgb - Ktx2Format.Bc1RgbUnorm + 1;

    private readonly GpuDevice _gpu;
    private readonly StagingRing _ring;
    private readonly MeshBuffer _meshBuffer;
    private readonly ILogger _logger;
    private readonly long _cap;
    private readonly StreamingScheduler _scheduler;
    private readonly ConcurrentQueue<object> _arrived = new();
    private readonly List<Texture> _textures = [];
    private readonly List<Mesh> _meshes = [];
    private readonly List<object> _uploading = [];
    private readonly List<Retired> _retired = [];
    private readonly sbyte[] _formats = new sbyte[BcFormats];
    private ResidencyBudget _budget;
    private long _frame;
    private long _textureBytes;
    private long _meshBytes;
    private long _reserved;
    private long _meshReserved;
    private int _requests;
    private long _streamedIn;
    private long _evicted;
    private int _failed;

    // How many textures are on their way out (LetGo).
    private int _leaving;
    private bool _disposed;

    internal GpuStreaming(GpuDevice gpu, StagingRing ring, MeshBuffer meshes, long cap, ILogger logger)
    {
        _gpu = gpu;
        _ring = ring;
        _meshBuffer = meshes;
        _cap = cap;
        _logger = logger;
        _budget = ResidencyBudget.From(gpu.MemoryBudget(), cap);
        _scheduler = new StreamingScheduler(new StreamingOptions { Threads = 2 });
    }

    /// <summary>The budget eviction keeps to: the split of what <c>VK_EXT_memory_budget</c> allows, or of <see cref="RenderingOptions.StreamingBudgetBytes"/>.</summary>
    public ResidencyBudget Budget => _budget;

    /// <summary>What is loaded and what streamed so far.</summary>
    public GpuStreamingStats Stats => new(
        _budget, _textureBytes, _meshBytes, _textures.Count, _meshes.Count, _requests, _streamedIn, _evicted, _failed, _ring.Stats);

    /// <summary>Asks for <paramref name="texture"/> sharp enough to cover <paramref name="screenTexels"/> texels across on screen, this Frame.</summary>
    /// <remarks>
    /// Call it each Frame the texture shows, on the main thread, before the renderer runs; several calls keep the most
    /// detailed. The level is <see cref="Texture.LevelFor"/>. A texture no one wants keeps its levels until the
    /// budget needs them. Allocates nothing.
    /// </remarks>
    [HotPath]
    public void Want(Texture texture, float screenTexels)
    {
        ArgumentNullException.ThrowIfNull(texture);
        Keep(texture);
        var level = texture.LevelFor(screenTexels);
        if (texture.WantedFrame != _frame)
        {
            texture.WantedFrame = _frame;
            texture.WantedLevel = level;
            texture.WantedTexels = float.IsFinite(screenTexels) ? Math.Max(0, screenTexels) : float.MaxValue;
            return;
        }

        texture.WantedLevel = Math.Min(texture.WantedLevel, level);
        texture.WantedTexels = Math.Max(texture.WantedTexels, float.IsFinite(screenTexels) ? screenTexels : float.MaxValue);
    }

    /// <summary>Asks for a loaded <paramref name="mesh"/> to be resident this Frame. Views do this for every mesh they draw.</summary>
    [HotPath]
    public void Want(Mesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.WantedFrame = _frame;
    }

    /// <summary>Cancels the reads, waits for the Streaming threads and frees every image and buffer. The GPU must be idle.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var texture in _textures)
        {
            if (texture.Work.Busy)
            {
                _scheduler.Cancel(texture.Work.Request);
            }
        }

        foreach (var mesh in _meshes)
        {
            if (mesh.Work!.Busy)
            {
                _scheduler.Cancel(mesh.Work.Request);
            }
        }

        _scheduler.Dispose();
        foreach (var texture in _textures)
        {
            Free(texture.Tail);
            Free(texture.Streamed);
            if (texture.Upload.Active)
            {
                Free(texture.Upload.Image);
            }

            texture.Work.End();
        }

        // The mesh buffer owns every upload that finished.
        foreach (var mesh in _meshes)
        {
            if (mesh.Upload!.Active)
            {
                Free(mesh.Upload.Buffer);
            }

            mesh.Work!.End();
        }

        foreach (var retired in _retired)
        {
            Free(retired);
        }
    }

    // A loader on a Streaming worker hands over a new texture or mesh.
    internal void Arrive(object loaded)
    {
        if (loaded is Texture texture)
        {
            texture.Holder = this;
        }

        _arrived.Enqueue(loaded);
    }

    // Gives a texture made in code back, on the main thread: its images go at the next Update, once no Frame in flight reads
    // them, and nothing here names it any more. Keep brings it back.
    internal void Remove(Texture texture)
    {
        if (texture.Stay == TextureStay.Held)
        {
            texture.Stay = TextureStay.Leaving;
            _leaving++;
        }
    }

    // Once per Frame, on the main thread, between the Staging Ring's BeginFrame and EndFrame.
    [HotPath]
    internal void Update()
    {
        FreeRetired();
        TakeArrivals();
        LetGo();
        if (_frame % BudgetInterval == 0)
        {
            _budget = ResidencyBudget.From(_gpu.MemoryBudget(), _cap);
        }

        while (_textureBytes + _reserved > _budget.Textures && EvictTexture())
        {
        }

        while (_meshBytes > _budget.Meshes && EvictMesh())
        {
        }

        Request();
        TakeFinished();
        Pump();
        _frame++;
    }

    private void TakeArrivals()
    {
        while (_arrived.TryDequeue(out var loaded))
        {
            if (loaded is Texture texture)
            {
                if (texture.Stay == TextureStay.Leaving)
                {
                    // Given back before it came: nothing of it was made.
                    texture.Stay = TextureStay.Gone;
                    _leaving--;
                    continue;
                }

                _textures.Add(texture);
                if (Unusable(texture) is { } problem)
                {
                    Fail(texture, problem);
                    continue;
                }

                if (!TryCreateImage(texture, texture.TailLevel, out var image))
                {
                    Fail(texture, "the GPU had no memory for its tail");
                    continue;
                }

                _textureBytes += image.Bytes;
                texture.Upload.Begin(image, null);
                _uploading.Add(texture);
            }
            else if (loaded is Mesh mesh)
            {
                _meshes.Add(mesh);
                _meshBuffer.Register(mesh);
                var data = mesh.Pending!;
                mesh.Pending = null;
                if (!TryCreateBuffer(mesh, out var buffer))
                {
                    Fail(mesh, "the GPU had no memory for it");
                    continue;
                }

                mesh.Upload!.Begin(buffer, data);
                _uploading.Add(mesh);
            }
        }
    }

    // Lets go of the textures given back. One that is read or uploaded stays until that has ended.
    private void LetGo()
    {
        for (var i = _textures.Count - 1; i >= 0 && _leaving > 0; i--)
        {
            var texture = _textures[i];
            if (texture.Stay != TextureStay.Leaving)
            {
                continue;
            }

            if (texture.Work.Reading)
            {
                Cancel(texture);
            }

            if (texture.Work.Busy || texture.Upload.Active)
            {
                continue;
            }

            Retire(texture.Tail);
            Retire(texture.Streamed);
            _textureBytes -= texture.Tail.Bytes + texture.Streamed.Bytes;
            (texture.Tail, texture.Streamed, texture.ResidentLevel) = (default, default, texture.Levels);
            texture.Stay = TextureStay.Gone;
            _textures.RemoveAt(i);
            _leaving--;
        }
    }

    // A material names the texture: one given back stays after all, or streams in anew.
    [HotPath]
    internal void Keep(Texture texture)
    {
        if (texture.Stay == TextureStay.Held)
        {
            return;
        }

        if (texture.Stay == TextureStay.Leaving)
        {
            _leaving--;
        }
        else
        {
            Arrive(texture);
        }

        texture.Stay = TextureStay.Held;
    }

    // Cancels stale reads and reprioritises running ones for everything, then queues reads for what is wanted and
    // missing while fewer than MaxRequests are out: meshes first, as missing geometry is worse than a blurred texture.
    private void Request()
    {
        for (var i = 0; i < _meshes.Count; i++)
        {
            var mesh = _meshes[i];
            if (mesh.Work!.Reading && _frame - mesh.WantedFrame > StaleFrames)
            {
                Cancel(mesh);
                continue;
            }

            if (_requests >= MaxRequests || mesh.WantedFrame != _frame || mesh.Failed || mesh.IsResident || mesh.Work.Busy || mesh.Upload!.Active || _frame < mesh.RetryFrame)
            {
                continue;
            }

            // A drawn mesh reads even over budget: missing geometry is worse than a budget overrun.
            while (_meshBytes + _meshReserved + mesh.DataBytes > _budget.Meshes && EvictMesh())
            {
            }

            mesh.Work.Start();
            mesh.Work.Reading = true;
            _meshReserved += mesh.DataBytes;
            mesh.Work.Request = _scheduler.Enqueue(mesh.Work, MeshPriority, mesh.DataBytes, mesh.Reader!.Position);
            _requests++;
        }

        for (var i = 0; i < _textures.Count; i++)
        {
            var texture = _textures[i];
            var work = texture.Work;
            if (work.Reading)
            {
                if (_frame - texture.WantedFrame > StaleFrames)
                {
                    Cancel(texture);
                }
                else if (texture.WantedFrame == _frame)
                {
                    _scheduler.SetPriority(work.Request, texture.WantedTexels);
                }

                continue;
            }

            if (_requests >= MaxRequests || texture.WantedFrame != _frame || texture.Failed || work.Busy || texture.Upload.Active || !texture.Tail.Exists || _frame < texture.RetryFrame)
            {
                continue;
            }

            var level = texture.WantedLevel;
            var current = texture.ResidentLevel;
            while (level < current && !Fits(texture, level))
            {
                level++;
            }

            if (level >= current)
            {
                continue;
            }

            work.Start(level);
            work.Reading = true;
            work.Reserved = Added(texture, level);
            _reserved += work.Reserved;
            work.Request = _scheduler.Enqueue(work, texture.WantedTexels, work.DecodedBytes(level), texture.Reader!.Position + texture.LevelIndex[level].Offset);
            _requests++;
        }
    }

    // The bytes an image of levels [top, …) adds to the texture's: it replaces the streamed image once it has uploaded,
    // so the budget counts only the difference, from the request until the old image is freed.
    private static long Added(Texture texture, int top) => Math.Max(0, texture.ImageBytes(top) - texture.Streamed.Bytes);

    // Whether an image of levels [top, …) fits the texture budget, evicting textures no one wanted this Frame to make room.
    private bool Fits(Texture texture, int top)
    {
        var needed = Added(texture, top);
        while (_textureBytes + _reserved + needed > _budget.Textures)
        {
            if (!EvictTexture())
            {
                return false;
            }
        }

        return true;
    }

    private void TakeFinished()
    {
        while (_scheduler.TryTakeFinished(out var request, out var work))
        {
            _requests--;
            if (work is TextureWork textureWork)
            {
                var texture = FindTexture(textureWork);
                textureWork.Reading = false;
                _reserved -= textureWork.Reserved;
                if (textureWork.Problem is { } problem)
                {
                    _scheduler.Release(request);
                    textureWork.End();
                    Fail(texture, problem);
                    continue;
                }

                if (!TryCreateImage(texture, textureWork.Top, out var image))
                {
                    _scheduler.Release(request);
                    textureWork.End();
                    texture.RetryFrame = _frame + RetryFrames;
                    LogNoMemory(_logger, texture.Name.Value, RetryFrames);
                    continue;
                }

                // Counts only what it adds to the streamed image it replaces, as its reservation did. The scheduler's
                // budget counts the decoded bytes until they are staged.
                _textureBytes += image.Bytes - texture.Streamed.Bytes;
                texture.Upload.Begin(image, textureWork.Decoded);
                _uploading.Add(texture);
            }
            else if (work is MeshWork meshWork)
            {
                var mesh = FindMesh(meshWork);
                meshWork.Reading = false;
                _meshReserved -= mesh.DataBytes;
                if (meshWork.Problem is { } problem)
                {
                    _scheduler.Release(request);
                    meshWork.End();
                    Fail(mesh, problem);
                    continue;
                }

                if (!TryCreateBuffer(mesh, out var buffer))
                {
                    _scheduler.Release(request);
                    meshWork.End();
                    mesh.RetryFrame = _frame + RetryFrames;
                    LogNoMemory(_logger, mesh.Name.Value, RetryFrames);
                    continue;
                }

                mesh.Upload!.Begin(buffer, meshWork.Data!);
                _uploading.Add(mesh);
            }
        }
    }

    // Copies through the Staging Ring, oldest first, while the Frame has room.
    private void Pump()
    {
        var i = 0;
        while (i < _uploading.Count && _ring.HasRoom)
        {
            var item = _uploading[i];
            if (item is Texture texture)
            {
                if (!texture.Upload.Pump(_ring))
                {
                    i++;
                    continue;
                }

                var image = texture.Upload.Image;
                if (texture.Upload.IsTail && !texture.Tail.Exists)
                {
                    texture.Tail = image;
                    texture.ResidentLevel = texture.TailLevel;
                }
                else
                {
                    // Its bytes left the count when the replacement was created.
                    Retire(texture.Streamed);
                    texture.Streamed = image;
                    texture.ResidentLevel = image.TopLevel;
                    End(texture.Work);
                }
            }
            else if (item is Mesh mesh)
            {
                if (!mesh.Upload!.Pump(_ring))
                {
                    i++;
                    continue;
                }

                // Copied into the mesh buffer at the start of this Frame's commands, after the transfer's acquire.
                _meshBuffer.Place(mesh, mesh.Upload.Buffer);
                if (mesh.Work!.Busy)
                {
                    End(mesh.Work);
                }
            }

            _streamedIn++;
            _uploading.RemoveAt(i);
        }
    }

    // Cancels a read nothing wants any more. Its work ends now, or on its thread when the running stage returns.
    private void Cancel(Texture texture)
    {
        var work = texture.Work;
        work.Reading = false;
        _reserved -= work.Reserved;
        _requests--;
        _scheduler.Cancel(work.Request);
    }

    private void Cancel(Mesh mesh)
    {
        var work = mesh.Work!;
        work.Reading = false;
        _meshReserved -= mesh.DataBytes;
        _requests--;
        _scheduler.Cancel(work.Request);
    }

    private void End(TextureWork work)
    {
        _scheduler.Release(work.Request);
        work.End();
    }

    private void End(MeshWork work)
    {
        _scheduler.Release(work.Request);
        work.End();
    }

    // Drops the streamed image no one wanted for the longest back to the tail; false when there is none.
    private bool EvictTexture()
    {
        Texture? victim = null;
        foreach (var texture in _textures)
        {
            // Not while a replacement is read or uploaded: the count holds only what that adds to this image.
            if (texture.Streamed.Exists && texture.WantedFrame != _frame && !texture.Work.Busy && !texture.Upload.Active
                && (victim is null || texture.WantedFrame < victim.WantedFrame))
            {
                victim = texture;
            }
        }

        if (victim is null)
        {
            return false;
        }

        Retire(victim.Streamed);
        _textureBytes -= victim.Streamed.Bytes;
        victim.Streamed = default;
        victim.ResidentLevel = victim.TailLevel;
        _evicted++;
        return true;
    }

    // Frees the loaded mesh no View drew for the longest; false when there is none.
    private bool EvictMesh()
    {
        Mesh? victim = null;
        foreach (var mesh in _meshes)
        {
            if (mesh.IsResident && mesh.WantedFrame != _frame && (victim is null || mesh.WantedFrame < victim.WantedFrame))
            {
                victim = mesh;
            }
        }

        if (victim is null)
        {
            return false;
        }

        _meshBuffer.Evict(victim);
        _meshBytes -= victim.ResidentBytes;
        victim.ResidentBytes = 0;
        _evicted++;
        return true;
    }

    private Texture FindTexture(TextureWork work)
    {
        foreach (var texture in _textures)
        {
            if (texture.Work == work)
            {
                return texture;
            }
        }

        throw new InvalidOperationException("A texture read finished for a texture GpuStreaming does not hold.");
    }

    private Mesh FindMesh(MeshWork work)
    {
        foreach (var mesh in _meshes)
        {
            if (mesh.Work == work)
            {
                return mesh;
            }
        }

        throw new InvalidOperationException("A mesh read finished for a mesh GpuStreaming does not hold.");
    }

    private void Fail(Texture texture, string problem)
    {
        texture.Failed = true;
        _failed++;
        LogTextureFailed(_logger, texture.Name.Value, problem);
    }

    private void Fail(Mesh mesh, string problem)
    {
        mesh.Failed = true;
        _failed++;
        LogMeshFailed(_logger, mesh.Name.Value, problem);
    }

    // Why the GPU can't hold the texture as KTX2 allows it, or null: its format, a cube array without imageCubeArray,
    // or the device's image limits. Such a texture fails at once and keeps the checker.
    private string? Unusable(Texture texture)
    {
        var header = texture.Header;
        ref var known = ref _formats[header.Format - Ktx2Format.Bc1RgbUnorm];
        if (known == 0)
        {
            const VkFormatFeatureFlags needed = VkFormatFeatureFlags.SampledImageBit | VkFormatFeatureFlags.TransferDstBit;
            var properties = _gpu.Physical.GetFormatProperties((VkFormat)header.Format);
            known = (sbyte)((_gpu.EnabledFeatures & DeviceFeatures.TextureCompressionBc) != 0 && (properties.OptimalTilingFeatures & needed) == needed ? 1 : -1);
        }

        var cube = header.Faces == 6;
        var largest = cube ? _gpu.MaxImageDimensionCube : _gpu.MaxImageDimension2D;
        return known < 0 ? $"the GPU can't sample {header.Format}"
            : cube && header.IsArray && (_gpu.EnabledFeatures & DeviceFeatures.ImageCubeArray) == 0 ? "it is a cube array, and the GPU has no imageCubeArray"
            : Math.Max(header.Width, header.Height) > largest ? $"it is {header.Width} x {header.Height}, and the GPU's images go up to {largest}"
            : texture.ArrayLayers > _gpu.MaxImageArrayLayers ? $"it has {texture.ArrayLayers} layers and faces, and the GPU's images up to {_gpu.MaxImageArrayLayers}"
            : null;
    }

    // False when the GPU has no memory for it within its budget, rather than throwing after the Frame's fence is reset.
    // The caller counts its bytes.
    private bool TryCreateImage(Texture texture, int top, out GpuImage created)
    {
        created = default;
        var size = texture.Size(top);
        var header = texture.Header;
        var cube = header.Faces == 6;
        var info = new VkImageCreateInfo
        {
            Flags = cube ? VkImageCreateFlags.CubeCompatibleBit : 0,
            ImageType = VkImageType._2D,
            Format = (VkFormat)header.Format,
            Extent = new VkExtent3D(size.X, size.Y, 1),
            MipLevels = header.Levels - top,
            ArrayLayers = texture.ArrayLayers,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice, Flags = VmaAllocationCreateFlags.WithinBudgetBit };
        if (_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out var allocated) != VkResult.Success)
        {
            return false;
        }

        var viewType = cube ? (header.IsArray ? VkImageViewType.CubeArray : VkImageViewType.Cube)
            : header.IsArray ? VkImageViewType._2DArray : VkImageViewType._2D;
        var viewInfo = new VkImageViewCreateInfo
        {
            Image = image,
            ViewType = viewType,
            Format = (VkFormat)header.Format,
            SubresourceRange = new VkImageSubresourceRange
            {
                AspectMask = VkImageAspectFlags.ColorBit, LevelCount = header.Levels - top, LayerCount = texture.ArrayLayers,
            },
        };
        VkImageView view;
        if (_gpu.Device.PInvoke.vkCreateImageView.Invoke(_gpu.Device.Handle, &viewInfo, null, &view) != VkResult.Success)
        {
            _gpu.Allocator.DestroyImage(image, memory);
            return false;
        }

        created = new GpuImage(image, view, memory, (long)allocated.Size.Value, top);
        return true;
    }

    private bool TryCreateBuffer(Mesh mesh, out GpuBuffer created)
    {
        created = default;
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)mesh.DataBytes,
            Usage = VkBufferUsageFlags.TransferSrcBit | VkBufferUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice, Flags = VmaAllocationCreateFlags.WithinBudgetBit };
        if (_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated) != VkResult.Success)
        {
            return false;
        }

        var bytes = (long)allocated.Size.Value;
        _meshBytes += bytes;
        mesh.ResidentBytes = bytes;
        created = new GpuBuffer(buffer, memory, bytes);
        return true;
    }

    // Frees after the Frames that may still use it have finished: the last Frame that drew it is at most this one's
    // predecessor, which has finished once the slot cycles round.
    private void Retire(GpuImage image)
    {
        if (image.Exists)
        {
            _retired.Add(new Retired(_frame, image, default));
        }
    }

    private void Retire(GpuBuffer buffer)
    {
        if (buffer.Exists)
        {
            _retired.Add(new Retired(_frame, default, buffer));
        }
    }

    private void FreeRetired()
    {
        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            if (_frame - _retired[i].Frame >= Swapchain.FramesInFlight)
            {
                Free(_retired[i]);
                _retired.RemoveAt(i);
            }
        }
    }

    private void Free(in Retired retired)
    {
        Free(retired.Image);
        Free(retired.Buffer);
    }

    private void Free(GpuImage image)
    {
        if (image.Exists)
        {
            _gpu.Device.DestroyImageView(image.View, null);
            _gpu.Allocator.DestroyImage(image.Image, image.Memory);
        }
    }

    private void Free(GpuBuffer buffer)
    {
        if (buffer.Exists)
        {
            _gpu.Allocator.DestroyBuffer(buffer.Buffer, buffer.Memory);
        }
    }

    [LoggerMessage(1, LogLevel.Warning, "The texture '{Name}' stays as it is: {Problem}")]
    private static partial void LogTextureFailed(ILogger logger, string name, string problem);

    [LoggerMessage(2, LogLevel.Warning, "The mesh '{Name}' stays as it is: {Problem}")]
    private static partial void LogMeshFailed(ILogger logger, string name, string problem);

    [LoggerMessage(3, LogLevel.Warning, "The GPU has no memory for more of '{Name}' within its budget; trying again in {Frames} Frames")]
    private static partial void LogNoMemory(ILogger logger, string name, int frames);

    private readonly record struct Retired(long Frame, GpuImage Image, GpuBuffer Buffer);
}
