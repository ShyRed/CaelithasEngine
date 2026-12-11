using System.Text.Json.Nodes;
using CaelithasEngine.Core.Settings;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Tests.Settings;

public sealed class AppSettingsTests
{
    [Fact]
    public void Section_FileOverridesSomeValues_KeepsDefaultsForTheRest()
    {
        var store = new InMemorySettingsStore { Text = """{ "VideoSettings": { "Width": 1280, "Mixer": 1 }, "AudioSettings": { "Mixer": { "Music": 0.2 } } }""" };
        var settings = new AppSettings(store, new RecordingLoggerProvider().CreateLogger("Settings"));

        var video = settings.Section(TestSettingsJson.Default.VideoSettings).Value;
        var audio = settings.Section(TestSettingsJson.Default.AudioSettings).Value;

        Assert.Equal(new VideoSettings { Width = 1280 }, video);
        Assert.Equal(new AudioSettings { Mixer = new MixerSettings { Music = 0.2f } }, audio);
    }

    [Fact]
    public void Save_AfterAChange_WritesOnlyTheDifferencesAndKeepsSectionsNoOneAskedFor()
    {
        var store = new InMemorySettingsStore { Text = """{ "FutureSettings": { "Rays": 4 }, "VideoSettings": { "Height": 720 } }""" };
        var settings = new AppSettings(store, new RecordingLoggerProvider().CreateLogger("Settings"));
        var video = settings.Section(TestSettingsJson.Default.VideoSettings);
        var audio = settings.Section(TestSettingsJson.Default.AudioSettings);

        video.Value = new VideoSettings { Fullscreen = true };
        audio.Value = audio.Value with { Mixer = new MixerSettings { Effects = 0.5f }, Device = null };
        Assert.True(settings.Save());

        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""{ "FutureSettings": { "Rays": 4 }, "VideoSettings": { "Fullscreen": true }, "AudioSettings": { "Device": null, "Mixer": { "Effects": 0.5 } } }"""u8),
            JsonNode.Parse(store.Text!)));
    }

    // Each row is a file a player or a crash could leave behind: the game starts with defaults and one message.
    [Theory]
    [InlineData(null, false, 1f, LogLevel.Information)]
    [InlineData("", false, 1f, LogLevel.Warning)]
    [InlineData("{ not json", false, 1f, LogLevel.Warning)]
    [InlineData("[1, 2]", false, 1f, LogLevel.Warning)]
    [InlineData("""{ "VideoSettings": { "Width": "wide" }, "AudioSettings": { "MasterVolume": 0.5 } }""", false, 0.5f, LogLevel.Warning)]
    [InlineData("""{ "AudioSettings": { "MasterVolume": 0.5 } }""", true, 1f, LogLevel.Warning)]
    public void Section_FileMissingOrInvalid_FallsBackToDefaultsAndLogsOnce(string? text, bool storeFails, float expectedVolume, LogLevel expectedLevel)
    {
        var recorded = new RecordingLoggerProvider();
        var store = new InMemorySettingsStore { Text = text, Failure = storeFails ? new IOException("locked") : null };

        var settings = new AppSettings(store, recorded.CreateLogger("Settings"));
        var video = settings.Section(TestSettingsJson.Default.VideoSettings).Value;
        var audio = settings.Section(TestSettingsJson.Default.AudioSettings).Value;

        Assert.Equal((new VideoSettings(), expectedVolume), (video, audio.MasterVolume));
        Assert.Equal([expectedLevel], recorded.Entries.Select(entry => entry.Level));
    }
}
