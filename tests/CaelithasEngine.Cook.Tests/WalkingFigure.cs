using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace CaelithasEngine.Cook.Tests;

/// <summary>A made-up person who walks straight ahead, written as the two kinds of file that movements come in, which say the same thing as differently as real ones do.</summary>
/// <remarks>Own work, so nothing recorded has to be in the repository. The hips are 0.9 m up and go evenly; a foot stands for <see cref="Share"/> of a stride, then goes ahead in an arc; arms swing against the legs.</remarks>
internal static class WalkingFigure
{
    public const float Speed = 1.35f;
    public const float Cycle = 1.1f;
    public const float Share = 0.6f;
    public const float Hips = 0.9f;
    private const int Rate = 60;

    // Parent, place at rest with the arms hanging (left; mirrored for the right), and its name in the two files.
    private static readonly (string Unreal, string Biovision, int Parent, Vector3 Place)[] Bones =
    [
        ("pelvis", "Hips", -1, new(0, 0.95f, 0)), ("spine_01", "Chest", 0, new(0, 1.05f, 0)), ("spine_02", "Chest2", 1, new(0, 1.2f, 0)), ("neck_01", "Neck", 2, new(0, 1.45f, 0)), ("head", "Head", 3, new(0, 1.55f, 0)),
        ("upperarm_l", "LeftShoulder", 2, new(0.18f, 1.4f, 0)), ("lowerarm_l", "LeftElbow", 5, new(0.18f, 1.12f, 0)), ("hand_l", "LeftWrist", 6, new(0.18f, 0.87f, 0)),
        ("upperarm_r", "RightShoulder", 2, new(-0.18f, 1.4f, 0)), ("lowerarm_r", "RightElbow", 8, new(-0.18f, 1.12f, 0)), ("hand_r", "RightWrist", 9, new(-0.18f, 0.87f, 0)),
        ("thigh_l", "LeftHip", 0, new(0.09f, Hips, 0)), ("calf_l", "LeftKnee", 11, new(0.09f, 0.49f, 0)), ("foot_l", "LeftAnkle", 12, new(0.09f, 0.08f, 0)), ("ball_l", "LeftToe", 13, new(0.09f, 0, 0.14f)),
        ("thigh_r", "RightHip", 0, new(-0.09f, Hips, 0)), ("calf_r", "RightKnee", 15, new(-0.09f, 0.49f, 0)), ("foot_r", "RightAnkle", 16, new(-0.09f, 0.08f, 0)), ("ball_r", "RightToe", 17, new(-0.09f, 0, 0.14f)),
    ];

