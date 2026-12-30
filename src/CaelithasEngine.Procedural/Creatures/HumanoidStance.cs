using System.Numerics;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>
/// The stance that cooked clips turn from (<c>ClipFile</c>): upright and facing +Z with +Y up and +X to the left, legs straight down, arms and fingers straight out to the sides, palms down.
/// </summary>
/// <remarks>
/// No body has to stand like that at rest. The way its bones point at rest is turned onto the way they point here, whoever was recorded and whoever plays it: the shortest turn, so arms that hang down with
/// the palms at the thighs come up with the palms down.
/// </remarks>
public static class HumanoidStance
{
    private static readonly Dictionary<string, (Vector3 Way, string? Next)> Bones = Limbs();

    /// <summary>Which way a bone points in the stance, and the bone it points to.</summary>
    /// <param name="bone">Its name, one of <see cref="HumanoidBones"/>.</param>
    /// <param name="way">The direction, of length 1.</param>
    /// <param name="next">The bone at its other end; null for the tip of a finger. A bone without one, or whose body lacks it, is turned as the bone it hangs on.</param>
    /// <returns>False for one that stands in the stance as it does at rest: hips, back, neck, head, shoulders, feet, and any bone by another name.</returns>
    public static bool TryGet(string bone, out Vector3 way, out string? next)
    {
        var found = Bones.TryGetValue(bone, out var entry);
        (way, next) = entry;
        return found;
    }

    private static Dictionary<string, (Vector3, string?)> Limbs()
    {
        var bones = new Dictionary<string, (Vector3, string?)>(StringComparer.Ordinal);
        foreach (var (side, sign) in ((string, float)[])[("left", 1), ("right", -1)])
        {
            var outwards = new Vector3(sign, 0, 0);
            Chain(side, outwards, "UpperArm", "LowerArm", "Hand", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", null);
            Chain(side, outwards, "IndexProximal", "IndexIntermediate", "IndexDistal", null);

            // Thumbs lie ahead of the palm and a little below it.
            Chain(side, new Vector3(0.8144f * sign, -0.3563f, 0.4581f), "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", null);
            Chain(side, new Vector3(0, -1, 0), "UpperLeg", "LowerLeg", "Foot");
        }

        return bones;

        void Chain(string side, Vector3 way, params ReadOnlySpan<string?> names)
        {
            for (var i = 0; i + 1 < names.Length; i++)
            {
                bones[side + names[i]] = (way, names[i + 1] is { } next ? side + next : null);
            }
        }
    }
}
