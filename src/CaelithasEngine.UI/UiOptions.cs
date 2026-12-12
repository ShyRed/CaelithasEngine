namespace CaelithasEngine.UI;

/// <summary>How the game sets up the UI kit in code.</summary>
public sealed record UiOptions
{
    /// <summary>
    /// The written permission from Ahwoo Limited that lets this game leave out the BRUTAL splash, such as
    /// <c>"Email from Ahwoo Limited, 2027-03-01, ref. 1234"</c>; null to show it. Default: null.
    /// </summary>
    /// <remarks>
    /// The BRUTAL License v1.0 (2.2) asks every game with graphics to show BRUTAL's logo before gameplay, unless Ahwoo
    /// Limited has given written permission not to (ADR 0001). The kit shows it on every launch. Set this only when
    /// you hold that permission; the log names it at start, so the reason travels with every build.
    /// </remarks>
    public string? BrutalSplashPermission { get; init; }

    /// <summary>The Skins the player can pick, by <see cref="Skin.Name"/>. The first is the default. Default: Dark, then Light.</summary>
    /// <remarks>The player's choice is saved by name in <see cref="UiSettings.Skin"/>; a saved name no longer listed falls back to the first.</remarks>
    public IReadOnlyList<Skin> Skins { get; init; } = [Skin.Dark, Skin.Light];
}
