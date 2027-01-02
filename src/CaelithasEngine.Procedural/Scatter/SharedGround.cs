using System.Diagnostics.CodeAnalysis;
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
/// <b>Memory:</b> at most <see cref="Chunks"/> chunks of about 145 KB, and more only while that many are in use at once. Once there are so many, it uses them
/// again and allocates nothing. A disc of Nodes placed from the middle out needs about 17 chunks for each Node of its radius to build none twice; with
/// fewer some are built again. Set it lower once everything is placed: a walk needs far fewer.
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
    private readonly List<Entry> _unused = [];
    private long _clock;
    private int _chunks;

    /// <summary>Makes it, without a chunk yet.</summary>
    /// <param name="chunks">The most chunks it keeps (<see cref="Chunks"/>). 512 are about 75 MB.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="chunks"/> is negative.</exception>
    public SharedGround(int chunks = 512)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(chunks);
        _chunks = chunks;
    }

    /// <summary>The most chunks it keeps. Set lower, it lets go at once of those that nobody uses; 0 keeps none.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below zero.</exception>
    public int Chunks
    {
        get
        {
            lock (_gate)
            {
                return _chunks;
            }
        }

        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            lock (_gate)
            {
                _chunks = value;
                if (_entries.Count > value)
                {
                    LetGo(_entries.Count - value);
                }
            }
        }
    }

    /// <summary>The chunks it holds now, in use or not, about 145 KB each.</summary>
    public int Held
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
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

            if (_entries.Count < _chunks || !TryEvict(out entry))
            {
                entry = new Entry();
            }

            (entry.Key, entry.Users, entry.Asked, entry.LastAsked, entry.IsBuilt) = ((source, node), 1, 1, ++_clock, false);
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
                    _entries.Remove(entry.Key);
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
            if (entry.Users == 0 && _entries.Count > _chunks)
            {
                _entries.Remove(entry.Key);
            }
        }
    }

    // Takes a chunk out that nobody uses: one that every Node around it has asked for, else the one not asked for the longest.
    private bool TryEvict([NotNullWhen(true)] out Entry? evicted)
    {
        evicted = null;
        foreach (var entry in _entries.Values)
        {
            if (entry.Users == 0 && entry.IsBuilt && (evicted is null || Compare(entry, evicted) < 0))
            {
                evicted = entry;
            }
        }

        if (evicted is null)
        {
            return false;
        }

        _entries.Remove(evicted.Key);
        return true;
    }

    private void LetGo(int count)
    {
        foreach (var entry in _entries.Values)
        {
            if (entry.Users == 0 && entry.IsBuilt)
            {
                _unused.Add(entry);
            }
        }

        _unused.Sort(Compare);
        for (var i = 0; i < count && i < _unused.Count; i++)
        {
            _entries.Remove(_unused[i].Key);
        }

        _unused.Clear();
    }

    // What goes first comes first.
    private static int Compare(Entry one, Entry other) => (one.Asked < Askers, one.LastAsked).CompareTo((other.Asked < Askers, other.LastAsked));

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
