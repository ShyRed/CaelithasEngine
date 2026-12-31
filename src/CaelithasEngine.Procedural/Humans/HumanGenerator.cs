using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>
/// The human Generator: a person's bones from a <see cref="HumanRecipe"/>, and how they walk (docs/design/humans.md). It takes a few
/// milliseconds, and the first one more, to unpack the base body: ask for it on a worker, not in a Frame. All of its output is Gameplay Output.
/// </summary>
[Deterministic]
public sealed class HumanGenerator : Generator<HumanRecipe, Human>
{
    // The walk that looked right on the first person, 1.74 m tall with hips 0.93 m high, at 1.4 m/s.
    private const double Pace = 0.215;
    private const double Stride = 1.43;
    private const double Lift = 0.097;
    private const double Sway = 0.027;

    // Where the sole is under the foot, as shares of its length: from the heel, and from there to where it rolls over the toes.
    private const double Heel = 0.38;
    private const double Toe = 0.52;

    /// <inheritdoc/>
    public override string Id => "human";

    /// <inheritdoc/>
    public override int Version => 3;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">A number of the Recipe is out of range.</exception>
    public override Human Generate(in HumanRecipe recipe, in GenContext context)
    {
        var body = HumanBody.Of(recipe);
        var bones = HumanBones.All.Select((bone, i) => new Bone(bone.Parent.Length == 0 ? -1 : HumanBones.Index(bone.Parent), Metres(body.Joints[i]))).ToImmutableArray();
        var left = LegOf(body, HumanBones.Index(HumanoidBones.LeftUpperLeg));
        var right = LegOf(body, HumanBones.Index(HumanoidBones.RightUpperLeg));
        var hips = body.Joints[left.Upper].Y;
        var gait = new Gait
        {
            Phases = [0, 0.5f],
            Duty = 0.62f,
            Stride = (float)(Stride * hips),
            Speed = (float)Math.Sqrt(Pace * recipe.Gravity * hips),
            Lift = (float)(Lift * hips),
            Sway = (float)(Sway * hips),
            Upright = 1,
            Trail = 0.05f,
            Leans = 1,
            Roll = 0.95f,
            Strike = 0.5f,
            Swings =
            [
                new(HumanBones.Index(HumanoidBones.LeftUpperArm), 0.5f, 0.30f), new(HumanBones.Index(HumanoidBones.LeftLowerArm), 0.55f, 0.18f),
                new(HumanBones.Index(HumanoidBones.RightUpperArm), 0, 0.30f), new(HumanBones.Index(HumanoidBones.RightLowerArm), 0.05f, 0.18f),
            ],
        };
        var eyes = body.Joints[HumanBones.Index(HumanoidBones.LeftEye)].Y;
        return new Human(
            new Skeleton(bones, [left, right], HumanBones.Index(HumanoidBones.Head)), new BoneNames([.. HumanBones.All.Select(static bone => bone.Name)]), gait, (float)body.Height, (float)eyes);
    }

    private static Leg LegOf(HumanBody body, int upper)
    {
        // The foot as long as what hangs on it and lies low.
        var (ankle, back, front) = (body.Joints[upper + 2], double.MaxValue, double.MinValue);
        foreach (var i in body.Base.Part(HumanPart.Body).Quads)
        {
            var at = body.Points[i];
            if (at.X * ankle.X > 0 && at.Y < ankle.Y)
            {
                (back, front) = (Math.Min(back, at.Z), Math.Max(front, at.Z));
            }
        }

        var length = front - back;
        return new Leg(
            upper, upper + 1, upper + 2, Metres(new double3(ankle.X, 0, back + (Heel * length))), Vector3.UnitZ, Toe: (float)(Toe * length), Heel: (float)(Heel * length));
    }

    private static Vector3 Metres(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
}
