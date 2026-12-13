using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Streaming;

// A device-local buffer: a loaded mesh's vertices, then its indices.
internal readonly record struct GpuBuffer(VkBuffer Buffer, VmaAllocation Memory, long Bytes)
{
    public bool Exists => Bytes > 0;
}

// Reads and decodes a texture's levels [Top, TailLevel) on a Streaming thread, into one pooled buffer, Top first. One
// per texture, reused: the owner starts it only while it is not busy, so a cancelled read still ending on a thread
// never shares it with the next request.
internal sealed class TextureWork(Texture texture) : IStreamingWork
{
    private byte[]? _stored;
    private volatile bool _busy;

    public int Top { get; private set; }

    public StreamingRequest Request { get; set; }

    // Owner thread only: queued or running on the scheduler, not yet taken or cancelled.
    public bool Reading { get; set; }

    public byte[]? Decoded { get; private set; }

    public string? Problem { get; private set; }

    public bool Busy => _busy;

    // The bytes the levels decode to, which the request holds from its read to its release.
    public long DecodedBytes(int top)
    {
        long bytes = 0;
        for (var level = top; level < texture.TailLevel; level++)
        {
            bytes += texture.Header.LevelLength(level);
        }

        return bytes;
    }

    public void Start(int top)
    {
        Top = top;
        Problem = null;
        _busy = true;
    }

    [SuppressMessage("Design", "CA1031", Justification = "A Streaming thread must not end the process: any failure becomes the texture's problem.")]
    public void Read()
    {
        try
        {
            var levels = texture.LevelIndex;
            long stored = 0;
            for (var level = Top; level < texture.TailLevel; level++)
            {
                stored += levels[level].Length;
            }

            if (stored > Array.MaxLength || DecodedBytes(Top) > Array.MaxLength)
            {
                Problem = $"Levels {Top} to {texture.TailLevel - 1} are more bytes than one buffer holds.";
                return;
            }

            _stored = ArrayPool<byte>.Shared.Rent((int)stored);
            var offset = 0;
            for (var level = Top; level < texture.TailLevel; level++)
            {
                var length = (int)levels[level].Length;
                texture.Reader!.Read(levels[level].Offset, _stored.AsSpan(offset, length));
                offset += length;
            }
        }
        catch (Exception exception)
        {
            Problem = exception.Message;
        }
    }

    [SuppressMessage("Design", "CA1031", Justification = "A Streaming thread must not end the process: any failure becomes the texture's problem.")]
    public void Decode()
    {
        if (Problem is not null || _stored is null)
        {
            ReturnStored();
            return;
        }

        try
        {
            var levels = texture.LevelIndex;
            Decoded = ArrayPool<byte>.Shared.Rent((int)DecodedBytes(Top));
            var from = 0;
            var to = 0;
            for (var level = Top; level < texture.TailLevel; level++)
            {
                var stored = (int)levels[level].Length;
                var decoded = (int)texture.Header.LevelLength(level);
                if (!Ktx2File.TryDecodeLevel(texture.Header, levels[level], _stored.AsSpan(from, stored), Decoded.AsSpan(to, decoded), out var problem))
                {
                    Problem = $"Level {level}: {problem}";
                    break;
                }

                from += stored;
                to += decoded;
            }
        }
        catch (Exception exception)
        {
            Problem = exception.Message;
        }
        finally
        {
            ReturnStored();
        }
    }

    public void Cancelled() => End();

    // After the upload copied everything, or the request failed: gives the buffers back and frees the work.
    public void End()
    {
        ReturnStored();
        if (Decoded is { } decoded)
        {
            ArrayPool<byte>.Shared.Return(decoded);
            Decoded = null;
        }

        _busy = false;
    }

    private void ReturnStored()
    {
        if (_stored is { } stored)
        {
            ArrayPool<byte>.Shared.Return(stored);
            _stored = null;
        }
    }
}

// Reads a loaded mesh again on a Streaming thread, after it was evicted, and converts it to its GPU layout.
internal sealed class MeshWork(Mesh mesh) : IStreamingWork
{
    private byte[]? _file;
    private volatile bool _busy;

    public StreamingRequest Request { get; set; }

    // Owner thread only: queued or running on the scheduler, not yet taken or cancelled.
    public bool Reading { get; set; }

    public byte[]? Data { get; private set; }

    public string? Problem { get; private set; }

    public bool Busy => _busy;

    public void Start()
    {
        Problem = null;
        _busy = true;
    }

    [SuppressMessage("Design", "CA1031", Justification = "A Streaming thread must not end the process: any failure becomes the mesh's problem.")]
    public void Read()
    {
        try
        {
            var reader = mesh.Reader!;
            _file = ArrayPool<byte>.Shared.Rent((int)reader.Length);
            reader.Read(0, _file.AsSpan(0, (int)reader.Length));
        }
        catch (Exception exception)
        {
            Problem = exception.Message;
        }
    }

