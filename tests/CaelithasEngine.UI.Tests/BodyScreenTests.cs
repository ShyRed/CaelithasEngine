using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.UI.Bodies;
using CaelithasEngine.Universe.Systems;
using Device = CaelithasEngine.UI.Tests.UiKitTests.Device;

namespace CaelithasEngine.UI.Tests;

// The planet Screens on the headless kit, in the smallest window they are laid out for. The game behind them is a fake that
// makes nothing and only remembers what it was asked for.
public sealed class BodyScreenTests : IDisposable
{
    private static readonly BodyChoice Islands = new("Islands", BodyRecipe.Temperate with { Seed = 11, OceanShare = 0.88 });
    private static readonly BodyChoice Desert = new("High Desert", BodyRecipe.Desert with { Seed = 5, Relief = 1.8 }) { About = "Hot and dry.", Tag = "mountains" };

    private readonly UiTestHost _host = new(new int2(1280, 720));
    private readonly Trips _trips = new();

    public void Dispose() => _host.Dispose();

    // The whole way by one device: pick, go, call it off, change a value, and have that made. The planet asked for in the end is
    // the one a developer would write in code.
    [Theory]
    [InlineData(Device.Gamepad)]
    [InlineData(Device.Keyboard)]
    [InlineData(Device.Mouse)]
    public void A_planet_is_picked_changed_and_gone_to(Device device)
    {
        var planets = Show();
        Activate("High Desert");
        Assert.Equal((Desert, new BodyTrip(BodyTripState.Making, 7, 12)), (_trips.Asked, _trips.TripTo(Desert)));
        Activate("Go there");
        Assert.Equal(BodyTripState.Leaving, _trips.TripTo(Desert).State);
        Activate("Stay here");
        Assert.Equal(BodyTripState.Making, _trips.TripTo(Desert).State);

        Activate("Change this planet");
        Activate("Ground");
        Side("Heights");
        Activate("Make this planet");

        Assert.Same(planets, _host.Ui.Current);
        Assert.Equal(new BodyChoice("High Desert, changed", Desert.Recipe with { Relief = device == Device.Mouse ? 3 : 1.9 }) { Tag = "mountains" }, _trips.Asked);
        Assert.Equal(_trips.Asked, planets.Selected);

        // Away, there is a way home here too; and on the planet's name it says so.
        _trips.IsAway = true;
        _host.RunFrames(2);
        Activate("Go home");
        Assert.False(_trips.IsAway);
        Assert.Empty(_host.Recorder.Problems);

        void Activate(string text)
        {
            var control = Find(text);
            if (device == Device.Mouse)
            {
                _host.Click((control.Min + control.Max) / 2f);
                return;
            }

            Focus(control);
            Tap(PadButton.South, Key.Enter);
        }

        void Side(string text)
        {
            var control = Find(text);
            if (device == Device.Mouse)
            {
                _host.Click(new float2(control.Max.X - 20, (control.Min.Y + control.Max.Y) / 2f));
                return;
            }

            Focus(control);
            Tap(PadButton.DPadRight, Key.Right);
        }

        // Down from wherever the focus is, round the Screen if need be, and along the pages once there: as a player goes.
        void Focus(UiControl control)
        {
            for (var step = 0; step < 60 && _host.Ui.FocusedControl != control.Id; step++)
            {
                var isAtTabs = _host.Ui.Controls.ToArray().Any(tab => tab.Kind == ControlKind.Tab && tab.Id == _host.Ui.FocusedControl);
                if (isAtTabs && control.Kind == ControlKind.Tab)
                {
                    Tap(PadButton.DPadRight, Key.Right);
                }
                else
                {
                    Tap(PadButton.DPadDown, Key.Down);
                }
            }

            Assert.Equal(control.Id, _host.Ui.FocusedControl);
        }

        void Tap(PadButton button, Key key)
        {
            if (device == Device.Gamepad)
            {
                _host.Tap(button);
            }
            else
            {
                _host.Tap(key);
            }

            _host.RunFrame();
        }
    }

    // Later slices add rows: on a page of their own or on one there is. Nothing outside the area moves, and all of it is on the
    // smallest window, with a pad's larger text too.
    [Fact]
    public void A_row_more_moves_nothing_and_everything_is_on_the_screen()
    {
        _host.Tap(PadButton.DPadDown);
        var before = Ends(BodyRow.All);
        var volcanoes = new BodyRow("Landforms", "Volcanoes", new SliderRange(0, 3, 0.1f), _ => null, (recipe, _) => recipe);
        var after = Ends([.. BodyRow.All, volcanoes with { Page = "Ground", Label = "Craters" }, volcanoes]);

        Assert.Equal(before, after);
        Assert.All(after, end => Assert.InRange(end, 0, 720));

        float[] Ends(IReadOnlyList<BodyRow> rows)
        {
            _trips.IsAway = true;
            var planets = Show(new BodyScreenOptions { Examples = [Islands, Desert], Rows = rows });
            var ends = new List<float> { Find("Back").Max.Y };
            _host.Ui.Show(new BodyChangeScreen(planets, Islands, 0));
            _host.RunFrames(2);
            foreach (var page in rows.Select(row => row.Page).Distinct())
            {
                _host.Tap(PadButton.RightShoulder);
                ends.AddRange([Find("Make this planet").Min.Y, Find("Back").Max.Y]);

                // The help of each row, at its longest: with a value to bring back.
                for (var row = 0; row < rows.Count(row => row.Page == page); row++)
                {
                    _host.Tap(PadButton.DPadDown);
                    _host.Tap(PadButton.DPadRight);
                    _host.Tap(PadButton.South);
                    Assert.True(_host.Ui.DetailsTop >= Find("Back").Max.Y, $"The help of {_host.Ui.FocusedText} covers Back.");
                }

                _host.Ui.FocusForTest(_host.Control(ControlKind.Tab).Id);
                _host.RunFrames(2);
            }

            return [.. ends.Distinct()];
        }
    }

