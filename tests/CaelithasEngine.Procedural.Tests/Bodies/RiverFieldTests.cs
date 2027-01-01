using System.Collections.Concurrent;
using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>The ground rivers make: their water lies in a bed, nothing in it leaps, and each place is the same whoever asks.</summary>
public sealed class RiverFieldTests
{
    // What is laid out for a place is kept for the next ones, so a mistake there shows as ground that depends on what was asked before. With even banks
    // it has the bits it had when there was no choice, and so it has without side arms.
    [Theory]
    [InlineData(0, 0, "fabae85a0ab5547adfd460357318dd5b")]
    [InlineData(1, 0, "638834e40fe0db0a87ab49bfb68181be")]
    [InlineData(1, 1, "ec18e366235e116d3f32e30965dc1a3b")]
    public void Ground_HasTheSamePinnedBits_WhateverWasAskedBefore(double unevenness, double arms, string pinned)
    {
        var body = Body.Of(1, unevenness, arms);
        var random = new Random(4);
        var places = Enumerable.Range(0, 900).Select(k => k % 3 == 0 ? Anywhere(random) : body.BesideARiver(random, 5_000)).ToArray();
        var first = places.Select(place => body.At(place, isSparse: true)).ToArray();

        (double, double)[] again = [];
        var order = Enumerable.Range(0, places.Length).ToArray();
        random.Shuffle(order);
        var thread = new Thread(() =>
        {
            again = new (double, double)[places.Length];
            foreach (var k in order)
            {
                again[k] = body.At(places[k], isSparse: false);
            }
        });
        thread.Start();
        thread.Join();

        Assert.Equal(first, again);
        using var hash = new GoldenHash();
        foreach (var (height, water) in first)
        {
            hash.Add<double>([height, water]);
        }

        Assert.Equal(pinned, hash.ToString());
    }

    // A large river divides around islands: an arm leaves it and comes back at the water's level there, with land between that both leave dry. Together they
    // carry what the river has. And from afar, on a grid coarser than an arm is wide, both have their numbers on either side, so that none has a gap.
    [Fact]
    public void Rivers_ThatSplit_DivideAroundLand_AndComeTogetherAgain()
    {
        var body = Body.Of(1);
        var rivers = body.Ends.Rivers;
        var whole = Body.Of(1, unevenness: 1, arms: 0).Ends.Rivers;
        var (arms, wet, lost, places, narrow) = (0, 0, 0, 0, 0);
        for (var node = 0; node < rivers.Nodes; node++)
        {
            for (var number = 0; number < rivers.ArmsOf(node); number++)
            {
                var (main, arm) = (rivers.Reach(node), rivers.Arm(node, number));
                arms++;
                var (from, to) = (PlaceOf(arm.At(0).Direction), PlaceOf(arm.At(1).Direction));
                foreach (var (own, other) in ((RiverPoint, double)[])[(arm.At(0), from), (arm.At(1), to)])
                {
                    var on = main.At(other);
                    Assert.True((own.Direction - on.Direction).Length() * body.Radius < 2 && Math.Abs(own.Level - on.Level) < 0.01 + (0.002 * main.Fall), $"An arm of node {node} begins or ends {(own.Direction - on.Direction).Length() * body.Radius:F0} m beside its river.");
                }

                var (there, here) = (arm.At(0.5), main.At((from + to) / 2));
                Assert.Equal(1, (there.Discharge + here.Discharge) / whole.Reach(node).DischargeAt((from + to) / 2), 0.01);

                // In the middle of the island, by what lies between the two edges.
                var way = here.Direction - there.Direction;
                var (gap, middle) = ((way.Length() * body.Radius) - ((there.Width + here.Width) / 2), Unit(there.Direction + (way * ((there.Width / 2 / body.Radius / way.Length()) + (0.5 * (1 - ((there.Width + here.Width) / 2 / body.Radius / way.Length())))))));
                narrow += gap > 0.2 * there.Width ? 0 : 1;
                var (height, water) = body.At(middle, isSparse: true);
                wet += water > height ? 1 : 0;

                // As far beyond the arm's edges as places lie that need its numbers.
                var off = Math.Min(60 + (2 * there.Width), 200);
                var grid = off / 1.42;
                foreach (var side in (double[])[-1, 1])
                {
                    var beside = Unit(there.Direction + (way * (side * ((there.Width / 2) + off) / body.Radius / way.Length())));
                    var both = body.River(beside, grid);
                    places++;
                    lost += IsOf(both.Width) || IsOf(both.OtherWidth) ? 0 : 1;
                }

                bool IsOf(double width) => width > 0.6 * there.Width && width < 1.6 * there.Width;

                // Along the river, to a millionth of the reach: each round looks between the two places beside the last one's.
                double PlaceOf(double3 place)
                {
                    var near = Enumerable.Range(0, 201).MinBy(k => (main.At(k / 200.0).Direction - place).Length()) / 200.0;
                    foreach (var step in (double[])[1e-4, 2e-6, 1e-7])
                    {
                        near += Enumerable.Range(-50, 101).MinBy(k => (main.At(near + (k * step)).Direction - place).Length()) * step;
                    }

                    return near;
                }
            }
        }

        Assert.InRange(arms, 40, int.MaxValue);
        Assert.True(narrow <= 0.05 * arms && wet <= 0.05 * arms && lost <= 0.05 * places, $"Of {arms} islands {narrow} have hardly any land and {wet} are under water in the middle, and at {lost} of {places} places an arm's numbers are missing.");
        Assert.Equal(0, Enumerable.Range(0, whole.Nodes).Sum(whole.ArmsOf));
    }

