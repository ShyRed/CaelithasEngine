using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace CaelithasEngine.Generators.Tests;

public sealed class ComponentIdGeneratorTests
{
    // Declarations inside namespace Game, the component to check, and its id. The ids are golden: saves and packets
    // carry them, so a change here breaks every save.
    public static TheoryData<string, string, uint> Ids() => new()
    {
        { "[Component] public partial struct Position { public float X; }", "Position", 0x52125328 },
        { "namespace Combat { [Component] public partial record struct Health(int Value); }", "Health", 0xf9a8e6a9 },
        { "[Component(\"Game.Combat.Health\")] public readonly partial struct HitPoints { public readonly int Value; }", "HitPoints", 0xf9a8e6a9 },
        { "public partial class Outer { [Component] internal partial struct Velocity; }", "Velocity", 0x1ce113f3 },
    };

    // Declarations inside namespace Game, text every CE0007 message must contain, and how many there are.
    public static TheoryData<string, string, int> Problems() => new()
    {
        { "[Component] public partial struct A; [Component(\"Game.A\")] public partial struct B;", "the same stable id", 2 },
        { "[Component(\"Clash6918\")] public partial struct A; [Component(\"Clash1380004\")] public partial struct B;", "the same stable id 0x45b910ee", 2 },
        { "[Component] public partial struct Pair<T> { public T Value; }", "is generic", 1 },
        { "public partial class Outer<T> { [Component] public partial struct Inner; }", "is generic", 1 },
        { "[Component(\"\")] public partial struct Blank;", "empty key", 1 },
    };

    [Theory]
    [MemberData(nameof(Ids))]
    public void Component_GetsTheStableIdOfItsKey(string declarations, string component, uint expected)
    {
        var (reported, generated) = AnalyzerHarness.Generate(new ComponentIdGenerator(), Source(declarations));

        Assert.Empty(reported);
        var match = Regex.Match(generated, $@"struct {component} : [\s\S]*?ComponentId => new\(0x(?<id>[0-9a-f]{{8}})u\)");
        Assert.True(match.Success, "No id generated for " + component + ":" + Environment.NewLine + generated);
        Assert.Equal(expected, uint.Parse(match.Groups["id"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    [Theory]
    [MemberData(nameof(Problems))]
    public void ComponentWithoutAStableId_IsReported(string declarations, string expected, int count)
    {
        var (reported, _) = AnalyzerHarness.Generate(new ComponentIdGenerator(), Source(declarations));

        Assert.Equal(count, reported.Length);
        Assert.All(reported, diagnostic =>
        {
            Assert.Equal((ComponentIdGenerator.DiagnosticId, DiagnosticSeverity.Error), (diagnostic.Id, diagnostic.Severity));
            Assert.Contains(expected, diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        });
    }

    private static string Source(string declarations) => $$"""
        using CaelithasEngine.Core.Entities;

        namespace Game
        {
            {{declarations}}
        }
        """;
}
