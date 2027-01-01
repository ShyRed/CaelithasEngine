using Brutal.JoltApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Physics;

/// <summary>Gets somebody out of something fixed that closed round them, such as a collider that was added where they stood.</summary>
/// <remarks>Jolt pushes them off each part by itself, which is enough for one. Parts that overlap may each push them into the next: then its solver stops, and even a push that is free
/// to go is lost. Who is still inside after half a second is taken to the nearest place with room: on top of it, else on the ground beside it, else higher up.</remarks>
internal struct WayOut
{
    // How deep somebody may be in something and still only touch it, in metres.
    private const float Touch = 0.05f;

    // What lets go by itself has done so by then: from 2 m deep it takes 17 steps.
    private const int Patience = PhysicsScene.StepsPerSecond / 2;

    // How far it looks, and how closely: upward, and along the level. In metres.
    private const double Farthest = 8;
    private const double Rise = 0.1;
    private const double Aside = 0.25;
    private const int Sides = 8;

    // The ball that feels for the ground beside it.
    private const float Foot = 0.08f;

    // As a push does: a share of what is left in each step, but no jump.
    private const double Share = 0.2;
    private const double Least = 0.01;
    private const double Most = 0.12;

    private int _inside;
    private double3? _to;

    /// <summary>Whether a shape is deeper in something than a touch, as of its last contacts.</summary>
    public static bool IsInside(CharacterVirtual body)
    {
        foreach (ref readonly var contact in body.GetActiveContacts())
        {
            if (contact.Distance < -Touch)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>After a step of its own: counts how long it has been inside something fixed, and looks for a way out once that is too long. Up to its own height the top comes first.</summary>
    [HotPath]
    public void Look(PhysicsScene scene, CharacterVirtual body, Shape shape, DefaultObjectLayerFilter filter, double3 place, double3 up, double height)
    {
        _inside = scene.IsInsideFixed(body, Touch) ? _inside + 1 : 0;
        if (_inside >= Patience)
        {
            _inside = 0;
            _to = Find(scene, body, shape, filter, place, up, height);
        }
    }

    /// <summary>Where it is after the next step on its way out; null when it is on none.</summary>
    [HotPath]
    public double3? Next(double3 place)
    {
        if (_to is not { } to)
        {
            return null;
        }

        var way = to - place;
        var left = way.Length();
        var step = Math.Clamp(left * Share, Least, Most);
        if (left > step)
        {
            return place + (way * (step / left));
        }

        _to = null;
        return to;
    }

    private static double3? Find(PhysicsScene scene, CharacterVirtual body, Shape shape, DefaultObjectLayerFilter filter, double3 place, double3 up, double height)
    {
        var turn = body.GetRotation();
        for (var rise = Rise; rise <= height; rise += Rise)
        {
            if (HasRoom(place + (up * rise)))
            {
                return place + (up * rise);
            }
        }

        var right = double3.Normalize(double3.Cross(up, Math.Abs(up.Y) < 0.9 ? new double3(0, 1, 0) : new double3(1, 0, 0)));
        var ahead = double3.Cross(right, up);
        for (var aside = Aside; aside <= Farthest; aside += Aside)
        {
            for (var i = 0; i < Sides; i++)
            {
                var (sin, cos) = Math.SinCos(i * 2 * Math.PI / Sides);
                var beside = place + (((right * cos) + (ahead * sin)) * aside);

                // Never below the ground, and never over an edge. A ball that begins inside something is as high as it can be, where there is no room.
                if (scene.FeelDown(beside, up, height, height, Foot, filter) is { } ground && HasRoom(beside + (up * (ground + Touch))))
                {
                    return beside + (up * (ground + Touch));
                }
            }
        }

        for (var rise = height + Rise; rise <= Farthest; rise += Rise)
        {
            if (HasRoom(place + (up * rise)))
            {
                return place + (up * rise);
            }
        }

        return null;

        bool HasRoom(double3 there) => scene.DepthOf(body, scene.ToLocal(there), turn, shape, filter, out _) <= 0;
    }
}