    // Over 30 km the width of Earth's rivers differs by a fifth of its mean in the middle of all stretches, by a tenth on a tenth of them and by over twice as
    // much on another, whatever their width. As much water goes through where a river is narrow as where it is wide, so there it is deeper, in its bed too.
    [Fact]
    public void Rivers_SwellAsOnEarth_AndAreShallowWhereTheyAreWide()
    {
        var (body, random) = (Body.Of(1), new Random(8));
        var rivers = body.Ends.Rivers;
        var (small, large, beds, even) = (new List<double>(), new List<double>(), new List<double>(), new List<double>());
        for (var node = 0; node < rivers.Nodes; node++)
        {
            if (rivers.DownOf(node) is not (>= 0 and var down) || down != node - 1)
            {
                continue;
            }

            // A cell of this map is some 40 km wide.
            var reach = rivers.Reach(node);
            var part = 30_000 / ((reach.At(1).Direction - reach.At(0).Direction).Length() * body.Radius);
            if (part > 1)
            {
                continue;
            }

            var swells = Enumerable.Range(0, 200).Select(step => reach.SwellAt(part * step / 200)).ToArray();
            var mean = swells.Average();
            (reach.At(0).Width / reach.SwellAt(0) > 600 ? large : small).Add(Math.Sqrt(swells.Average(swell => (swell - mean) * (swell - mean))) / mean);
            if (body.Ends.HasWater(node) && beds.Count < 400)
            {
                var at = random.NextDouble();
                beds.Add(DeepAt(Body.Of(1, unevenness: 1, arms: 0)));
                even.Add(DeepAt(Body.Of(1, unevenness: 0, arms: 0)));

                // Against what the river says itself. The ground's bed is somewhat shallower than that in its middle, with even banks too.
                double DeepAt(Body of)
                {
                    var point = of.Ends.Rivers.Reach(node).At(at);
                    var (height, water) = of.At(point.Direction, isSparse: true);
                    return (water - height) / (1.5 * point.Depth);
                }
            }
        }

        foreach (var spread in (List<double>[])[small, large])
        {
            spread.Sort();
            var (low, middle, high) = (spread[spread.Count / 10], spread[spread.Count / 2], spread[spread.Count * 9 / 10]);
            Assert.True(spread.Count > 50 && low is > 0.06 and < 0.15 && middle is > 0.15 and < 0.25 && high is > 0.3 and < 0.5, $"Widths differ by {low:F2} / {middle:F2} / {high:F2} of their mean on {spread.Count} stretches.");
        }

        // Between two places the ground's river is straight and changes evenly, so by some per cent.
        var off = beds.Zip(even, (one, other) => Math.Abs(one - other)).Order().ToArray();
        Assert.True(off[off.Length * 9 / 10] < 0.06, $"On a tenth of {off.Length} places a bed is off by over {off[off.Length * 9 / 10]:P0} of its depth, by {off[off.Length / 2]:P0} in the middle.");
    }

