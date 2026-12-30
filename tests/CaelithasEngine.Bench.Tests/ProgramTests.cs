namespace CaelithasEngine.Bench.Tests;

#if !DEBUG
// Serial: takes the process's console. The tool refuses to do anything in a Debug build.
[Collection(SerialTests.Name)]
public sealed class ProgramTests
{
    // It crashed on the first benchmark that cleans up after a Setup it never had.
    [Fact]
    public void List_NamesEveryBenchmarkOnce_AndEndsWell()
    {
        var before = Console.Out;
        using var written = new StringWriter();
        Console.SetOut(written);
        try
        {
            Assert.Equal(0, Program.Main(["--list"]));
        }
        finally
        {
            Console.SetOut(before);
        }

        var names = written.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(BenchmarkCatalog.Create().Length, names.Length);
        Assert.Equal(names.Length, names.Distinct().Count());
    }
}
#endif
