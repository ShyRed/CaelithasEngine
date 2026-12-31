using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Animation.Tests;

public sealed class LooseGarmentTests
{
    private const double Radius = 6_371_000;

    // The same tunic on a slim person and a broad one, and on two crossed sticks. All through walks and runs with bends, a stop and a turn on the spot, half of
    // it with an arm raised for a torch, nothing it hides comes through it: from there the way out of the body always meets cloth. What it hides isn't drawn, so a
    // place that did come through would be a hole. A scarf does the same on a head, and mouth and chin lie behind it.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("slim", "tunic", 0.2)]
    [InlineData("broad", "tunic", 0.2)]
    [InlineData("scarecrow", "tunic", 0.2)]
    [InlineData("broad", "scarf", 0.02)]
    [InlineData("slim", "cape", 0.001)]
    [InlineData("broad", "cape", 0.001)]
    [InlineData("scarecrow", "cape", 0.001)]
    [InlineData("slim", "hood", 0.02)]
    [InlineData("broad", "hood", 0.02)]
    public void Loose_cloth_keeps_what_it_hides_inside_through_walks_and_runs(string who, string what, double least)
    {
        var (form, human) = who == "scarecrow" ? (Sticks(), null) : Person(who);
        var tunic = new GarmentTailor(Garment.Tunic, form, Seed.From(5));
        var tailor = what switch
        {
            "scarf" => new GarmentTailor(Garment.Scarf, form, Seed.From(5)),
            "cape" => new GarmentTailor(Garment.Cape, form, Seed.From(6), tunic),
            "hood" => new GarmentTailor(Garment.Hood, form, Seed.From(6), tunic),
            _ => tunic,
        };
        var cloth = MeshDraft.Take(new GenScratch(32 << 20), 40_000, 120_000);
        tailor.Lay(ref cloth, level: 0);
        var level = cloth.ToDetailLevel();
        var hidden = Enumerable.Range(0, form.Points.Length).Where(tailor.Hides).ToArray();
        Assert.True(hidden.Length > least * form.Points.Length, $"{who}, {what}: {hidden.Length} of {form.Points.Length} points are hidden");
        if (what == "scarf")
        {
            var atRest = new Grid(Posed(level.Vertices, level.Weights, form.Joints, Rest(form)), level.Indices);
            var face = form.Points.Where(at => at.Y > human!.EyeHeight - 0.11f && at.Y < human.EyeHeight - 0.055f && Math.Abs(at.X) < 0.03f && at.Z > 0.1f).ToArray();
            Assert.True(face.Length > 20 && Array.TrueForAll(face, at => atRest.Meets(at, Vector3.UnitZ, 0.2f)), $"{who}: a mouth of {face.Length} points shows");
        }

        var (worst, through) = ("", new Dictionary<string, int>());
        foreach (var (pose, bones) in human is null ? [("at rest", Rest(form))] : Poses(human))
        {
            var places = Posed(level.Vertices, level.Weights, form.Joints, bones);
            var grid = new Grid(places, level.Indices);
            foreach (var point in hidden)
            {
                var at = Moved(form.Points[point], form.Weights[point], form.Joints, bones);
                var bone = form.Weights[point][0].Bone;

                // Out of the body: away from the bone it hangs on.
                var next = Array.FindIndex(form.Names.All.ToArray(), name => name == Next(form.Names.All[bone]));
                var (from, to) = (bones[bone].Position, next < 0 ? bones[bone].Position + Vector3.UnitY : bones[next].Position);
                var along = Vector3.Normalize(to - from);
                var way = Vector3.Normalize(at - from - (along * Vector3.Dot(at - from, along)));

                // That way may lead down a sleeve and out at its cuff, where an elbow is bent sharply: then nearly all round the place there is cloth. What comes through has the open
                // on one side, and what lies behind a hole sees it wide.
                if (!grid.Meets(at - (way * 0.002f), way, 0.4f) && OpenRound(grid, at) > 0.05f)
                {
                    through[form.Names.All[bone]] = through.GetValueOrDefault(form.Names.All[bone]) + 1;
                    worst = $"{pose}: {at} on {form.Names.All[bone]}";
                }
            }
        }

        Assert.True(through.Count == 0, $"{who}, {what}: places come through on {string.Join(", ", through)}, such as {worst}");
    }

