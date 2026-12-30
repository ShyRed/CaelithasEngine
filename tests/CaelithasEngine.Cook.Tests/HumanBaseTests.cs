using System.Globalization;
using System.Text;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Cook.Tests;

/// <summary><c>Cook --human-base</c> on a small stand-in for MakeHuman's data, and the body the engine ships.</summary>
public sealed class HumanBaseTests : IDisposable
{
    private const string Released = "# This asset was explicitly released as CC0 in september 2020.\n# Copyright (C) 2020 Somebody\n";

    // Every group is a square of four points of its own; the last is the helper that ADR 0027 leaves out.
    private static readonly string[] Groups = ["body", "helper-l-eye", "helper-r-eye", "helper-skirt", "helper-tights", "helper-genital"];

    private readonly TemporaryFolder _folder = new();

    public HumanBaseTests()
    {
        var mesh = new StringBuilder(Released);
        for (var i = 0; i < 4 * Groups.Length; i++)
        {
            mesh.AppendLine(CultureInfo.InvariantCulture, $"v {i % 4 / 2} {(i + 1) % 4 / 2} {i / 4}");
        }

        for (var group = 0; group < Groups.Length; group++)
        {
            var first = (4 * group) + 1;
            mesh.AppendLine(CultureInfo.InvariantCulture, $"g {Groups[group]}\nf {first}/1 {first + 1}/1 {first + 2}/1 {first + 3}/1");
        }

        Write("base.obj", mesh.ToString());
        Write("rigs/default.mhskel", """
            {"license": "CC0", "copyright": "Somebody", "joints": {"a": [0, 1], "b": [2, 3]},
             "bones": {"child": {"parent": "root", "head": "b", "tail": "a"}, "root": {"parent": null, "head": "a", "tail": "b"}}}
            """);
        Write("rigs/default_weights.mhw", """{"license": "CC0", "copyright": "Somebody", "weights": {"root": [[0, 0.25], [20, 1]], "child": [[0, 0.75]]}}""");
        foreach (var sex in (string[])["female", "male"])
        {
            WriteShape($"african-{sex}-young", "0 .3 0 0\n20 1 1 1");
            WriteShape($"asian-{sex}-young", "0 0 .3 0");
            WriteShape($"caucasian-{sex}-young", "0 0 0 .6\n1 0 0 .0001");
            foreach (var muscle in (string[])["min", "average", "max"])
            {
                foreach (var weight in (string[])["min", "average", "max"])
                {
                    WriteShape($"universal-{sex}-young-{muscle}muscle-{weight}weight", muscle == "average" && weight == "average" ? "" : "2 0 -.5 0");
                }
            }
        }
    }

    public void Dispose() => _folder.Dispose();

    private string Data => _folder.Combine("makehuman");

    [Fact]
    public void HumanBase_CleanFolder_PacksWhatIsKeptTheSameEachTime()
    {
        Assert.Equal(0, Run("first", out _));
        Assert.Equal(0, Run("second", out _));
        var bytes = File.ReadAllBytes(_folder.Combine("first", "engine/humans/body.bin"));
        Assert.Equal(bytes, File.ReadAllBytes(_folder.Combine("second", "engine/humans/body.bin")));

        var body = HumanBase.Read(bytes);
        Assert.Equal(["body", "left-eye", "right-eye", "skirt", "tights"], body.Parts.Select(static part => part.Name));
        Assert.Equal(3 * 4 * 5, body.Points.Length); // without the helper's four points
        Assert.Equal(2 * (1 + 8), body.Shapes.Length); // an empty shape is none

        // The even mix of three, in tenths of a millimetre from decimetres, and only what moves.
        var female = body.Shape("female");
        Assert.Equal([0], female.Points);
        Assert.Equal([100, 100, 200], female.Moves);
        Assert.Equal(["root", "child"], body.Bones.Select(static bone => bone.Name));
        Assert.Equal((0, 750), (body.Bones[1].Parent, body.Bones[1].Weights.Single()));

        // Every file it read is in the Provenance beside it.
        var provenance = File.ReadAllText(_folder.Combine("first", "provenance-human-body.json"));
        Assert.All(Directory.GetFiles(Data, "*", SearchOption.AllDirectories), file => Assert.Contains($"\"path\": \"{Path.GetRelativePath(Data, file).Replace('\\', '/')}\"", provenance));
    }

    [Theory]
    [InlineData("base.obj", "# All rights reserved\nv 0 0 0", "doesn't say in its first lines that it was released as CC0")]
    [InlineData("targets/asian-male-young.target", "# basemesh hm08\n0 1 1 1\n# released as CC0", "doesn't say in its first lines that it was released as CC0")]
    [InlineData("rigs/default.mhskel", """{"license": "AGPL3", "bones": {}, "joints": {}}""", "its \"license\" is \"AGPL3\"")]
    [InlineData("targets/genitals/any.target", Released, "no body of files named \"genital\"")]
    [InlineData("targets/Stomach-Pregnant.target", Released, "no body of files named \"pregnan\"")]
    [InlineData("targets/caucasian-male-child.target", Released, "no body of files named \"child\"")]
    [InlineData("targets/african-female-young.target", Released + "0 1 1 1", "isn't made for the base mesh")]
    public void HumanBase_FileThatMayNotBeUsed_IsRefusedAndNothingIsWritten(string name, string content, string expected)
    {
        Write(name, content);
        Assert.Equal(1, Run("out", out var output));
        Assert.Contains(name, output);
        Assert.Contains(expected, output);
        Assert.False(Directory.Exists(_folder.Combine("out")));
    }

    // The body in the package: closed, whole, and without anything ADR 0027 leaves out.
    [Fact]
    public void ShippedBody_IsClosedAndHoldsOnlyWhatIsKept()
    {
        var body = HumanBase.Shared;
        Assert.Equal(["body", "left-eye", "right-eye", "skirt", "tights"], body.Parts.Select(static part => part.Name));
        Assert.Equal(2 * (1 + 8), body.Shapes.Length);
        Assert.Equal(163, body.Bones.Length);

        var quads = body.Part(HumanPart.Body).Quads;
        Assert.Equal(4 * 13_378, quads.Length);
        var edges = new HashSet<(int, int)>();
        for (var i = 0; i < quads.Length; i++)
        {
            Assert.True(edges.Add((quads[i], quads[i % 4 == 3 ? i - 3 : i + 1])), "an edge runs the same way twice");
        }

        Assert.True(edges.All(edge => edges.Contains((edge.Item2, edge.Item1))), "an edge has a face on one side only");
    }

    private void WriteShape(string name, string moves) => Write($"targets/{name}.target", $"{Released}# basemesh hm08\n{moves}\n");

    private void Write(string name, string content)
    {
        var path = Path.Combine(Data, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private int Run(string to, out string output)
    {
        using var writer = new StringWriter();
        var code = CookCommand.Run(["--human-base", Data, "--source", "https://example.org/data", "--out", _folder.Combine(to)], ImporterSet.CreateDefault(), writer);
        output = writer.ToString();
        return code;
    }
}
