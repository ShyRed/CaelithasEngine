using System.Collections.Immutable;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Structures;

/// <summary>A place where a building's walls have come down.</summary>
/// <param name="Wall">The wall whose middle of the fall it is, counted as in <see cref="StoneBuildingRecipe.Corners"/>.</param>
/// <param name="Along">The distance of that middle from the wall's first corner, in metres.</param>
/// <param name="Width">How far along the walls it reaches in all, in metres; it goes on round the corners.</param>
/// <param name="Left">How high the wall still stands in its middle, in metres; 0 for a gap to walk through.</param>
public readonly record struct StoneBreach(int Wall, float Along, float Width, float Left);

/// <summary>What time has done to a building: where its walls have come down, and what lies below.</summary>
/// <remarks>
/// The line up to which the walls still stand comes from here and the ground plan alone. The colliders and the stones that
/// are taken away both follow it, so it is Gameplay Output, and which stones a wall has never is.
/// </remarks>
/// <example>
/// <code>
/// // One corner has come down to 1 m; the tops have lost up to 1.4 m elsewhere.
/// var ruin = StoneBuildings.Watchtower(Seed.From(3)) with { Ruin = new StoneRuin([new StoneBreach(Wall: 2, Along: 0, Width: 19, Left: 1)]) { Wear = 1.4f } };
/// </code>
/// </example>
/// <param name="Breaches">The places where walls have come down; none for walls that are only worn at the top.</param>
public readonly record struct StoneRuin(ImmutableArray<StoneBreach> Breaches) : IRecipe
{
    /// <summary>How much the tops have lost everywhere, in metres at the most, 0 to 3; it differs from place to place.</summary>
    public float Wear { get; init; } = 0.8f;

    /// <summary>The share of what fell that still lies there, 0 to 1. Most ruins were robbed of their stone. None lies in the way through a doorway that still stands.</summary>
    public float Rubble { get; init; } = 0.15f;

    /// <summary>The share of the joints the rain has washed out, 0 to 1.</summary>
    public float Washed { get; init; } = 0.3f;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        var breaches = Breaches.IsDefault ? [] : Breaches;
        writer.Write(breaches.Length);
        foreach (var breach in breaches)
        {
            writer.Write(breach.Wall);
            writer.Write(breach.Along);
            writer.Write(breach.Width);
            writer.Write(breach.Left);
        }

        writer.Write(Wear);
        writer.Write(Rubble);
        writer.Write(Washed);
    }
}
