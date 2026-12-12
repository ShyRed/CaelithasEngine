namespace CaelithasEngine.Core.Hosting;

/// <summary>What a <see cref="Feature"/> sees while <see cref="EngineAppBuilder.Build"/> validates: the other Features, and a way to require them.</summary>
public sealed class FeatureCheck
{
    private readonly IReadOnlyList<Feature> _features;
    private readonly List<int>[] _requires;
    private readonly List<string> _problems = [];
    private int _current;

    internal FeatureCheck(IReadOnlyList<Feature> features)
    {
        _features = features;
        _requires = new List<int>[features.Count];
        for (var i = 0; i < _requires.Length; i++)
        {
            _requires[i] = [];
        }
    }

    /// <summary>Whether the app uses a <typeparamref name="TFeature"/>.</summary>
    public bool Has<TFeature>()
        where TFeature : Feature => IndexOf<TFeature>() >= 0;

    /// <summary>Requires a <typeparamref name="TFeature"/>: it starts first, and if it is missing, Build() fails naming <paramref name="useCall"/>.</summary>
    /// <param name="useCall">The call that adds it, such as <c>"UseAuthority()"</c>.</param>
    public void Require<TFeature>(string useCall)
        where TFeature : Feature
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(useCall);
        var index = IndexOf<TFeature>();
        if (index < 0)
        {
            _problems.Add($"{_features[_current].UseCall} needs {useCall}. Add builder.{useCall} before Build().");
        }
        else if (index != _current)
        {
            _requires[_current].Add(index);
        }
    }

    /// <summary>Fails <see cref="EngineAppBuilder.Build"/> with <paramref name="problem"/>, one line among the others, for a rule <see cref="Require{TFeature}"/> can't express.</summary>
    /// <param name="problem">What is wrong and how to fix it, naming the <c>Use…</c> call or option that does.</param>
    public void Report(string problem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(problem);
        _problems.Add(problem);
    }

    // Validates every Feature and returns them in start order: each after the Features it requires, otherwise in use order.
    internal static Feature[] Order(IReadOnlyList<Feature> features)
    {
        var check = new FeatureCheck(features);
        for (check._current = 0; check._current < features.Count; check._current++)
        {
            features[check._current].Validate(check);
        }

        if (check._problems.Count > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, check._problems));
        }

        var order = new List<Feature>(features.Count);
        var state = new byte[features.Count]; // 0 = not visited, 1 = visiting, 2 = placed
        for (var i = 0; i < features.Count; i++)
        {
            check.Place(i, state, order);
        }

        return [.. order];
    }

    private void Place(int index, byte[] state, List<Feature> order)
    {
        if (state[index] == 2)
        {
            return;
        }

        if (state[index] == 1)
        {
            throw new InvalidOperationException(
                $"{_features[index].UseCall} is part of a cycle of Features that require each other. A Feature can't start before itself: break the cycle.");
        }

        state[index] = 1;
        foreach (var required in _requires[index])
        {
            Place(required, state, order);
        }

        state[index] = 2;
        order.Add(_features[index]);
    }

    private int IndexOf<TFeature>()
        where TFeature : Feature
    {
        for (var i = 0; i < _features.Count; i++)
        {
            if (_features[i] is TFeature)
            {
                return i;
            }
        }

        return -1;
    }
}