    // Also on a body of which all is smaller, as its cells are: these maps are coarse, so it has a sixteenth of Earth's radius.
    // Its rivers are steeper, and their water has the mean height of half their width.
    [Theory]
    [InlineData(1, 0.05, 0)]
    [InlineData(1, 0.05, 1)]
    [InlineData(1, 0.05, 2)]
    [InlineData(0.0625, 0.3, 0)]
    [InlineData(0.0625, 0.3, 1)]
    public void Rivers_HoldTheirWaterInABed_AndTheGroundBesideThemNeverLeaps(double radius, double off, double young)
    {
        var body = Body.Of(radius);
        var size = body.Field.Size;
        var random = new Random(9);
        var (dry, high) = (0, 0);
        for (var k = 0; k < 300; k++)
        {
            var (river, _) = body.OnARiver(random);
            var (ground, water) = body.At(river.Direction, isSparse: true, young);
            dry += water < ground ? 1 : 0;
            high += Math.Abs(water - river.Level) > off * size ? 1 : 0;
        }

        // Where two rivers meet, the other one's level may be the one that stands.
        Assert.True(dry == 0 && high <= 6, $"Of 300 places in the middle of a river {dry} are dry, and at {high} the water stands at another height than the river has.");

        for (var k = 0; k < 1_500; k++)
        {
            // Three metres, then always the half that differs more: what is left is a leap.
            // With walls also up on them, as far as a river reaches and beyond.
            var a = body.BesideARiver(random, (young > 0 && k % 2 == 0 ? 4_500 : 330) * size);
            var b = Beside(a, random, 3 * size / body.Radius);
            Assert.True(Leap(a, b, isWater: false) < 0.02 * size && Leap(a, b, isWater: true) < 0.02 * size, $"The ground or its water leaps at {a}.");
        }

        // Water only counts where it stands: under the banks it ends.
        double Leap(double3 a, double3 b, bool isWater)
        {
            var (low, up) = (Of(a), Of(b));
            for (var half = 0; half < 13; half++)
            {
                var middle = a + b;
                middle *= 1 / middle.Length();
                var height = Of(middle);
                (a, b, low, up) = Math.Abs(height - low) > Math.Abs(up - height) ? (a, middle, low, height) : (middle, b, height, up);
            }

            return isWater && !(IsWet(a) && IsWet(b)) ? 0 : Math.Abs(up - low);

            double Of(double3 place) => isWater ? body.At(place, true, young).Water : body.At(place, true, young).Height;

            bool IsWet(double3 place) => body.At(place, true, young) is var (height, water) && water > height;
        }
    }

    // By this a river is drawn between places too far apart to find its bed: the numbers cross 0 at its middle, and nothing is drawn above its spring.
    [Theory]
    [InlineData(1)]
    [InlineData(0.0625)]
    public void Rivers_SayWhereAPlaceLiesToTheirMiddle_AndRunOutAboveTheirSpring(double radius)
    {
        var body = Body.Of(radius);
        var random = new Random(11);
        var (lost, beyond) = (0, 0);
        foreach (var (_, point, way) in body.Reaches(random, isFirst: false).Take(300))
        {
            var (place, half) = (point.Direction, point.Width / 2);
            var left = double3.Cross(place, way) * (half / body.Radius);
            var (onLeft, middle, onRight) = (body.River(Unit(place + left)), body.River(place), body.River(Unit(place - left)));

            // The numbers go by the straight pieces that carve the bed, not by the curve. A small body's rivers wind more for their width, and
            // there one place in 11 lies over a tenth of half a width off its piece, one in 400 over half. How far off follows from the bends, which go by
            // the usual width, and not from how narrow the river is right there.
            lost += onLeft.Across > 0 && Math.Abs(middle.Across) < half / point.Swell / 2 && onRight.Across < 0 ? 0 : 1;
        }

        foreach (var (reach, point, way) in body.Reaches(random, isFirst: true).Take(2_000))
        {
            beyond += body.River(Unit(point.Direction - (way * (3 * reach.At(0).Width / body.Radius)))).Width > 0 ? 1 : 0;
        }

        // Where two rivers meet, the other one's water may be nearer; and above a spring another river may run: on the small body above one in 30.
        Assert.True(lost <= 9 && beyond <= 80, $"At {lost} of 300 places the numbers don't cross 0 at the river's middle, and {beyond} of 2,000 rivers go on above their spring.");
    }

