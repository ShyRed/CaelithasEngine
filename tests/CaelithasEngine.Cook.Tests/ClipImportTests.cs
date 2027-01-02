using System.Numerics;
using System.Text;
using CaelithasEngine.Core.Assets;
using CsCheck;

namespace CaelithasEngine.Cook.Tests;

/// <summary>The <c>clip</c> importer's behaviours: what a list of clips and the movements beside it cook into, read back through <see cref="ClipFile"/>.</summary>
public sealed class ClipImportTests
{
    // The same walk as a model and as a recording, which differ in names, rest, units, facing and in how still the feet are (WalkingFigure), cooks into the same clip: its turns are those the figure
    // was made with, seen from arms held out, its speed and footfalls too. On the spot it says how fast it would go. And one stride looked for in a longer take is one stride.
    [Theory]
    [InlineData("glb", "\"loop\": true, \"end\": 1.1")]
    [InlineData("glb on the spot", "\"loop\": true, \"end\": 1.1")]
    [InlineData("glb that reaches", "\"loop\": true, \"end\": 1.1")]
    [InlineData("bvh", "\"loop\": true, \"end\": 1.1")]
    [InlineData("bvh", "\"stride\": true")]
    [InlineData("glb", "\"stride\": true, \"start\": 0.3")]
    public void Import_AWalk_GivesTheSameClipFromAnyFile(string file, string how)
    {
        var clip = Clip(file, how);

        Assert.True(clip.IsLoop);
        Assert.Equal(WalkingFigure.Cycle, clip.Seconds, 0.02f);
        Assert.Equal(WalkingFigure.Speed, clip.Speed, 0.03f);
        Assert.Equal(WalkingFigure.Hips, clip.HipHeight, 0.01f);
        Assert.InRange(clip.TurnRate, -0.02f, 0.02f);

        // Ahead is ahead, whichever way the file faces.
        Assert.InRange(Math.Abs(clip.Roots[^1].Place.X), 0, 0.02f);
        Assert.True(clip.Roots[^1].Place.Y > 1);

        // Each foot comes down once, half a stride after the other, for as long as it was made to.
        Assert.Equal(2, clip.Contacts.Length);
        Assert.All(clip.Contacts, contact => Assert.Equal(WalkingFigure.Share * WalkingFigure.Cycle, contact.Lifts - contact.Lands, 0.06f));
        Assert.Equal(WalkingFigure.Cycle / 2, clip.Contacts[1].Lands - clip.Contacts[0].Lands, 0.04f);

        // The left foot lands where the figure's does, at the beginning of its stride, to within three of the looks taken a second however the feet tremble; a stride that was looked for begins there, so when that was is known only as well as a landing is found.
        var landed = clip.Contacts.Single(contact => clip.Bones[contact.Bone] == "leftFoot").Lands;
        Assert.InRange(landed > WalkingFigure.Cycle / 2 ? landed - WalkingFigure.Cycle : landed, -0.05f, 0.05f);
        var starts = how.Contains("stride", StringComparison.Ordinal) ? Enumerable.Range(-10, 15).Select(static i => i * 0.005f) : [0];
        var (off, worst) = starts.Select(start => Farthest(clip, start)).MinBy(static found => found.Off);
        Assert.True(off < 0.06f, $"{worst} is off by {off}.");
        Assert.All(clip.Bones, bone => Assert.Equal(clip.Turn(clip.Bones.IndexOf(bone), 0), clip.Turn(clip.Bones.IndexOf(bone), clip.Keys - 1)));
    }