    // The share of all directions from a place in which there is no cloth within 40 cm.
    private static float OpenRound(Grid grid, Vector3 at)
    {
        const int Directions = 400;
        var open = 0;
        for (var i = 0; i < Directions; i++)
        {
            // Evenly over a sphere, along a spiral.
            var up = 1 - ((i + 0.5f) * 2 / Directions);
            var (sin, cos) = MathF.SinCos(i * 2.399963f);
            open += grid.Meets(at, new Vector3(MathF.Sqrt(1 - (up * up)) * cos, MathF.Sqrt(1 - (up * up)) * sin, up), 0.4f) ? 0 : 1;
        }

        return open / (float)Directions;
    }

    // A piece that would give a mesh of nothing is refused as soon as somebody asks for it, before a key is made of it, and by what is wrong with it.
    [Fact]
    public void A_broken_piece_is_refused_by_name()
    {
        var trunk = Garment.Tunic.Wraps[0];
        foreach (var (what, broken) in ((string, GarmentWrap)[])[("Pulls", trunk with { Pulls = default }), ("Pulls", trunk with { Pulls = [new(1, 0, Reach: 0, 0.01f)] }), ("Creased", trunk with { Creased = (0, 0) }), ("Material", trunk with { Material = HumanMeshGenerator.Eyes }), ("Peak", trunk with { Peak = -0.1f }), ("Peak", trunk with { Peak = float.PositiveInfinity })])
        {
            var look = HumanLook.Traveller with { Wears = [Garment.Tunic with { Wraps = [broken] }] };
            var fault = Assert.Throws<ArgumentException>(() => new HumanMeshGenerator().Key(new HumanMeshRecipe(HumanRecipe.From(1.7f, Seed.From(1)), look)));
            Assert.Contains(what, fault.Message, StringComparison.Ordinal);
        }
    }

    private static (GarmentForm Form, Human? Human) Person(string who)
    {
        var recipe = who == "slim"
            ? HumanRecipe.From(1.55f, Seed.From(3)) with { Male = 0, Muscle = 0.35f, Weight = 0.2f }
            : HumanRecipe.From(1.85f, Seed.From(4)) with { Male = 1, Muscle = 0.85f, Weight = 0.65f, Shoulders = 1.06f };
        var human = new HumanGenerator().Generate(recipe, new GenContext(new GenScratch(0)));
        var level = new HumanMeshGenerator().Generate(new HumanMeshRecipe(recipe, HumanLook.Traveller with { Wears = [.. HumanLook.Traveller.Wears.Where(static garment => garment is TightGarment)] }), new GenContext(new GenScratch(64 << 20))).Levels[0];

        // Each place once: where two pieces of a texture meet, the mesh has it twice.
        var points = level.Vertices.ToArray().Zip(level.Weights.ToArray(), static (vertex, weights) => (vertex.Position, Weights: weights)).Distinct().ToArray();
        return (new GarmentForm([.. points.Select(static point => point.Position)], [.. points.Select(static point => point.Weights)], human.Names, human.Skeleton.Joints), human);
    }