    // Drawn on a coarse grid a river needs its numbers at all places around it. Beside a joint a place has those of both rivers, so that each is
    // whole right into the other: with the nearest one's alone the wider one broke there, or the narrower one ended before it.
    [Fact]
    public void Rivers_ThatJoin_AreBothWhole_OnTheGridTheyAreDrawnOn()
    {
        var body = Body.Of(1);
        var random = new Random(17);
        var (places, lost, alone) = (0, 0, 0);
        foreach (var (wide, narrow) in body.BesideJoints(random).Take(300))
        {
            // As far beyond their banks as places lie that need their numbers, on the coarsest grid that shows the narrower one; and that one on its
            // last way, at its end and a little past it, in the other's water.
            var off = Math.Min(60 + (2 * narrow.Width), 200);
            var grid = off / 1.42;
            foreach (var (river, ahead) in ((River, double)[])[(wide, 0), (narrow, -1.5 * grid), (narrow, -0.5 * grid), (narrow, 0), (narrow, Math.Min(0.4 * wide.Width, grid))])
            {
                foreach (var aside in (double[])[-off - (river.Width / 2), off + (river.Width / 2)])
                {
                    var beside = Unit(river.Place + (((river.Way * ahead) + (double3.Cross(river.Place, river.Way) * aside)) * (1 / body.Radius)));
                    var both = body.River(beside, grid);
                    places++;
                    lost += IsOf(both.Width) || IsOf(both.OtherWidth) || IsOf(both.Narrow.Width) || IsOf(both.OtherNarrow.Width) ? 0 : 1;
                    alone += IsOf(both.Width) ? 0 : 1;
                }

                bool IsOf(double width) => width > 0.75 * river.Width && width < 1.33 * river.Width;
            }
        }

        Assert.True(places > 1_000 && alone > 0.2 * places && lost < 0.1 * alone, $"At {lost} of {places} places beside two rivers that join the numbers of one are missing, and at {alone} if a place had one river's.");
    }

    // A side river is of another kind on its last way, and only there: that every reach says by itself, whatever is known of what comes farther down.
    // Where it goes over, places of one triangle share a kind, and so do those of a Node and its parent, which blend. Else the river had a gap there.
    [Fact]
    public void SideRivers_GoOverToAKindOfTheirOwn_WithoutAGap()
    {
        var body = Body.Of(1);
        var random = new Random(29);
        var (pairs, over, gaps, early, late, rivers) = (0, 0, 0, 0, 0, 0);
        foreach (var reach in body.SideRivers(random).Take(150))
        {
            var (turns, width, middle) = (RiverNetwork.TurnsAt(reach.End), reach.At(0.5 * reach.End).Width, body.River(reach.At(0.98 * reach.End).Direction));
            var grid = Math.Min(60 + (2 * width), 200) / 1.42;
            rivers++;
            early += body.River(reach.At(0.4 * turns).Direction, grid) is { IsJoining: false, OtherWidth: <= 0 } ? 0 : 1;
            late += middle.IsJoining ? 0 : 1;
            for (var k = 0; k < 100; k++)
            {
                // Two places at most the root of 2 of the grid apart.
                var point = reach.At(turns + (0.3 * (random.NextDouble() - 0.5)));
                (var place, width) = (point.Direction, point.Width);
                var (one, two) = (body.River(Beside(place, random, 0.7 * grid / body.Radius), grid), Beside(place, random, 0.7 * grid / body.Radius));
                foreach (var other in (RiverWater[])[body.River(two, grid), body.River(two, 2 * grid)])
                {
                    var (first, second) = (KindsOf(one), KindsOf(other));
                    pairs++;
                    over += first != second ? 1 : 0;
                    gaps += (first & second) == 0 ? 1 : 0;
                }
            }

            // By bits: whether the river goes through there, and whether it joins.
            int KindsOf(in RiverWater water) => (Is(water.Width) ? water.IsJoining ? 2 : 1 : 0) | (Is(water.OtherWidth) ? water.IsJoining ? 1 : 2 : 0);

            bool Is(double wide) => wide > 0.6 * width && wide < 1.6 * width;
        }

        // Some have another river near, a loop of their own or a joint on their last way.
        Assert.True(rivers == 150 && over > 300 && gaps < 0.005 * pairs && early < 15 && late < 15, $"Of {pairs} pairs of places at {rivers} rivers {over} differ in their kinds and {gaps} share none; {early} rivers are side rivers too early, {late} aren't at their end.");
    }

