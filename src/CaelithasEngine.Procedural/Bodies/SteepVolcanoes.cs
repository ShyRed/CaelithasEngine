using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Surfaces;
using static CaelithasEngine.Procedural.Bodies.SphereWays;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Steep single volcanoes with a crater, 8 to 21 km from the middle to the foot: most behind the trenches where one plate
/// goes under another, a few on quiet land.</summary>
/// <remarks>
/// <para>
/// One is smaller than a cell of the coarse map. The map holds the mean of it over each cell, so that rain and rivers know of it, and
/// which one stands there (<see cref="Layer"/>); the ground adds what the mean leaves out.
/// </para>
/// <para>
/// Each comes from its own number, which alone says where it would stand and how large it is, and is left out where the ground doesn't
/// suit it. So a body with longer trenches has more, more of them move none that is there, and its number is enough to find it again.
/// Numbers are from docs/research/volcanoes-and-old-ranges.md.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class SteepVolcanoes
{
    /// <summary>The layer of which one stands in a cell, or reaches into it: 0 for none, else its number. Only a body that asks for them has
    /// it.</summary>
    public const string Layer = "steep";

    /// <summary>From foot to foot of a pinned one that doesn't say, as a chord.</summary>
    public const double UsualWidth = 30 * Km;

    // Of so many on a body like Earth some 80 find ground that suits them.
    private const int Tried = 24_000;

    // The first number of the pinned ones, past all others.
    private const int FirstPinned = (int)(Tried * Landforms.MostAmount) + 1;

    // From the middle to the foot.
    private const double LeastReach = 8 * Km;
    private const double MostReach = 21 * Km;

    // Metres of height for each kilometre of reach: 25 to 33 degrees near the top. Rubble lies no steeper than some 35, so a body of
    // stronger relief gets little more.
    private const double LeastRise = 170;
    private const double MostRise = 240;
    private const double Steepest = 1.35;

    // How far behind the trench: over the belt's lower side and the lowland just behind it.
    private const double LeastBehind = 150 * Km;
    private const double MostBehind = 380 * Km;

    // Of those that fall on quiet land so many stay, so that about one in seven stands there.
    private const double ShareElsewhere = 0.0022;

    // Metres over the sea a natural one's foot has at most. Among the highest peaks it would be one more, and all snow.
    private const double MostGround = 4_000;

    // Metres over the sea all ground around it has at least.
    private const double LeastGround = 20;

    private readonly LandformParameters _asked;
    private readonly double _scale;
    private readonly Seed _seed;

    /// <param name="asked">What the body asks for.</param>
    /// <param name="scale">What all heights are multiplied by afterwards.</param>
    /// <param name="seed">The body's.</param>
    public SteepVolcanoes(LandformParameters asked, double scale, Seed seed) =>
        (_asked, _scale, _seed) = (asked, scale, seed.Derive("steep-volcanoes"));

    /// <summary>Raises the ground by the mean of each over the cells it reaches.</summary>
    /// <param name="grid">The body's.</param>
    /// <param name="height">In metres before the scale.</param>
    /// <param name="uplift">The same for what isn't the land's own level.</param>
    /// <param name="sea">The sea's level.</param>
    /// <param name="behind">How far behind a trench each cell lies, as a chord, below 0 where it doesn't; null without plates.</param>
    /// <returns>Layer <see cref="Layer"/>.</returns>
    public int[] Raise(BodyGrid grid, float[] height, float[] uplift, double sea, float[]? behind)
    {
        var numbers = new int[grid.Count];
        var (own, cells, means) = (uplift.AsSpan().ToArray(), new List<int>(), new List<double>());

        // Pinned ones first: they go where they are put, and others keep away from them.
        for (var k = 0; k < _asked.Pins.Count; k++)
        {
            if (_asked.Pins[k].Kind == LandformKind.SteepVolcano && _scale > 0)
            {
                Add(FirstPinned + k, Pinned(_asked.Pins[k]), isPinned: true);
            }
        }

        // On the shape they would lie elsewhere than on the coarse map, as old ranges would.
        for (var number = 1; grid.Size >= 256 && number <= (int)(Tried * _asked.Steep); number++)
        {
            Add(number, Natural(number), isPinned: false);
        }

        return numbers;

        void Add(int number, in Cone cone, bool isPinned)
        {
            var home = grid.CellAt(cone.Place);
            if (!isPinned && !Suits(home, number))
            {
                return;
            }

            Reach(grid, home, cone, cells, means);
            foreach (var cell in cells)
            {
                // One stands there already, or a shore is near.
                if (numbers[cell] != 0 || (!isPinned && height[cell] < sea + LeastGround))
                {
                    return;
                }
            }

            for (var k = 0; k < cells.Count; k++)
            {
                numbers[cells[k]] = number;
                height[cells[k]] += (float)means[k];
                uplift[cells[k]] += (float)means[k];
            }
        }

        bool Suits(int home, int number)
        {
            var over = height[home] - sea;
            if (over < 4 * LeastGround || over > MostGround)
            {
                return false;
            }

            return (behind is not null && behind[home] >= LeastBehind && behind[home] <= MostBehind)
                || (own[home] < 500 && Own(number).At(6).ToUnitDouble() < ShareElsewhere);
        }
    }

    /// <summary>Whether <see cref="Raise"/> leaves out a pinned one, as it shares a cell with another before it.</summary>
    /// <param name="grid">The body's.</param>
    public bool LeavesOutPinned(BodyGrid grid)
    {
        // Two cells' diagonals and more, so that only those near another are looked at closely.
        var (near, taken) = (5.0 / grid.Size, new HashSet<int>());
        var pinned = _asked.Pins.Where(pin => pin.Kind == LandformKind.SteepVolcano && _scale > 0).Select(pin => Pinned(pin)).ToArray();
        var (cells, means) = (new List<int>(), new List<double>());
        foreach (var cone in pinned)
        {
            if (pinned.Count(other => Math.Sqrt(Square(other.Place - cone.Place)) < other.Reach + cone.Reach + near) > 1)
            {
                Reach(grid, grid.CellAt(cone.Place), cone, cells, means);
                if (cells.Exists(taken.Contains))
                {
                    return true;
                }

                taken.UnionWith(cells);
            }
        }

        return false;
    }

    /// <summary>One by its number in layer <see cref="Layer"/>.</summary>
    public Cone Of(int number) => number >= FirstPinned ? Pinned(_asked.Pins[number - FirstPinned]) : Natural(number);

    /// <summary>The cells one reaches and its mean height over each, before the scale.</summary>
    public static IEnumerable<(int Cell, double Mean)> Means(BodyGrid grid, Cone cone)
    {
        var (cells, means) = (new List<int>(), new List<double>());
        Reach(grid, grid.CellAt(cone.Place), cone, cells, means);
        return cells.Zip(means);
    }

    // The cells it reaches and its mean height over each.
    private static void Reach(BodyGrid grid, int home, in Cone cone, List<int> cells, List<double> means)
    {
        cells.Clear();
        means.Clear();
        cells.Add(home);
        means.Add(Mean(grid, home, cone));
        for (var k = 0; k < cells.Count; k++)
        {
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (grid.Neighbour(cells[k], slot) is >= 0 and var next && !cells.Contains(next) && Mean(grid, next, cone) is > 0 and var mean)
                {
                    cells.Add(next);
                    means.Add(mean);
                }
            }
        }
    }

    private static double Mean(BodyGrid grid, int cell, in Cone cone)
    {
        const int Parts = 24;
        var (face, x, y) = grid.Place(cell);
        var step = 1.0 / (grid.Size * Parts);
        var sum = 0.0;
        for (var k = 0; k < Parts * Parts; k++)
        {
            sum += cone.RiseAt(CubeSphere.Direction(face, ((x * Parts) + (k % Parts) + 0.5) * step, ((y * Parts) + (k / Parts) + 0.5) * step));
        }

        return sum / (Parts * Parts);
    }

    private Seed Own(int number) => _seed.At((ulong)number);

    private Cone Natural(int number)
    {
        var own = Own(number);
        var reach = LeastReach + ((MostReach - LeastReach) * own.At(2).ToUnitDouble());

        // Lengths shrink with a small body, and its heights with them, or it would be a needle.
        var rise = LeastRise + ((MostRise - LeastRise) * own.At(3).ToUnitDouble());
        var height = rise * (reach / Km) * Math.Min(1, _asked.Radius * Km / 1_000);
        height *= _scale > 0 ? Math.Min(_asked.Height, Steepest / _scale) : 0;
        return new Cone(Anywhere(own), reach, height, 2.3 + (0.8 * own.At(4).ToUnitDouble()), own.At(5).ToUnitDouble());
    }

    private Cone Pinned(in LandformPin pin)
    {
        var own = Seed.From(0).Derive(pin.Name);
        var reach = pin.Width / (2 * _asked.Radius) ?? (UsualWidth / 2);
        var height = (pin.Height ?? (0.2 * reach * _asked.Radius)) / _scale;
        return new Cone(PlaceAt(pin.LatitudeDegrees, pin.LongitudeDegrees), reach, height, 2.3 + (0.8 * own.At(4).ToUnitDouble()), own.At(5).ToUnitDouble());
    }

    /// <summary>One of them, without gullies and crater.</summary>
    /// <param name="Place">Its middle.</param>
    /// <param name="Reach">From there to its foot, as a chord.</param>
    /// <param name="Height">Over the ground it stands on, in metres before the scale.</param>
    /// <param name="Power">How hollow its flanks are.</param>
    /// <param name="Turn">0 to 1, for what else is its own.</param>
    internal readonly record struct Cone(double3 Place, double Reach, double Height, double Power, double Turn)
    {
        public double RiseAt(double3 place)
        {
            var rest = 1 - (Math.Sqrt(Square(place - Place)) / Reach);
            return rest <= 0 ? 0 : Height * rest * rest * DetMath.Pow(rest, Power - 2);
        }
    }
}
