namespace CaelithasEngine.UI;

/// <summary>A page of a game's own UI, such as the main menu or Settings. Show it with <see cref="Ui.Show"/>.</summary>
/// <remarks>
/// A Screen draws through the UI kit only, so it gets pad focus, Glyphs and the Skin for free; analyzer <c>CE0008</c>
/// reports raw <c>ImGui.*</c> calls in any type that implements this interface, directly or through a base type.
/// Rule page: <c>docs/analyzers/CE0008.md</c>. Helpers that a Screen calls are not Screens: give them the kit's types.
/// </remarks>
public interface IScreen
{
    /// <summary>Draws this Screen's controls for the current Frame, top to bottom, and reacts to what they report.</summary>
    /// <remarks>Runs on the main thread inside the UI pass, every Frame the Screen is on top. Must allocate nothing.</remarks>
    void Draw(Ui ui);
}
