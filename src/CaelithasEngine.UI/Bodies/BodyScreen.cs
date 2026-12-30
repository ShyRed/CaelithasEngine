using System.Globalization;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.UI.Bodies;

/// <summary>What a <see cref="BodyScreen"/> offers.</summary>
public sealed record BodyScreenOptions
{
    /// <summary>The game's own planets, first in the list.</summary>
    public IReadOnlyList<BodyChoice> Examples { get; init; } = [];

    /// <summary>What follows them, and what a planet can be started from.</summary>
    public IReadOnlyList<BodyChoice> StartingPoints { get; init; } = BodyChoice.StartingPoints;

    /// <summary>The values a player can change; fewer than <see cref="BodyRow.All"/> for a simpler Screen.</summary>
    public IReadOnlyList<BodyRow> Rows { get; init; } = BodyRow.All;

    /// <summary>The light, days and seasons where the planets will be, for what the Screen says about them. Null for Earth's.</summary>
    public BodyOrbit? Orbit { get; init; }
}

/// <summary>Lets a player or a developer pick a planet, change it, have it made and go there, while the game runs on.</summary>
/// <remarks>
/// Two Screens: a list to pick from, and one with every value of the planet picked. Picking one starts making it. Each value says
/// whether it is set or as the planet would have it, and what is unusual about the whole is said in words; nothing is refused.
/// Its text is English. Keep one Screen for as long as the game runs, as it remembers what the player made.
/// </remarks>
/// <example>
/// <code>
/// // Only making planets, all in one place:
/// var planets = new BodyScreen(game.Bodies, place);
/// if (ui.Button("Planets")) { ui.Show(planets); }
/// </code>
/// </example>
public sealed class BodyScreen : IScreen
{
    // As many as fit a window 720 px high with everything else on the Screen.
    private const int ListRows = 5;

    private readonly IBodyTrips _trips;
    private readonly BodyScreenOptions _options;
    private readonly BodyChecks _checks = new();
    private readonly Random _random;
    private readonly List<BodyChoice> _choices;
    private readonly List<string> _names = [];
    private readonly List<BodyTrip> _seen = [];
    private readonly BodyChoice[] _starts;

    // Whether the first of the list is what the player made last, and which start that came from.
    private bool _hasOwn;
    private int _ownStart;

    private int _selected;
    private (BodyChoice? Choice, BodyTrip Trip, string? About) _said;
    private string _state = "";

    /// <summary>A Screen for a game that takes the player to its planets.</summary>
    /// <param name="trips">Makes the planets and takes the player there.</param>
    /// <param name="options">What it offers; null for the engine's starting points and every value.</param>
    public BodyScreen(IBodyTrips trips, BodyScreenOptions? options = null)
        : this(trips, options, Random.Shared)
    {
    }

    /// <summary>A Screen that makes one planet at a time in one place, each in place of the last.</summary>
    /// <param name="bodies">The game's bodies, <c>game.Bodies</c>.</param>
    /// <param name="place">Where the planet is; null for one that is only made, and not drawn.</param>
    /// <param name="options">What it offers; null for the engine's starting points and every value.</param>
    public BodyScreen(BodyList bodies, BodyPlace? place, BodyScreenOptions? options = null)
        : this(
            new ListedBody(bodies ?? throw new ArgumentNullException(nameof(bodies)), place),
            (options ?? new BodyScreenOptions()) is { Orbit: null } open ? open with { Orbit = place?.Seasons } : options,
            Random.Shared)
    {
    }

    internal BodyScreen(IBodyTrips trips, BodyScreenOptions? options, Random random)
    {
        ArgumentNullException.ThrowIfNull(trips);
        (_trips, _options, _random) = (trips, options ?? new BodyScreenOptions(), random);
        _starts = [.. _options.Examples, .. _options.StartingPoints];
        if (_starts.Length == 0)
        {
            throw new ArgumentException("A BodyScreen needs a planet to start from: give it an example or keep the starting points.", nameof(options));
        }

        foreach (var row in _options.Rows)
        {
            if (row.Page == BodyChangeScreen.StartPage)
            {
                throw new ArgumentException($"The row '{row.Label}' can't be on the page '{row.Page}', which is the Screen's own: name another.", nameof(options));
            }
        }

        _choices = [.. _starts];
        foreach (var choice in _choices)
        {
            _names.Add(choice.Name);
            _seen.Add(default);
        }
    }

    /// <summary>The planet picked now.</summary>
    public BodyChoice Selected => _choices[_selected];