    // Hips that sway about level, as a swimmer's do, face now a little ahead and now a little back. They go the way their head points, or on their back their feet, all the time.
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Import_WhoLies_GoesTheWayTheyLie(int side)
    {
        var bytes = WalkingFigure.Glb(1.1f, onTheSpot: true, lies: at => side * ((MathF.PI / 2) + (0.15f * MathF.Sin(2 * MathF.PI * at / WalkingFigure.Cycle))));
        var asset = Assert.Single(Import("{ \"source\": \"swim.glb\", \"clips\": { \"swim\": { \"loop\": true } } }", "swim.glb", bytes));
        Assert.True(ClipFile.TryRead(asset.Content, out var clip, out var problem), problem);
        for (var key = 0; key < clip.Keys; key++)
        {
            var head = Vector3.Transform(Vector3.UnitY, clip.Turn(clip.Bones.IndexOf("hips"), key));
            Assert.True(head.Z * side > 0.95f, $"At key {key} their head points {head}.");
        }
    }

    // How far a bone points at most from where the figure's does, as a share of its length, if the clip begins at a time of the figure's.
    private static (float Off, string Worst) Farthest(ClipFile clip, float start)
    {
        // A palm that is down with the arm held out faces the thigh with the arm down, and an arm swings about that very way.
        var palms = ((string, float)[])[("left", 1), ("right", -1)];
        var farthest = palms.SelectMany(palm => Enumerable.Range(0, clip.Keys).Select(key => (Off: Vector3.Distance(new Vector3(-palm.Item2, 0, 0), Vector3.Transform(-Vector3.UnitY, clip.Turn(clip.Bones.IndexOf(palm.Item1 + "Hand"), key))), Worst: $"the {palm.Item1} palm at key {key}"))).MaxBy(static palm => palm.Off);
        foreach (var (ours, theirs, held) in ((string, string, Vector3)[])
            [("leftHand", "hand_l", Vector3.UnitX), ("rightHand", "hand_r", -Vector3.UnitX), ("leftUpperArm", "upperarm_l", Vector3.UnitX), ("rightLowerArm", "lowerarm_r", -Vector3.UnitX), ("leftUpperLeg", "thigh_l", -Vector3.UnitY), ("rightLowerLeg", "calf_r", -Vector3.UnitY), ("chest", "spine_02", Vector3.UnitY)])
        {
            var hangs = held == Vector3.UnitY ? held : -Vector3.UnitY;
            for (var key = 0; key < clip.Keys; key++)
            {
                var expected = Vector3.Transform(hangs, Quaternion.CreateFromAxisAngle(Vector3.UnitX, WalkingFigure.Swing(theirs, start + (key * clip.Seconds / (clip.Keys - 1)))));
                var off = Vector3.Distance(expected, Vector3.Transform(held, clip.Turn(clip.Bones.IndexOf(ours), key)));
                farthest = off > farthest.Off ? (off, $"{ours} at key {key}") : farthest;
            }
        }

        return farthest;
    }

