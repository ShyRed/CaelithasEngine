using Brutal.JoltApi;

namespace CaelithasEngine.Physics;

/// <summary>Jolt's own process-wide state: its allocator and its table of types.</summary>
/// <remarks>Started by the first scene and never ended, as Jolt has one of each per process and a worker may still be
/// building a shape when the last scene goes. Every handle the binding returns carries a reference of its own: dispose it
/// once, and never add one.</remarks>
internal static class JoltLibrary
{
    private static readonly Lazy<bool> Started = new(Start);

    public static void EnsureStarted() => _ = Started.Value;

    private static bool Start()
    {
        Jolt.RegisterDefaultAllocator();
        if (!Jolt.VerifyJoltVersionID())
        {
            throw new InvalidOperationException("The native Jolt library is another version than its binding. Make Ahwoo.BRUTAL.Jolt and Ahwoo.BRUTAL.Jolt.Native the same version, and remove older copies of it beside the program.");
        }

        var configuration = Jolt.GetConfigurationString().ToString16();
        if (!configuration.StartsWith("Single precision", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Expected a single-precision Jolt, which the binding is made for, but this one is: {configuration}");
        }

        Factory.Instance = Factory.Create();
        Jolt.RegisterTypes();
        return true;
    }
}
