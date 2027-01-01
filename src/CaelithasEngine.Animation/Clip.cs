using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

/// <summary>A movement made in advance: how some bones turn over a stretch of time.</summary>
/// <remarks>
/// <para>
/// A bone's turn is from its turn at rest, seen from the bone it hangs on. So a clip has no lengths in it, and one of a tall body
/// fits a short one. Bones are known by name: a body without one of them does the rest. How far the hips move is in hip heights, so that a tall body sits down as far as a short one for its size.
/// </para>
/// <para>Keys lie <see cref="KeysPerSecond"/> to the second, or closer in a cooked clip that has more. Any thread may read a clip. Make one with <see cref="ClipDraft"/>.</para>
/// </remarks>
public sealed class Clip
{
    /// <summary>How many keys a second has.</summary>
    public const int KeysPerSecond = 30;

    // A row of turns for each key; a loop's last row is its first again.
    private readonly Quaternion[] _turns;
    private readonly int _keys;

    // Keys to the second: more than usual where a cooked clip has more.
    private readonly double _rate;

    // Where the hips are at each key, from where they are at rest, in hip heights; none where they stay.
    private readonly Vector3[] _hips;

    internal Clip(string name, ImmutableArray<string> bones, bool isLoop, int keys, Quaternion[] turns, Vector3[] hips, double rate = KeysPerSecond)
    {
        (Name, Bones, IsLoop, _keys, _turns, _hips, _rate) = (name, bones, isLoop, keys, turns, hips, rate);
        Seconds = (keys - 1) / rate;
    }

    /// <summary>What it is called.</summary>
    public string Name { get; }

    /// <summary>The bones it moves, by name.</summary>
    public ImmutableArray<string> Bones { get; }

    /// <summary>How long it takes.</summary>
    public double Seconds { get; }

    /// <summary>Whether it begins again at its end; otherwise it holds its last key.</summary>
    public bool IsLoop { get; }

    /// <summary>A cooked clip, fitted to a body: from how its bones lie at rest, whether its arms hang down there or are held out.</summary>
    /// <remarks>Do it once for each body and clip, where the body is made: it takes some microseconds and allocates the clip. Bones that either lacks are left out, and what hangs on one the clip lacks turns as seen from where that stays.</remarks>
    /// <param name="file">The cooked clip. Its length is rounded to whole keys where <see cref="KeysPerSecond"/> are to the second; one with more keeps its own.</param>
    /// <param name="name">What to call it.</param>
    /// <param name="skeleton">The body's bones at rest.</param>
    /// <param name="names">What they are called.</param>
    /// <exception cref="ArgumentException">The clip and the body have no bone in common.</exception>
    public static Clip From(ClipFile file, string name, Skeleton skeleton, BoneNames names)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        var count = skeleton.Bones.Length;
        var bones = skeleton.Bones;
        var toStance = HumanoidStance.TurnsFrom(
            [.. Enumerable.Range(0, count).Select(i => i < names.All.Length ? names.All[i] : "")], [.. bones.Select(static bone => bone.Parent)],
            [.. bones.Select(static bone => new double3(bone.Position.X, bone.Position.Y, bone.Position.Z))]).Select(static turn => new Quaternion((float)turn.X, (float)turn.Y, (float)turn.Z, (float)turn.W)).ToArray();
        var (theirs, moved) = (new int[count], new List<int>());
        for (var i = 0; i < count; i++)
        {
            theirs[i] = i < names.All.Length && names.All[i].Length > 0 ? file.Bones.IndexOf(names.All[i]) : -1;
            toStance[i] = file.Stance.IsEmpty ? toStance[i] : ToStance(i, theirs[i], file, skeleton, names);
            if (theirs[i] >= 0)
            {
                moved.Add(i);
            }
        }

        if (moved.Count == 0)
        {
            throw new ArgumentException($"'{name}' moves {string.Join(", ", file.Bones)}, and the body has none of them.", nameof(file));
        }

