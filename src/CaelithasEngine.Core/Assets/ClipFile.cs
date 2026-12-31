using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Text;

namespace CaelithasEngine.Core.Assets;

/// <summary>Where a body is at one key of a <see cref="ClipFile"/>: its way over the ground, and its hips above that.</summary>
/// <param name="Place">How far it has gone, to its left at the clip's start (X) and ahead (Y), in hip heights.</param>
/// <param name="Heading">How far it has turned to its left since the clip's start, in radians.</param>
/// <param name="Hips">How far the hips are from where they are at rest, in the body's own axes now: to the left, up and ahead, in hip heights.</param>
public readonly record struct ClipRoot(Vector2 Place, float Heading, Vector3 Hips);

/// <summary>A foot's time on the ground in a <see cref="ClipFile"/>.</summary>
/// <param name="Bone">The foot, into <see cref="ClipFile.Bones"/>.</param>
/// <param name="Lands">When it lands, in seconds from the start.</param>
/// <param name="Lifts">When it lifts, after it lands. In a loop that may be after the clip's end, so in its next round.</param>
public readonly record struct ClipContact(int Bone, float Lands, float Lifts);

/// <summary>How a bone points in the stance a clip turns from, for a body that isn't a person's.</summary>
/// <param name="Way">The direction from its joint to that of <paramref name="Next"/>, of length 1, in the body's own axes; zero for a bone that is turned from however it lies at rest, as an animal keeps its own neck.</param>
/// <param name="Next">Which of the clip's bones it points to, or -1 with a way of zero.</param>
public readonly record struct ClipStance(Vector3 Way, int Next)
{
    /// <summary>A bone that is turned from however it lies at rest.</summary>
    public static ClipStance AtRest { get; } = new(default, -1);
}

/// <summary>A cooked movement, which fits any body whose bones have these names: what <c>Cook</c>'s clip importer makes of a recording or an animated model.</summary>
/// <remarks>
/// <para>
/// It holds no lengths of a body. A bone's turn is from one stance that all share, upright with the arms held straight out to the sides and the palms down, facing +Z with +Y up, and
/// is seen from the body's own axes, not from the bone it hangs on. Places are in hip heights: how high the joints of the thighs are above the ground when that body stands. So one clip fits a tall body
/// and a short one, and one whose arms hang down at rest as one that holds them out. The Animation package's <c>Clip.From</c> does the fitting.
/// </para>
/// <para>A clip of another body, such as a horse, brings its <see cref="Stance"/> along: how the legs of whoever was recorded stand. So a deer's legs, which are bent otherwise at rest, take the same steps.</para>
/// <para>Keys lie evenly over <see cref="Seconds"/>, about 30 to the second for a person and more for a body whose feet are quicker; a loop's last key is its first again. Any thread may read it.</para>
/// <para>
/// File layout (little-endian): a <see cref="HeaderLength"/>-byte header, then the bones' names, the tags, the way of the root, the contacts, and the turns, as four 16-bit numbers each, a row of
/// all bones for each key. <see cref="TryRead"/> checks all of it and gives a reason instead of an exception, as a content error must not stop a running game.
/// </para>
/// </remarks>
public sealed class ClipFile
{
    /// <summary>The header's length in bytes.</summary>
    public const int HeaderLength = 40;

    /// <summary>The format version this reader and writer use.</summary>
    public const uint Version = 1;

    /// <summary>The most bones a clip moves.</summary>
    public const int MaxBones = 128;

    /// <summary>The most keys a clip has: more than half an hour.</summary>
    public const int MaxKeys = 1 << 16;

    /// <summary>The most contacts, and the most tags.</summary>
    public const int MaxContacts = 1 << 14;

    /// <summary>The most tags a clip has.</summary>
    public const int MaxTags = 32;

    private const uint Magic = 0x504C4343; // "CCLP"
    private const int MaxNameLength = 64;
    private const int RootLength = 24;
    private const int ContactLength = 12;
    private const int TurnLength = 8;
    private const int StanceLength = 16;

    // The header's last number: whether a stance of its own follows the names.
    private const uint HasStance = 1;

    private readonly Quaternion[] _turns;

