using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>The ground rivers make: their water lies in a bed, nothing in it leaps, and each place is the same whoever asks.</summary>
public sealed class RiverFieldTests
{
    // What is laid out for a place is kept for the next ones, so a mistake there shows as ground that depends on what was asked before.
    [Fact]
    public void Ground_HasTheSamePinnedBits_WhateverWasAskedBefore()
    {
        var body = new Body(1);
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

        Assert.Equal("feaa37c8670b4ca4c8c1bc5ee4a8f971", hash.ToString());
    }

    [Fact]
    public void Rivers_HoldTheirWaterInABed_AndTheGroundBesideThemNeverLeaps()
    {
        var body = new Body(1);
        var random = new Random(9);
        var (dry, high) = (0, 0);
        for (var k = 0; k < 300; k++)
        {
            var (river, _) = body.OnARiver(random);
            var (ground, water) = body.At(river.Direction, isSparse: true);
            dry += water < ground ? 1 : 0;
            high += Math.Abs(water - river.Level) > 0.05 ? 1 : 0;
        }

        // Where two rivers meet, the other one's level may be the one that stands.
        Assert.True(dry == 0 && high <= 6, $"Of 300 places in the middle of a river {dry} are dry, and at {high} the water stands at another height than the river has.");

        for (var k = 0; k < 1_500; k++)
        {
            // Three metres, then always the half that differs more: what is left is a leap.
            var a = body.BesideARiver(random, 330);
            var b = Beside(a, random, 3 / Body.Radius);
            var (low, up) = (body.At(a, true).Height, body.At(b, true).Height);
            for (var half = 0; half < 13; half++)
            {
                var middle = a + b;
                middle *= 1 / middle.Length();
                var height = body.At(middle, true).Height;
                (a, b, low, up) = Math.Abs(height - low) > Math.Abs(up - height) ? (a, middle, low, height) : (middle, b, height, up);
            }

            Assert.True(Math.Abs(up - low) < 0.02, $"The ground leaps by {up - low} m at {a}.");
        }
    }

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

    private sealed class Body
    {
        public const double Radius = 6_371_000;

        private readonly MapShape _shape;
        private readonly RiverEnds _ends;
        private readonly RiverField _field;

        public Body(ulong seed)
        {
            var recipe = new BodyRecipe { Seed = seed, Radius = Radius };
            var map = SharedBodies.Bake(recipe);
            _shape = new MapShape(recipe, map);
            var wear = CoarseWear.Of(recipe, map, _shape)!;
            wear.Lay(int.MaxValue);
            _ends = wear.BodyWaters.Ends;
            _ends.Go(int.MaxValue);
            _field = new RiverField(recipe.Seed, Radius, BakeRegions.Fineness * map.Grid.Size, wear.BodyWaters);
        }

        public (double Height, double Water) At(double3 place, bool isSparse)
        {
            _field.Look(place, isSparse, out var look);
            var height = _field.Height(ref look, _shape.Strength.Sample(place), _shape.Map.Sample(place), 0, out var water);
            return (height, water);
        }

        public (RiverPoint River, double Half) OnARiver(Random random)
        {
            while (true)
            {
                var node = random.Next(_ends.Rivers.Nodes);
                if (_ends.Rivers.DownOf(node) >= 0)
                {
                    var reach = _ends.Reach(node);
                    var point = reach.At(random.NextDouble() * reach.End);
                    return (point, point.Width / 2);
                }
            }
        }

        public double3 BesideARiver(Random random, double most)
        {
            var (river, half) = OnARiver(random);
            return Beside(river.Direction, random, (half + (most * random.NextDouble() * random.NextDouble())) / Radius);
        }
    }
}
