using System.Globalization;
using CaelithasEngine.Generators.CodeFixes;

namespace CaelithasEngine.Generators.Tests;

public sealed class DeterminismAnalyzerTests
{
    // Every row is the body of a [Deterministic] method; the expected text must appear in a CE0003 message, or null for none.
    public static TheoryData<string, string?> Bodies() => new()
    {
        { "var x = Math.Sin(d);", "Math.Sin" },
        { "var x = MathF.Pow(f, f);", "MathF.Pow" },
        { "var x = Math.FusedMultiplyAdd(d, d, d);", "FusedMultiplyAdd" },
        { "var x = double.Exp(d);", "Double.Exp" },
        { "Func<double, double> g = Math.Log;", "Math.Log" },
        { "var x = new Random(42).Next();", "Random" },
        { "var x = Random.Shared.NextDouble();", "Random" },
        { "var x = Guid.NewGuid();", "Guid.NewGuid" },
        { "var x = DateTime.UtcNow;", "DateTime.UtcNow" },
        { "var x = DateTimeOffset.Now;", "DateTimeOffset.Now" },
        { "var x = Environment.TickCount64;", "TickCount64" },
        { "var x = Stopwatch.GetTimestamp();", "Stopwatch" },
        { "var x = time.GetUtcNow();", "TimeProvider" },
        { "var x = s.GetHashCode();", "String.GetHashCode" },
        { "var x = HashCode.Combine(1, 2);", "HashCode" },
        { "var x = new Widget().GetHashCode();", "Object.GetHashCode" },
        { "foreach (var pair in map) { }", "Enumerating a 'Dictionary'" },
        { "foreach (var key in map.Keys) { }", "Enumerating a 'KeyCollection'" },
        { "foreach (var n in set) { }", "Enumerating a 'HashSet'" },
        { "foreach (var pair in (IReadOnlyDictionary<int, int>)map) { }", "Enumerating a 'IReadOnlyDictionary'" },

        { "var x = Math.Sqrt(d) + Math.Floor(d) + Math.Abs(d) + Math.Min(d, d) + Math.Clamp(d, 0, 1) + MathF.Ceiling(f);", null },
        { "var x = Math.Round(d) + double.Sqrt(d);", null },
        { "var x = time.TimestampFrequency; var y = 1 + 2;", null },
        { "foreach (var pair in sorted) { } foreach (var n in list) { }", null },
        { "var x = map[1]; var y = set.Contains(2); var z = map.Count;", null },
    };

    public static TheoryData<string, int> Marks() => new()
    {
        { "[Deterministic] void M() { var x = Math.Sin(1.0); }", 1 },
        { "[Deterministic] class C { void M() { var x = Math.Sin(1.0); } class Inner { void N() { var y = Math.Cos(1.0); } } }", 2 },
        { "[Deterministic] double P => Math.Sin(1.0);", 1 },
        { "void M() { var x = Math.Sin(1.0); }", 0 },
        { "[HotPath] void M() { var x = Math.Sin(1.0); }", 0 },

        // [VisualOutput] opts out (ADR 0029): silent inside it, firing beside it; the nearest mark decides.
        { "[Deterministic] class C { [VisualOutput] void M() { var x = Math.Sin(1.0); } void N() { var y = Math.Cos(1.0); } }", 1 },
        { "[Deterministic] class C { [VisualOutput] double P => Math.Sin(1.0); [VisualOutput] C() { var x = Math.Exp(1.0); } }", 0 },
        { "[Deterministic] class C { [VisualOutput] class Leaves { void M() { var x = Math.Sin(1.0); } [Deterministic] void N() { var y = Math.Cos(1.0); } } }", 1 },
        { "[Deterministic] class C { [VisualOutput] void M() { Func<double, double> f = d => Math.Sin(d); double L(double d) => Math.Cos(d); } }", 0 },
        { "[VisualOutput] void M() { var x = Math.Sin(1.0); }", 0 },
    };