    /// <summary>A clip of these parts.</summary>
    /// <param name="bones">The bones it moves, by name.</param>
    /// <param name="turns">A turn for each bone, key after key.</param>
    /// <param name="roots">Where the body is at each key.</param>
    /// <param name="seconds">How long it takes.</param>
    /// <param name="isLoop">Whether it begins again at its end.</param>
    /// <param name="hipHeight">How high the hips of whoever was recorded are, in metres, for how fast they went.</param>
    /// <param name="contacts">When each foot is on the ground, in the order they land.</param>
    /// <param name="tags">Words a game looks clips up by.</param>
    /// <param name="stance">How each bone points in the stance the turns are from; left out, it is the one that people share.</param>
    /// <exception cref="ArgumentException">A part breaks a rule; the message says which.</exception>
    public ClipFile(
        ImmutableArray<string> bones, ReadOnlySpan<Quaternion> turns, ImmutableArray<ClipRoot> roots, float seconds, bool isLoop, float hipHeight, ImmutableArray<ClipContact> contacts, ImmutableArray<string> tags,
        ImmutableArray<ClipStance> stance = default)
    {
        (Bones, Roots, Seconds, IsLoop, HipHeight) = (bones, roots, seconds, isLoop, hipHeight);
        (Contacts, Tags, Stance) = (contacts.IsDefault ? [] : contacts, tags.IsDefault ? [] : tags, stance.IsDefault ? [] : stance);
        _turns = turns.ToArray();
        if (Problem() is { } problem)
        {
            throw new ArgumentException(problem);
        }
    }

    private ClipFile(ImmutableArray<string> bones, Quaternion[] turns, ImmutableArray<ClipRoot> roots, float seconds, bool isLoop, float hipHeight, ImmutableArray<ClipContact> contacts, ImmutableArray<string> tags, ImmutableArray<ClipStance> stance, bool _) =>
        (Bones, _turns, Roots, Seconds, IsLoop, HipHeight, Contacts, Tags, Stance) = (bones, turns, roots, seconds, isLoop, hipHeight, contacts, tags, stance);

    /// <summary>The bones it moves, by name.</summary>
    public ImmutableArray<string> Bones { get; }

    /// <summary>Where the body is at each key.</summary>
    public ImmutableArray<ClipRoot> Roots { get; }

    /// <summary>How many keys it has.</summary>
    public int Keys => Roots.Length;

    /// <summary>How long it takes.</summary>
    public float Seconds { get; }

    /// <summary>Whether it begins again at its end.</summary>
    public bool IsLoop { get; }

    /// <summary>How high the thighs' joints of whoever was recorded are, in metres.</summary>
    public float HipHeight { get; }

    /// <summary>When each foot is on the ground, in the order they land.</summary>
    public ImmutableArray<ClipContact> Contacts { get; }

    /// <summary>Words a game looks clips up by.</summary>
    public ImmutableArray<string> Tags { get; }

    /// <summary>How each bone points in the stance the turns are from, or none for the one that people share.</summary>
    public ImmutableArray<ClipStance> Stance { get; }

    /// <summary>How fast whoever was recorded went, in metres a second: the way from start to end over the time it took.</summary>
    public float Speed => (Roots[^1].Place - Roots[0].Place).Length() * HipHeight / Seconds;

    /// <summary>How fast they turned to their left, in radians a second.</summary>
    public float TurnRate => (Roots[^1].Heading - Roots[0].Heading) / Seconds;

