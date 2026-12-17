using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Leaves;

namespace CaelithasEngine.Procedural.Tests.Leaves;

public sealed class LeafGeneratorTests
{
    private static readonly GenContext Context = new(new GenScratch(0));

    public static TheoryData<string> Species => new(["broadleaf", "birch", "lobed", "needle"]);

    // Each leaf's outline is one closed loop that never crosses itself, and it stays inside its cell's gutter, so mips
    // never mix cells, for twelve leaves of each species in 2 × 2 atlases.
    [Theory]
    [MemberData(nameof(Species))]
    public void Species_AnySeed_ContourIsClosedSimpleAndInsideItsCell(string species)
    {
        for (var seed = 0UL; seed < 3; seed++)
        {
            var atlas = new LeafGenerator().Generate(Recipe(species, seed) with { Size = 32, Cells = 2 }, Context);
            for (var cell = 0; cell < 4; cell++)
            {
                var contour = atlas.Leaves[cell].Contour;
                Assert.True(contour.Length > 8, $"{species} Seed {seed} cell {cell}: {contour.Length} points");
                Assert.Equal(contour[0], contour[^1]);
                Assert.True(Area(contour) > 0.01, $"{species} Seed {seed} cell {cell}: the outline encloses {Area(contour)} of its cell");

                var (left, top) = (0.5 * (cell % 2), 0.5 * (cell / 2));
                var gutter = 0.5 / 64;
                foreach (var p in contour)
                {
                    Assert.InRange(p.X, left + (0.5 * gutter), left + 0.5 - (0.5 * gutter));
                    Assert.InRange(p.Y, top + (0.5 * gutter), top + 0.5 - (0.5 * gutter));
                }

                Assert.False(new Loop(contour).CrossesItself(), $"{species} Seed {seed} cell {cell}: the outline crosses itself");
            }
        }
    }

    // The veins are one tree from the petiole's base, every vein inside the leaf, and they reach the margin: no point of
    // the margin is further from a vein than a fifth of the blade's half-width (or, for a needle, its whole width), and
    // craspedodromous secondaries end on it.
    [Theory]
    [MemberData(nameof(Species))]
    public void Species_AnySeed_VeinTreeIsConnectedAndReachesTheMargin(string species)
    {
        for (var seed = 0UL; seed < 4; seed++)
        {
            var recipe = Recipe(species, seed) with { Size = 16 };
            var leaf = new LeafGenerator().Generate(recipe, Context).Leaves[0];
            var veins = leaf.Veins;
            var loop = new Loop(leaf.Contour);
            Assert.Equal(-1, veins.Parent[0]);
            for (var i = 1; i < veins.Points.Length; i++)
            {
                Assert.InRange(veins.Parent[i], 0, i - 1);
                Assert.True(loop.Inside(veins.Points[i], veins.Radius[i] + 1e-4), $"{species} Seed {seed}: vein point {i} at {veins.Points[i]} is outside the leaf: order {veins.Order[i]}, radius {veins.Radius[i]:E2}, {loop.Distance(veins.Points[i]):E2} from the margin, children {Array.IndexOf(veins.Parent, i)}");
            }

            for (var j = 0; j < veins.Joins.Length; j++)
            {
                Assert.InRange(veins.Joins[j], 0, veins.Points.Length - 1);
            }

            // In atlas units: the blade's half-width is its width over 2, scaled.
            var halfWidth = 0.5 * leaf.Width / leaf.MetresPerUnit;
            var reach = species == "needle" ? 2 * halfWidth : 0.2 * halfWidth;
            for (var k = 0; k < leaf.Contour.Length; k += 4)
            {
                var p = leaf.Contour[k];
                var nearest = double.MaxValue;
                foreach (var v in veins.Points)
                {
                    nearest = Math.Min(nearest, Distance(p, v));
                }

                // The petiole's sides and the tip are vein-free only by a hair.
                Assert.True(nearest <= reach, $"{species} Seed {seed}: margin point {p} is {nearest / halfWidth:F2} half-widths from a vein");
            }

            if (recipe.Secondaries == SecondaryVeins.Craspedodromous && recipe.SecondaryPairs.Max > 0)
            {
                for (var i = 1; i < veins.Points.Length; i++)
                {
                    var isEnd = veins.Order[i] == 2 && Array.IndexOf(veins.Parent, i) < 0;
                    if (isEnd)
                    {
                        Assert.True(loop.Distance(veins.Points[i]) < 0.1 * halfWidth, $"{species} Seed {seed}: secondary end {i} stops short of the margin");
                    }
                }
            }
        }
    }

