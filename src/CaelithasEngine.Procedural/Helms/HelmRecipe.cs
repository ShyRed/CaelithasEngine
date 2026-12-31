using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Helms;

/// <summary>What one sees through in a closed helm: a slit across it, level with the eyes.</summary>
/// <param name="Width">From end to end, in metres.</param>
/// <param name="Height">How high it is, in metres.</param>
/// <param name="Bridge">How wide the metal over the nose is that parts it in two, in metres; 0 for one slit.</param>
/// <param name="Fall">How much lower its ends are than its middle, in metres, as the brow falls.</param>
public readonly record struct HelmSlit(float Width, float Height, float Bridge = 0, float Fall = 0);

/// <summary>A helm of beaten metal: a closed one with a slit for the eyes, one with an open face, a hat with a brim (docs/design/helms.md).</summary>
/// <remarks>
/// Every height counts from the eyes of whoever wears it, so one helm sits right on any head it is wide enough for: <see cref="Fitting"/> makes it so, and
/// <see cref="On"/> says where it goes. Begin with <see cref="Guard"/> or <see cref="KettleHat"/>.
/// </remarks>
/// <example>
/// <code>
/// var helm = HelmRecipe.Guard(seed) with { Closed = 0.8f, Metal = new(0.55f, 0.36f, 0.16f) };   // of bronze, with a gap down to the chin
/// MeshBundle mesh = new HelmGenerator().Generate(helm, context);
/// </code>
/// </example>
/// <param name="Seed">Picks how uneven it is beaten and where it is stained.</param>
public readonly record struct HelmRecipe(Seed Seed) : IRecipe
{
    /// <summary>From one side to the other where it is widest, in metres.</summary>
    public float Width { get; init; }

    /// <summary>From its front to its back there, in metres.</summary>
    public float Depth { get; init; }

    /// <summary>How high its crown is above the eyes, in metres.</summary>
    public float Above { get; init; }

    /// <summary>How far down it reaches in front, in metres below the eyes. Below 0 it ends above them, as a hat does.</summary>
    public float Below { get; init; }

    /// <summary>How much lower it ends behind than in front, in metres; below 0 how much higher, as a neck leans forward and the shoulders are close behind.</summary>
    public float Drop { get; init; }

    /// <summary>How far in front of its middle the eyes are, in metres.</summary>
    public float Eyes { get; init; }

    /// <summary>How far it draws in at the neck, as a share of its size, from 0 to 0.4.</summary>
    public float Nape { get; init; }

    /// <summary>How far its face runs forward down to the chin, as a share of its size, from 0 to 0.3.</summary>
    public float Chin { get; init; }

    /// <summary>How pointed the crown is, from 0, round, to 2, a steep arch.</summary>
    public float Peak { get; init; }

    /// <summary>How high the ridge from the brow over the crown to the neck is, in metres, from 0 to 0.02.</summary>
    public float Keel { get; init; }

    /// <summary>How closed the face is, from 0, open from cheek to cheek, to 1, with nothing but the <see cref="Slit"/>. Without a slit it says nothing.</summary>
    public float Closed { get; init; }

    /// <summary>What one sees through; null for a helm that ends above the eyes.</summary>
    public HelmSlit? Slit { get; init; }

    /// <summary>How many columns of small holes to breathe through there are on either side of the mouth, from 0 to 5, if the face is closed there.</summary>
    public int Breaths { get; init; }

    /// <summary>How wide the brim is, in metres; 0 for none, or from 0.03 to 0.2.</summary>
    public float Brim { get; init; }

    /// <summary>How steeply the brim falls, in radians from level, from 0 to 1.2.</summary>
    public float BrimFall { get; init; }

    /// <summary>How thick the metal is, in metres, from 0.0008 to 0.006.</summary>
    public float Thickness { get; init; }

    /// <summary>How thick its rolled edges are, along the rim and round the slit, as a radius in metres, from 0 for none to 0.008.</summary>
    public float Edge { get; init; }

    /// <summary>How many rivets hold its lining, all round, from 0 to 40.</summary>
    public int Rivets { get; init; }

    /// <summary>How uneven it is beaten, in metres, from 0 to 0.003.</summary>
    public float Uneven { get; init; }

    /// <summary>What the metal reflects, linear, from 0 to 1: about 0.55 all through for bright steel, less and warmer once it has aged, (0.55, 0.36, 0.16) for old bronze.</summary>
    public Vector3 Metal { get; init; }

    /// <summary>How stained it is, from 0, polished, to 1.</summary>
    public float Stained { get; init; }

    /// <summary>
    /// A guard's helm: skull, neck and rolled edge of an Italian barbute of about 1470 (Metropolitan Museum of Art, 14.25.580), its face closed but for a slit in two and holes to breathe through.
    /// </summary>
    /// <param name="seed">The Seed.</param>
    public static HelmRecipe Guard(Seed seed) => new(seed)
    {
        Width = 0.218f, Depth = 0.246f, Above = 0.132f, Below = 0.126f, Drop = -0.026f, Eyes = 0.088f, Nape = 0.24f, Chin = 0.08f, Keel = 0.004f,
        Closed = 1, Slit = new(0.136f, 0.012f, 0.022f, 0.008f), Breaths = 3, Thickness = 0.0018f, Edge = 0.0034f, Rivets = 14, Uneven = 0.0005f, Metal = new(0.37f, 0.335f, 0.285f), Stained = 0.5f,
    };

    /// <summary>An iron hat with a wide brim that leaves the face free, pointed and with a ridge, dark from the forge.</summary>
    /// <param name="seed">The Seed.</param>
    public static HelmRecipe KettleHat(Seed seed) => new(seed)
    {
        Width = 0.216f, Depth = 0.244f, Above = 0.18f, Below = -0.06f, Drop = 0, Eyes = 0.088f, Peak = 0.5f, Keel = 0.005f, Brim = 0.07f, BrimFall = 0.45f,
        Thickness = 0.0018f, Edge = 0.0028f, Rivets = 8, Uneven = 0.0006f, Metal = new(0.115f, 0.105f, 0.095f), Stained = 0.5f,
    };

    /// <summary>The same, as large as somebody's head asks for.</summary>
    /// <remarks>A head is known by how far its eyes are apart, which goes with its size. The metal stays as thick, and so do its edges and rivets.</remarks>
    /// <param name="skeleton">Who wears it.</param>
    /// <param name="names">What their bones are called.</param>
    /// <exception cref="ArgumentException">They have no eyes or no head by those names.</exception>
    public HelmRecipe Fitting(Skeleton skeleton, BoneNames names)
    {
        // Of whom the numbers of this class are for, in metres.
        const float Usual = 0.0612f;
        var (left, right, _) = Face(skeleton, names);
        var k = Vector3.Distance(left, right) / Usual;
        return this with
        {
            Width = Width * k, Depth = Depth * k, Above = Above * k, Below = Below * k, Drop = Drop * k, Eyes = Eyes * k,
            Slit = Slit is { } slit ? new HelmSlit(slit.Width * k, slit.Height, slit.Bridge * k, slit.Fall * k) : null,
        };
    }

    /// <summary>Where it sits on somebody: for <c>Pose.Place</c>, or at rest.</summary>
    /// <param name="skeleton">Who wears it.</param>
    /// <param name="names">What their bones are called.</param>
    /// <returns>The head's bone, and where the helm's own origin is from that bone's joint, at rest.</returns>
    /// <exception cref="ArgumentException">They have no eyes or no head by those names.</exception>
    public (int Bone, Vector3 Offset) On(Skeleton skeleton, BoneNames names)
    {
        var (left, right, head) = Face(skeleton, names);
        return (head, ((left + right) / 2) - skeleton.Bones[head].Position - new Vector3(0, 0, Eyes));
    }

    /// <summary>How far below its own origin its lowest edge is, in metres: so high its origin stands on a table.</summary>
    public float Foot => new HelmForm(this).Foot;

    /// <summary>Whether a place lies inside it, where nobody sees it: neither below the rim nor through an open face.</summary>
    /// <param name="at">The place, in the helm's own axes: +Y up, +Z ahead, the origin <see cref="Eyes"/> behind the eyes.</param>
    public bool Hides(Vector3 at) => new HelmForm(this).Hides(at);

    /// <summary>Throws if a value is out of its range.</summary>
    /// <exception cref="ArgumentException">A value is out of its range.</exception>
    public void Validate()
    {
        Within(Width, 0.05f, 3, nameof(Width));
        Within(Depth, 0.05f, 3, nameof(Depth));
        Within(Above, 0.02f, 3, nameof(Above));
        Within(Below, -0.8f * Above, 3, nameof(Below));
        Within(Drop, -0.3f * (Above + Below), 0.5f * (Above + Below), nameof(Drop));
        Within(Eyes, 0, 0.5f * Depth, nameof(Eyes));
        Within(Nape, 0, 0.4f, nameof(Nape));
        Within(Chin, 0, 0.3f, nameof(Chin));
        Within(Peak, 0, 2, nameof(Peak));
        Within(Keel, 0, 0.02f, nameof(Keel));
        Within(Closed, 0, 1, nameof(Closed));
        Within(Breaths, 0, 5, nameof(Breaths));
        Within(Brim, Brim == 0 ? 0 : 0.03f, 0.2f, nameof(Brim));
        Within(BrimFall, 0, 1.2f, nameof(BrimFall));
        Within(Thickness, 0.0008f, 0.006f, nameof(Thickness));
        Within(Edge, 0, 0.008f, nameof(Edge));
        Within(Rivets, 0, 40, nameof(Rivets));
        Within(Uneven, 0, 0.003f, nameof(Uneven));
        Within(Stained, 0, 1, nameof(Stained));
        Within(Math.Min(Metal.X, Math.Min(Metal.Y, Metal.Z)), 0, 1, nameof(Metal));
        Within(Math.Max(Metal.X, Math.Max(Metal.Y, Metal.Z)), 0, 1, nameof(Metal));
        if (Slit is { } slit)
        {
            if (Below < 2 * slit.Height)
            {
                throw new ArgumentException($"A helm that ends {Below} m below the eyes has no room for a {nameof(Slit)} {slit.Height} m high: let it reach lower ({nameof(Below)}), or leave the slit out.");
            }

            Within(slit.Height, 0.002f, 0.1f, nameof(HelmSlit.Height));
            Within(slit.Width, 0.02f, 0.85f * Width, nameof(HelmSlit.Width));
            Within(slit.Bridge, 0, slit.Width - 0.02f, nameof(HelmSlit.Bridge));
            Within(slit.Fall, 0, 0.3f * Below, nameof(HelmSlit.Fall));
        }

        static void Within(float value, float least, float most, string name)
        {
            if (!(value >= least && value <= most))
            {
                throw new ArgumentException($"A helm's {name} is from {least} to {most}, not {value}. Start from {nameof(HelmRecipe)}.{nameof(Guard)} or {nameof(KettleHat)}.");
            }
        }
    }

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        foreach (var number in (ReadOnlySpan<float>)[
            Width, Depth, Above, Below, Drop, Eyes, Nape, Chin, Peak, Keel, Closed, Brim, BrimFall, Thickness, Edge, Uneven, Metal.X, Metal.Y, Metal.Z, Stained,
            Slit?.Width ?? 0, Slit?.Height ?? 0, Slit?.Bridge ?? 0, Slit?.Fall ?? 0])
        {
            writer.Write(number);
        }

        writer.Write(Breaths);
        writer.Write(Rivets);
    }

    private static (Vector3 Left, Vector3 Right, int Head) Face(Skeleton skeleton, BoneNames names)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        var (left, right, head) = (names.IndexOf(HumanoidBones.LeftEye), names.IndexOf(HumanoidBones.RightEye), names.IndexOf(HumanoidBones.Head));
        return left >= 0 && right >= 0 && head >= 0
            ? (skeleton.Bones[left].Position, skeleton.Bones[right].Position, head)
            : throw new ArgumentException($"A helm is fitted by the eyes, and this body has no \"{HumanoidBones.LeftEye}\", \"{HumanoidBones.RightEye}\" or \"{HumanoidBones.Head}\": say yourself how large it is and where it goes.", nameof(names));
    }
}