    // In high mountains a valley may lie hundreds of metres under open land. Where two rivers are equally near the ground goes over from the one's
    // to the other's as it does anywhere else, and not in a knife's edge.
    [Fact]
    public void Ground_HasNoEdge_HalfwayBetweenTwoRivers()
    {
        const double Step = 10;
        var body = Body.Of(1);
        var random = new Random(13);
        var turns = new List<double>();
        for (var k = 0; k < 20_000 && turns.Count < 200; k++)
        {
            // Along a line from beside a river the way to the nearest one grows until another is as near.
            var place = body.BesideARiver(random, 3_000);
            var aside = double3.Cross(place, Anywhere(random));
            aside *= 1 / (aside.Length() * body.Radius);
            var (from, to) = (0.0, 6_000.0);
            while (to - from > 1)
            {
                var (first, second) = (from + ((to - from) / 3), to - ((to - from) / 3));
                (from, to) = body.InMountains(Unit(place + (aside * first))).Least < body.InMountains(Unit(place + (aside * second))).Least ? (first, to) : (from, second);
            }

            var (left, middle, right) = (body.InMountains(Unit(place + (aside * (from - Step)))), body.InMountains(Unit(place + (aside * from))), body.InMountains(Unit(place + (aside * (from + Step)))));
            if (middle.Least is > 1_900 and < 3_200 && left.Least + right.Least - (2 * middle.Least) < -0.6 * Step)
            {
                turns.Add(Math.Abs(left.Height + right.Height - (2 * middle.Height)) / Step);
            }
        }

        turns.Sort();
        Assert.True(turns.Count == 200 && turns[100] < 0.15 && turns[190] < 0.6, $"Of {turns.Count} places half turn the slope by {turns[turns.Count / 2]:F3} and 5 % by over {turns[turns.Count * 19 / 20]:F3} within 20 m.");
    }

    // A thread lays out the bends near a place in a ring, where the oldest makes room for the next. The nearest one is read again after all others
    // near the place, and one of those had taken its room: then the river lay elsewhere, or reading it threw. Asked for a second time
    // nothing is left to lay out, so that is what is right.
    [Fact]
    public void Rivers_LieWhereTheyDo_WhateverWasAskedBefore()
    {
        var body = Body.Of(1);
        var random = new Random(23);

        // Back and forth between places that need more bends together than the ring holds, so that some are old when they are asked for again.
        var places = body.Reaches(random, isFirst: false).Select(reach => reach.Point.Direction).Take(150).ToArray();
        var (asked, wrong) = (0, 0);
        for (; asked < 60_000; asked++)
        {
            var beside = Beside(places[random.Next(places.Length)], random, 1_500 / body.Radius);
            var first = body.River(beside);
            wrong += first == body.River(beside) ? 0 : 1;
        }

        // Beside a joint a place on a grid knows more than one river: the same ones on a thread that has laid out all around it as on a new one.
        var other = 0;
        foreach (var (wide, _) in body.BesideJoints(random).Take(400))
        {
            var beside = Beside(wide.Place, random, 1_000 / body.Radius);
            body.Field.Forget();
            var first = body.River(beside, 100);
            for (var k = 0; k < 40; k++)
            {
                body.River(Beside(beside, random, 1_000 / body.Radius), 100, isSparse: false);
            }

            other += first == body.River(beside, 100) ? 0 : 1;
        }

        Assert.True(wrong == 0 && other == 0, $"At {wrong} of {asked} places the nearest river lies elsewhere when the place is asked for a second time, and at {other} of 400 beside a joint others are near.");
    }

