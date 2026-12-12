using CaelithasEngine.Fuzz;
using SharpFuzz;

// Runs one fuzz target under AFL++: `afl-fuzz ... -- dotnet CaelithasEngine.Fuzz.dll <target>`. Outside AFL it runs the
// target once on standard input, which replays a crash: `dotnet CaelithasEngine.Fuzz.dll pack < crash`.
if (args.Length != 1 || !FuzzTargets.TryGet(args[0], out var target))
{
    Console.Error.WriteLine($"Usage: CaelithasEngine.Fuzz <target>, where target is one of: {string.Join(", ", FuzzTargets.Names)}.");
    return 2;
}

Fuzzer.OutOfProcess.Run(stream =>
{
    using var bytes = new MemoryStream();
    stream.CopyTo(bytes);
    target(bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
});
return 0;
