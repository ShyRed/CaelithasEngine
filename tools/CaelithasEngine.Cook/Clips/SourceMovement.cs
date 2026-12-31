using Brutal.Numerics;

namespace CaelithasEngine.Cook.Clips;

/// <summary>A bone's joint and turn in its file's own axes.</summary>
internal readonly record struct SourceBone(double3 Position, Turn Rotation)
{
    // Where a bone that hangs on this one is, from where it is on it.
    public SourceBone Carry(double3 place, Turn turn) => new(Position + Rotation.Apply(place), (Rotation * turn).Unit());
}

/// <summary>A movement as its file has it, whatever the format: named bones, how they are at rest, and where they are at any time.</summary>
/// <param name="name">What the file calls it; empty for a format that holds one without a name.</param>
/// <param name="bones">The bones' names, in the file's order. Names may repeat; a bone map then can't name them.</param>
/// <param name="parents">What each hangs on, or -1.</param>
/// <param name="rest">Where they are at rest.</param>
/// <param name="seconds">How long it takes.</param>
/// <param name="rate">About how many keys a second the file has.</param>
/// <param name="sample">Works out where every bone is at a time, clamped to the movement.</param>
internal sealed class SourceMovement(string name, string[] bones, int[] parents, SourceBone[] rest, double seconds, double rate, Action<double, SourceBone[]> sample)
{
    public string Name { get; } = name;

    public string[] Bones { get; } = bones;

    public int[] Parents { get; } = parents;

    public SourceBone[] Rest { get; } = rest;

    public double Seconds { get; } = seconds;

    public double Rate { get; } = rate;

    public void Sample(double at, SourceBone[] bones) => sample(at, bones);
}