    [SuppressMessage("Design", "CA1031", Justification = "A Streaming thread must not end the process: any failure becomes the mesh's problem.")]
    public void Decode()
    {
        try
        {
            if (Problem is null && _file is not null)
            {
                var file = _file.AsSpan(0, (int)mesh.Reader!.Length);
                if (!MeshFile.TryRead(file, out var header, out var problem))
                {
                    Problem = problem;
                }
                else if (header.VertexCount != mesh.VertexCount || header.IndexCount != mesh.IndexCount)
                {
                    Problem = "The file changed since it loaded.";
                }
                else
                {
                    Data = ArrayPool<byte>.Shared.Rent((int)mesh.DataBytes);
                    MeshLoader.Convert(file, header, Data);
                }
            }
        }
        catch (Exception exception)
        {
            Problem = exception.Message;
        }
        finally
        {
            ReturnFile();
        }
    }

    public void Cancelled() => End();

    public void End()
    {
        ReturnFile();
        if (Data is { } data)
        {
            ArrayPool<byte>.Shared.Return(data);
            Data = null;
        }

        _busy = false;
    }

    private void ReturnFile()
    {
        if (_file is { } file)
        {
            ArrayPool<byte>.Shared.Return(file);
            _file = null;
        }
    }
}

// Copies a texture image's levels through the Staging Ring, as many bands per Frame as fit: decoded levels above the
// tail from the request, the tail's from the texture. One per texture, reused.
internal sealed class TextureUpload(Texture texture)
{
    private byte[]? _decoded;
    private int _level;
    private int _layer;
    private int _row;
    private bool _started;

    public GpuImage Image { get; private set; }

    public bool Active { get; private set; }

    // Whether the image is the tail image rather than a streamed one.
    public bool IsTail => Image.TopLevel == texture.TailLevel;

    public void Begin(GpuImage image, byte[]? decoded)
    {
        Image = image;
        _decoded = decoded;
        _level = image.TopLevel;
        _layer = 0;
        _row = 0;
        _started = false;
        Active = true;
    }

    // Copies what fits; true once every level is copied and the image handed to the graphics queue.
    [HotPath]
    public bool Pump(StagingRing ring)
    {
        var levels = texture.Levels - Image.TopLevel;
        var layers = texture.ArrayLayers;
        if (!_started)
        {
            ring.BeginImage(Image.Image, levels, layers);
            _started = true;
        }

        var header = texture.Header;
        while (_level < texture.Levels)
        {
            var length = (int)header.LevelLength(_level);
            var perLayer = length / layers;
            var level = _level < texture.TailLevel
                ? _decoded.AsSpan((int)(texture.Work.DecodedBytes(Image.TopLevel) - texture.Work.DecodedBytes(_level)), length)
                : texture.TailBytes.AsSpan((int)(texture.ImageBytes(texture.TailLevel) - texture.ImageBytes(_level)), length);
            var size = texture.Size(_level);
            var rows = (size.Y + 3) / 4;
            while (_layer < layers)
            {
                var copied = ring.CopyToImage(level.Slice(_layer * perLayer, perLayer), Image.Image, _level - Image.TopLevel, _layer, size, header.BlockBytes, _row);
                if (copied == 0)
                {
                    return false;
                }

                _row += copied;
                if (_row >= rows)
                {
                    _row = 0;
                    _layer++;
                }
            }

            _layer = 0;
            _level++;
        }

        ring.FinishImage(Image.Image, levels, layers);
        Active = false;
        _decoded = null;
        return true;
    }

    public void Abandon()
    {
        Active = false;
        _decoded = null;
    }
}

// Copies a loaded mesh's vertices and indices through the Staging Ring, as many bytes per Frame as fit.
internal sealed class MeshUpload(Mesh mesh)
{
    private byte[]? _data;
    private long _offset;

    public GpuBuffer Buffer { get; private set; }

    public bool Active { get; private set; }

    public void Begin(GpuBuffer buffer, byte[] data)
    {
        Buffer = buffer;
        _data = data;
        _offset = 0;
        Active = true;
    }

    [HotPath]
    public bool Pump(StagingRing ring)
    {
        var length = mesh.DataBytes;
        while (_offset < length)
        {
            var copied = ring.CopyToBuffer(_data.AsSpan((int)_offset, (int)(length - _offset)), Buffer.Buffer, (ulong)_offset);
            if (copied == 0)
            {
                return false;
            }

            _offset += copied;
        }

        ring.FinishBuffer(Buffer.Buffer);
        Active = false;
        _data = null;
        return true;
    }

    public void Abandon()
    {
        Active = false;
        _data = null;
    }
}
