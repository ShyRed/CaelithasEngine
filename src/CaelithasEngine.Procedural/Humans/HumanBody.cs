using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Humans;

// The base body with a Recipe's flesh, lengths and height, standing with its arms down: every point and every bone's joint. In metres,
// +Y up, +Z ahead and +X to its left, the ground at 0 and the hips above the origin. The joints decide where a Human's feet and hands
// are, so all of it is exact: +, −, ×, ÷ and square roots alone (ADR 0006).
[GameplayOutput]
internal sealed class HumanBody
{
    private const double Down = -1;

    // How far the finger's joints are bent at rest, and how far the forearm is turned so that the palms face the thighs, in radians.
    private const double Curl = 0.42;
    private const double Turned = 0.66;

    private HumanBody(HumanBase from, double3[] points, double3[] joints, double3[] ends, double height) =>
        (Base, Points, Joints, Ends, Height) = (from, points, joints, ends, height);

    public HumanBase Base { get; }

    // As the base body's.
    public double3[] Points { get; }

    // One for each of HumanBones.All: where it begins, and what it is heading for.
    public double3[] Joints { get; }

    public double3[] Ends { get; }

    public double Height { get; }

    public static HumanBody Of(in HumanRecipe recipe)
    {
        recipe.Check();
        var from = HumanBase.Shared;
        var own = Own(recipe);
        var points = Fleshed(from, own);
        var bones = from.Bones;
        var (heads, tails) = (new double3[bones.Length], new double3[bones.Length]);
        for (var b = 0; b < bones.Length; b++)
        {
            (heads[b], tails[b]) = (Middle(points, bones[b].Head), Middle(points, bones[b].Tail));
        }

        // Where each bone's joint comes to lie, and how what hangs on it is stretched and turned about it.
        var placed = new double3[bones.Length];
        var ways = new Matrix[bones.Length];
        var turns = new Matrix[bones.Length];
        for (var b = 0; b < bones.Length; b++)
        {
            var parent = bones[b].Parent;
            placed[b] = parent < 0 ? heads[b] : placed[parent] + ways[parent].Of(heads[b] - heads[parent]);
            turns[b] = TurnOf(from, b, heads, parent < 0 ? Matrix.Identity : turns[parent]);
            ways[b] = turns[b].After(StretchOf(HumanBones.All[HumanBones.Of(bones[b].Name)].Name, tails[b] - heads[b], own));
        }

        var moved = Hung(from, points, heads, placed, ways);
        var ourJoints = new double3[HumanBones.All.Length];
        var ourEnds = new double3[HumanBones.All.Length];
        for (var i = 0; i < ourJoints.Length; i++)
        {
            var entry = HumanBones.All[i];
            var sum = double3.Zero;
            foreach (var head in entry.Heads)
            {
                sum += placed[from.Bone(head)];
            }

            var end = from.Bone(entry.End);
            (ourJoints[i], ourEnds[i]) = (sum * (1.0 / entry.Heads.Length), entry.EndIsTail ? placed[end] + ways[end].Of(tails[end] - heads[end]) : placed[end]);
        }

        // To its height, with the lowest point of its soles on the ground and the origin under the hips.
        var (low, high) = (double.MaxValue, double.MinValue);
        foreach (var i in from.Part(HumanPart.Body).Quads)
        {
            (low, high) = (Math.Min(low, moved[i].Y), Math.Max(high, moved[i].Y));
        }

        var scale = recipe.Height / (high - low);
        var origin = new double3(0, low, ourJoints[0].Z);
        foreach (var all in (double3[][])[moved, ourJoints, ourEnds])
        {
            for (var i = 0; i < all.Length; i++)
            {
                all[i] = (all[i] - origin) * scale;
            }
        }

        return new HumanBody(from, moved, ourJoints, ourEnds, recipe.Height);
    }

