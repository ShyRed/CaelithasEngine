using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Screenshots;

// --record <length>:<path>: the next Frames as a PNG sequence, at a fixed clock step of 1/30 s so the clip plays at real
// speed however long each Frame takes; then, for a .mp4 or .webm path, an encode by an external ffmpeg. The length
// follows --measure's convention: seconds (20, 20s) or Frames (600f). An encoded clip's PNGs, gigabytes for half a minute,
// are deleted once the encoder is done with them; a path without an ending keeps them. A clip is SDR: on an HDR window an encode switches
// the main swapchain to SDR for the recording, never the player's setting, and back after. Done when the last PNG is
// written, or the encode has exited. Every way out returns the game's clock to real time and the swapchain's mode.
internal sealed class RecordStep : IScriptedStep
{
    // The clip's rate: the clock steps 1/Rate s a Frame, and the encoder reads the PNGs at this rate.
    public const int Rate = 30;

    // The longest recording, about 55 minutes at the rate: its file names are made when it starts.
    private const int MaxFrames = 100_000;

    private readonly GameContext _game;
    private readonly Renderer _renderer;
    private readonly string _output;
    private readonly string _folder;
    private readonly string? _container;
    private readonly int _frames;
    private int _state;
    private long _presented;
    private RecordingHandle _clip;
    // How many Frames the swapchain may take to come back in SDR before the step gives up.
    private const int SdrWaitFrames = 120;

    private readonly Queue<string> _encoderErrors = new();
    private Process? _encoder;
    private CancellationTokenRegistration _killOnStop;
    private bool _restoreHdr;
    private int _sdrWait;

    public RecordStep(GameContext game, Renderer renderer, string value)
    {
        _game = game;
        _renderer = renderer;
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || colon == value.Length - 1)
        {
            throw new ArgumentException(
                $"--record needs <length>:<path>, a length in seconds (20, 20s) or Frames (600f), such as --record 20:out/walk.mp4, not '{value}'.", nameof(value));
        }

        _frames = Frames(value[..colon]);
        _output = ScriptedRun.OutputPath("--record", value[(colon + 1)..]);
        var extension = Path.GetExtension(_output).ToUpperInvariant();
        if (extension is not ("" or ".MP4" or ".WEBM"))
        {
            throw new ArgumentException($"--record writes a folder of PNGs, a .mp4 or a .webm, not '{_output}'.", nameof(value));
        }

        (_folder, _container) = extension.Length > 0 ? (Path.ChangeExtension(_output, null), extension) : (_output, null);
        if (_folder.Contains('%', StringComparison.Ordinal))
        {
            throw new ArgumentException($"--record's path can't hold '%', which an encoder's image-sequence pattern reads: '{_output}'.", nameof(value));
        }

