using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Tests.Devices;

// What a Crash Report says the GPU was at, from the marks it wrote until it stopped.
public sealed class GpuTrailTests
{
    // How many of its six marks each Frame's GPU work wrote, in the order it wrote them: "r2" reached the second pass,
    // "f1" finished the first. The third Frame reuses the first one's slot, whose old marks must not count.
    [Theory]
    [InlineData("r1 f1 r2 f2 r3 f3", "r1 f1 r2", "Frame 11: finished. Frame 12: finished uploads, was in shadows")]
    [InlineData("r1 f1 r2 r3", "", "Frame 11: finished uploads, was in shadows, views. Frame 12: not begun")]
    [InlineData("r1 f1", "", "Frame 11: finished uploads, had not begun shadows. Frame 12: not begun")]
    [InlineData("r1", "", "Frame 11: was in uploads. Frame 12: not begun")]
    [InlineData("f2", "", "Frame 11: finished shadows, had not begun views. Frame 12: not begun")]
    [InlineData("poison", "poison", "Frame 11: not begun. Frame 12: not begun")]
    public void Describe_NamesThePassesBegunButNotFinishedOfEachFrameInFlight(string eleventh, string twelfth, string expected)
    {
        var trail = new GpuTrail();
        var marks = new int[GpuTrail.Marks];
        Run(10, "r1 f1 r2 f2 r3 f3");
        Run(11, eleventh);
        Run(12, twelfth);

        Assert.Equal(expected, trail.Describe(marks));

        // An upload on its own queue shows only while it is not done.
        trail.Begin(GpuMarkQueue.Uploads, 0, 12);
        marks[GpuTrail.Place(GpuMarkQueue.Uploads, 0)] = trail.Enter(GpuMarkQueue.Uploads, 0, "copies");
        Assert.Equal(expected + ". Uploads of Frame 12: was in copies", trail.Describe(marks));
        marks[GpuTrail.Place(GpuMarkQueue.Uploads, 0) + 1] = trail.Leave(GpuMarkQueue.Uploads, 0);
        Assert.Equal(expected, trail.Describe(marks));

        // More steps than have names, such as many Views': the Frame is not finished before its last one is.
        trail.Begin(GpuMarkQueue.Frame, 0, 13);
        for (var step = 0; step < 300; step++)
        {
            marks[GpuTrail.Place(GpuMarkQueue.Frame, 0) + 1] = trail.Leave(GpuMarkQueue.Frame, 0);
            marks[GpuTrail.Place(GpuMarkQueue.Frame, 0)] = trail.Enter(GpuMarkQueue.Frame, 0, "views");
        }

        Assert.EndsWith("Frame 13: finished a later step, was in a later step", trail.Describe(marks), StringComparison.Ordinal);

        void Run(int frame, string written)
        {
            var slot = frame % 2;
            var place = GpuTrail.Place(GpuMarkQueue.Frame, slot);
            var byName = new Dictionary<string, (int Place, int Mark)>();
            trail.Begin(GpuMarkQueue.Frame, slot, frame);
            string[] passes = ["uploads", "shadows", "views"];
            for (var pass = 1; pass <= passes.Length; pass++)
            {
                byName[$"r{pass}"] = (place, trail.Enter(GpuMarkQueue.Frame, slot, passes[pass - 1]));
                byName[$"f{pass}"] = (place + 1, trail.Leave(GpuMarkQueue.Frame, slot));
            }

            byName["poison"] = (place, unchecked((int)0xCDCDCDCD));
            foreach (var name in written.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                marks[byName[name].Place] = byName[name].Mark;
            }
        }
    }
}
