using CaelithasEngine.Core.Settings;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Hosting;

/// <summary>Collects the app's Features and options, then builds the <see cref="EngineApp"/>.</summary>
/// <remarks>
/// Packages add their Features through <c>Use…</c> extension methods. Using a Feature of the same type again replaces the
/// earlier one in its place, so a later call can change what a <c>…Defaults()</c> call chose.
/// </remarks>
public sealed class EngineAppBuilder
{
    private readonly List<Feature> _features = [];
    private Action<ILoggingBuilder>? _configureLogging;

    internal EngineAppBuilder(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        Args = [.. args];
    }

    /// <summary>The command-line arguments the app was created with.</summary>
    public IReadOnlyList<string> Args { get; }

    /// <summary>The app's time source: <see cref="TimeProvider.System"/> unless a test sets a fake.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>How the worker schedulers share the cores, and their priority.</summary>
    public WorkerOptions Workers { get; set; } = new();

    /// <summary>Where the settings file lives. <see langword="null"/> (the default) keeps settings in memory, so nothing persists.</summary>
    public ISettingsStore? SettingsStore { get; set; }

    /// <summary>Loads settings from, and saves them to, the JSON file at <paramref name="path"/>. A missing file means defaults.</summary>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args).SettingsFile("settings.json").UseServerDefaults().Build();
    /// </code>
    /// </example>
    public EngineAppBuilder SettingsFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        SettingsStore = new FileSettingsStore(path);
        return this;
    }

    /// <summary>Configures the app's logging. The console provider is added first; call <c>ClearProviders()</c> to drop it.</summary>
    public EngineAppBuilder ConfigureLogging(Action<ILoggingBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _configureLogging += configure;
        return this;
    }

    /// <summary>Adds <paramref name="feature"/>, replacing a Feature of the same type. Packages call this from their <c>Use…</c> methods.</summary>
    public EngineAppBuilder Use(Feature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        var index = _features.FindIndex(existing => existing.GetType() == feature.GetType());
        if (index >= 0)
        {
            _features[index] = feature;
        }
        else
        {
            _features.Add(feature);
        }

        return this;
    }

    /// <summary>Whether a <typeparamref name="TFeature"/> is used, so a <c>…Defaults()</c> call can keep one the game chose.</summary>
    public bool Has<TFeature>()
        where TFeature : Feature
    {
        foreach (var feature in _features)
        {
            if (feature is TFeature)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Validates the Features, creates the schedulers and logging, and starts every Feature.</summary>
    /// <exception cref="InvalidOperationException">A Feature needs another that isn't used; the message names its <c>Use…</c> call.</exception>
    public EngineApp Build()
    {
        var order = FeatureCheck.Order(_features);
        var roles = ProcessRoles.None;
        foreach (var feature in order)
        {
            roles |= feature.Roles;
        }

        return EngineApp.Start(this, order, roles, _configureLogging);
    }
}
