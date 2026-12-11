namespace CaelithasEngine.Core.Assets;

// The Streaming scheduler (docs/design/threading.md): engine-owned threads for file reads and decoding, below normal
// priority. Work arrives while other work runs, which BRUTAL's batches can't take. First in, first out for now;
// priorities by screen size and distance come with streaming in M2.
internal sealed class StreamingWorkers : IDisposable
{
    private readonly Queue<Action> _queue = new();
    private readonly Thread[] _threads;
    private bool _stopping;

    public StreamingWorkers(int count, ThreadPriority priority)
    {
        _threads = new Thread[count];
        for (var i = 0; i < count; i++)
        {
            _threads[i] = new Thread(Work) { IsBackground = true, Name = $"Streaming {i}", Priority = priority };
            _threads[i].Start();
        }
    }

    public void Enqueue(Action work)
    {
        lock (_queue)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            _queue.Enqueue(work);
            Monitor.Pulse(_queue);
        }
    }

    // Finishes the queued work, then joins the threads.
    public void Dispose()
    {
        lock (_queue)
        {
            if (_stopping)
            {
                return;
            }

            _stopping = true;
            Monitor.PulseAll(_queue);
        }

        foreach (var thread in _threads)
        {
            thread.Join();
        }
    }

    private void Work()
    {
        while (true)
        {
            Action work;
            lock (_queue)
            {
                while (_queue.Count == 0)
                {
                    if (_stopping)
                    {
                        return;
                    }

                    Monitor.Wait(_queue);
                }

                work = _queue.Dequeue();
            }

            work();
        }
    }
}