    // Every row puts its value into the Recipe, within the range the engine takes, to the bit as written in code; and lets go of it.
    [Fact]
    public void Every_row_sets_its_value_and_lets_go_of_it()
    {
        var plain = new BodyRecipe { Seed = 3 };
        foreach (var row in BodyRow.All)
        {
            foreach (var value in (float[])[row.Range.Min, row.Range.Min + (3 * row.Range.Step), row.Range.Max])
            {
                var open = new OpenValue(0);
                var recipe = row.Put(plain, open.SetTo(value));
                Assert.Equal(value, row.Get(recipe) ?? row.Own(plain.Check()) ?? double.NaN, 1e-4);
                Assert.True(recipe.Check().Checks[(int)BodyConstraint.InRange].Outcome == CheckOutcome.Held, $"{row.Label} at {value} is out of range.");
                Assert.Equal(plain, row.Put(recipe, open));
            }
        }

        var heights = Assert.Single(BodyRow.All, row => row.Label == "Heights");
        Assert.Equal(Desert.Recipe, heights.Put(Desert.Recipe with { Relief = 1 }, new OpenValue(1) { Set = 0.1f * 18 }));
    }

    // What is unusual is said, and why; a planet as it comes has nothing.
    [Theory]
    [InlineData(288.0, 0.7, 1.0, null, 1.0, "Mild, 15 °C on average, 70 % sea.", "Nothing unusual.")]
    [InlineData(330.0, 0.0, 1.0, null, 1.0, "Dry, 57 °C on average, no sea.", "Unusual, but made so: warmer than its star's light would make it.")]
    [InlineData(213.0, 0.7, 1.0, null, 0.0, "Frozen", "Unusual, but made so: colder than its star's light would make it. 1 more.")]
    [InlineData(null, 0.0, 0.0, 1.0, 1.0, "Bare rock without air", "rain without air")]
    public void What_is_unusual_is_said_in_words(double? mean, double sea, double pressure, double? rain, double relief, string kind, string unusual)
    {
        var words = BodyWords.Of(new BodyRecipe { Seed = 1, MeanTemperature = mean, OceanShare = sea, Pressure = pressure, Rainfall = rain, Relief = relief });

        Assert.StartsWith(kind, words.Kind, StringComparison.Ordinal);
        Assert.Contains(unusual, words.Unusual, StringComparison.Ordinal);
    }

    // A menu Frame allocates nothing, also while a planet is made.
    [Fact]
    public void Both_Screens_allocate_nothing_at_rest()
    {
        var planets = Show();
        _trips.Ask(Islands);
        Settle(() => planets.Selected == Islands);
        Allocations.AssertNone(_host.RunFrame);
        var change = new BodyChangeScreen(planets, Islands, 0);
        _host.Ui.Show(change);
        _host.Tap(PadButton.RightShoulder);
        Settle(() => change.Words is not null);
        Allocations.AssertNone(_host.RunFrame);

        void Settle(Func<bool> isThere)
        {
            Eventually.Until(
                () =>
                {
                    _host.RunFrame();
                    return isThere() && planets.IsAtRest;
                },
                "the words about a planet");
            _host.RunFrames(3);
        }
    }

    private BodyScreen Show(BodyScreenOptions? options = null)
    {
        var planets = new BodyScreen(_trips, options ?? new BodyScreenOptions { Examples = [Islands, Desert] }, new Random(1));
        _host.Ui.Show(planets);
        _host.RunFrames(2);
        return planets;
    }

    private UiControl Find(string text) =>
        Assert.Single(_host.Ui.Controls.ToArray(), control => control.TextHash == string.GetHashCode(text.AsSpan()));

    // Makes a planet for ever, and goes when told.
    private sealed class Trips : IBodyTrips
    {
        private BodyChoice? _going;

        public BodyChoice? Asked { get; private set; }

        public bool CanTravel => true;

        public bool IsAway { get; set; }

        public void Ask(BodyChoice choice) => Asked = choice;

        public BodyTrip TripTo(BodyChoice choice) =>
            choice == _going ? new BodyTrip(BodyTripState.Leaving) : choice == Asked ? new BodyTrip(BodyTripState.Making, 7, 12) : default;

        public void Go(BodyChoice choice) => (Asked, _going) = (choice, choice);

        public void Stay() => _going = null;

        public void GoHome() => IsAway = false;
    }
}