    // A pole and a crossbar, as thick as an arm, with the names of a person's bones where cloth asks for them.
    private static GarmentForm Sticks()
    {
        ImmutableArray<(string Name, Vector3 Joint)> bones =
        [
            (HumanoidBones.Hips, new(0, 0.95f, 0)), (HumanoidBones.Spine, new(0, 1, 0)), (HumanoidBones.Chest, new(0, 1.1f, 0)), (HumanoidBones.UpperChest, new(0, 1.3f, 0)), (HumanoidBones.Neck, new(0, 1.5f, 0)),
            (HumanoidBones.LeftUpperLeg, new(0.02f, 0.9f, 0)), (HumanoidBones.LeftLowerLeg, new(0.02f, 0.5f, 0)), (HumanoidBones.RightUpperLeg, new(-0.02f, 0.9f, 0)), (HumanoidBones.RightLowerLeg, new(-0.02f, 0.5f, 0)),
            (HumanoidBones.LeftShoulder, new(0.04f, 1.42f, 0)), (HumanoidBones.LeftUpperArm, new(0.18f, 1.42f, 0)), (HumanoidBones.LeftLowerArm, new(0.45f, 1.42f, 0)), (HumanoidBones.LeftHand, new(0.7f, 1.42f, 0)),
            (HumanoidBones.RightShoulder, new(-0.04f, 1.42f, 0)), (HumanoidBones.RightUpperArm, new(-0.18f, 1.42f, 0)), (HumanoidBones.RightLowerArm, new(-0.45f, 1.42f, 0)), (HumanoidBones.RightHand, new(-0.7f, 1.42f, 0)),
        ];
        var (points, weights) = (ImmutableArray.CreateBuilder<Vector3>(), ImmutableArray.CreateBuilder<BoneWeights>());
        Stick(new(0, 0.3f, 0), new(0, 1.55f, 0), Vector3.UnitX, ["hips", "spine", "chest", "upperChest", "neck", "leftUpperLeg", "rightUpperLeg"]);
        Stick(new(-0.75f, 1.42f, 0), new(0.75f, 1.42f, 0), Vector3.UnitY, ["leftShoulder", "leftUpperArm", "leftLowerArm", "rightShoulder", "rightUpperArm", "rightLowerArm"]);
        return new GarmentForm(points.ToImmutable(), weights.ToImmutable(), new BoneNames([.. bones.Select(static bone => bone.Name)]), [.. bones.Select(static bone => bone.Joint)]);

        void Stick(Vector3 from, Vector3 to, Vector3 side, string[] on)
        {
            for (var i = 0; i <= 80; i++)
            {
                var middle = Vector3.Lerp(from, to, i / 80f);
                var nearest = on.MinBy(name => bones.First(bone => bone.Name == name) is var bone && Vector3.Distance(bone.Joint, middle) is var far ? far : 0)!;
                for (var a = 0; a < 16; a++)
                {
                    // Not where one stick goes through the other: that is no skin.
                    var (sin, cos) = MathF.SinCos(a * MathF.Tau / 16);
                    var at = middle + (0.04f * ((side * cos) + (Vector3.UnitZ * sin)));
                    if (side == Vector3.UnitX ? new Vector2(at.Y - 1.42f, at.Z).Length() < 0.045f : new Vector2(at.X, at.Z).Length() < 0.045f)
                    {
                        continue;
                    }

                    points.Add(at);
                    weights.Add(BoneWeights.On(bones.Select(static bone => bone.Name).ToList().IndexOf(nearest)));
                }
            }
        }
    }

    // Of the gait's own walk, and of the recorded walk and run at their paces and as fast as a player goes: a run swings the thighs far back and bends the elbows.
    private static List<(string Name, BoneTransform[] Bones)> Poses(Human human)
    {
        var ground = new HillySurface(Radius, height: 0, length: 22);
        var torch = new ClipDraft("torch", seconds: 1).Turn(HumanoidBones.RightUpperArm, 0, Quaternion.CreateFromYawPitchRoll(0, -0.9f, -0.5f)).Turn(HumanoidBones.RightLowerArm, 0, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -1.5f)).Build();
        var poses = new List<(string, BoneTransform[])>();
        foreach (var (speed, isRecorded) in ((double, bool)[])[(human.Gait.Speed, false), (1.4, true), (3, true), (3.5, true)])
        {
            var driver = isRecorded ? new GaitDriver(human.Skeleton, StrideClipsTests.Strides(human.Skeleton, human.Names)) : new GaitDriver(human.Skeleton, human.Gait);
            var layers = new PoseLayers(human.Skeleton, human.Names);
            var arm = layers.Add(HumanoidBones.RightUpperArm);
            var walk = new GaitDriverTests.Walk(Radius, speed);
            for (var frame = 0; frame < 720; frame++)
            {
                const double Seconds = 1 / 60.0;
                driver.Advance(ground, walk.Next(frame, Seconds), Seconds);
                if (frame == 300)
                {
                    arm.Play(torch);
                }

                layers.Apply(driver.Pose, Seconds);
                if (frame > 100 && frame % 19 == 0)
                {
                    poses.Add(($"{(isRecorded ? "recorded, " : "")}{speed:F1} m/s, Frame {frame}", driver.Pose.Bones.ToArray()));
                }
            }
        }