    /// <inheritdoc/>
    public void Draw(Ui ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ui.Title("Planets");
        using (ui.Rows("planets", ListRows))
        {
            for (var i = 0; i < _choices.Count; i++)
            {
                NoteTrip(i);
                if (ui.Item(i, _names[i], i == _selected))
                {
                    _selected = i;
                    _trips.Ask(Selected);
                }
            }
        }

        var trip = _trips.TripTo(Selected);
        ui.Text(StateOf(trip, Selected.About.Length > 0 ? Selected.About : _checks.For(Selected.Recipe, _options.Orbit)?.Kind), lines: 2);
        if (_trips.CanTravel && trip.State != BodyTripState.Here && ui.Button(trip.State == BodyTripState.Leaving ? "Stay here###go" : "Go there###go"))
        {
            if (trip.State == BodyTripState.Leaving)
            {
                _trips.Stay();
            }
            else
            {
                _trips.Go(Selected);
            }
        }

        if (ui.Button("Change this planet"))
        {
            if (trip.State == BodyTripState.Leaving)
            {
                // Or the player would be taken away in the middle of it, and what they changed lost.
                _trips.Stay();
            }

            ui.Show(new BodyChangeScreen(this, Selected, _hasOwn ? _selected == 0 ? _ownStart : _selected - 1 : _selected));
        }

        if (ui.Button("Random planet"))
        {
            Take(RandomChoice(), IndexOf(BodyRecipe.Temperate));
        }

        if (_trips.IsAway && ui.Button("Go home"))
        {
            _trips.GoHome();
        }

        if (ui.Button("Back"))
        {
            ui.Back();
        }
    }

    internal BodyScreenOptions Options => _options;

    // Whether nothing more will be said about the planet picked: for tests, which wait for it.
    internal bool IsAtRest => _checks.IsAtRest;

    internal IReadOnlyList<BodyChoice> Starts => _starts;

    internal ulong AnotherSeed() => (ulong)_random.Next(1, (int)BodyChangeScreen.MostSeed + 1);

    // What the player made: the first of the list from now on, picked and asked for.
    // One that is in the list already, unchanged, is only picked.
    internal void Take(BodyChoice choice, int start)
    {
        if (_choices.IndexOf(choice) is var there and >= 0)
        {
            _selected = there;
            _trips.Ask(choice);
            return;
        }

        if (!_hasOwn)
        {
            _hasOwn = true;
            _choices.Insert(0, choice);
            _names.Insert(0, choice.Name);
            _seen.Insert(0, default);
        }

        (_choices[0], _names[0], _seen[0]) = (choice, choice.Name, default);
        (_ownStart, _selected) = (start, 0);
        _trips.Ask(choice);
    }

    // Mild enough to walk on, and different each time: a Seed alone gives much the same warmth and sea in one place. With as many
    // volcanoes, old ranges and young mountains as it would have.
    private BodyChoice RandomChoice()
    {
        var seed = AnotherSeed();
        return new BodyChoice(string.Create(CultureInfo.InvariantCulture, $"Random planet {seed}"), BodyRecipe.Temperate with
        {
            Seed = Seed.From(seed),
            OceanShare = _random.Next(4, 19) * 5 / 100.0,
            MeanTemperature = Math.Round(273.15 + (_random.Next(-1, 8) * 5), 2),
            Relief = _random.Next(6, 21) / 10.0,
            // Steep volcanoes only by their own row until their look is approved.
            Landforms = Landforms.Natural with { SteepVolcanoes = 0 },
        });
    }

    private int IndexOf(BodyRecipe start)
    {
        for (var i = _starts.Length - 1; i > 0; i--)
        {
            if (_starts[i].Recipe with { Seed = start.Seed } == start)
            {
                return i;
            }
        }

        return 0;
    }

    // Says beside a planet's name when it is there. Its text is made again only when that changes.
    private void NoteTrip(int i)
    {
        var trip = _trips.TripTo(_choices[i]);
        if (trip.State == _seen[i].State)
        {
            return;
        }

        _seen[i] = trip;
        _names[i] = trip.State switch
        {
            BodyTripState.Ready => $"{_choices[i].Name} (ready)",
            BodyTripState.Here => $"{_choices[i].Name} (you are here)",
            _ => _choices[i].Name,
        };
    }

    // What it is, and how far.
    private string StateOf(in BodyTrip trip, string? about)
    {
        if (_said != (Selected, trip, about))
        {
            _said = (Selected, trip, about);
            var state = trip.State switch
            {
                BodyTripState.Making when trip.Steps == 0 => "Being made.",
                BodyTripState.Making => string.Create(CultureInfo.InvariantCulture, $"Being made: step {Math.Min(trip.StepsDone + 1, trip.Steps)} of {trip.Steps}."),
                BodyTripState.Ready => "Ready.",
                BodyTripState.Leaving => $"You leave for {Selected.Name} as soon as it is ready.",
                BodyTripState.Here => "You are here.",
                BodyTripState.Failed => $"{Selected.Name} could not be made. The log says why.",
                _ => "Not made yet.",
            };
            _state = $"{about}\n{state}";
        }

        return _state;
    }
}
