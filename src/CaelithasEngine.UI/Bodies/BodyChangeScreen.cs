using System.Globalization;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.UI.Bodies;

// Every value of one planet, by pages. Nothing is made before the player says so.
internal sealed class BodyChangeScreen : IScreen
{
    // Each up to here can be reached with left and right, and told to somebody else.
    public const float MostSeed = 999;

    // As many as fit a window 720 px high with everything else on the Screen.
    private const int PageRows = 6;

    public const string StartPage = "Start";

    private const string Changed = ", changed";

    private readonly BodyScreen _planets;
    private readonly BodyChecks _checks = new();
    private readonly IReadOnlyList<BodyRow> _rows;
    private readonly OpenValue[] _values;
    private readonly string[] _texts;
    private readonly string[] _helps;
    private readonly string[] _pages;
    private readonly string[] _starts;
    // The planet the player came with, and the start it was made from; undoing leads back to it.
    private readonly BodyChoice _opened;
    private readonly int _openedStart;
    private string _title = "";
    private BodyChoice _from;
    private BodyRecipe _recipe;
    private BodyWords? _words;
    private int _page;
    private int _start;

    public BodyChangeScreen(BodyScreen planets, BodyChoice choice, int start)
    {
        (_planets, _rows, _opened, _openedStart, _from) = (planets, planets.Options.Rows, choice, start, choice);
        _values = new OpenValue[_rows.Count];
        _texts = new string[_rows.Count];
        _helps = new string[_rows.Count];
        _starts = new string[planets.Starts.Count];
        for (var i = 0; i < _starts.Length; i++)
        {
            _starts[i] = planets.Starts[i].Name;
        }

        var pages = new List<string> { StartPage };
        foreach (var row in _rows)
        {
            if (!pages.Contains(row.Page))
            {
                pages.Add(row.Page);
            }
        }

        _pages = [.. pages];
        StartFrom(choice, start);
    }

    // What is said about the planet as it is now; null until that is worked out.
    public BodyWords? Words => _checks.IsAtRest ? _words : null;

    public void Draw(Ui ui)
    {
        ui.Title(_title);
        ui.Tabs(ref _page, _pages);
        using (ui.Rows(_pages[_page], PageRows))
        {
            if (_page == 0)
            {
                DrawStart(ui);
            }
            else
            {
                DrawPage(ui, _pages[_page]);
            }
        }

        var words = _checks.For(_recipe, _planets.Options.Orbit);
        if (!ReferenceEquals(words, _words))
        {
            _words = words;
            for (var i = 0; i < _rows.Count; i++)
            {
                Say(i);
            }
        }

        ui.Text(words?.Both, lines: 2);
        if (ui.Button("Make this planet"))
        {
            _planets.Take(_recipe == _from.Recipe ? _from : _from with { Name = _from.Name.EndsWith(Changed, StringComparison.Ordinal) ? _from.Name : _from.Name + Changed, Recipe = _recipe, About = "" }, _start);
            ui.Back();
        }

        if (ui.Button("Back"))
        {
            ui.Back();
        }
    }

    private void DrawStart(Ui ui)
    {
        if (ui.Dropdown("Start from", ref _start, _starts))
        {
            StartFrom(_planets.Starts[_start], _start);
        }

        ui.Tooltip("Sets every value to those of another planet.");
        if (_recipe.Seed.Value <= MostSeed)
        {
            var seed = (float)_recipe.Seed.Value;
            if (ui.Slider("Seed", ref seed, 1, MostSeed, 1))
            {
                _recipe = _recipe with { Seed = Seed.From((ulong)seed) };
            }

            ui.Tooltip("Picks all that isn't set. The same Seed gives the same planet.");
        }
        else
        {
            // One from code: a slider can't show it.
            ui.Text("Its Seed is beyond the 999 there are here.");
        }

        if (ui.Button("Another Seed"))
        {
            _recipe = _recipe with { Seed = Seed.From(_planets.AnotherSeed()) };
        }

        if (ui.Button("Everything as it comes"))
        {
            var open = _recipe;
            foreach (var row in _rows)
            {
                open = row.Put(open, new OpenValue(row.Middle));
            }

            // Steep volcanoes and archipelagos only by their own rows until their look is approved.
            Load(open with { Landforms = open.Landforms with { SteepVolcanoes = 0, Archipelagos = 0, YoungRanges = 0 } });
        }

        ui.Tooltip("Light and Seed decide all. Adds volcanoes and old mountains.");
        if (ui.Button("Undo all changes"))
        {
            StartFrom(_opened, _openedStart);
        }
    }

    private void DrawPage(Ui ui, string page)
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (row.Page != page)
            {
                continue;
            }

            if (ui.Slider(row.Label, ref _values[i], row.Range, _texts[i]))
            {
                _recipe = row.Put(_recipe, _values[i]);
                Say(i);
            }

            ui.Tooltip(_helps[i]);
        }
    }

    private void StartFrom(BodyChoice choice, int start)
    {
        (_from, _start, _title) = (choice, start, $"Change {choice.Name}");
        Load(choice.Recipe);
    }

    private void Load(in BodyRecipe recipe)
    {
        _recipe = recipe;
        for (var i = 0; i < _rows.Count; i++)
        {
            _values[i] = new OpenValue(_rows[i].Middle) { Set = (float?)_rows[i].Get(recipe) };
            Say(i);
        }
    }

    // The texts of a row, after its value or what is known of the planet has changed.
    private void Say(int i)
    {
        var row = _rows[i];
        var own = _words is { } words ? row.Own(words.Report) : null;
        if (!_values[i].IsSet)
        {
            _values[i] = _values[i] with { Own = own is { } known ? (float)known : row.Middle };
        }

        var value = _values[i];
        _texts[i] = row.TextOf(value, own.HasValue);
        _helps[i] = value.IsSet ? $"{row.Help} Confirm lets go of it."
            : value.Last is { } last ? string.Create(CultureInfo.InvariantCulture, $"{row.Help} Confirm brings {row.Shown(Math.Clamp(last, row.Range.Min, row.Range.Max))} back.")
            : row.Help;
    }
}
