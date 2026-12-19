using System.Reflection;
using Xunit.v3;

[assembly: CaelithasEngine.Tests.Common.GpuTestLock]

namespace CaelithasEngine.Tests.Common;

/// <summary>
/// Lets one test process at a time on this machine use the GPU: before its first test with the <c>Gpu</c> trait, a test
/// process takes a machine-wide lock and holds it until it exits. Headless tests never wait for it.
/// </summary>
/// <remarks>
/// A whole-solution <c>dotnet test</c> runs test projects at once, and two worktrees may run theirs at the same time;
/// GPU tests sharing a GPU failed validation and goldens (docs/design/testing-and-ci.md, "Keeping it fast"). The lock
/// is a named mutex, owned by a thread of its own because a mutex belongs to the thread that took it. A process that
/// dies holding it abandons it, and the next one takes it over.
/// <para>
/// xUnit runs constructors, field initialisers and class, collection and assembly fixtures before this attribute, so a
/// <c>Gpu</c> test starts its GPU device and window inside the test method, never in one of those.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class GpuTestLockAttribute : BeforeAfterTestAttribute
{
    // Per user, across sessions and terminals: Linux scopes an unprefixed name to the terminal's session.
    private const string Name = "CaelithasEngine.GpuTests";

    // One wait covers every holder ahead of this process, up to every GPU test project of another run, so a wait this
    // long means a stuck holder. It is one deadline for the process: after it, the remaining Gpu tests fail at once.
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(60);

    private static readonly ManualResetEventSlim Held = new();
    private static readonly ManualResetEventSlim Exiting = new();
    private static readonly Lock Gate = new();
    private static Thread? holder;
    private static DateTimeOffset deadline;
    private static Exception? failure;

    public override void Before(MethodInfo methodUnderTest, IXunitTest test)
    {
        if (!test.Traits.TryGetValue("Category", out var categories) || !categories.Contains("Gpu"))
        {
            return;
        }

        lock (Gate)
        {
            if (holder is null)
            {
                deadline = TimeProvider.System.GetUtcNow() + Patience;
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Exiting.Set();
                holder = new Thread(Hold) { IsBackground = true, Name = "GPU test lock" };
                holder.Start();
            }
        }

        var left = deadline - TimeProvider.System.GetUtcNow();
        if (!Held.Wait(left > TimeSpan.Zero ? left : TimeSpan.Zero, TestContext.Current.CancellationToken))
        {
            throw new TimeoutException(
                $"Another test process held the GPU test lock for {Patience.TotalMinutes} minutes. Close other " +
                "dotnet test runs that use the GPU, or end the stuck test process.");
        }

        if (failure is not null)
        {
            throw new InvalidOperationException($"The GPU test lock '{Name}' could not be taken.", failure);
        }
    }

    private static void Hold()
    {
        Mutex mutex;
        try
        {
            mutex = new Mutex(false, Name, new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false }, out _);
            try
            {
                mutex.WaitOne();
            }
            catch (AbandonedMutexException)
            {
                // Its holder died without releasing it; this thread owns it now.
            }
        }
#pragma warning disable CA1031 // Any failure to take the lock is reported by the Gpu tests, not by a crashed process.
        catch (Exception e)
#pragma warning restore CA1031
        {
            failure = e;
            Held.Set();
            return;
        }

        using (mutex)
        {
            Held.Set();
            Exiting.Wait();
            mutex.ReleaseMutex();
        }
    }
}
