namespace CaelithasEngine.UI;

/// <summary>
/// A screen of a game's UI: a main menu, a settings page, a dialog that fills the view. A screen draws through the UI kit
/// only, so it gets pad focus, Glyphs and the Skin for free; analyzer <c>CE0008</c> reports raw <c>ImGui.*</c> calls in
/// any type that implements this interface, directly or through a base type. Rule page: <c>docs/analyzers/CE0008.md</c>.
/// </summary>
/// <remarks>
/// The UI kit adds the drawing member. Helpers that a screen calls are not screens: give them the kit's types, or make
/// them part of the kit.
/// </remarks>
#pragma warning disable CA1040 // The kit adds the drawing member; until then the interface only marks screens.
public interface IScreen
#pragma warning restore CA1040
{
}
