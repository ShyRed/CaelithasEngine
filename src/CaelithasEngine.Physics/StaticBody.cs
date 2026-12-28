namespace CaelithasEngine.Physics;

/// <summary>Something fixed in a Physics Scene that others collide with, from <see cref="PhysicsScene.AddStatic"/>: a small
/// value, safe to keep after it was removed.</summary>
public readonly record struct StaticBody
{
    // Jolt's id plus one, so that default is none.
    private readonly ulong _id;

    internal StaticBody(uint id) => _id = id + 1UL;

    /// <summary>No body: what a thing without colliders gets.</summary>
    public static StaticBody None => default;

    internal bool IsNone => _id == 0;

    internal uint Id => (uint)(_id - 1);
}