    // What Preview measures for each species, over sixteen leaves, falls within the species' reference statistics: the
    // aspect, vein pairs and teeth drawn. (The length is drawn from the target's range, so it is not checked.)
    [Theory]
    [MemberData(nameof(Species))]
    public void Species_AnySeed_StatisticsMeetTheirTargets(string species)
    {
        for (var seed = 0UL; seed < 4; seed++)
        {
            var recipe = Recipe(species, seed) with { Size = 32, Cells = 2 };
            var targets = recipe.Targets;
            foreach (var leaf in new LeafGenerator().Generate(recipe, Context).Leaves)
            {
                var name = $"{species} Seed {seed}";
                Assert.True(leaf.Aspect >= targets.Aspect.Min && leaf.Aspect <= targets.Aspect.Max, $"{name}: aspect {leaf.Aspect:F2}");
                Assert.True(leaf.SecondaryPairs >= targets.SecondaryPairs.Min && leaf.SecondaryPairs <= targets.SecondaryPairs.Max, $"{name}: {leaf.SecondaryPairs} vein pairs");
                Assert.True(leaf.TeethPerSide >= targets.TeethPerSide.Min && leaf.TeethPerSide <= targets.TeethPerSide.Max, $"{name}: {leaf.TeethPerSide} teeth a side");
            }
        }
    }

    // The upper face's, lower face's and transmitted means over each leaf stay in the ranges measured for the species
    // (docs/research/nature-leaf-generator.md), and the lower face is paler than the upper.
    [Theory]
    [InlineData("broadleaf", 0.04, 0.08, 0.08, 0.15, 0.02, 0.05, 0.06, 0.11, 0.12, 0.22, 0.03, 0.07, 0.03, 0.07, 0.08, 0.15, 0.01, 0.04)]
    [InlineData("birch", 0.05, 0.10, 0.10, 0.18, 0.02, 0.06, 0.07, 0.14, 0.14, 0.26, 0.03, 0.08, 0.04, 0.09, 0.10, 0.18, 0.02, 0.05)]
    public void Species_AnySeed_AlbedoAndTransmittanceStayInMeasuredRanges(string species, params double[] ranges)
    {
        for (var seed = 0UL; seed < 6; seed++)
        {
            var leaves = new LeafGenerator().Generate(Recipe(species, seed) with { Size = 64 }, Context);
            var front = Mean(leaves, leaves.Albedo, 4);
            var back = Mean(leaves, leaves.BackAlbedo, 3);
            var through = Mean(leaves, leaves.Transmittance, 3);
            for (var c = 0; c < 3; c++)
            {
                var name = $"{species} Seed {seed} channel {c}";
                Assert.True(front[c] >= ranges[2 * c] && front[c] <= ranges[(2 * c) + 1], $"{name}: upper face {front[c]:F4}");
                Assert.True(back[c] >= ranges[6 + (2 * c)] && back[c] <= ranges[7 + (2 * c)], $"{name}: lower face {back[c]:F4}");
                Assert.True(through[c] >= ranges[12 + (2 * c)] && through[c] <= ranges[13 + (2 * c)], $"{name}: transmittance {through[c]:F4}");
                Assert.True(back[c] > front[c], $"{name}: the lower face is not paler");
            }
        }
    }