    // What light shows of hills a grid misses begins at the same Node whatever the body's size: they and its samples are smaller alike.
    [Fact]
    public void Grain_BeginsWhereAGridMissesValleys_OnASmallBodyToo()
    {
        var (large, small) = (new RiverField(1, 6_371_000, 1024, null), new RiverField(1, 1_737_000, 1024, null));
        for (var level = 0; level < 20; level++)
        {
            Assert.Equal(large.GrainOf(level), small.GrainOf(level), 0.01);
        }

        Assert.True(large.GrainOf(7) > 0.4 && large.GrainOf(8) == 0 && small.GrainOf(8) == 0);
    }

    // A planet and its moon in one picture: a thread turns from one to the other with every Node. It lays neither out anew in new memory.
    [Fact]
    public void Ground_OfTwoBodiesByTurns_IsTheSameAsAlone_AndAllocatesNothing()
    {
        Body[] bodies = [Body.Of(1), Body.Of(0.0625)];
        var random = new Random(6);
        double3[] middles = [bodies[0].BesideARiver(random, 3_000), bodies[1].BesideARiver(random, 200)];
        var places = Enumerable.Range(0, 200).Select(k => Beside(middles[k % 2], random, 2_000 * bodies[k % 2].Field.Size / bodies[k % 2].Radius)).ToArray();
        var alone = new (double, double)[places.Length];
        for (var which = 0; which < 2; which++)
        {
            for (var k = which; k < places.Length; k += 2)
            {
                alone[k] = bodies[which].At(places[k], isSparse: false);
            }
        }

        var turns = new (double, double)[places.Length];
        var allocated = ParallelAllocations.EachTime(() =>
        {
            for (var k = 0; k < places.Length; k++)
            {
                turns[k] = bodies[k % 2].At(places[k], isSparse: false);
            }
        });

        Assert.Equal(alone, turns);
        Assert.Equal(0, allocated);
    }

    // The way from a river turns round in its middle, and what runs along that way must have ended there: the ground goes on evenly from side to side.
    // Against the same ground without them, so that no bank counts.
    [Fact]
    public void YoungRanges_AcrossTheMiddleOfARiver_HaveNoStep()
    {
        var body = Body.Of(1);
        var random = new Random(21);
        var (crossed, most, where) = (0, 0.0, default(double3));
        foreach (var (_, point, way) in body.Reaches(random, isFirst: false).Where(reach => body.StrengthAt(reach.Point.Direction) > 900).Take(60))
        {
            var place = point.Direction;

            // Where it turns round, first to a metre.
            var across = Unit(double3.Cross(place, way)) * (1 / body.Radius);
            var (turns, at) = (0.0, 0);
            for (var k = -300; k < 300; k++)
            {
                var turn = double3.Distance(body.Away(Unit(place + (across * k))), body.Away(Unit(place + (across * (k + 1)))));
                (turns, at) = turn > turns ? (turn, k) : (turns, at);
            }

            if (turns < 0.5)
            {
                continue;
            }

            crossed++;
            var before = double.NaN;
            for (var k = -5; k <= 15; k++)
            {
                var here = Unit(place + (across * (at + (0.1 * k))));
                var stands = body.At(here, isSparse: true, young: 1).Height - body.At(here, isSparse: true).Height;
                (most, where) = Math.Abs(stands - before) > most ? (Math.Abs(stands - before), here) : (most, where);
                before = stands;
            }
        }

        Assert.True(crossed > 20 && most < 0.05, $"Over {crossed} rivers' middles the ranges rise by up to {most:F2} m within 10 cm, at {where}.");
    }

