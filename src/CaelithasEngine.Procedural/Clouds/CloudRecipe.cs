using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Clouds;

/// <summary>A body's low cloud layer while there is no weather: how much of the sky it covers, the clouds' kind and where they sit.</summary>
/// <remarks>
/// <para>
/// Visual Output (ADR 0029): the renderer bakes its noise volumes on the GPU from <see cref="Seed"/> and marches the layer
/// between <see cref="Base"/> and <see cref="Top"/> (docs/design/clouds-and-weather-look.md). Once the Weather Map exists
/// it supplies coverage and type in place of <see cref="Coverage"/> and <see cref="Type"/>. Values outside their ranges
/// are clamped where they are read.
/// </para>
/// <para>
/// <see cref="FairWeather"/> is a summer morning's cumulus humilis and mediocris over mid-latitude land
/// (docs/research/nature-cumulus.md, "Reference Set").
/// </para>
/// </remarks>
/// <example>
/// <code>
/// atmosphere.Clouds = CloudRecipe.FairWeather with { Seed = recipe.Seed.Derive("clouds"), Coverage = 0.5 };
/// </code>
/// </example>
public readonly record struct CloudRecipe : IRecipe
{
    /// <summary>Creates the fair-weather Recipe; change it with <c>with</c>.</summary>
    public CloudRecipe()
    {
    }

    /// <summary>Scattered fair-weather cumulus on a summer morning.</summary>
    public static CloudRecipe FairWeather => new();

    /// <summary>The Seed of the noise the clouds are shaped from.</summary>
    public Seed Seed { get; init; }

    /// <summary>The share of the sky the layer covers seen from below, 0 (clear) to 1 (overcast).</summary>
    public double Coverage { get; init; } = 0.35;

    /// <summary>The clouds' kind, 0 (flat humilis) to 1 (towering congestus): how tall they grow within the layer.</summary>
    public double Type { get; init; } = 0.35;

    /// <summary>The layer's base above the ground, in metres: where the flat cloud bases sit.</summary>
    public double Base { get; init; } = 1_200;

    /// <summary>The layer's top above the ground, in metres: the tallest cloud's top.</summary>
    public double Top { get; init; } = 3_000;

    /// <summary>The extinction per metre at full density: 0.02 gives a fair-weather cumulus 500 m deep an optical thickness near 10, the top of its usual 5 to 10.</summary>
    public double Extinction { get; init; } = 0.02;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Coverage);
        writer.Write(Type);
        writer.Write(Base);
        writer.Write(Top);
        writer.Write(Extinction);
    }
}
