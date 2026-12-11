using System.Text.Json.Serialization;

namespace CaelithasEngine.Core.Tests.Settings;

public enum Quality
{
    Low,
    High,
}

public sealed record VideoSettings
{
    public int Width { get; init; } = 1920;

    public int Height { get; init; } = 1080;

    public bool Fullscreen { get; init; }

    public Quality Quality { get; init; } = Quality.High;
}

public sealed record AudioSettings
{
    public float MasterVolume { get; init; } = 1f;

    public string? Device { get; init; } = "default";

    public MixerSettings Mixer { get; init; } = new();
}

public sealed record MixerSettings
{
    public float Music { get; init; } = 0.8f;

    public float Effects { get; init; } = 1f;
}

// A game's source-generated context: the engine reads and writes settings only through its type info.
[JsonSerializable(typeof(VideoSettings))]
[JsonSerializable(typeof(AudioSettings))]
public sealed partial class TestSettingsJson : JsonSerializerContext;