    // Young ranges are for mountain land alone: the sea and every river stay as they are, and where they stand the ground is as
    // steep as the Alps, whose slope over 160 m is 0.52 in the mean (docs/research/fine-ground.md).
    [Fact]
    public void YoungRanges_MakeMountainsSteep_AndMoveNoShoreAndNoRiver()
    {
        var body = Body.Of(1);
        var random = new Random(12);
        for (var k = 0; k < 4_000; k++)
        {
            var place = k % 2 == 0 ? Anywhere(random) : body.BesideARiver(random, 400);
            var (soft, water) = body.At(place, isSparse: true);
            var (steep, waterNow) = body.At(place, isSparse: true, young: 1);
            Assert.Equal(water, waterNow, 0.001);
            if (soft < 0)
            {
                Assert.Equal(soft, steep, 0.001);
            }

            Assert.Equal(water > soft, waterNow > steep);
        }

        var (before, now, places) = (0.0, 0.0, 0);
        while (places < 400)
        {
            var place = Anywhere(random);
            if (body.StrengthAt(place) < 1_100 || body.At(place, isSparse: true).Height < 500)
            {
                continue;
            }

            var beside = place + (Anywhere(random) * (160 / body.Radius));
            beside *= 1 / beside.Length();
            var far = double3.Distance(place, beside) * body.Radius;
            before += Math.Abs(body.At(place, true).Height - body.At(beside, true).Height) / far;
            now += Math.Abs(body.At(place, true, 1).Height - body.At(beside, true, 1).Height) / far;
            places++;
        }

        // A slope seen along any way is 2/π of itself.
        var steepness = now / places * Math.PI / 2;
        Assert.True(steepness is > 0.4 and < 0.7 && now > 1.6 * before, $"Mountains slope by {steepness:F2}, and by {before / places * Math.PI / 2:F2} without.");
    }

    private static double3 Unit(double3 way) => way * (1 / way.Length());

    private static double3 Anywhere(Random random)
    {
        var place = new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
        return place * (1 / place.Length());
    }

    private static double3 Beside(double3 place, Random random, double most)
    {
        var beside = place + (Anywhere(random) * most);
        return beside * (1 / beside.Length());
    }

    private readonly record struct River(double Width, double3 Place, double3 Way);

    private sealed class Body
    {
        private const double Earths = 6_371_000;

        private readonly MapShape _shape;
        private readonly RiverEnds _ends;
        private readonly RiverField _field;

        // Finding where a body's rivers end takes most of such a test.
        private static readonly ConcurrentDictionary<(double Size, double Unevenness, double Arms), Lazy<Body>> Made = new();

        public static Body Of(double size, double unevenness = 1, double arms = 1) =>
            Made.GetOrAdd((size, unevenness, arms), static of => new Lazy<Body>(() => new Body(1, of.Size, of.Unevenness, of.Arms))).Value;

        private Body(ulong seed, double size, double unevenness, double arms)
        {
            Radius = size * Earths;
            var recipe = new BodyRecipe { Seed = seed, Radius = Radius };
            var map = SharedBodies.Bake(recipe);
            recipe = recipe with { Rivers = new Rivers { Unevenness = unevenness, Arms = arms } };
            _shape = new MapShape(recipe, map);
            var wear = CoarseWear.Of(recipe, map, _shape)!;
            wear.Lay(int.MaxValue);
            _ends = wear.BodyWaters.Ends;
            _ends.Go(int.MaxValue);
            _field = new RiverField(recipe.Seed, Radius, BakeRegions.Fineness * map.Grid.Size, wear.BodyWaters);
        }

        public double Radius { get; }

        public RiverEnds Ends => _ends;

        public RiverField Field => _field;

        public double StrengthAt(double3 place) => _shape.Strength.Sample(place);

        // The mean way from the rivers near.
        public double3 Away(double3 place)
        {
            _field.Look(place, null, null, isSparse: true, out var look);
            return look.Away;
        }