    // A Recipe out of range is refused, naming the field.
    [Theory]
    [InlineData("size", "Size")]
    [InlineData("cells", "Cells")]
    [InlineData("aspect", "Aspect")]
    [InlineData("teeth", "ToothDepth")]
    [InlineData("colour", "colour")]
    [InlineData("veins", "Veinlets")]
    public void Recipe_OutOfRange_IsRefusedNamingTheField(string change, string field)
    {
        var recipe = LeafSpecies.Broadleaf(Seed.From(1));
        recipe = change switch
        {
            "size" => recipe with { Size = 100 },
            "cells" => recipe with { Cells = 3 },
            "aspect" => recipe with { Aspect = (0.5, 2) },
            "teeth" => recipe with { ToothDepth = 0.5 },
            "veins" => recipe with { Veinlets = (Venation)5 },
            _ => recipe with { Front = new double3(1.5, 0.1, 0.1) },
        };

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new LeafGenerator().Generate(recipe, Context));
        Assert.Contains(field, error.Message, StringComparison.Ordinal);
    }

    internal static LeafRecipe Recipe(string species, ulong seed) => species switch
    {
        "birch" => LeafSpecies.Birch(Seed.From(seed)),
        "lobed" => LeafSpecies.Lobed(Seed.From(seed)),
        "needle" => LeafSpecies.Needle(Seed.From(seed)),
        _ => LeafSpecies.Broadleaf(Seed.From(seed)),
    };

    // The mean colour over the fully covered texels.
    private static double[] Mean(LeafBundle leaves, float[] map, int stride)
    {
        var sum = new double[3];
        var count = 0;
        for (var t = 0; t < leaves.Size * leaves.Size; t++)
        {
            if (leaves.Albedo[(t * 4) + 3] >= 1)
            {
                count++;
                for (var c = 0; c < 3; c++)
                {
                    sum[c] += map[(t * stride) + c];
                }
            }
        }

        return [sum[0] / count, sum[1] / count, sum[2] / count];
    }

    private static double Area(double2[] loop)
    {
        var area = 0.0;
        for (var i = 0; i + 1 < loop.Length; i++)
        {
            area += (loop[i].X * loop[i + 1].Y) - (loop[i + 1].X * loop[i].Y);
        }

        return Math.Abs(area / 2) * 4; // as a share of a 2 × 2 atlas's cell
    }

    // A closed loop's segments in bands by height, so the checks look only at the segments near a point.
    private sealed class Loop
    {
        private const int Bands = 64;
        private readonly double2[] _points;
        private readonly List<int>[] _bands = new List<int>[Bands];
        private readonly double _bottom;
        private readonly double _height;

        public Loop(double2[] points)
        {
            _points = points;
            (_bottom, var top) = (double.MaxValue, double.MinValue);
            foreach (var p in points)
            {
                (_bottom, top) = (Math.Min(_bottom, p.Y), Math.Max(top, p.Y));
            }

            _height = Math.Max(top - _bottom, 1e-9);
            for (var b = 0; b < Bands; b++)
            {
                _bands[b] = [];
            }

            for (var i = 0; i + 1 < points.Length; i++)
            {
                var (b0, b1) = (Band(Math.Min(points[i].Y, points[i + 1].Y)), Band(Math.Max(points[i].Y, points[i + 1].Y)));
                for (var b = b0; b <= b1; b++)
                {
                    _bands[b].Add(i);
                }
            }
        }

        public bool CrossesItself()
        {
            var n = _points.Length - 1;
            foreach (var band in _bands)
            {
                foreach (var i in band)
                {
                    foreach (var j in band)
                    {
                        if (j > i + 1 && !(i == 0 && j == n - 1) && Crosses(_points[i], _points[i + 1], _points[j], _points[j + 1]))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        // Inside the loop, or within the tolerance of its edge.
        public bool Inside(double2 p, double tolerance)
        {
            var inside = false;
            if (p.Y >= _bottom && p.Y <= _bottom + _height)
            {
                foreach (var i in _bands[Band(p.Y)])
                {
                    var (a, b) = (_points[i], _points[i + 1]);
                    if ((a.Y <= p.Y) != (b.Y <= p.Y) && p.X < a.X + ((p.Y - a.Y) / (b.Y - a.Y) * (b.X - a.X)))
                    {
                        inside = !inside;
                    }
                }
            }

            return inside || Distance(p) <= tolerance;
        }

        // The distance to the loop, exact within a band's height.
        public double Distance(double2 p)
        {
            var nearest = double.MaxValue;
            var band = Band(p.Y);
            for (var b = Math.Max(0, band - 1); b <= Math.Min(Bands - 1, band + 1); b++)
            {
                foreach (var i in _bands[b])
                {
                    var (a, c) = (_points[i], _points[i + 1]);
                    var (dx, dy) = (c.X - a.X, c.Y - a.Y);
                    var length = (dx * dx) + (dy * dy);
                    var t = length > 0 ? Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / length, 0, 1) : 0;
                    nearest = Math.Min(nearest, LeafGeneratorTests.Distance(p, new double2(a.X + (dx * t), a.Y + (dy * t))));
                }
            }

            return nearest;
        }

        private int Band(double y) => Math.Clamp((int)((y - _bottom) / _height * Bands), 0, Bands - 1);

        private static bool Crosses(double2 a, double2 b, double2 c, double2 d)
        {
            static double Side(double2 p, double2 q, double2 r) => ((q.X - p.X) * (r.Y - p.Y)) - ((q.Y - p.Y) * (r.X - p.X));
            var (d1, d2, d3, d4) = (Side(a, b, c), Side(a, b, d), Side(c, d, a), Side(c, d, b));
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }
    }

    internal static double Distance(double2 a, double2 b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}