        var turns = new Quaternion[file.Keys * moved.Count];
        var now = new Quaternion[count];
        for (var (key, at) = (0, 0); key < file.Keys; key++)
        {
            for (var i = 0; i < count; i++)
            {
                var on = skeleton.Bones[i].Parent < 0 ? Quaternion.Identity : now[skeleton.Bones[i].Parent];
                now[i] = theirs[i] < 0 ? on : Quaternion.Normalize(file.Turn(theirs[i], key) * toStance[i]);
                if (theirs[i] >= 0)
                {
                    turns[at++] = Quaternion.Normalize(Quaternion.Conjugate(on) * now[i]);
                }
            }
        }

        var isUsual = file.Keys == (int)Math.Round((double)file.Seconds * KeysPerSecond) + 1;
        return new Clip(name, [.. moved.Select(i => names.All[i])], file.IsLoop, file.Keys, turns, [.. file.Roots.Select(static root => root.Hips)], isUsual ? KeysPerSecond : (file.Keys - 1) / (double)file.Seconds);
    }

    // The turn from how a bone points at rest to how it points in the stance that a clip brings along.
    private static Quaternion ToStance(int bone, int theirs, ClipFile file, Skeleton skeleton, BoneNames names)
    {
        if (theirs < 0 || file.Stance[theirs] is not { Next: >= 0 } stands || names.IndexOf(file.Bones[stands.Next]) is not (>= 0 and var end))
        {
            return Quaternion.Identity;
        }

        var way = skeleton.Bones[end].Position - skeleton.Bones[bone].Position;
        return way.LengthSquared() < 1e-12f ? Quaternion.Identity : Between(Vector3.Normalize(way), stands.Way);
    }

    // The shortest turn from one way to another.
    private static Quaternion Between(Vector3 way, Vector3 other)
    {
        var dot = Vector3.Dot(way, other);
        return dot > -0.9999f
            ? Quaternion.Normalize(new Quaternion(Vector3.Cross(way, other), 1 + dot))
            : Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI);
    }

    // How a bone is turned at a key.
    internal Quaternion TurnAtKey(int bone, int key) => _turns[(key * Bones.Length) + bone];

    /// <summary>How a bone is turned at a time.</summary>
    /// <param name="bone">Which of <see cref="Bones"/>.</param>
    /// <param name="seconds">When. A loop goes on before its beginning and after its end, any other clip holds still there.</param>
    [HotPath]
    public Quaternion TurnAt(int bone, double seconds)
    {
        var (key, part) = KeyAt(seconds);
        var row = (key * Bones.Length) + bone;
        return Quaternion.Slerp(_turns[row], _turns[row + Bones.Length], part);
    }

    /// <summary>How far the hips are from where they are at rest: to the left, up and ahead, in hip heights.</summary>
    /// <remarks><see cref="PoseLayers"/> leave the hips to the gait; <see cref="BodyStates{T}"/> move them.</remarks>
    /// <param name="seconds">When, as for <see cref="TurnAt"/>.</param>
    [HotPath]
    public Vector3 HipsAt(double seconds)
    {
        if (_hips.Length == 0)
        {
            return default;
        }

        var (key, part) = KeyAt(seconds);
        return Vector3.Lerp(_hips[key], _hips[key + 1], part);
    }

    private (int Key, float Part) KeyAt(double seconds)
    {
        var at = IsLoop ? seconds - (Math.Floor(seconds / Seconds) * Seconds) : Math.Clamp(seconds, 0, Seconds);
        var key = Math.Min((int)(at * _rate), _keys - 2);
        return (key, (float)((at * _rate) - key));
    }
}

/// <summary>Makes a <see cref="Clip"/> of a few poses: say how a bone is turned when, and what lies between is eased.</summary>
/// <example>
/// <code>
/// // A hand that waves, with the arm held up.
/// Clip wave = new ClipDraft("wave", seconds: 0.8, isLoop: true)
///     .Turn(HumanoidBones.RightUpperArm, 0, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -2.4f))
///     .Turn(HumanoidBones.RightLowerArm, 0, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.5f))
///     .Turn(HumanoidBones.RightLowerArm, 0.4, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.4f))
///     .Build();
/// </code>
/// </example>
/// <param name="name">What the clip is called.</param>
/// <param name="seconds">How long it takes; it is rounded to whole keys.</param>
/// <param name="isLoop">Whether it begins again at its end.</param>
public sealed class ClipDraft(string name, double seconds, bool isLoop = false)
{
    private readonly List<string> _bones = [];
    private readonly List<List<(double At, Quaternion Turn)>> _keys = [];
    private readonly List<(double At, Vector3 Place)> _hips = [];

