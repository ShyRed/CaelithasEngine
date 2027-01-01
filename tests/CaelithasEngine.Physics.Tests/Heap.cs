using System.Numerics;

namespace CaelithasEngine.Physics.Tests;

/// <summary>What a game may add round somebody: one box, or three hulls along X that overlap by half a metre, as a mound of rubble has them.</summary>
internal static class Heap
{
    public static PhysicsDescription Of(string what)
    {
        var top = what == "towers" ? 3 : 0.72f;
        if (what == "box")
        {
            return new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, top / 2, 0), Quaternion.Identity, new Vector3(1.5f, top / 2, 1.5f))]);
        }

        const float Side = 1.44f;
        var hulls = new HullCollider[3];
        for (var i = 0; i < hulls.Length; i++)
        {
            // Tents come to a ridge.
            var (from, to, ridge) = (i - 1.5f, (float)i, what == "tents" ? 0 : Side);
            hulls[i] = new HullCollider([
                new(from, top, ridge), new(to, top, ridge), new(from, top, -ridge), new(to, top, -ridge),
                new(from, -0.1f, Side), new(to, -0.1f, Side), new(from, -0.1f, -Side), new(to, -0.1f, -Side),
            ]);
        }

        return new PhysicsDescription(0, default, hulls: hulls);
    }
}