        public (double Height, double Water) At(double3 place, bool isSparse, double young = 0)
        {
            _field.Look(place, null, null, isSparse, out var look);
            var height = _field.Height(ref look, _shape.Strength.Sample(place), _shape.Map.Sample(place), 0, new YoungRanges.Here(young, 1), out var river);
            return (height, river.Level);
        }

        // As if its hills were as strong as the highest mountains', with the way to the nearest river.
        public (double Height, double Least) InMountains(double3 place)
        {
            _field.Look(place, null, null, isSparse: true, out var look);
            return (_field.Height(ref look, 1_500, 2_500, 0, default, out _), look.Least);
        }

        // Places on a river up to 800 m above where another one joins it that is at most three quarters as wide, and that one's end.
        public IEnumerable<(River Wide, River Narrow)> BesideJoints(Random random)
        {
            var rivers = _ends.Rivers;
            foreach (var (joined, last) in rivers.Branches.ToArray())
            {
                if (rivers.DownOf(joined) < 0 || !_ends.HasWater(last))
                {
                    continue;
                }

                var (reach, side) = (_ends.Reach(joined), _ends.Reach(last));
                var most = 800 / ((reach.At(1).Direction - reach.At(0).Direction).Length() * Radius);
                var t = Math.Clamp(rivers.PlaceOfJoint(joined, last) - (most * random.NextDouble()), 0, 0.99);
                var (wide, narrow) = (On(reach, t), On(side, side.End));
                if (reach.End == 1 && narrow.Width < 0.75 * wide.Width)
                {
                    yield return (wide, narrow);
                }
            }

            static River On(RiverReach reach, double at)
            {
                var (here, before) = (reach.At(at), reach.At(Math.Max(at - 0.001, 0)).Direction);
                var next = at < 0.001 ? reach.At(at + 0.001).Direction : here.Direction;
                var way = next - (at < 0.001 ? here.Direction : before);
                return new River(here.Width, here.Direction, way * (1 / way.Length()));
            }
        }

        // The last ways of rivers into another one, in any order.
        public IEnumerable<RiverReach> SideRivers(Random random)
        {
            foreach (var (_, last) in _ends.Rivers.Branches.ToArray().OrderBy(_ => random.Next()))
            {
                if (_ends.HasWater(last))
                {
                    yield return _ends.Reach(last);
                }
            }
        }

        public RiverWater River(double3 place, double grid = 0, bool isSparse = true)
        {
            _field.Look(place, null, null, isSparse, out var look);
            _field.Height(ref look, _shape.Strength.Sample(place), _shape.Map.Sample(place), 0, default, out var river, grid / Radius);
            return river;
        }

        // Its water at a share of its way, and the way it takes there.
        public IEnumerable<(RiverReach Reach, RiverPoint Point, double3 Way)> Reaches(Random random, bool isFirst)
        {
            while (true)
            {
                var node = random.Next(_ends.Rivers.Nodes);
                if (_ends.Rivers.DownOf(node) >= 0 && _ends.HasWater(node) && _ends.Reach(node) is var reach && (reach.IsFirst || !isFirst))
                {
                    var at = isFirst ? 0 : (0.05 + (0.9 * random.NextDouble())) * reach.End;
                    var (point, next) = (reach.At(at), reach.At(at + (0.001 * reach.End)).Direction);
                    yield return (reach, point, (next - point.Direction) * (1 / (next - point.Direction).Length()));
                }
            }
        }

        // Dry valleys count only where they are asked for.
        public (RiverPoint River, double Half) OnARiver(Random random, bool orDry = false)
        {
            while (true)
            {
                var node = random.Next(_ends.Rivers.Nodes);
                if (_ends.Rivers.DownOf(node) >= 0 && (orDry || _ends.HasWater(node)))
                {
                    var reach = _ends.Reach(node);
                    var point = reach.At(random.NextDouble() * reach.End);
                    return (point, point.Width / 2);
                }
            }
        }

        public double3 BesideARiver(Random random, double most)
        {
            var (river, half) = OnARiver(random, orDry: true);
            return Beside(river.Direction, random, (half + (most * random.NextDouble() * random.NextDouble())) / Radius);
        }
    }
}
