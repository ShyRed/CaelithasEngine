namespace CaelithasEngine.UI;

/// <summary>
/// The kit's Credits Screen: BRUTAL's notice, then every entry of the <see cref="Credits"/> in a list; Confirm on an
/// entry shows its licence, copyright and licence texts on a Screen of their own, and Back, or its Back button, returns.
/// </summary>
/// <remarks>Its headings are English. A game with its own Credits Screen can show this one from it, or draw <see cref="Credits"/> itself.</remarks>
/// <example>
/// <code>
/// if (ui.Button("Credits")) ui.Show(new CreditsScreen(Credits.Load()));
/// </code>
/// </example>
public sealed class CreditsScreen : IScreen
{
    private readonly Credits _credits;
    private int _selected = -1;

    /// <summary>A Screen listing <paramref name="credits"/>.</summary>
    public CreditsScreen(Credits credits)
    {
        ArgumentNullException.ThrowIfNull(credits);
        _credits = credits;
    }

    /// <inheritdoc/>
    public void Draw(Ui ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ui.Title("Credits");
        if (_credits.Notice.Length > 0)
        {
            ui.Text(_credits.Notice);
        }

        if (ui.List("Credits##entries", ref _selected, _credits.Titles, rows: 7))
        {
            ui.Show(new EntryScreen(_credits.Entries[_selected]));

            // Nothing stays selected, so Confirm on the same entry opens it again after Back.
            _selected = -1;
        }

        // Back on a pad or Escape does the same; this is the way back with the mouse alone.
        if (ui.Button("Back"))
        {
            ui.Back();
        }
    }

    // One entry: what it is, its licence and copyright, and its licence texts to scroll through.
    private sealed class EntryScreen : IScreen
    {
        private readonly CreditsEntry _entry;
        private readonly string _licence;
        private readonly string _text;

        public EntryScreen(CreditsEntry entry)
        {
            _entry = entry;
            _licence = entry.Licence.Length > 0 ? $"Licence: {entry.Licence}" : string.Empty;

            // ImGui draws neither tabs nor form feeds as space.
            _text = entry.ReadTexts().Replace("\t", "    ", StringComparison.Ordinal).Replace('\f', ' ');
        }

        public void Draw(Ui ui)
        {
            ui.Title(_entry.Title);
            if (_licence.Length > 0)
            {
                ui.Text(_licence);
            }

            if (_entry.Copyright.Length > 0)
            {
                ui.Text(_entry.Copyright);
            }

            if (_entry.Source.Length > 0)
            {
                ui.Text(_entry.Source);
            }

            ui.LongText("Licence texts##text", _text);
            if (ui.Button("Back"))
            {
                ui.Back();
            }
        }
    }
}
