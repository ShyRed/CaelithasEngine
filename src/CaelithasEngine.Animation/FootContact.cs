using Brutal.Numerics;

namespace CaelithasEngine.Animation;

/// <summary>Where a creature's foot is, as a <see cref="GaitDriver"/> left it.</summary>
/// <param name="Position">Its sole's middle, from the body's centre in the body-fixed frame, in metres. While the foot is down it
/// doesn't change by a bit, though a foot that rolls over its toe is drawn with its heel up.</param>
/// <param name="Normal">The ground's unit normal there.</param>
/// <param name="IsDown">Whether it stands on the ground.</param>
/// <param name="HasLanded">Whether it came down in the last <see cref="GaitDriver.Advance"/>: for a sound or dust.</param>
public readonly record struct FootContact(double3 Position, double3 Normal, bool IsDown, bool HasLanded);
