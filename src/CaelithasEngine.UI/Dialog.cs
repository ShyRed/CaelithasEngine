namespace CaelithasEngine.UI;

/// <summary>A question over the current Screen with one or two answers, such as "Quit the game?". Create it once.</summary>
/// <remarks>
/// While a dialog is open, focus stays inside it and Back answers Cancel. A destructive dialog focuses Cancel first,
/// so a player who presses Confirm twice by accident loses nothing; others focus Confirm. When it closes, focus goes
/// back to the control that opened it.
/// </remarks>
/// <example>
/// <code>
/// static readonly Dialog Quit = new("Quit the game?", "Progress since the last save is lost.")
/// {
///     Confirm = "Quit",
///     IsDestructive = true,
/// };
///
/// if (ui.Button("Quit")) ui.Open(Quit);
/// if (ui.Dialog(Quit) == DialogAnswer.Confirmed) game.Quit();
/// </code>
/// </example>
/// <param name="title">The question.</param>
/// <param name="message">What happens if the player confirms; empty for none.</param>
public sealed class Dialog(string title, string message = "")
{
    /// <summary>The question.</summary>
    public string Title { get; } = title;

    /// <summary>What happens if the player confirms.</summary>
    public string Message { get; } = message;

    /// <summary>The Confirm button's label.</summary>
    public string Confirm { get; init; } = "OK";

    /// <summary>The Cancel button's label, or null for a dialog that only informs.</summary>
    public string? Cancel { get; init; } = "Cancel";

    /// <summary>Whether confirming loses something, such as progress or a save. Cancel then has focus first.</summary>
    public bool IsDestructive { get; init; }
}

/// <summary>What the player answered to a <see cref="Dialog"/>.</summary>
public enum DialogAnswer
{
    /// <summary>No answer this Frame: closed, or still open.</summary>
    None,

    /// <summary>The player chose Confirm.</summary>
    Confirmed,

    /// <summary>The player chose Cancel or pressed Back.</summary>
    Cancelled,
}

/// <summary>The kind of device the player used last. The kit hides the cursor unless it is the mouse.</summary>
public enum ActiveDevice
{
    /// <summary>The mouse moved more than a few pixels, clicked or scrolled.</summary>
    Mouse,

    /// <summary>A key was pressed.</summary>
    Keyboard,

    /// <summary>A pad button was pressed or a stick or trigger pushed past half way.</summary>
    Gamepad,
}
