namespace CaelithasEngine.Rendering.Tests.Screenshots;

// Screenshot goldens, kept per renderer under Goldens/<renderer>/<name>.png (docs/design/testing-and-ci.md, "Screenshot
// goldens"). The renderer is the driver's first word, such as llvmpipe or nvidia: CI compares lavapipe with lavapipe
// only, and a GPU without goldens only gets its screenshot saved for a person to look at.
internal static class Goldens
{
    // The renderers CI must have goldens for.
    private static readonly string[] Required = ["llvmpipe"];

    // CAELITHAS_GOLDENS_CAPTURE=1, set by the gpu-tests workflow's capture mode only (docs/design/ci-pipeline.md,
    // "Capturing goldens"): a missing or differing golden is saved and logged instead of failing, so one run captures
    // every golden of a test. Never set for a run that verifies goldens.
    private static readonly bool Capture = Environment.GetEnvironmentVariable("CAELITHAS_GOLDENS_CAPTURE") == "1";

    // The test project whose goldens these are: the test host is named after it.
    private static string Project => System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "<the test project>";

    // The renderer key of a driver name from the timing report, such as "llvmpipe Mesa 26.2.4 (LLVM 20.1.8)".
    public static string RendererOf(string driver) => driver.Split(' ', 2)[0].ToLowerInvariant();

    // Passes when the screenshot matches the renderer's golden: no channel more than 16/255 off, and at most 0.1% of
    // pixels more than 2/255 off (docs/research/screenshots.md section 1). For renderer goldens, which draw fixture
    // content (Fixtures/README.md). On a mismatch, or without a golden, the screenshot is saved under
    // artifacts/screenshots/<renderer>/ for the nightly to upload, and again at its golden's path under
    // artifacts/goldens/, which CI uploads as the goldens artefact. In capture mode it is recorded, not failed.
    public static void AssertMatches(string actualPath, string renderer, string name) => Check(actualPath, renderer, name, null);

    // Passes when FLIP finds the screenshot within bound of the renderer's golden, the Drift Bound unless the test names
    // its own. For scene goldens of sample content: single-Frame fixed scenes that draw Generator art, whose Visual
    // Output may drift as float maths does (docs/design/testing-and-ci.md, "Screenshot goldens"). None yet: the camera
    // stops have no scene goldens (the maintainer, 2026-12-19). 8-bit pictures only: a 16-bit one fails, in capture
    // mode too. Saved and captured as AssertMatches.
    public static void AssertLooksLike(string actualPath, string renderer, string name, FlipBound? bound = null) =>
        Check(actualPath, renderer, name, bound ?? FlipBound.Drift);

    // Passes when two screenshots of one run match within the golden tolerance, as the same scene from different places must.
    public static void AssertAlike(string actualPath, string expectedPath, string what)
    {
        var actual = PngImage.Read(actualPath);
        var expected = PngImage.Read(expectedPath);
        AssertSameShape(actual, expected);
        var (within, detail) = Verdict(actual, expected, null);
        Assert.True(within, $"{what}: {detail}.");
    }

