using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// Surface Chunks that several <see cref="ScatterGround"/>s share, so that Nodes placed side by side build the ground between them once.
/// Each Node needs its own chunk and the eight around it: alone, every chunk of a forest is built nine times.
/// </summary>
/// <remarks>
/// <para>
/// Make one for everything that is placed on one body at one level, give it to each <see cref="ScatterGround"/>, and call
/// <see cref="ScatterGround.Release"/> once a placed Node's ground has been read. What is placed is the same, to the bit, with one or without.
/// </para>
/// <para>
/// <b>Memory:</b> at most <see cref="Chunks"/> chunks of about 145 KB, and more only while that many are in use at once. The chunks stay for the next
/// Nodes; <see cref="Trim"/> lets go of them, for when everything is placed. A disc of Nodes placed from the middle out needs about 17 chunks for each
/// Node of its radius to build none twice. With fewer some are built again.
/// </para>
/// <para>
/// <b>Threads:</b> any. A chunk that another thread is building is waited for, never longer than that one build: a thread builds one chunk at a
/// time and waits for none meanwhile, so one always gets on. A built chunk is only read: never write to one that came from here.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var shared = new SharedGround();
/// // On each worker, with a ScatterGround and a ScatterChunk of its own:
/// var around = new ScatterGround(shared);
/// around.Build(surface, node);
/// scatter.Place(around, chunk);
/// around.Release();
/// </code>
/// </example>
public sealed class SharedGround
{
    // A chunk's own Node and those around it. Who places a Node again, or several Scatters, asks more often: then it is only kept less long.
    private const int Askers = 9;

    private readonly object _gate = new();
    private readonly Dictionary<(object Source, NodeId Node), Entry> _entries = [];
    private readonly Stack<Entry> _spare = new();
    private long _clock;

    /// <summary>Makes it, without a chunk yet.</summary>
    /// <param name="chunks">The most chunks it keeps; above zero. 512 are about 75 MB.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="chunks"/> is zero or less.</exception>
    public SharedGround(int chunks = 512)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunks);
        Chunks = chunks;
    }

    /// <summary>The most chunks it keeps.</summary>
    public int Chunks { get; }

    /// <summary>The chunks it holds now, in use or not, about 145 KB each.</summary>
    public int Held
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count + _spare.Count;
            }
        }
    }

    /// <summary>Lets go of chunks that nobody uses until at most <paramref name="keep"/> are left, such as once all is placed.</summary>
    /// <param name="keep">How many may stay, for the next Nodes as a player walks: with too few, each step allocates.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="keep"/> is negative.</exception>
    public void Trim(int keep = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(keep);
        lock (_gate)
        {
            while (_entries.Count + _spare.Count > keep && (_spare.TryPop(out _) || TryEvict(out _)))
            {
            }
        }
    }

    // The chunk of node, for one more user; built here and now if nobody has. Null if another thread is at it and waits is false.
    // source: what the ground comes from, whose chunks of a Node are always the same.
    internal Entry? Take(object source, ISurface surface, NodeId node, bool waits)
    {
        Entry? entry;
        lock (_gate)
        {
            while (_entries.TryGetValue((source, node), out entry))
            {
                if (entry.IsBuilt)
                {
                    entry.Users++;
                    entry.Asked++;
                    entry.LastAsked = ++_clock;
                    return entry;
                }

                if (!waits)
                {
                    return null;
                }

                Monitor.Wait(_gate);
            }

            if (!_spare.TryPop(out entry) && (_entries.Count < Chunks || !TryEvict(out entry)))
            {
                entry = new Entry();
            }

            (entry!.Key, entry.Users, entry.Asked, entry.LastAsked, entry.IsBuilt) = ((source, node), 1, 1, ++_clock, false);
            _entries.Add(entry.Key, entry);
        }

        var isBuilt = false;
        try
        {
            surface.Build(node, entry.Chunk);
            isBuilt = true;
            return entry;
        }
        finally
        {
            lock (_gate)
            {
                entry.IsBuilt = isBuilt;
                if (!isBuilt)
                {
                    // Whoever waits for it tries it themself, and sees why it failed.
                    Drop(entry);
                }

                Monitor.PulseAll(_gate);
            }
        }
    }

    internal void Return(Entry entry)
    {
        lock (_gate)
        {
            entry.Users--;
            if (entry.Users == 0 && _entries.Count + _spare.Count > Chunks)
            {
                _entries.Remove(entry.Key);
                entry.Key = default;
            }
        }
    }

    private void Drop(Entry entry)
    {
        _entries.Remove(entry.Key);
        entry.Key = default;
        _spare.Push(entry);
    }

    // Takes a chunk out that nobody uses: one that every Node around it has asked for, else the one not asked for the longest.
    private bool TryEvict(out Entry? evicted)
    {
        evicted = null;
        foreach (var entry in _entries.Values)
        {
            if (entry.Users == 0 && entry.IsBuilt && (evicted is null || Rank(entry).CompareTo(Rank(evicted)) < 0))
            {
                evicted = entry;
            }
        }

        if (evicted is null)
        {
            return false;
        }

        _entries.Remove(evicted.Key);
        evicted.Key = default;
        return true;

        static (bool IsNeeded, long LastAsked) Rank(Entry entry) => (entry.Asked < Askers, entry.LastAsked);
    }

    internal sealed class Entry
    {
        public SurfaceChunk Chunk { get; } = new();

        public (object Source, NodeId Node) Key;
        public int Users;
        public int Asked;
        public long LastAsked;
        public bool IsBuilt;
    }
}
