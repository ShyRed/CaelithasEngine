using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Cook.Clips;

/// <summary>Which bone of a file is which of ours: a table of names, one for each program or recording such files come from, or a game's own.</summary>
internal static class BoneMap
{
    // Our names, in the order each table lists its own. An empty one is missing there.
    private static readonly string[] Trunk =
        [HumanoidBones.Hips, HumanoidBones.Spine, HumanoidBones.Chest, HumanoidBones.UpperChest, HumanoidBones.Neck, HumanoidBones.Head];

    private static readonly string[] Side =
    [
        "Shoulder", "UpperArm", "LowerArm", "Hand", "UpperLeg", "LowerLeg", "Foot", "Toes",
        "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "IndexProximal", "IndexIntermediate", "IndexDistal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal",
    ];

    // {0} is the side as the table writes it.
    private static readonly (string Name, string Left, string Right, string[] Trunk, string[] Side)[] Tables =
    [
        ("vrm", "left", "right", Trunk, [.. Side.Select(static name => "{0}" + name)]),
        ("unreal", "l", "r", ["pelvis", "spine_01", "spine_02", "spine_03", "neck_01", "head"],
            [
                "clavicle_{0}", "upperarm_{0}", "lowerarm_{0}", "hand_{0}", "thigh_{0}", "calf_{0}", "foot_{0}", "ball_{0}",
                "thumb_01_{0}", "thumb_02_{0}", "thumb_03_{0}", "index_01_{0}", "index_02_{0}", "index_03_{0}", "middle_01_{0}", "middle_02_{0}", "middle_03_{0}",
            ]),
        ("mixamo", "Left", "Right", ["Hips", "Spine", "Spine1", "Spine2", "Neck", "Head"],
            [
                "{0}Shoulder", "{0}Arm", "{0}ForeArm", "{0}Hand", "{0}UpLeg", "{0}Leg", "{0}Foot", "{0}ToeBase",
                "{0}HandThumb1", "{0}HandThumb2", "{0}HandThumb3", "{0}HandIndex1", "{0}HandIndex2", "{0}HandIndex3", "{0}HandMiddle1", "{0}HandMiddle2", "{0}HandMiddle3",
            ]),

        // The same names under a spine that begins one lower, as the motion lab of Ohio State writes them.
        ("tospine", "Left", "Right", ["Hips", "ToSpine", "Spine", "Spine1", "Neck", "Head"],
            ["{0}Shoulder", "{0}Arm", "{0}ForeArm", "{0}Hand", "{0}UpLeg", "{0}Leg", "{0}Foot", "{0}ToeBase"]),

        // Biovision's own, which suits with sensors write: joints by what they are, not bones.
        ("biovision", "Left", "Right", ["Hips", "Chest", "Chest2", "Chest4", "Neck", "Head"],
            ["{0}Collar", "{0}Shoulder", "{0}Elbow", "{0}Wrist", "{0}Hip", "{0}Knee", "{0}Ankle", "{0}Toe"]),
    ];

    /// <summary>The names of the tables.</summary>
    public static IEnumerable<string> Names => Tables.Select(static table => table.Name);

    /// <summary>The name of the map for a file whose bones are called as ours are, with '_' for a space.</summary>
    public const string Same = "same";

    /// <summary>Which of a file's bones each of ours is.</summary>
    /// <param name="bones">The file's bones.</param>
    /// <param name="table">A table by its name; null for the one that fits the most of them.</param>
    /// <param name="own">A game's own: the file's name for each of ours. Then nothing but it is asked.</param>
    /// <param name="body">Whose bones have to be among them.</param>
    /// <returns>Our name and the file's bone, in the file's order.</returns>
    /// <exception cref="InvalidDataException">No table fits, or the map names a bone the file hasn't got.</exception>
    public static IReadOnlyList<(string Ours, int Bone)> Find(string[] bones, string? table, IReadOnlyDictionary<string, string>? own, ClipBody body)
    {
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var twice = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < bones.Length; i++)
        {
            // Some programs put the figure's name before each: mixamorig:Hips.
            var name = bones[i][(bones[i].LastIndexOf(':') + 1)..];
            if (!index.TryAdd(name, i))
            {
                twice.Add(name);
            }
        }

        if (own is null && table == Same)
        {
            var same = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in bones.Where(name => !twice.Contains(name) && !name.EndsWith(" end", StringComparison.Ordinal)))
            {
                same.TryAdd(name.Replace('_', ' '), name);
            }

            own = same;
        }

        if (own is not null)
        {
            var mapped = new List<(string Ours, int Bone)>();
            foreach (var (ours, theirs) in own.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                if (theirs is null || twice.Contains(theirs) || !index.TryGetValue(theirs, out var bone))
                {
                    throw new InvalidDataException($"The bone map calls '{theirs}' {ours}, but the file has no such bone, or two. It has: {List(bones)}.");
                }

                mapped.Add((ours, bone));
            }

            Check(mapped, "The bone map");
            return Sorted(mapped);
        }

        List<(string Ours, int Bone)> best = [];
        var asked = Tables.Where(entry => table is null || entry.Name == table).ToArray();
        if (asked.Length == 0)
        {
            throw new InvalidDataException($"There is no bone map '{table}'; there are {string.Join(", ", Names)}, or write 'boneMap' yourself.");
        }

        foreach (var entry in asked)
        {
            var found = new List<(string Ours, int Bone)>();
            for (var i = 0; i < Trunk.Length; i++)
            {
                Add(Trunk[i], entry.Trunk[i]);
            }

            foreach (var (ours, theirs) in ((string, string)[])[("left", entry.Left), ("right", entry.Right)])
            {
                for (var i = 0; i < entry.Side.Length; i++)
                {
                    Add(ours + Side[i], entry.Side[i].Replace("{0}", theirs, StringComparison.Ordinal));
                }
            }

            best = found.Count > best.Count ? found : best;

            void Add(string ours, string theirs)
            {
                if (index.TryGetValue(theirs, out var bone) && !twice.Contains(theirs))
                {
                    found.Add((ours, bone));
                }
            }
        }

        Check(best, table is null ? $"None of the bone maps ({string.Join(", ", Names)}) fits, the best" : $"The bone map '{table}'");
        return Sorted(best);

        // The hips, then every leg's first bone, every leg's second, and so on.
        IEnumerable<string> Needed() => Enumerable.Range(0, body.Legs!.Max(static leg => leg.Length)).SelectMany(at => body.Legs!.Where(leg => at < leg.Length).Select(leg => leg[at])).Prepend(body.Hips!);

        void Check(List<(string Ours, int Bone)> map, string what)
        {
            // Without these nothing says how high the hips are, which way the body faces and where its feet are.
            var missing = Needed().Where(name => !map.Exists(pair => pair.Ours == name)).ToArray();
            if (missing.Length > 0)
            {
                throw new InvalidDataException($"{what} lacks {string.Join(", ", missing)}. The file has the bones {List(bones)}. Name them with 'boneMap'.");
            }
        }
    }

    private static List<(string Ours, int Bone)> Sorted(List<(string Ours, int Bone)> map) => [.. map.OrderBy(static pair => pair.Bone).ThenBy(static pair => pair.Ours, StringComparer.Ordinal)];

    private static string List(string[] bones) => string.Join(", ", bones.Take(80)) + (bones.Length > 80 ? ", ..." : "");
}