    private static void Check(string actualPath, string renderer, string name, FlipBound? flip)
    {
        var golden = Path.Combine(AppContext.BaseDirectory, "Goldens", renderer, name + ".png");
        var actual = PngImage.Read(actualPath);
        if (Capture)
        {
            Record(actualPath, actual, golden, renderer, name, flip);
            return;
        }

        if (!File.Exists(golden))
        {
            var saved = Save(actualPath, renderer, name);
            Assert.False(
                Required.Contains(renderer),
                $"No golden {renderer}/{name}.png. Check {saved} by eye, then copy it to tests/{Project}/Goldens/{renderer}/.");
            TestContext.Current.TestOutputHelper?.WriteLine($"No goldens for {renderer}: the screenshot is at {saved} for a person to check.");
            return;
        }

        var expected = PngImage.Read(golden);
        AssertSameShape(actual, expected);
        var (within, detail) = Verdict(actual, expected, flip);
        if (!within)
        {
            var saved = Save(actualPath, renderer, name);
            Assert.Fail($"{name} differs from the {renderer} golden in tests/{Project}/Goldens: {detail}. The screenshot is at {saved}.");
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{name} matches the {renderer} golden: {detail}.");
    }

    // Capture mode: saves a screenshot that has no golden or differs from it, as Check would fail on, and logs it.
    private static void Record(string actualPath, PngImage actual, string golden, string renderer, string name, FlipBound? flip)
    {
        string why;
        if (!File.Exists(golden))
        {
            why = "no golden";
        }
        else
        {
            var expected = PngImage.Read(golden);
            if (!SameShape(actual, expected))
            {
                why = $"the golden is {expected.Width} x {expected.Height} at {expected.BitDepth} bits";
            }
            else
            {
                var (within, detail) = Verdict(actual, expected, flip);
                if (within)
                {
                    TestContext.Current.TestOutputHelper?.WriteLine($"{name} matches the {renderer} golden: {detail}.");
                    return;
                }

                why = detail;
            }
        }

        var saved = Save(actualPath, renderer, name);
        TestContext.Current.TestOutputHelper?.WriteLine($"Captured {renderer}/{name}.png ({why}): {saved}");
    }

    // Whether two pictures of one shape match, by the pixel rule or within a FLIP bound, and the numbers that say so.
    private static (bool Within, string Detail) Verdict(PngImage actual, PngImage expected, FlipBound? flip)
    {
        if (flip is { } bound)
        {
            var map = Flip.Compare(Rgba8(expected), Rgba8(actual), actual.Width, actual.Height);
            return (bound.Holds(map), bound.Describe(map));
        }

        var (far, worst) = Compare(actual, expected);
        return (Within(actual, far, worst), $"{far} pixels off by more than 2/255 (at most {Allowed(actual)} allowed), the worst channel by {worst} of {actual.Max}");
    }

    // A picture as FLIP takes it: 8-bit sRGB RGBA rows from the top.
    private static byte[] Rgba8(PngImage image)
    {
        if (image.BitDepth != 8 || image.Channels < 3)
        {
            Assert.Fail($"FLIP compares 8-bit RGB or RGBA pictures; this one has {image.Channels} channels at {image.BitDepth} bits.");
        }

        var pixels = new byte[image.Width * image.Height * 4];
        for (var p = 0; p < image.Width * image.Height; p++)
        {
            for (var c = 0; c < 3; c++)
            {
                pixels[(p * 4) + c] = (byte)image.Samples[(p * image.Channels) + c];
            }

            pixels[(p * 4) + 3] = 255;
        }

        return pixels;
    }

    // The golden rule: at most 0.1% of pixels more than 2/255 off, and no channel more than 16/255 off.
    private static bool Within(PngImage actual, int far, int worst) =>
        far <= Allowed(actual) && worst <= 16 * (actual.Max / 255);

    private static int Allowed(PngImage actual) => actual.Width * actual.Height / 1000;

    private static bool SameShape(PngImage actual, PngImage expected) =>
        (actual.Width, actual.Height, actual.BitDepth, actual.Channels) == (expected.Width, expected.Height, expected.BitDepth, expected.Channels);

    private static void AssertSameShape(PngImage actual, PngImage expected)
    {
        if (!SameShape(actual, expected))
        {
            Assert.Fail(
                $"The screenshot is {actual.Width} x {actual.Height} at {actual.BitDepth} bits, " +
                $"the golden {expected.Width} x {expected.Height} at {expected.BitDepth} bits.");
        }
    }

    // How many pixels differ by more than 2/255 in any channel, and the largest channel difference.
    private static (int Far, int Worst) Compare(PngImage actual, PngImage expected)
    {
        var near = 2 * (actual.Max / 255);
        var far = 0;
        var worst = 0;
        for (var pixel = 0; pixel < actual.Width * actual.Height; pixel++)
        {
            var off = 0;
            for (var c = 0; c < actual.Channels; c++)
            {
                var index = (pixel * actual.Channels) + c;
                off = Math.Max(off, Math.Abs(actual.Samples[index] - expected.Samples[index]));
            }

            far += off > near ? 1 : 0;
            worst = Math.Max(worst, off);
        }

        return (far, worst);
    }

    private static string Save(string actualPath, string renderer, string name)
    {
        var folder = AppContext.BaseDirectory;
        while (folder is not null && Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)) != "artifacts")
        {
            folder = Path.GetDirectoryName(folder.TrimEnd(Path.DirectorySeparatorChar));
        }

        var target = Path.Combine(folder ?? Path.GetTempPath(), "screenshots", renderer, name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(actualPath, target, overwrite: true);

        // The same file at its golden's path in the repository, so `gh run download <run> -n goldens` puts it in place.
        var inRepository = Path.Combine(folder ?? Path.GetTempPath(), "goldens", "tests", Project, "Goldens", renderer, name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(inRepository)!);
        File.Copy(actualPath, inRepository, overwrite: true);
        return target;
    }
}
