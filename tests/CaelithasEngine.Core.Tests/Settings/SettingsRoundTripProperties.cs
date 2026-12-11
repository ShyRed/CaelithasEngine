using CaelithasEngine.Core.Settings;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Core.Tests.Settings;

public sealed class SettingsRoundTripProperties
{
    // Half the values stay at their defaults, so overrides are sparse like a player's file.
    private static Gen<T> OrDefault<T>(T defaultValue, Gen<T> other) => Gen.Frequency((1, Gen.Const(defaultValue)), (1, other));

    private static readonly Gen<VideoSettings> Video = Gen.Select(
        OrDefault(1920, Gen.Int[1, 8000]),
        OrDefault(1080, Gen.Int[1, 8000]),
        Gen.Bool,
        OrDefault(Quality.High, Gen.Const(Quality.Low)),
        (width, height, fullscreen, quality) => new VideoSettings { Width = width, Height = height, Fullscreen = fullscreen, Quality = quality });

    private static readonly Gen<AudioSettings> Audio = Gen.Select(
        OrDefault(1f, Gen.Single),
        OrDefault<string?>("default", Gen.Frequency((1, Gen.Const(() => (string?)null)), (3, Gen.String.AlphaNumeric.Select(text => (string?)text)))),
        OrDefault(0.8f, Gen.Single),
        OrDefault(1f, Gen.Single),
        (volume, device, music, effects) => new AudioSettings { MasterVolume = volume, Device = device, Mixer = new MixerSettings { Music = music, Effects = effects } });

    // Now and then every setting is at its default, the case where a save must write nothing.
    private static readonly Gen<(VideoSettings, AudioSettings)> Everything = Gen.Frequency(
        (1, Gen.Const(() => (new VideoSettings(), new AudioSettings()))),
        (4, Gen.Select(Video, Audio, (video, audio) => (video, audio))));

    [Fact]
    public void Save_AnySettingsOverAnyEarlierFile_LoadsBackAsSavedAndDefaultsWriteNothing()
    {
        Gen.Select(Everything, Everything, (before, after) => (before, after)).Sample(pair =>
        {
            var store = new InMemorySettingsStore();
            Save(store, pair.before);

            Save(store, pair.after);

            var loaded = Load(store);
            Assert.Equal(pair.after, loaded);
            if (pair.after == (new VideoSettings(), new AudioSettings()))
            {
                Assert.Null(store.Text);
            }
        });
    }

    private static void Save(InMemorySettingsStore store, (VideoSettings Video, AudioSettings Audio) values)
    {
        var settings = new AppSettings(store, NullLogger.Instance);
        settings.Section(TestSettingsJson.Default.VideoSettings).Value = values.Video;
        settings.Section(TestSettingsJson.Default.AudioSettings).Value = values.Audio;
        Assert.True(settings.Save());
    }

    private static (VideoSettings, AudioSettings) Load(InMemorySettingsStore store)
    {
        var settings = new AppSettings(store, NullLogger.Instance);
        return (settings.Section(TestSettingsJson.Default.VideoSettings).Value, settings.Section(TestSettingsJson.Default.AudioSettings).Value);
    }
}
