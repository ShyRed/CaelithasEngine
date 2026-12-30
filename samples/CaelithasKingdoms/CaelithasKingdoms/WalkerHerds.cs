using CaelithasEngine.Gameplay.Movement;

namespace CaelithasKingdoms;

/// <summary>The sample's herds as data: hinds that graze, and stone walkers that keep each other company.</summary>
/// <remarks>Hinds after what is published of red deer (docs/design/herds.md): they go by the nearest two, and about one in seven has her head up.
/// Times and distances nobody published are set by eye.</remarks>
public static class WalkerHerds
{
    /// <summary>What a hind does with her head down, at a tuft or a step on to the next.</summary>
    public const string Graze = "graze";

    /// <summary>A step or two to the next tuft, head down.</summary>
    public const string StepOn = "step on";

    /// <summary>Head up, looking about.</summary>
    public const string LookUp = "look up";

    /// <summary>Hinds on a meadow. When one walks on to better grass, those beside her soon do too.</summary>
    public static HerdPlan Hinds { get; } = new()
    {
        Near = 3.2,
        Far = 10,
        Habits =
        [
            new Habit(Graze) { Seconds = (4, 11), Weight = 1 },
            new Habit(StepOn) { Seconds = (4, 8), Weight = 0.9, Pace = 0.3, Metres = (0.7, 1.8) },
            new Habit(LookUp) { Seconds = (4, 10), Weight = 0.13, Catching = 0.5 },
            new Habit("walk on") { Seconds = (10, 25), Weight = 0.02, Catching = 12, Pace = 0.75, Metres = (5, 11) },
        ],
    };

    /// <summary>Stone walkers that keep together: they stand face to face for a long while, then plod on side by side.</summary>
    public static HerdPlan Company { get; } = new()
    {
        Near = 3,
        Far = 14,
        Habits =
        [
            new Habit("stand") { Seconds = (8, 20), Facing = Facing.Neighbour },
            new Habit("plod on") { Seconds = (20, 60), Weight = 0.5, Catching = 4, Pace = 1, Metres = (8, 20) },
        ],
    };
}