    // A list or a file that can't give what is asked for is refused with a reason that says what to do, and with no other exception.
    [Theory]
    [InlineData("{ \"clips\": { \"a\": {} } }", null, "needs a 'source'")]
    [InlineData("{ \"source\": \"walk.bvh\", \"clips\": { \"a\": { \"lop\": true } } }", null, "Not a valid list of clips")]
    [InlineData("{ \"source\": \"walk.fbx\", \"clips\": { \"a\": {} } }", null, "neither a .glb nor a .bvh")]
    [InlineData("{ \"source\": \"walk.bvh\", \"clips\": { \"A b\": {} } }", null, "can't name a clip")]
    [InlineData("{ \"source\": \"walk.bvh\", \"clips\": { \"a\": { \"movement\": \"Run\" } } }", null, "has no such movement")]
    [InlineData("{ \"source\": \"walk.bvh\", \"clips\": { \"a\": { \"start\": 1, \"end\": 9 } } }", null, "asks for 1.00 to 9.00 s")]
    [InlineData("{ \"source\": \"walk.bvh\", \"clips\": { \"a\": { \"loop\": true, \"end\": 0.5 } } }", null, "that is no loop")]
    [InlineData("{ \"source\": \"walk.bvh\", \"clips\": { \"a\": { \"stride\": true, \"end\": 0.9 } } }", null, "no whole stride")]
    [InlineData("{ \"source\": \"walk.bvh\", \"bones\": \"unreal\", \"clips\": { \"a\": {} } }", null, "'unreal' lacks hips")]
    [InlineData("{ \"source\": \"walk.bvh\", \"boneMap\": { \"hips\": \"Pelvis\" }, \"clips\": { \"a\": {} } }", null, "no such bone")]
    [InlineData("{ \"source\": \"walk.bvh\", \"body\": { \"hips\": \"hips\", \"legs\": [[\"leftUpperLeg\"]] }, \"clips\": { \"a\": {} } }", null, "at least two 'legs'")]
    [InlineData("{ \"source\": \"walk.bvh\", \"body\": { \"hips\": \"hips\", \"low\": 0, \"legs\": [[\"a\", \"b\"], [\"c\", \"d\"]] }, \"clips\": { \"a\": {} } }", null, "'low' is more than 0")]
    [InlineData("{ \"source\": \"walk.bvh\", \"bones\": \"same\", \"body\": { \"hips\": \"trunk\", \"legs\": [[\"a\", \"b\"], [\"c\", \"d\"]] }, \"clips\": { \"a\": {} } }", null, "lacks trunk")]
    [InlineData("{ \"source\": \"walk.bvh\", \"clips\": { \"a\": {} } }", "Frames:\t121>Frames:\t999999999", "bytes behind them hold")]
    [InlineData("{ \"source\": \"walk.bvh\", \"clips\": { \"a\": {} } }", "CHANNELS 3>CHANNELS 7", "0 to 6")]
    [InlineData("{ \"source\": \"walk.bvh\", \"clips\": { \"a\": {} } }", "MOTION>", "is missing at byte")]
    public void Import_WhatCantBe_IsRefusedWithAReason(string list, string? damage, string expected)
    {
        var movements = WalkingFigure.Bvh(2);
        if (damage?.Split('>') is [var old, var changed])
        {
            Assert.Contains(old, movements, StringComparison.Ordinal);
            movements = movements.Replace(old, changed, StringComparison.Ordinal);
        }

        var refused = Assert.Throws<InvalidDataException>(() => Import(list, "walk.bvh", Encoding.UTF8.GetBytes(movements)));

        Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
    }

