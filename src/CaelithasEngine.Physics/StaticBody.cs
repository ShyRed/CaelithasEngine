namespace CaelithasEngine.Physics;

/// <summary>Something fixed in a Physics Scene that others collide with, from <see cref="PhysicsScene.AddStatic"/>: a small
/// value, safe to keep after it was removed.</summary>
/// <remarks>A number of the scene's own that is never used again. Jolt's id of a body comes round after 256 uses of its
/// place.</remarks>
public readonly record struct StaticBody
{
    private readonly ulong _number;

    internal StaticBody(ulong number) => _number = number;

    /// <summary>No body: what a thing without colliders gets.</summary>
    public static StaticBody None => default;
}