    // This one's numbers: the Recipe's, each a little off by the Seed.
    private static HumanRecipe Own(HumanRecipe recipe)
    {
        var seed = recipe.Seed.Derive("build");
        var (at, variety) = (0, recipe.Variety);
        return recipe with
        {
            Muscle = Math.Clamp(recipe.Muscle + (5 * Off()), 0, 1), Weight = Math.Clamp(recipe.Weight + (5 * Off()), 0, 1),
            Legs = recipe.Legs * (1 + Off()), Arms = recipe.Arms * (1 + Off()), Shoulders = recipe.Shoulders * (1 + Off()), Hips = recipe.Hips * (1 + Off()), Head = recipe.Head * (1 + Off()),
        };

        float Off() => (float)(variety * ((2 * seed.At((ulong)at++).ToUnitDouble()) - 1));
    }

    // The base body moved towards the shapes: a woman's and a man's, and of each what muscle and weight add. In metres.
    private static double3[] Fleshed(HumanBase from, in HumanRecipe own)
    {
        const double Step = 1.0 / HumanBase.StepsPerMetre;
        var points = new double3[from.Points.Length / 3];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new double3(from.Points[3 * i], from.Points[(3 * i) + 1], from.Points[(3 * i) + 2]) * Step;
        }

        foreach (var shape in from.Shapes)
        {
            var words = shape.Name.Split('-');
            var share = (words[0] == "male" ? own.Male : 1.0 - own.Male) * (words.Length == 1 ? 1 : Share(words[1], own.Muscle) * Share(words[2], own.Weight));
            if (share > 0)
            {
                for (var i = 0; i < shape.Points.Length; i++)
                {
                    points[shape.Points[i]] += new double3(shape.Moves[3 * i], shape.Moves[(3 * i) + 1], shape.Moves[(3 * i) + 2]) * (share * Step);
                }
            }
        }

        return points;

