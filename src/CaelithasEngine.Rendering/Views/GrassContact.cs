using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

/// <summary>What presses on the grass in one Frame: a foot, a body lying down, a wheel (<see cref="Renderer.GrassContacts"/>).</summary>
/// <param name="Position">Where it meets the ground. Farther above or below the ground than the grass is high there, and than 0.25 m, it presses nothing: on a bridge or a roof, or in a cave.</param>
/// <param name="Velocity">How it moves over the ground in m/s, along the axes of <paramref name="Position"/>'s Reference
/// Frame: the grass under it lies along this, and a fast contact presses the ground it crossed since the last Frame, a quarter of a
/// second's at most. Zero for one that jumped.</param>
/// <param name="Radius">Its size in metres: it presses the grass flat to about 0.7 of this, less towards its rim, and grass leans away
/// from it to nearly twice as far.</param>
/// <param name="Weight">How flat it presses the grass, 0 (not at all) to 1 (to the ground), clamped to that.</param>
public readonly record struct GrassContact(UniversePosition Position, double3 Velocity, float Radius, float Weight = 1);

/// <summary>
/// The Frame's Grass Contacts, which bend and flatten the grass blades and flower heads around them; the grass rises again
/// over seconds.
/// </summary>
/// <remarks>
/// Owned by the main thread, and allocates nothing. The renderer takes the contacts and empties the list each Frame, so a
/// game adds every contact again each Frame while it touches the ground. Contacts further than
/// <see cref="Reach"/> from the first View's camera leave no mark, and neither do those on a bridge above the grass or in a cave below
/// it: a game need not tell them apart. The bending is Visual Output: add contacts from
/// replicated state, and never read the grass back.
/// </remarks>
/// <example>
/// <code>
/// // Each Frame, for a character on the ground:
/// renderer.GrassContacts.TryAdd(new GrassContact(feet, velocity, Radius: 0.3f));
/// </code>
/// </example>
public sealed class GrassContacts
{
    /// <summary>The most contacts a Frame takes.</summary>
    public const int Capacity = 256;

    /// <summary>How far from the first View's camera the grass remembers contacts, in metres along the ground's axes.</summary>
    public const double Reach = InteractionLattice.Side * InteractionLattice.Texel / 2;

    private readonly GrassContact[] _contacts = new GrassContact[Capacity];

    internal GrassContacts()
    {
    }

    /// <summary>The contacts added since the last Frame.</summary>
    public int Count { get; private set; }

    internal ReadOnlySpan<GrassContact> Added => _contacts.AsSpan(0, Count);

    /// <summary>Adds a contact to this Frame.</summary>
    /// <returns>Whether it was taken: false once <see cref="Capacity"/> are, when it leaves no mark this Frame, so add the
    /// nearest first.</returns>
    /// <exception cref="ArgumentException">The position or velocity is not finite, the radius is not positive and finite, or the weight is not a number.</exception>
    [HotPath]
    public bool TryAdd(in GrassContact contact)
    {
        if (!IsFinite(contact.Position.Offset) || !IsFinite(contact.Velocity) || !(contact.Radius > 0 && float.IsFinite(contact.Radius)) || float.IsNaN(contact.Weight))
        {
            throw new ArgumentException("A Grass Contact needs a finite position and velocity, a radius in metres above 0, such as 0.3 for a person, and a weight from 0 to 1.", nameof(contact));
        }

        if (Count == Capacity)
        {
            return false;
        }

        _contacts[Count++] = contact;
        return true;
    }

    internal void Clear() => Count = 0;

    private static bool IsFinite(double3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
}