        // At Build, so the plan and its timings don't change in the middle of the run.
        renderer.EnableScreenshots();
    }

    public StepStatus Advance()
    {
        switch (_state)
        {
            case 0:
                var swapchain = _renderer.MainSwapchain;
                if (_container is not null && swapchain.Format.IsHdr)
                {
                    // The swapchain recreates before the next Frame; wait until it is SDR.
                    _restoreHdr = true;
                    swapchain.Mode = HdrMode.Sdr;
                    if (++_sdrWait > SdrWaitFrames)
                    {
                        End();
                        return StepStatus.Failed($"The window did not switch to SDR within {SdrWaitFrames} Frames (is it minimised?), so {_output} can't be recorded.");
                    }

                    return StepStatus.Running;
                }

                // This Frame read the real clock; the next is the first to step, and the first recorded.
                _game.Client.FixedFrameStep = TimeSpan.FromSeconds(1.0 / Rate);
                _state = 1;
                return StepStatus.Running;
            case 1:
                try
                {
                    _clip = _renderer.Record(_folder, _frames);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    End();
                    return StepStatus.Failed($"{_folder} can't be recorded into: {exception.Message}");
                }

                _presented = _renderer.FramesPresented;
                _state = 2;
                return StepStatus.Running;
            case 2:
                return WhileRecording();
            default:
                return Encoding();
        }
    }

    private static int Frames(string length)
    {
        if (length.EndsWith('f'))
        {
            if (int.TryParse(length.AsSpan(0, length.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var frames) && frames is > 0 and <= MaxFrames)
            {
                return frames;
            }
        }
        else
        {
            var number = length.EndsWith('s') ? length.AsSpan(0, length.Length - 1) : length.AsSpan();
            if (double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)
                && Math.Round(seconds * Rate) is >= 1 and <= MaxFrames and var frames)
            {
                return (int)frames;
            }
        }

        throw new ArgumentException($"--record needs a length above zero in seconds (20, 20s) or Frames (600f), not '{length}'.", nameof(length));
    }

    // While the Frames record: each one must present, or the clock stepped a Frame the clip doesn't hold.
    private StepStatus WhileRecording()
    {
        var presented = _renderer.FramesPresented;
        if (!_clip.IsFinished && presented == _presented && _clip.Requested < _clip.Frames)
        {
            End();
            return StepStatus.Failed(
                $"A Frame was not presented while recording {_folder} (the window minimised, or its swapchain was out of date), so the clip would skip time. Keep the window shown.");
        }

        _presented = presented;
        if (!_clip.IsFinished)
        {
            return StepStatus.Running;
        }

        End();
        if (_clip.Failure is { } reason)
        {
            return StepStatus.Failed(reason);
        }

        if (_container is null)
        {
            return StepStatus.Done;
        }

        return StartEncoder();
    }

    private StepStatus StartEncoder()
    {
        var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in EncoderArguments(_folder, _output, _container!))
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            _encoder = Process.Start(start);
        }
        catch (Win32Exception exception)
        {
            return StepStatus.Failed(
                $"ffmpeg could not start ({exception.Message}): install it on PATH, a dev tool the engine never ships. The PNGs are in {_folder}; encode them with: ffmpeg {string.Join(' ', EncoderArguments(_folder, _output, _container!))}");
        }

        if (_encoder is null)
        {
            return StepStatus.Failed("ffmpeg did not start.");
        }

        // Read on the pipe's own thread, so a chatty encoder never blocks on a full pipe; the last lines go in a failure.
        _encoder.ErrorDataReceived += (_, line) =>
        {
            if (line.Data is { Length: > 0 } text)
            {
                lock (_encoderErrors)
                {
                    _encoderErrors.Enqueue(text);
                    if (_encoderErrors.Count > 5)
                    {
                        _encoderErrors.Dequeue();
                    }
                }
            }
        };
        _encoder.BeginErrorReadLine();
        _encoder.StandardInput.Close();

        // A run that stops first, by --timeout or a closed window, takes the encoder with it.
        var encoder = _encoder;
        _killOnStop = _game.Stopping.Register(() => Kill(encoder));
        _state = 3;
        return StepStatus.Waiting;
    }

    // The encode runs outside the Frames: Waiting, so a test's fixed-step clock stands still for it.
    private StepStatus Encoding()
    {
        if (!_encoder!.HasExited)
        {
            return StepStatus.Waiting;
        }

        // The exit and the last stderr lines: WaitForExit drains the asynchronous reads first.
        _encoder.WaitForExit();
        var code = _encoder.ExitCode;
        _killOnStop.Dispose();
        _encoder.Dispose();
        if (code == 0)
        {
            DeletePngs();
            return StepStatus.Done;
        }

        string errors;
        lock (_encoderErrors)
        {
            errors = string.Join(" / ", _encoderErrors);
        }

        return StepStatus.Failed($"ffmpeg exited with {code} encoding {_output} ({errors}); the PNGs are in {_folder}.");
    }

    // Only the ones this step wrote, and the folder if nothing else is in it. The clip is there: what can't go now, as a viewer has it open, stays.
    private void DeletePngs()
    {
        try
        {
            for (var i = 0; i < _frames; i++)
            {
                File.Delete(Path.Combine(_folder, Recording.FileName(i)));
            }

            if (!Directory.EnumerateFileSystemEntries(_folder).Any())
            {
                Directory.Delete(_folder);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    // The ffmpeg command for a PNG sequence: image2 input of our own files only, never a screen grab. H.264 or VP9 at a
    // capped rate (8 Mbit/s) so 20 s stays near 20 MB, under the 25 MB an approval clip may take, in yuv420p, which every player shows.
    internal static string[] EncoderArguments(string folder, string output, string container)
    {
        string[] input = ["-y", "-nostdin", "-hide_banner", "-loglevel", "error", "-framerate", Rate.ToString(CultureInfo.InvariantCulture), "-i", Path.Combine(folder, Recording.FilePattern)];
        string[] video = container == ".WEBM"
            ? ["-c:v", "libvpx-vp9", "-crf", "24", "-b:v", "8M", "-maxrate", "8M", "-bufsize", "16M", "-row-mt", "1"]
            : ["-c:v", "libx264", "-preset", "slow", "-crf", "18", "-maxrate", "8M", "-bufsize", "16M", "-movflags", "+faststart"];
        return [.. input, .. video, "-pix_fmt", "yuv420p", output];
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Killing an encoder as the run stops is best effort: one that already exited, or can't be killed, must not throw on the stop's thread.")]
    private static void Kill(Process encoder)
    {
        try
        {
            if (!encoder.HasExited)
            {
                encoder.Kill();
            }
        }
        catch (Exception)
        {
        }
    }

    // Back to real time, and the swapchain to the player's HDR setting, whatever it became meanwhile.
    private void End()
    {
        _game.Client.FixedFrameStep = TimeSpan.Zero;
        if (_restoreHdr)
        {
            _renderer.MainSwapchain.Mode = _renderer.Settings.Hdr;
            _restoreHdr = false;
        }
    }
}