        return poses;
    }

    private static BoneTransform[] Rest(GarmentForm form) => [.. form.Joints.Select(static joint => new BoneTransform(joint, Quaternion.Identity))];

    private static string Next(string bone) => bone switch
    {
        _ when bone.EndsWith("UpperLeg", StringComparison.Ordinal) => bone.Replace("Upper", "Lower", StringComparison.Ordinal),
        _ when bone.EndsWith("UpperArm", StringComparison.Ordinal) => bone.Replace("Upper", "Lower", StringComparison.Ordinal),
        _ when bone.EndsWith("LowerArm", StringComparison.Ordinal) => bone.Replace("LowerArm", "Hand", StringComparison.Ordinal),
        _ when bone.EndsWith("Shoulder", StringComparison.Ordinal) => bone.Replace("Shoulder", "UpperArm", StringComparison.Ordinal),
        _ => "",
    };

    private static Vector3[] Posed(ReadOnlySpan<Core.Assets.MeshFileVertex> vertices, ReadOnlySpan<BoneWeights> weights, ImmutableArray<Vector3> joints, BoneTransform[] bones)
    {
        var places = new Vector3[vertices.Length];
        for (var v = 0; v < places.Length; v++)
        {
            places[v] = Moved(vertices[v].Position, weights[v], joints, bones);
        }

        return places;
    }

    private static Vector3 Moved(Vector3 rest, BoneWeights weights, ImmutableArray<Vector3> joints, BoneTransform[] bones)
    {
        var sum = Vector3.Zero;
        for (var k = 0; k < BoneWeights.MaxBones; k++)
        {
            var (bone, share) = weights[k];
            sum += share / (float)BoneWeights.Whole * (bones[bone].Position + Vector3.Transform(rest - joints[bone], bones[bone].Rotation));
        }

        return sum;
    }

    // Triangles by the cells of 6 cm they touch, so that a ray looks only at those on its way.
    private sealed class Grid
    {
        private const float Cell = 0.06f;
        private readonly Vector3[] _places;
        private readonly Dictionary<(int, int, int), List<(int A, int B, int C)>> _cells = [];

        public Grid(Vector3[] places, ReadOnlySpan<uint> indices)
        {
            _places = places;
            for (var i = 0; i < indices.Length; i += 3)
            {
                var (a, b, c) = ((int)indices[i], (int)indices[i + 1], (int)indices[i + 2]);

                // A step of a ray wider, as its steps may pass over a cell's corner.
                var wider = new Vector3(Cell / 4);
                var (low, high) = (At(Vector3.Min(places[a], Vector3.Min(places[b], places[c])) - wider), At(Vector3.Max(places[a], Vector3.Max(places[b], places[c])) + wider));
                for (var x = low.X; x <= high.X; x++)
                {
                    for (var y = low.Y; y <= high.Y; y++)
                    {
                        for (var z = low.Z; z <= high.Z; z++)
                        {
                            (System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_cells, (x, y, z), out _) ??= []).Add((a, b, c));
                        }
                    }
                }
            }
        }

        public bool Meets(Vector3 from, Vector3 way, float most)
        {
            var last = (int.MaxValue, 0, 0);
            for (var far = 0f; far <= most; far += Cell / 4)
            {
                var cell = At(from + (way * far));
                if (cell == last)
                {
                    continue;
                }

                last = cell;
                if (_cells.TryGetValue(cell, out var triangles) && triangles.Exists(t => Hits(from, way, _places[t.A], _places[t.B], _places[t.C], most)))
                {
                    return true;
                }
            }

            return false;
        }

        private static (int X, int Y, int Z) At(Vector3 place) => ((int)MathF.Floor(place.X / Cell), (int)MathF.Floor(place.Y / Cell), (int)MathF.Floor(place.Z / Cell));

        private static bool Hits(Vector3 from, Vector3 way, Vector3 a, Vector3 b, Vector3 c, float most)
        {
            var (ab, ac, to) = (b - a, c - a, from - a);
            var across = Vector3.Cross(way, ac);
            var whole = Vector3.Dot(ab, across);
            if (Math.Abs(whole) < 1e-12f)
            {
                return false;
            }

            var over = Vector3.Cross(to, ab);
            var (u, v, t) = (Vector3.Dot(to, across) / whole, Vector3.Dot(way, over) / whole, Vector3.Dot(ac, over) / whole);
            return u >= -1e-3f && v >= -1e-3f && u + v <= 1.001f && t > 0 && t < most;
        }
    }
}