    /// <summary>A bone is turned like this at a time. With one key it holds that turn all along.</summary>
    /// <param name="bone">Its name.</param>
    /// <param name="at">When, from 0 to the clip's length.</param>
    /// <param name="turn">Its turn from rest, seen from the bone it hangs on.</param>
    /// <exception cref="ArgumentOutOfRangeException">The time lies outside the clip, or not after the bone's last one.</exception>
    public ClipDraft Turn(string bone, double at, Quaternion turn)
    {
        ArgumentException.ThrowIfNullOrEmpty(bone);
        var index = _bones.IndexOf(bone);
        if (index < 0)
        {
            index = _bones.Count;
            _bones.Add(bone);
            _keys.Add([]);
        }

        Check(at, _keys[index]);
        _keys[index].Add((at, Quaternion.Normalize(turn)));
        return this;
    }

    /// <summary>The hips are here at a time, as of somebody who sits. With one key they stay there all along.</summary>
    /// <param name="at">When, from 0 to the clip's length.</param>
    /// <param name="place">How far from where they are at rest: to the left, up and ahead, in hip heights, or in metres for a body without legs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The time lies outside the clip, or not after the last one.</exception>
    public ClipDraft Hips(double at, Vector3 place)
    {
        Check(at, _hips);
        _hips.Add((at, place));
        return this;
    }

    private void Check<T>(double at, List<(double At, T)> keys)
    {
        if (!(at >= 0 && at <= seconds) || (keys.Count > 0 && at <= keys[^1].At))
        {
            throw new ArgumentOutOfRangeException(nameof(at), at, $"'{name}' lasts {seconds} s, and the keys of a bone come one after another.");
        }
    }

    /// <summary>The clip.</summary>
    /// <exception cref="InvalidOperationException">It moves nothing, or is shorter than two keys.</exception>
    public Clip Build()
    {
        var count = (int)Math.Round(seconds * Clip.KeysPerSecond) + 1;
        if (_bones.Count + _hips.Count == 0 || !(seconds > 0) || count < 2)
        {
            throw new InvalidOperationException($"'{name}' needs at least one bone that turns or hips that move, and {1.0 / Clip.KeysPerSecond:F3} s.");
        }

        var turns = new Quaternion[count * _bones.Count];
        for (var key = 0; key < count; key++)
        {
            for (var bone = 0; bone < _bones.Count; bone++)
            {
                turns[(key * _bones.Count) + bone] = At(_keys[bone], When(key), Quaternion.Slerp);
            }
        }

        Vector3[] hips = _hips.Count == 0 ? [] : [.. Enumerable.Range(0, count).Select(key => At(_hips, When(key), Vector3.Lerp))];
        return new Clip(name, [.. _bones], isLoop, count, turns, hips);

        double When(int key) => isLoop && key == count - 1 ? 0 : key / (double)Clip.KeysPerSecond;
    }

    private T At<T>(List<(double At, T Turn)> keys, double at, Func<T, T, float, T> between)
    {
        var next = keys.FindIndex(key => key.At > at);
        if (keys.Count == 1 || (!isLoop && next == 0))
        {
            return keys[0].Turn;
        }

        if (!isLoop && next < 0)
        {
            return keys[^1].Turn;
        }

        // Round the end of a loop: from the last key to the first one.
        var (from, to) = (next > 0 ? keys[next - 1] : keys[^1], next < 0 ? keys[0] : keys[next]);
        var (length, since) = (to.At - from.At, at - from.At);
        (length, since) = (length <= 0 ? length + seconds : length, since < 0 ? since + seconds : since);
        var part = since / length;
        return between(from.Turn, to.Turn, (float)(part * part * (3 - (2 * part))));
    }
}