    /// <summary>A bone's turn from the shared stance at a key, in the body's own axes.</summary>
    /// <param name="bone">Into <see cref="Bones"/>.</param>
    /// <param name="key">From 0 to <see cref="Keys"/> - 1.</param>
    public Quaternion Turn(int bone, int key)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)bone, (uint)Bones.Length, nameof(bone));
        return _turns[(key * Bones.Length) + bone];
    }

    /// <summary>Whether a file is a cooked clip, by its first bytes.</summary>
    public static bool IsClip(ReadOnlySpan<byte> file) => file.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(file) == Magic;

    /// <summary>The clip as a file's bytes: the same clip always gives the same ones.</summary>
    public byte[] ToBytes()
    {
        var names = Bones.Concat(Tags).Select(Encoding.UTF8.GetBytes).ToArray();
        var file = new byte[HeaderLength + names.Sum(static name => 1 + name.Length) + (Stance.Length * StanceLength) + (Keys * RootLength) + (Contacts.Length * ContactLength) + (_turns.Length * TurnLength)];
        var at = 0;
        Unsigned(Magic);
        Unsigned(Version);
        Unsigned((uint)Bones.Length);
        Unsigned((uint)Keys);
        Unsigned((uint)Contacts.Length);
        Unsigned((uint)Tags.Length);
        Unsigned(IsLoop ? 1u : 0);
        Single(Seconds);
        Single(HipHeight);
        Unsigned(Stance.IsEmpty ? 0 : HasStance);
        foreach (var name in names)
        {
            file[at++] = (byte)name.Length;
            name.CopyTo(file, at);
            at += name.Length;
        }

        foreach (var stands in Stance)
        {
            Single(stands.Way.X);
            Single(stands.Way.Y);
            Single(stands.Way.Z);
            Unsigned((uint)(stands.Next + 1));
        }

        foreach (var root in Roots)
        {
            Single(root.Place.X);
            Single(root.Place.Y);
            Single(root.Heading);
            Single(root.Hips.X);
            Single(root.Hips.Y);
            Single(root.Hips.Z);
        }

        foreach (var contact in Contacts)
        {
            Unsigned((uint)contact.Bone);
            Single(contact.Lands);
            Single(contact.Lifts);
        }

        foreach (var turn in _turns)
        {
            // The same turn either way round; one of them, so that equal clips have equal bytes.
            var q = turn.W < 0 ? -turn : turn;
            Short(q.X);
            Short(q.Y);
            Short(q.Z);
            Short(q.W);
        }

        return file;

        void Unsigned(uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at), value);
            at += 4;
        }

        void Single(float value)
        {
            BinaryPrimitives.WriteSingleLittleEndian(file.AsSpan(at), value);
            at += 4;
        }

        void Short(float value)
        {
            BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(at), (short)Math.Round(Math.Clamp(value, -1, 1) * short.MaxValue));
            at += 2;
        }
    }

    /// <summary>Reads and checks a cooked clip.</summary>
    /// <param name="file">The file's bytes.</param>
    /// <param name="clip">The clip, or null.</param>
    /// <param name="problem">What is wrong with the file, or null.</param>
    /// <returns>Whether it is a sound clip.</returns>
    public static bool TryRead(ReadOnlySpan<byte> file, [NotNullWhen(true)] out ClipFile? clip, [NotNullWhen(false)] out string? problem)
    {
        clip = null;
        if (file.Length < HeaderLength || !IsClip(file))
        {
            problem = $"Not a cooked clip: {file.Length} bytes without its header.";
            return false;
        }

        var version = Unsigned(file, 4);
        if (version != Version)
        {
            problem = $"Clip format version {version}; this reader knows {Version}. Cook it again.";
            return false;
        }

        var (bones, keys, contacts, tags, loop) = (Unsigned(file, 8), Unsigned(file, 12), Unsigned(file, 16), Unsigned(file, 20), Unsigned(file, 24));
        var stands = Unsigned(file, 36);
        if (bones is 0 or > MaxBones || keys is < 2 or > MaxKeys || contacts > MaxContacts || tags > MaxTags || loop > 1 || stands > HasStance)
        {
            problem = $"The header names {bones} bones, {keys} keys, {contacts} contacts and {tags} tags, or a flag it doesn't know: out of range.";
            return false;
        }

        // The names have lengths of their own; all behind them follows from the counts.
        var at = HeaderLength;
        var names = new string[bones + tags];
        for (var i = 0; i < names.Length; i++)
        {
            if (at >= file.Length || file.Length - at - 1 < file[at])
            {
                problem = $"Name {i} runs past the end of the file.";
                return false;
            }

            names[i] = Encoding.UTF8.GetString(file.Slice(at + 1, file[at]));
            at += 1 + file[at];
        }

        var expected = at + ((long)stands * bones * StanceLength) + ((long)keys * RootLength) + ((long)contacts * ContactLength) + ((long)keys * bones * TurnLength);
        if (file.Length != expected)
        {
            problem = $"The file has {file.Length} bytes where its counts ask for {expected}.";
            return false;
        }

        var stance = ImmutableArray.CreateBuilder<ClipStance>((int)(stands * bones));
        for (var i = 0; i < stance.Capacity; i++, at += StanceLength)
        {
            stance.Add(new ClipStance(new Vector3(Single(file, at), Single(file, at + 4), Single(file, at + 8)), (int)Math.Min(Unsigned(file, at + 12), int.MaxValue) - 1));
        }

        var roots = ImmutableArray.CreateBuilder<ClipRoot>((int)keys);
        for (var i = 0; i < keys; i++, at += RootLength)
        {
            roots.Add(new ClipRoot(new Vector2(Single(file, at), Single(file, at + 4)), Single(file, at + 8), new Vector3(Single(file, at + 12), Single(file, at + 16), Single(file, at + 20))));
        }

        var grounds = ImmutableArray.CreateBuilder<ClipContact>((int)contacts);
        for (var i = 0; i < contacts; i++, at += ContactLength)
        {
            grounds.Add(new ClipContact((int)Math.Min(Unsigned(file, at), int.MaxValue), Single(file, at + 4), Single(file, at + 8)));
        }

        var turns = new Quaternion[keys * bones];
        for (var i = 0; i < turns.Length; i++, at += TurnLength)
        {
            var turn = new Quaternion(Short(file, at), Short(file, at + 2), Short(file, at + 4), Short(file, at + 6));
            if (turn.LengthSquared() is not (> 0.98f and < 1.02f))
            {
                problem = $"Turn {i} is no turn.";
                return false;
            }

            turns[i] = Quaternion.Normalize(turn);
        }

        var read = new ClipFile([.. names[..(int)bones]], turns, roots.MoveToImmutable(), Single(file, 28), loop == 1, Single(file, 32), grounds.MoveToImmutable(), [.. names[(int)bones..]], stance.MoveToImmutable(), false);
        problem = read.Problem();
        clip = problem is null ? read : null;
        return problem is null;
    }

    private static uint Unsigned(ReadOnlySpan<byte> file, int at) => BinaryPrimitives.ReadUInt32LittleEndian(file[at..]);

    private static float Single(ReadOnlySpan<byte> file, int at) => BinaryPrimitives.ReadSingleLittleEndian(file[at..]);

    private static float Short(ReadOnlySpan<byte> file, int at) => BinaryPrimitives.ReadInt16LittleEndian(file[at..]) / (float)short.MaxValue;

    // What breaks a rule, or null.
    private string? Problem()
    {
        if (Bones.IsDefaultOrEmpty || Bones.Length > MaxBones || Roots.IsDefault || Keys is < 2 or > MaxKeys)
        {
            return $"A clip moves 1 to {MaxBones} bones over 2 to {MaxKeys} keys.";
        }

        if (_turns.Length != Bones.Length * Keys)
        {
            return $"{Bones.Length} bones over {Keys} keys need {Bones.Length * Keys} turns, not {_turns.Length}.";
        }

        if (!(Seconds > 0 && Seconds < 1e5f) || !(HipHeight > 1e-3f && HipHeight < 1e3f))
        {
            return $"A clip takes longer than 0 s, and hips are above the ground; not {Seconds} s and {HipHeight} m.";
        }

        if (Tags.Length > MaxTags || Contacts.Length > MaxContacts)
        {
            return $"A clip has at most {MaxTags} tags and {MaxContacts} contacts.";
        }

        foreach (var name in Bones.Concat(Tags))
        {
            if (string.IsNullOrEmpty(name) || Encoding.UTF8.GetByteCount(name) > MaxNameLength || name.Contains('\uFFFD', StringComparison.Ordinal))
            {
                return $"'{name}' is no name: bones and tags have 1 to {MaxNameLength} bytes of UTF-8.";
            }
        }

        if (Bones.Distinct(StringComparer.Ordinal).Count() != Bones.Length)
        {
            return "Two bones have the same name.";
        }

        if (Stance.Length != 0 && Stance.Length != Bones.Length)
        {
            return $"A stance says how each of the {Bones.Length} bones points, not {Stance.Length}.";
        }

        for (var i = 0; i < Stance.Length; i++)
        {
            var (way, next) = Stance[i];
            if (next < -1 || next >= Bones.Length || next == i || (next < 0 ? way != default : !(Math.Abs(way.Length() - 1) < 1e-3f)))
            {
                return $"{Bones[i]} points nowhere in the stance: a way of length 1 to another bone, or none.";
            }
        }

        foreach (var root in Roots)
        {
            if (!(root.Place.Length() < 1e6f) || !(Math.Abs(root.Heading) < 1e4f) || !(root.Hips.Length() < 1e3f))
            {
                return "A place of the body is out of range or not a number.";
            }
        }

        foreach (var turn in _turns)
        {
            if (turn.LengthSquared() is not (> 0.98f and < 1.02f))
            {
                return "A turn is not of length 1.";
            }
        }

        var last = float.NegativeInfinity;
        foreach (var contact in Contacts)
        {
            if ((uint)contact.Bone >= (uint)Bones.Length || !(contact.Lands >= Math.Max(0, last)) || !(contact.Lands <= Seconds)
                || !(contact.Lifts > contact.Lands) || !(contact.Lifts <= (IsLoop ? contact.Lands + Seconds : Seconds)))
            {
                return $"{contact}: a foot is one of the bones, lands within the clip, in order, and lifts after that.";
            }

            last = contact.Lands;
        }

        return null;
    }
}