    // A body with four legs, which the list names by their bones: each hoof's footfall is found, when it lands after the left hind one and for how long it stands, in shares of a stride, as they were traced. In the walk each
    // lands by itself, one side after the other, in the trot two land crosswise at once, in the canter all but two by themselves, the left fore one last. And the clip says how the legs stand that it was traced for, so that another animal can go by it.
    [Theory]
    [InlineData("walk", 1.3f, 0.59f, 0.23f, 0.5f, 0.73f)]
    [InlineData("trot", 3.3f, 0.445f, 0.5f, 0.5f, 0)]
    [InlineData("canter", 4.3f, 0.45f, 0.3f, 0.65f, 0.92f)]
    public void Import_AHorse_FindsTheFootfallsOfAllItsLegs(string gait, float speed, float stands, float leftFore, float rightHind, float rightFore)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "animals");
        var asset = Assert.Single(Import(File.ReadAllText(Path.Combine(folder, $"horse-{gait}.clips")), $"horse-{gait}.bvh", File.ReadAllBytes(Path.Combine(folder, $"horse-{gait}.bvh"))));
        Assert.True(ClipFile.TryRead(asset.Content, out var clip, out var problem), problem);

        Assert.Equal(speed, clip.Speed, 0.05f);
        Assert.Equal(4, clip.Contacts.Length);
        Assert.All(clip.Contacts, contact => Assert.Equal(stands, (contact.Lifts - contact.Lands) / clip.Seconds, 0.07f));
        Assert.Equal(leftFore, After("left foreleg 5"), 0.03f);
        Assert.Equal(rightHind, After("right hind leg 4"), 0.03f);
        Assert.Equal(rightFore, After("right foreleg 5"), 0.03f);

        // The cannon bone of a hind leg hangs nearly straight down, and leads to the foot.
        var stance = clip.Stance[clip.Bones.IndexOf("left hind leg 3")];
        Assert.Equal("left hind leg 4", clip.Bones[stance.Next]);
        Assert.InRange(stance.Way.Y, -1, -0.9f);

        float After(string foot) => ((Lands(foot) - Lands("left hind leg 4") + (1.05f * clip.Seconds)) % clip.Seconds / clip.Seconds) - 0.05f;
        float Lands(string foot) => clip.Contacts.Single(contact => clip.Bones[contact.Bone] == foot).Lands;
    }

    // The committed walk (Assets/clip-seeds) cooks into the same bytes on every machine. A change in them bumps ClipImporter.Version.
    [Fact]
    public void Import_TheCommittedWalk_CooksToTheGoldenBytes()
    {
        var asset = Assert.Single(Import("{ \"source\": \"walk.bvh\", \"clips\": { \"a\": { \"stride\": true } } }", "walk.bvh", Seed()));

        Assert.Equal("697e6d3e6a45f058e2636bdd946b01a4", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(asset.Content).AsSpan(0, 16)));
    }

    // Damage anywhere in a recording cooks or is refused, and nothing else.
    [Fact]
    [Trait("Category", "Fuzz")]
    public void Import_RandomDamage_CooksOrRefusesWithInvalidDataOnly()
    {
        var seed = Seed();
        Gen.Select(Gen.Select(Gen.Int.NonNegative, Gen.Byte).Array[1, 8], Gen.Int[0, 3].SelectMany(static cut => cut == 0 ? Gen.Int[1, 400] : Gen.Const(0))).Sample(damage =>
        {
            var file = seed.ToArray();
            foreach (var (position, value) in damage.Item1)
            {
                file[position % file.Length] = value;
            }

            try
            {
                Import("{ \"source\": \"walk.bvh\", \"clips\": { \"a\": { \"stride\": true } } }", "walk.bvh", file[..^damage.Item2]);
            }
            catch (InvalidDataException)
            {
                // Refused: what a damaged file must do.
            }
        }, iter: 500);
    }

    private static byte[] Seed() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "clip-seeds", "walk.bvh"));

    private static ClipFile Clip(string file, string how)
    {
        var isModel = file.StartsWith("glb", StringComparison.Ordinal);
        var name = isModel ? "walk.glb" : "walk.bvh";
        var content = isModel ? WalkingFigure.Glb(4, file.EndsWith("spot", StringComparison.Ordinal), file.EndsWith("reaches", StringComparison.Ordinal)) : Encoding.UTF8.GetBytes(WalkingFigure.Bvh(4));
        var asset = Assert.Single(Import($"{{ \"source\": \"{name}\", \"clips\": {{ \"walk\": {{ {how} }} }} }}", name, content));
        Assert.Equal("people/moves.walk.clip", asset.Name.Value);
        Assert.True(ClipFile.TryRead(asset.Content, out var clip, out var problem), problem);
        return clip;
    }

    // As Cook does: the list first says what it reads, then gets it.
    private static IReadOnlyList<CookedAsset> Import(string list, string name, byte[] movements)
    {
        var importer = new Clips.ClipImporter();
        var source = new ImportSource(AssetName.Parse("people/moves.clips"), Encoding.UTF8.GetBytes(list), "clips");
        Assert.Equal([AssetName.Parse("people/" + name)], importer.FindDependencies(source));
        var output = new ImportOutput();
        importer.Import(source with { Dependencies = new Dictionary<AssetName, ReadOnlyMemory<byte>> { [AssetName.Parse("people/" + name)] = movements } }, output);
        return output.Assets;
    }
}
