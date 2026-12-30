using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How full a body's lakes are: every hollow to its sill unless asked for something else. With <see cref="Natural"/> its Climate decides:
/// where more water comes than the air takes a lake runs over, and elsewhere it shrinks until both are equal, down to a salt flat.</summary>
/// <example>
/// <code>
/// var earth = Lakes.Natural;                                    // as rain and warmth have it
/// var brimming = new Lakes { HaveWater = true };                // every hollow full to its sill, also in a desert
/// var saltPans = Lakes.Natural with { Evaporation = 3, WetTimes = 10 };  // small salt lakes in wide white beds
/// </code>
/// </example>
public readonly record struct Lakes : IRecipe
{
    /// <summary>Creates the default, all hollows full; change it with <c>with</c>.</summary>
    public Lakes()
    {
    }

    /// <summary>What the body's rain and warmth give, with water and shores. Without rain there is no lake.</summary>
    public static Lakes Natural { get; } = new() { Evaporation = 1, HaveWater = true };

    /// <summary>Whether they have water and shores in the ground, as rivers have beds. Without, the default, their hollows are dry ground like any
    /// other, and rivers end on it.</summary>
    public bool HaveWater { get; init; }

    /// <summary>Times what open water loses to the air, 0 to 100: 0 for no balance at all, so that every hollow is full, also where no rain falls;
    /// 100 for hardly any water left. At 1 it is too little for a hot desert's lake (Lake Eyre) and too much for a very salty one (the Dead
    /// Sea).</summary>
    public double Evaporation { get; init; }

    /// <summary>How many times as much water as today once stood in basins that don't run over, 1 to 100: so far their flat, salty bed reaches. 1 for no
    /// bed beside the water.</summary>
    public double WetTimes { get; init; } = 3;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Evaporation);
        writer.Write(WetTimes);
        writer.Write(HaveWater);
    }

    internal Lakes Nearest(string name) => this with
    {
        Evaporation = BodyRecipe.Within(name, nameof(Evaporation), Evaporation, 0, 100),
        WetTimes = BodyRecipe.Within(name, nameof(WetTimes), WetTimes, 1, 100),
    };
}
