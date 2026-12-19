namespace CaelithasEngine.Rendering.Screenshots;

/// <summary>A screenshot on its way to a PNG file: poll <see cref="IsFinished"/> in later Frames.</summary>
/// <remarks>
/// Get one from <see cref="Renderer.TakeScreenshot(string)"/>. A handle is a small struct, safe to copy and to read from any
/// thread. It finishes a few Frames after the request: the copy waits for its Frame's fence, then a Streaming worker
/// encodes and writes the file.
/// </remarks>
/// <example>
/// <code>
/// var shot = renderer.TakeScreenshot("out/menu.png");
/// // in a later Frame:
/// if (shot.IsFinished &amp;&amp; shot.Failure is { } reason) { logger.LogError("No screenshot: {Reason}", reason); }
/// </code>
/// </example>
public readonly struct ScreenshotHandle : IEquatable<ScreenshotHandle>
{
    private readonly ScreenshotRequest? _request;

    internal ScreenshotHandle(ScreenshotRequest request) => _request = request;

    /// <summary>The file the PNG goes to, as it was asked for.</summary>
    public string Path => Request.Path;

    /// <summary>Whether the request ended: the file is written, or it failed and <see cref="Failure"/> says why.</summary>
    public bool IsFinished => Request.IsFinished;

    /// <summary>Whether the PNG is written and closed.</summary>
    public bool IsWritten => Request.IsFinished && Request.Failure is null;

    /// <summary>Why the screenshot failed, such as a full disk, or <see langword="null"/> while it runs and once written.</summary>
    public string? Failure => Request.IsFinished ? Request.Failure : null;

    private ScreenshotRequest Request => _request ?? throw new InvalidOperationException(
        "This ScreenshotHandle is default and names no screenshot. Get handles from renderer.TakeScreenshot(path).");

    /// <inheritdoc/>
    public bool Equals(ScreenshotHandle other) => ReferenceEquals(_request, other._request);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is ScreenshotHandle other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => _request?.GetHashCode() ?? 0;

    /// <inheritdoc/>
    public override string ToString() => _request is null
        ? "(no screenshot)"
        : $"{_request.Path} ({(!_request.IsFinished ? "running" : _request.Failure ?? "written")})";

    /// <summary>Whether two handles name the same request.</summary>
    public static bool operator ==(ScreenshotHandle left, ScreenshotHandle right) => left.Equals(right);

    /// <summary>Whether two handles name different requests.</summary>
    public static bool operator !=(ScreenshotHandle left, ScreenshotHandle right) => !left.Equals(right);
}

// One request's state. The main thread or a Streaming worker finishes it once; any thread reads it through a handle.
internal sealed class ScreenshotRequest(string path)
{
    private volatile bool _finished;
    private string? _failure;

    public string Path { get; } = path;

    public bool IsFinished => _finished;

    // Read only after IsFinished: the volatile write below publishes it.
    public string? Failure => _failure;

    public void Written() => _finished = true;

    public void Fail(string reason)
    {
        _failure = reason;
        _finished = true;
    }
}