    // Each row: a [Deterministic] method body, the body after the CE0003 fix, and how many diagnostics remain. Fixing one
    // diagnostic at a time and Fix All give the same body.
    public static TheoryData<string, string, int> Fixes() => new()
    {
        { "var x = Math.Sin(d);", "var x = DetMath.Sin(d);", 0 },
        { "var x = Math.Pow(d, Math.Exp(d)) + Math.Cosh(d);", "var x = DetMath.Pow(d, DetMath.Exp(d)) + DetMath.Cosh(d);", 0 },
        { "var x = double.Atan2(d, d) * System.Math.Asin(d);", "var x = DetMath.Atan2(d, d) * DetMath.Asin(d);", 0 },
        { "float x = MathF.Sinh(MathF.Log(f));", "float x = (float)DetMath.Sinh((float)DetMath.Log(f));", 0 },
        { "var s = MathF.Sin(f).ToString();", "var s = ((float)DetMath.Sin(f)).ToString();", 0 },
        { "var x = Sqrt(Cos(d)) + Sin(d);", "var x = Sqrt(DetMath.Cos(d)) + DetMath.Sin(d);", 0 }, // using static System.Math
        { "var x = Math.Sin(a: d);", "var x = Math.Sin(a: d);", 1 }, // DetMath names its parameter x
        { "Func<double, double> g = Math.Log;", "Func<double, double> g = DetMath.Log;", 0 },
        { "var x = Math.Tan(d) + Math.Log(d, 2.0);", "var x = Math.Tan(d) + Math.Log(d, 2.0);", 2 },
        { "var x = new Random(1).Next();", "var x = new Random(1).Next();", 2 },
    };

    [Theory]
    [MemberData(nameof(Fixes))]
    public async Task CodeFix_Rewrites_MathFunctionsThatDetMathHas(string body, string expected, int remaining)
    {
        foreach (var (hasUsing, fixAll) in ((bool, bool)[])[(false, false), (true, false), (false, true)])
        {
            var source = $$"""
                using System;
                using static System.Math;
                using CaelithasEngine.Core.Analysis;
                {{(hasUsing ? "using CaelithasEngine.Core.Maths;" : "")}}

                public class C
                {
                    [Deterministic]
                    public void M(double d, float f)
                    {
                        {{body}}
                    }
                }
                """;

            var (fixedSource, diagnostics) = await AnalyzerHarness.FixAsync(new DeterminismAnalyzer(), new DeterminismCodeFix(), source, fixAll);

            Assert.Contains(expected, fixedSource, StringComparison.Ordinal);
            Assert.Equal(remaining, diagnostics.Length);
            var usings = fixedSource.Split("using CaelithasEngine.Core.Maths;").Length - 1;
            Assert.Equal(hasUsing || body != expected ? 1 : 0, usings);
        }
    }

    [Theory]
    [MemberData(nameof(Bodies))]
    public async Task DeterministicMethod_Reports_NonDeterministicApisAndOnlyThose(string body, string? expected)
    {
        var source = $$"""
            using System;
            using System.Collections.Generic;
            using System.Diagnostics;
            using CaelithasEngine.Core.Analysis;

            public sealed class Widget { }

            public class C
            {
                [Deterministic]
                public void M(double d, float f, string s, TimeProvider time, Dictionary<int, int> map, HashSet<int> set, SortedDictionary<int, int> sorted, List<int> list)
                {
                    {{body}}
                }
            }
            """;

        var diagnostics = await AnalyzerHarness.RunAsync(new DeterminismAnalyzer(), source);

        var messages = string.Join(Environment.NewLine, diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture)));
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
            using System;
            using CaelithasEngine.Core.Analysis;

            {{(members.StartsWith("[Deterministic] class", StringComparison.Ordinal) ? members : "public class C { " + members + " }")}}
            """;

        var diagnostics = await AnalyzerHarness.RunAsync(new DeterminismAnalyzer(), source);

        Assert.Equal(expected, diagnostics.Length);
    }
}
