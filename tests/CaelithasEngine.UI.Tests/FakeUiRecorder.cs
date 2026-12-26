using Brutal.Numerics;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Ui;

namespace CaelithasEngine.UI.Tests;

// Stands in for the UI pass: keeps what a Frame of UI hands the GPU and checks the rules the real pass relies on. Each
// broken rule adds a line to Problems. Allocates nothing per Frame once its lists have grown, so the allocation test
// can use it.
internal sealed class FakeUiRecorder : IUiRecorder
{
    private readonly Dictionary<int, int2> _live = [];
    private readonly Dictionary<int, int> _lastDrawn = [];
    private int _nextTexture = 1;
    private bool _begun;
    private int _vertexTotal;
    private int _indexTotal;
    private int _listVertices;
    private int _listIndices;
    private int _vertices;
    private int _indices;
    private ushort[] _indexCopy = [];

    public List<string> Problems { get; } = [];

    // Frames ended so far; texture events carry the number of the Frame they happened in.
    public int Frame { get; private set; }

    public List<(int Frame, int Texture, int2 Size)> Created { get; } = [];

    public List<(int Frame, int Texture)> Uploads { get; } = [];

    public List<(int Frame, int Texture)> Destroyed { get; } = [];

    // When set, keeps a copy of each texture's first full upload, for tests that look at the pixels. Allocates.
    public bool KeepPixels { get; set; }

    public Dictionary<int, byte[]> Pixels { get; } = [];

    public int DrawsThisFrame { get; private set; }

    public int VerticesThisFrame { get; private set; }

    public HashSet<int> TexturesDrawnThisFrame { get; } = [];

    public int CreateTexture(int width, int height)
    {
        ExpectBeforeBegin(nameof(CreateTexture));
        if (width <= 0 || height <= 0)
        {
            Problems.Add($"Frame {Frame}: created a {width}x{height} texture.");
        }

        var texture = _nextTexture++;
        _live.Add(texture, new int2(width, height));
        Created.Add((Frame, texture, new int2(width, height)));
        return texture;
    }

    public void UpdateTexture(int texture, int x, int y, int width, int height, ReadOnlySpan<byte> pixels, int pitch)
    {
        ExpectBeforeBegin(nameof(UpdateTexture));
        if (!_live.TryGetValue(texture, out var size))
        {
            Problems.Add($"Frame {Frame}: uploaded to texture {texture}, which is not live.");
            return;
        }

        if (x < 0 || y < 0 || width <= 0 || height <= 0 || x + width > size.X || y + height > size.Y)
        {
            Problems.Add($"Frame {Frame}: upload ({x},{y}) {width}x{height} lies outside texture {texture} of {size.X}x{size.Y}.");
        }

        if (pitch < width * 4 || pixels.Length < ((height - 1) * pitch) + (width * 4))
        {
            Problems.Add($"Frame {Frame}: upload of {width}x{height} came with {pixels.Length} bytes at pitch {pitch}.");
        }

        if (KeepPixels && x == 0 && y == 0 && width == size.X && height == size.Y && !Pixels.ContainsKey(texture))
        {
            var copy = new byte[width * height * 4];
            for (var row = 0; row < height; row++)
            {
                pixels.Slice(row * pitch, width * 4).CopyTo(copy.AsSpan(row * width * 4));
            }

            Pixels[texture] = copy;
        }

        Uploads.Add((Frame, texture));
    }

    public void DestroyTexture(int texture)
    {
        ExpectBeforeBegin(nameof(DestroyTexture));
        if (!_live.Remove(texture))
        {
            Problems.Add($"Frame {Frame}: destroyed texture {texture}, which is not live.");
            return;
        }

        // A Frame still in flight may sample it: the GPU half defers the free, but the UI must also stop using it first.
        if (_lastDrawn.TryGetValue(texture, out var drawn) && Frame - drawn <= Swapchain.FramesInFlight)
        {
            Problems.Add($"Frame {Frame}: destroyed texture {texture}, last drawn in Frame {drawn}.");
        }

        Destroyed.Add((Frame, texture));
    }

    public void Begin(float2 displayPosition, float2 displaySize, int vertexCount, int indexCount)
    {
        if (_begun)
        {
            Problems.Add($"Frame {Frame}: began twice.");
        }

        if (displaySize.X <= 0 || displaySize.Y <= 0)
        {
            Problems.Add($"Frame {Frame}: began with display size {displaySize.X}x{displaySize.Y}.");
        }

        _begun = true;
        _vertexTotal = vertexCount;
        _indexTotal = indexCount;
        _vertices = 0;
        _indices = 0;
        DrawsThisFrame = 0;
        VerticesThisFrame = 0;
        TexturesDrawnThisFrame.Clear();
    }

    public void AddList(ReadOnlySpan<UiVertex> vertices, ReadOnlySpan<ushort> indices)
    {
        if (!_begun)
        {
            Problems.Add($"Frame {Frame}: added a list before Begin.");
        }

        _listVertices = vertices.Length;
        _listIndices = indices.Length;
        _vertices += vertices.Length;
        VerticesThisFrame += vertices.Length;
        _indices += indices.Length;
        if (_indexCopy.Length < indices.Length)
        {
            _indexCopy = new ushort[indices.Length * 2];
        }

        indices.CopyTo(_indexCopy);
    }

    public void Draw(in UiDrawCommand command)
    {
        if (!_live.ContainsKey(command.Texture))
        {
            Problems.Add($"Frame {Frame}: drew with texture {command.Texture}, which is not live.");
        }

        if (command.IndexOffset < 0 || command.IndexCount <= 0 || command.IndexOffset + command.IndexCount > _listIndices)
        {
            Problems.Add($"Frame {Frame}: drew indices {command.IndexOffset}+{command.IndexCount} of a list with {_listIndices}.");
        }
        else
        {
            var indices = _indexCopy.AsSpan(command.IndexOffset, command.IndexCount);
            for (var i = 0; i < indices.Length; i++)
            {
                if (command.VertexOffset + indices[i] >= _listVertices)
                {
                    Problems.Add($"Frame {Frame}: index {indices[i]} + {command.VertexOffset} is past the list's {_listVertices} vertices.");
                    break;
                }
            }
        }

        if (command.ScissorSize.X < 0 || command.ScissorSize.Y < 0)
        {
            Problems.Add($"Frame {Frame}: drew with a negative scissor.");
        }

        _lastDrawn[command.Texture] = Frame;
        TexturesDrawnThisFrame.Add(command.Texture);
        DrawsThisFrame++;
    }

    // Called by the test after each Build.
    public void EndFrame()
    {
        if (!_begun)
        {
            Problems.Add($"Frame {Frame}: never began.");
        }
        else if (_vertices != _vertexTotal || _indices != _indexTotal)
        {
            Problems.Add($"Frame {Frame}: Begin promised {_vertexTotal} vertices and {_indexTotal} indices, the lists held {_vertices} and {_indices}.");
        }

        _begun = false;
        Frame++;
    }

    private void ExpectBeforeBegin(string call)
    {
        if (_begun)
        {
            Problems.Add($"Frame {Frame}: {call} came after Begin.");
        }
    }
}
