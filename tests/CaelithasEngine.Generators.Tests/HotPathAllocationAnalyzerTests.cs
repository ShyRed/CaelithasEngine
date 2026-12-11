namespace CaelithasEngine.Generators.Tests;

public sealed class HotPathAllocationAnalyzerTests
{
    // Every row is the body of a [HotPath] method; the expected text must appear in a CE0002 message, or null for none.
    public static TheoryData<string, string?> Bodies() => new()
    {
        { "var x = new List<int>();", "'new List'" },
        { "var x = new Widget();", "'new Widget'" },
        { "var x = new { A = i };", "anonymous object" },
        { "var x = new int[8];", "An array" },
        { "int[] x = [1, 2, i];", "collection expression" },
        { "var x = list.Where(n => n > 1).ToList();", "LINQ" },
        { "var x = from n in list select n;", "LINQ" },
        { "Func<int> f = () => i;", "capturing lambda" },
        { "Func<int> f = () => _field;", "capturing lambda" },
        { "Func<int> f = Local; int Local() => i;", "capturing local function" },
        { "Func<int> f = Instance;", "instance method" },
        { "object x = i;", "Boxing a 'Int32'" },
        { "Take(i);", "Boxing" },
        { "Many(1, 2, 3);", "params array" },
        { "var x = s + i;", "String concatenation" },
        { "s += \"x\";", "String concatenation" },
        { "var x = $\"{i}\";", "interpolated string" },
        { "Console.Write($\"{i}\");", "interpolated string" },
        { "var x = string.Format(\"{0}\", s);", "string.Format" },
        { "var x = string.Join(\",\", list);", "string.Join" },
        { "Func<Task> f = async () => await Task.Yield();", "async lambda" },

        { "var x = i + 1; Span<int> buffer = stackalloc int[4]; buffer.Clear();", null },
        { "var x = new Point(i, i); var y = new Span<int>(); var z = default(Point);", null },
        { "Func<int, int> f = static n => n + 1;", null },
        { "Func<int, int> f = n => n + 1;", null },
        { "Func<int> f = Static;", null },
        { "Many();", null },
        { "ManySpan(1, 2, 3);", null },
        { "Span<int> x = [1, 2, 3];", null },
        { "const string c = \"a\"; var x = \"a\" + c; var y = $\"{c}\";", null },
        { "System.Diagnostics.Debug.Assert(i > 0, $\"{i}\");", null },
        { "if (i < 0) throw new ArgumentException($\"bad {i}\" + s);", null },
        { "Local(); int Local() => i;", null },
    };

    public static TheoryData<string, int> Marks() => new()
    {
        { "[HotPath] void M() { var x = new Widget(); }", 1 },
        { "[HotPath] class C { void M() { var x = new Widget(); } class Inner { void N() { var y = new Widget(); } } }", 2 },
        { "[HotPath] int P => new Widget().GetHashCode();", 1 },
        { "int P { [HotPath] get => new Widget().GetHashCode(); }", 1 },
        { "[HotPath] C() { var x = new Widget(); }", 1 },
        { "[HotPath] async Task M() { await Task.Yield(); }", 1 },
        { "void M() { var x = new Widget(); }", 0 },
        { "void M() { } [HotPath] void N() { }", 0 },
    };

    [Theory]
    [MemberData(nameof(Bodies))]
    public async Task HotPathMethod_Reports_AllocationsAndOnlyAllocations(string body, string? expected)
    {
        var source = $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            using CaelithasEngine.Core.Analysis;

            public sealed class Widget { }
            public readonly record struct Point(int X, int Y);

            public class C
            {
                private int _field;
                private static int Static() => 1;
                private int Instance() => _field;
                private static void Take(object o) { }
                private static void Many(params int[] values) { }
                private static void ManySpan(params ReadOnlySpan<int> values) { }

                [HotPath]
                public void M(int i, string s, List<int> list)
                {
                    {{body}}
                }
            }
            """;

        var diagnostics = await AnalyzerHarness.RunAsync(new HotPathAllocationAnalyzer(), source);

        var messages = string.Join(Environment.NewLine, diagnostics.Select(d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)));
        if (expected is null)
        {
            Assert.True(diagnostics.IsEmpty, messages);
        }
        else
        {
            Assert.Contains(expected, messages);
        }
    }

    [Theory]
    [MemberData(nameof(Marks))]
    public async Task Marks_Decide_WhichCodeIsChecked(string members, int expected)
    {
        var source = $$"""
            using System.Threading.Tasks;
            using CaelithasEngine.Core.Analysis;

            public sealed class Widget { }

            {{(members.StartsWith("[HotPath] class", StringComparison.Ordinal) ? members : "public class C { " + members + " }")}}
            """;

        var diagnostics = await AnalyzerHarness.RunAsync(new HotPathAllocationAnalyzer(), source);

        Assert.Equal(expected, diagnostics.Length);
    }
}
