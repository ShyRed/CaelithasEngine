using System.Reflection;

namespace CaelithasEngine.Architecture.Tests;

/// <summary>
/// Enforces the package layers in docs/design/architecture.md ("Package layers"): headless packages never reference
/// client packages or device-bound BRUTAL bindings, and nothing references the Editor or a backend adapter.
/// </summary>
public sealed class PackageLayeringTests
{
    private static readonly string[] HeadlessPackages =
    [
        "CaelithasEngine.Core", "CaelithasEngine.Universe", "CaelithasEngine.Animation", "CaelithasEngine.Procedural", "CaelithasEngine.Physics",
        "CaelithasEngine.Networking", "CaelithasEngine.Networking.RakNet", "CaelithasEngine.Gameplay",
        "CaelithasEngine.AI", "CaelithasEngine.Testing", "CaelithasEngine.Generators", "CaelithasEngine.Generators.CodeFixes",

        // Not a package, but a headless tool: Preview draws with its own CPU rasteriser, never Rendering.
        "CaelithasEngine.Preview",
    ];

    private static readonly string[] ClientOnlyAssemblies =
    [
        "CaelithasEngine.Platform", "CaelithasEngine.Rendering", "CaelithasEngine.Rendering.Fsr", "CaelithasEngine.Audio", "CaelithasEngine.Audio.OpenAL",
        "CaelithasEngine.UI", "CaelithasEngine.XR", "CaelithasEngine.Editor",
        "Brutal.Vulkan", "Brutal.Vulkan.Abstractions", "Brutal.Vulkan.Vma", "Brutal.Glfw", "Brutal.Sdl", "Brutal.ImGui",
        "Brutal.ImGui.Backends", "Brutal.OpenAl", "Brutal.Fmod", "Brutal.OpenGl",
    ];

    private static readonly string[] NeverReferenced =
    [
        "CaelithasEngine.Editor", "CaelithasEngine.Networking.RakNet", "CaelithasEngine.Audio.OpenAL", "CaelithasEngine.Rendering.Fsr",
    ];

    public static TheoryData<string> AllPackages() => new(HeadlessPackages.Concat(
    [
        "CaelithasEngine.Platform", "CaelithasEngine.Rendering", "CaelithasEngine.Rendering.Fsr", "CaelithasEngine.Audio", "CaelithasEngine.Audio.OpenAL",
        "CaelithasEngine.UI", "CaelithasEngine.XR", "CaelithasEngine.Editor",
    ]));

    public static TheoryData<string> Headless() => new(HeadlessPackages);

    [Theory]
    [MemberData(nameof(Headless))]
    public void HeadlessPackage_References_NoClientAssemblies(string package)
    {
        var offending = ReferencesOf(package).Intersect(ClientOnlyAssemblies).ToArray();

        Assert.True(offending.Length == 0, $"{package} is headless but references {string.Join(", ", offending)}.");
    }

    [Theory]
    [MemberData(nameof(AllPackages))]
    public void Package_References_NoEditorOrBackendAdapter(string package)
    {
        var offending = ReferencesOf(package).Intersect(NeverReferenced).ToArray();

        Assert.True(offending.Length == 0, $"{package} references {string.Join(", ", offending)}, which only apps may reference.");
    }

    private static IEnumerable<string> ReferencesOf(string package) =>
        Assembly.Load(package).GetReferencedAssemblies().Select(name => name.Name ?? string.Empty);
}