        // From the least over the average in the middle to the most.
        static double Share(string amount, double value) => amount switch
        {
            "min" => Math.Max(0, 1 - (2 * value)),
            "max" => Math.Max(0, (2 * value) - 1),
            _ => 1 - Math.Abs((2 * value) - 1),
        };
    }

    // Limbs are stretched along themselves, trunk bones to the side, and the head all ways.
    private static Matrix StretchOf(string bone, double3 along, in HumanRecipe own) => bone switch
    {
        HumanoidBones.LeftUpperLeg or HumanoidBones.RightUpperLeg or HumanoidBones.LeftLowerLeg or HumanoidBones.RightLowerLeg => Matrix.Along(along, own.Legs),
        HumanoidBones.LeftUpperArm or HumanoidBones.RightUpperArm or HumanoidBones.LeftLowerArm or HumanoidBones.RightLowerArm => Matrix.Along(along, own.Arms),
        HumanoidBones.LeftShoulder or HumanoidBones.RightShoulder => Matrix.Along(along, own.Shoulders),
        HumanoidBones.UpperChest => Matrix.Along(double3.UnitX, own.Shoulders),
        HumanoidBones.Chest => Matrix.Along(double3.UnitX, (own.Shoulders + 1.0) / 2),
        HumanoidBones.Spine => Matrix.Along(double3.UnitX, (own.Hips + 1.0) / 2),
        HumanoidBones.Hips => Matrix.Along(double3.UnitX, own.Hips),
        HumanoidBones.Head or HumanoidBones.LeftEye or HumanoidBones.RightEye or HumanoidBones.LeftUpperLid or HumanoidBones.RightUpperLid or HumanoidBones.LeftLowerLid or HumanoidBones.RightLowerLid
            => new Matrix(double3.UnitX * own.Head, double3.UnitY * own.Head, double3.UnitZ * own.Head),
        _ => Matrix.Identity,
    };

    // The base body holds its arms out and stands with its feet apart. Which way its bones have to turn for arms that hang down and feet
    // under the hips; every other bone turns as its parent does.
    private static Matrix TurnOf(HumanBase from, int bone, double3[] heads, Matrix parent)
    {
        var name = from.Bones[bone].Name;
        var side = name.EndsWith(".L", StringComparison.Ordinal) ? 1 : -1;
        var s = side > 0 ? ".L" : ".R";
        double3 Head(string of) => heads[from.Bone(of + s)];
        switch (name.Split('.')[0])
        {
            case "upperarm01":
                return Matrix.Between(Head("lowerarm01") - Head("upperarm01"), new double3(side * 0.17, Down, -0.06));
            case "lowerarm01":
                var fore = new double3(side * 0.05, Down, 0.22);
                return Matrix.About(fore, -side * Turned).After(Matrix.Between(Head("wrist") - Head("lowerarm01"), fore));
            case "upperleg01":
                var leg = Head("foot") - Head("upperleg01");
                return Matrix.Between(leg, new double3(side * -0.012 * leg.Y, leg.Y, leg.Z));
            case "foot":
                return Matrix.Identity;
            case ['f', 'i', 'n', 'g', 'e', 'r', >= '2', ..]:
                // About the knuckles, towards the side of the palm that the thumb is on.
                var finger = Head("finger3-2") - Head("finger3-1");
                var palm = double3.Cross(Head("finger2-1") - Head("wrist"), Head("finger5-1") - Head("wrist"));
                palm *= double3.Dot(palm, Head("finger1-3") - Head("finger3-1")) > 0 ? 1 : -1;
                return parent.After(Matrix.About(double3.Cross(finger, palm), Curl));
            default:
                return parent;
        }
    }

    // Each point where its bones put it, by their shares.
    private static double3[] Hung(HumanBase from, double3[] points, double3[] heads, double3[] placed, Matrix[] ways)
    {
        var (moved, whole) = (new double3[points.Length], new int[points.Length]);
        for (var b = 0; b < from.Bones.Length; b++)
        {
            var bone = from.Bones[b];
            for (var i = 0; i < bone.Points.Length; i++)
            {
                var point = bone.Points[i];
                moved[point] += (placed[b] + ways[b].Of(points[point] - heads[b])) * bone.Weights[i];
                whole[point] += bone.Weights[i];
            }
        }

        for (var i = 0; i < moved.Length; i++)
        {
            moved[i] = whole[i] > 0 ? moved[i] * (1.0 / whole[i]) : placed[0] + ways[0].Of(points[i] - heads[0]);
        }

        return moved;
    }

    private static double3 Middle(double3[] points, ushort[] of)
    {
        var sum = double3.Zero;
        foreach (var i in of)
        {
            sum += points[i];
        }

        return sum * (1.0 / of.Length);
    }

    // A linear map by where it puts the three axes.
    private readonly record struct Matrix(double3 X, double3 Y, double3 Z)
    {
        public static Matrix Identity => new(double3.UnitX, double3.UnitY, double3.UnitZ);

        public double3 Of(double3 v) => (X * v.X) + (Y * v.Y) + (Z * v.Z);

        // First the other, then this.
        public Matrix After(in Matrix first) => new(Of(first.X), Of(first.Y), Of(first.Z));

        // Longer along a way, unchanged across it.
        public static Matrix Along(double3 way, double factor)
        {
            var more = way * ((factor - 1) / double3.Dot(way, way));
            return new(double3.UnitX + (more * way.X), double3.UnitY + (more * way.Y), double3.UnitZ + (more * way.Z));
        }

        // A turn about an axis, counter-clockwise when it points at one.
        public static Matrix About(double3 axis, double angle) => Turn(axis * (1 / Math.Sqrt(double3.Dot(axis, axis))), DetMath.Sin(angle), DetMath.Cos(angle));

        // The shortest turn from one way to another; they aren't opposite.
        public static Matrix Between(double3 from, double3 to)
        {
            var scale = 1 / Math.Sqrt(double3.Dot(from, from) * double3.Dot(to, to));
            var axis = double3.Cross(from, to) * scale;
            var sin = Math.Sqrt(double3.Dot(axis, axis));
            return sin < 1e-12 ? Identity : Turn(axis * (1 / sin), sin, double3.Dot(from, to) * scale);
        }

        private static Matrix Turn(double3 axis, double sin, double cos)
        {
            return new(Turned(double3.UnitX), Turned(double3.UnitY), Turned(double3.UnitZ));

            double3 Turned(double3 v) => (v * cos) + (double3.Cross(axis, v) * sin) + (axis * (double3.Dot(axis, v) * (1 - cos)));
        }
    }
}