    /// <summary>A model in metres that faces +Z, with its arms held out at rest and bones whose own axes lie anyhow.</summary>
    /// <param name="seconds">How long it walks.</param>
    /// <param name="onTheSpot">Whether the ground goes by instead of the body.</param>
    /// <param name="reaches">Whether it stands at rest as somebody recorded may: upper arms sloping down, elbows bent ahead, hands dipped and rolled; and has the knuckles that show where its palms face.</param>
    /// <param name="lies">How far its hips are turned over ahead as it moves, by the time: a quarter turn for a swimmer, who lies on their belly. Null for who goes upright.</param>
    public static byte[] Glb(float seconds, bool onTheSpot = false, bool reaches = false, Func<float, float>? lies = null)
    {
        // Every bone's own axes at rest: another turn for each, as an exporter may have them.
        var own = Bones.Select(static (_, i) => Quaternion.Normalize(new Quaternion(0.3f * i, 0.5f, -0.1f * i, 1))).ToArray();
        var rest = Bones.Select(static bone => Out(bone.Unreal, bone.Place)).ToArray();

        // How each bone is turned at rest from arms held out, and where that brings what hangs on it.
        var held = Bones.Select((_, i) => reaches && IsArm(i, out var side) ? Reaches((i - 5) % 3, side) : Quaternion.Identity).ToArray();
        for (var (i, straight) = (0, rest.ToArray()); i < rest.Length; i++)
        {
            rest[i] = Bones[i].Parent < 0 ? rest[i] : rest[Bones[i].Parent] + Vector3.Transform(straight[i] - straight[Bones[i].Parent], held[Bones[i].Parent]);
        }

        var frames = (int)(seconds * Rate) + 1;
        var data = new List<float>();
        data.AddRange(Enumerable.Range(0, frames).Select(static frame => frame / (float)Rate));
        var (places, turns) = (new List<float>(), new List<float>[Bones.Length]);
        for (var i = 0; i < Bones.Length; i++)
        {
            turns[i] = [];
        }

        for (var frame = 0; frame < frames; frame++)
        {
            var at = frame / (float)Rate;
            places.AddRange([0, Bones[0].Place.Y, onTheSpot ? 0 : Speed * at]);
            var world = new Quaternion[Bones.Length];
            for (var i = 0; i < Bones.Length; i++)
            {
                // From arms held out to arms that hang, then as they swing, then the bone's own axes.
                var down = IsArm(i, out var side) ? Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -side * MathF.PI / 2) : Quaternion.Identity;
                world[i] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, Swing(i, at) + (lies?.Invoke(at) ?? 0)) * down * own[i];
                var turn = Bones[i].Parent < 0 ? world[i] : Quaternion.Conjugate(world[Bones[i].Parent]) * world[i];
                turns[i].AddRange([turn.X, turn.Y, turn.Z, turn.W]);
            }
        }

        data.AddRange(places);
        foreach (var turn in turns)
        {
            data.AddRange(turn);
        }

        var nodes = Bones.Select((bone, i) =>
        {
            var on = bone.Parent;
            var place = on < 0 ? rest[i] : Vector3.Transform(rest[i] - rest[on], Quaternion.Conjugate(held[on] * own[on]));
            var turn = on < 0 ? own[i] : Quaternion.Conjugate(held[on] * own[on]) * held[i] * own[i];
            var children = Enumerable.Range(0, Bones.Length).Where(child => Bones[child].Parent == i).ToArray();
            return new Dictionary<string, object>
            {
                ["name"] = bone.Unreal, ["translation"] = new[] { place.X, place.Y, place.Z }, ["rotation"] = new[] { turn.X, turn.Y, turn.Z, turn.W },
            }.Concat(children.Length > 0 ? [new("children", children)] : Array.Empty<KeyValuePair<string, object>>()).ToDictionary();
        }).ToList();
        foreach (var hand in reaches ? (int[])[7, 10] : [])
        {
            nodes[hand]["children"] = new[] { nodes.Count, nodes.Count + 1 };
            foreach (var (finger, ahead) in ((string, float)[])[("index", 0.022f), ("middle", 0)])
            {
                var place = Vector3.Transform(new Vector3(hand == 7 ? 0.09f : -0.09f, 0, ahead), Quaternion.Conjugate(own[hand]));
                nodes.Add(new Dictionary<string, object> { ["name"] = $"{finger}_01_{(hand == 7 ? 'l' : 'r')}", ["translation"] = new[] { place.X, place.Y, place.Z } });
            }
        }

        var bytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(data)).ToArray();
        var views = new List<object> { View(0, frames), View(frames, frames * 3) };
        var accessors = new List<object> { Accessor(0, "SCALAR"), Accessor(1, "VEC3") };
        for (var i = 0; i < Bones.Length; i++)
        {
            views.Add(View((frames * 4) + (i * frames * 4), frames * 4));
            accessors.Add(Accessor(i + 2, "VEC4"));
        }

        return GltfModels.Glb(
            System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["asset"] = new { version = "2.0" },
                ["buffers"] = new[] { new { byteLength = bytes.Length } },
                ["bufferViews"] = views,
                ["accessors"] = accessors,
                ["nodes"] = nodes,
                ["animations"] = new[]
                {
                    new
                    {
                        name = "Walk",
                        samplers = Enumerable.Range(0, Bones.Length + 1).Select(static i => new { input = 0, output = i + 1 }),
                        channels = Enumerable.Range(0, Bones.Length + 1).Select(static i => new { sampler = i, target = new { node = Math.Max(0, i - 1), path = i == 0 ? "translation" : "rotation" } }),
                    },
                },
            }))!,
            bytes);

        static object View(int from, int count) => new { buffer = 0, byteOffset = from * 4, byteLength = count * 4 };

        object Accessor(int view, string type) => new { bufferView = view, componentType = 5126, count = frames, type };
    }

    /// <summary>A recording in centimetres that goes along +X, with the arms hanging at rest, from somewhere off the origin, whose feet tremble by a few millimetres.</summary>
    public static string Bvh(float seconds)
    {
        var text = new StringBuilder("HIERARCHY\n");
        Joint(0, "ROOT");
        var frames = (int)(seconds * Rate) + 1;
        text.Append(CultureInfo.InvariantCulture, $"MOTION\nFrames:\t{frames}\nFrame Time: {1.0 / Rate:F7}\n");
        for (var frame = 0; frame < frames; frame++)
        {
            var at = frame / (float)Rate;
            var tremble = 0.3f * MathF.Sin(at * 71);
            text.Append(CultureInfo.InvariantCulture, $"{(Speed * at * 100) - 320 + tremble:F4} {(Bones[0].Place.Y * 100) + tremble:F4} 55.5");
            for (var i = 0; i < Bones.Length; i++)
            {
                // Facing +X, what turns about the left turns about -Z.
                var turn = Swing(i, at) - (Bones[i].Parent < 0 ? 0 : Swing(Bones[i].Parent, at));
                text.Append(CultureInfo.InvariantCulture, $" 0 {-turn * 180 / MathF.PI:F4} 0");
            }

            text.Append('\n');
        }

        return text.ToString();

        void Joint(int bone, string word)
        {
            var place = Bones[bone].Place - (Bones[bone].Parent < 0 ? Vector3.Zero : Bones[Bones[bone].Parent].Place);
            text.Append(CultureInfo.InvariantCulture, $"{word} {Bones[bone].Biovision}\n{{\n\tOFFSET {place.Z * 100:F3} {place.Y * 100:F3} {-place.X * 100:F3}\n");
            text.Append(bone == 0 ? "\tCHANNELS 6 Xposition Yposition Zposition Xrotation Zrotation Yrotation\n" : "\tCHANNELS 3 Xrotation Zrotation Yrotation\n");
            var isTip = true;
            for (var child = bone + 1; child < Bones.Length; child++)
            {
                if (Bones[child].Parent == bone)
                {
                    Joint(child, "JOINT");
                    isTip = false;
                }
            }

            text.Append(isTip ? "\tEnd Site\n\t{\n\t\tOFFSET 4.0 0.0 0.0\n\t}\n}\n" : "}\n");
        }
    }

    /// <summary>How far a bone is turned about the body's left at a time, from where it hangs.</summary>
    /// <param name="bone">Its name in the <c>.glb</c>.</param>
    /// <param name="at">When, in seconds; the left foot lands at 0.</param>
    public static float Swing(string bone, float at) => Swing(Array.FindIndex(Bones, entry => entry.Unreal == bone), at);

    private static float Swing(int bone, float at)
    {
        var phase = at / Cycle;
        switch (bone)
        {
            // Arms against the legs of their side; an elbow is bent a little all along.
            case >= 5 and <= 10:
                var arm = 0.4f * MathF.Cos(2 * MathF.PI * (phase + (bone < 8 ? 0 : 0.5f)));
                return bone is 5 or 8 ? arm : arm - 0.35f;
            case >= 11:
                var isLeft = bone < 15;
                var (thigh, shin) = Leg(phase + (isLeft ? 0 : 0.5f));
                return ((bone - 11) % 4) switch { 0 => thigh, 1 => shin, _ => 0 };
            default:
                return bone is 1 or 2 ? 0.05f : 0;
        }
    }

    // Thigh and shin from a foot that stands on the ground, then goes ahead in an arc: two bones of 0.41 m.
    private static (float Thigh, float Shin) Leg(float phase)
    {
        phase -= MathF.Floor(phase);
        var half = Speed * Cycle * Share / 2;
        var air = (phase - Share) / (1 - Share);
        var smooth = air * air * (3 - (2 * air));
        var (ahead, up) = phase < Share ? (half - (Speed * Cycle * phase), 0f) : (-half + (2 * half * smooth), 0.12f * MathF.Sin(MathF.PI * air));
        const float Bone = 0.41f;

        // The hips a little lower than a straight leg would hold them.
        var way = new Vector2(ahead, up - (Hips - 0.08f - 0.06f));
        var reach = Math.Min(way.Length(), (2 * Bone) - 1e-3f);
        var (bend, lean) = (MathF.Acos(reach / (2 * Bone)), MathF.Atan2(way.X, -way.Y));

        // Ahead is a turn against the left axis' own sense.
        return (-(lean + bend), -(lean - bend));
    }

    // Upper arm, forearm or hand, from held out to the side with the palm down.
    private static Quaternion Reaches(int part, int side) => part switch
    {
        0 => About(Vector3.UnitZ, -0.3f * side),
        1 => About(Vector3.UnitX, 0.35f) * About(Vector3.UnitY, -1.5f * side),
        _ => About(Vector3.UnitX, 0.5f) * About(Vector3.UnitY, -1.6f * side) * About(Vector3.UnitX, 0.4f),
    };

    private static Quaternion About(Vector3 axis, float angle) => Quaternion.CreateFromAxisAngle(axis, angle);

    private static bool IsArm(int bone, out int side)
    {
        side = bone < 8 ? 1 : -1;
        return bone is >= 5 and <= 10;
    }

    // Where a bone is with the arms held out.
    private static Vector3 Out(string bone, Vector3 place)
    {
        var index = Array.FindIndex(Bones, entry => entry.Unreal == bone);
        if (!IsArm(index, out var side))
        {
            return place;
        }

        var shoulder = Bones[side > 0 ? 5 : 8].Place;
        return shoulder + new Vector3(side * (shoulder.Y - place.Y), 0, 0);
    }
}
