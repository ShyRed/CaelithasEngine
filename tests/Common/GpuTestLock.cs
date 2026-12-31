using System.Reflection;
using Xunit.v3;

[assembly: CaelithasEngine.Tests.Common.GpuTestLock]

namespace CaelithasEngine.Tests.Common;

/// <summary>
/// Lets one test process at a time on this machine use the GPU: before its first test with the <c>Gpu</c> or
/// <c>LocalGpu</c> trait, a test process takes a machine-wide lock and holds it until it exits. Tests outside the serial
/// collection never wait for it. While the mark of a lost GPU is there (<see cref="GpuLoss"/>), such a test fails instead of
/// starting, and a loss in this process ends it.
/// </summary>
/// <remarks>
/// <para>
/// A whole-solution <c>dotnet test</c> runs test projects at once, and two worktrees may run theirs at the same time;
/// GPU tests sharing a GPU failed validation and goldens (docs/design/running-tests.md, "Keeping it fast"). The lock
/// is a named mutex, owned by a thread of its own because a mutex belongs to the thread that took it. On exit the
/// process releases it; a process that dies holding it abandons it, and the next one takes it over.
/// </para>
/// <para>
/// xUnit runs constructors, field initialisers and class, collection and assembly fixtures before this attribute, so a
/// <c>Gpu</c> test starts its GPU device and window inside the test method, never in one of those.
/// </para>
/// <para>
/// Limits: a test waiting for the lock counts as hung to <c>--hangdump-timeout</c>, so give a waiting run a longer one
/// or none. On Linux the mutex lives under the temporary folder (<c>$TMPDIR</c>), so processes with a different
/// <c>TMPDIR</c>, a private <c>/tmp</c> or another container do not share it. It is per user: on Windows, a lock held
/// by another account's tests fails the <c>Gpu</c> tests with the reason instead of waiting; on Linux it is not shared
/// with them at all. A <c>Gpu</c> test goes in the serial collection, so that a wait holds up only that collection.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class GpuTestLockAttribute : BeforeAfterTestAttribute
{
    // Per user, across sessions and terminals: Linux scopes an unprefixed name to the terminal's session.
    private const string Name = "CaelithasEngine.GpuTests";

    // One wait covers every holder ahead of this process, up to every GPU test project of another run, so a wait this
    // long means a stuck holder. After it, this process's Gpu tests fail at once and it stops queueing for the lock.
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(60);

    // How long exit waits for the release, so the next process normally takes the lock released, not abandoned.
    private static readonly TimeSpan ReleaseOnExit = TimeSpan.FromSeconds(5);

    private static readonly ManualResetEventSlim Settled = new();
    private static readonly ManualResetEventSlim Exiting = new();
    private static readonly ManualResetEventSlim Released = new();
    private static readonly Lock Gate = new();
    private static Thread? holder;
    private static Exception? failure;

    public override void Before(MethodInfo methodUnderTest, IXunitTest test)
    {
        if (!test.Traits.TryGetValue("Category", out var categories) || !(categories.Contains("Gpu") || categories.Contains("LocalGpu")))
        {
            return;
        }

        lock (Gate)
        {
            if (holder is null)
            {
                GpuLoss.Process.Watch();
                AppDomain.CurrentDomain.ProcessExit += (_, _) =>
                {
                    Exiting.Set();
                    // Only a held lock has a release to wait for; one taken after this check is left abandoned.
                    if (Settled.IsSet && failure is null)
                    {
                        Released.Wait(ReleaseOnExit);
                    }
                };
                holder = new Thread(Hold) { IsBackground = true, Name = "GPU test lock" };
                holder.Start();
            }
        }

        Settled.Wait(TestContext.Current.CancellationToken);
        if (failure is not null)
        {
            throw new InvalidOperationException($"This process does not hold the GPU test lock '{Name}'.", failure);
        }

        // Once the lock is held: the process that held it before may have lost the GPU meanwhile.
        if (GpuLoss.Process.Refusal is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }
    }

    // Takes the lock, or records why not, then settles; holds it until the process exits.
    private static void Hold()
    {
        Mutex mutex;
        try
        {
            var options = new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false };
            mutex = new Mutex(false, Name, options, out _);
            try
            {
                if (!mutex.WaitOne(Patience))
                {
                    mutex.Dispose();
                    failure = new TimeoutException(
                        $"Another test process held the GPU test lock for {Patience.TotalMinutes} minutes. Close " +
                        "other dotnet test runs that use the GPU, or end the stuck test process.");
                    Settled.Set();
                    return;
                }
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
            Settled.Set();
            return;
        }

        using (mutex)
        {
            Settled.Set();
            Exiting.Wait();
            mutex.ReleaseMutex();
            Released.Set();
        }
    }
}
