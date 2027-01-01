using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Where the rivers of a network end: a side river's water where it first touches the river it joins, or a larger side river on
/// its way there, at the height that has there. So does one that touches a larger river on its way into the same cell of a lake or the
/// sea.</summary>
/// <remarks>
/// <para>
/// All of them wind, so nearly each touches somewhat before the place it was going to, and a few long before
/// (<see cref="RiverContact"/>). An end reads the nodes beside the one that is joined, so whoever has those finds the same.
/// </para>
/// <para>
/// They are found once, in pieces: <see cref="Go"/>. Place by place, as all rivers that meet somewhere may touch the same ones, and
/// from mouths up, so that a river's own end is known before those of its side rivers. Until all are, <see cref="Reach"/> throws.
/// </para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class RiverEnds
{
    // Reaches kept laid out.
    private const int MostLaid = 64;

    private readonly RiverEnds? _others;
    private readonly double _radius;
    private readonly double _least;
    private Func<int, (float End, float Level)?>? _known;

    // By river: how far along its last reach, and how high.
    private readonly float[] _ends;
    private readonly float[] _levels;

    // The three lists of places where rivers come together, and those places in the order they are done: all of one round can be done at the
    // same time, once the round before is finished.
    private readonly ReadOnlyMemory<(int Joined, int Last)>[] _lists;
    private readonly Lock _lock = new();
    private readonly Stack<Finder> _finders = [];
    private Place[]? _places;
    private int _taken;
    private int _finished;

    /// <param name="rivers">The network.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    /// <param name="others">The ends of the network it joins (<see cref="RiverNetwork.Others"/>), all found.</param>
    /// <param name="least">Reaches with less, in cubic metres a second, have no water: only their valleys are there. They end nowhere sooner, as
    /// nothing has to meet.</param>
    /// <param name="known">By the node of a last reach (<see cref="RiverNetwork.LastOf"/>) how far along and how high it ends, where that was found
    /// before; null where it wasn't.</param>
    public RiverEnds(RiverNetwork rivers, double radius, RiverEnds? others = null, double least = 0, Func<int, (float End, float Level)?>? known = null)
    {
        (Rivers, _radius, _others, _least, _known) = (rivers, radius, others, least, known);
        (_ends, _levels) = (new float[rivers.Rivers.Length], new float[rivers.Rivers.Length]);
        Array.Fill(_ends, 1);
        _lists = [Wet(rivers.Mouths), Wet(rivers.BranchesOnOthers), Wet(rivers.Branches)];
    }

    /// <summary>The network.</summary>
    public RiverNetwork Rivers { get; }

    /// <summary>Whether water flows in the reach from a node, or only its valley is there.</summary>
    [HotPath]
    public bool HasWater(int node) => Rivers.DischargeOf(node) >= _least;

    /// <summary>Whether all ends are found.</summary>
    public bool IsDone => Volatile.Read(ref _finished) == Volatile.Read(ref _places)?.Length;

    /// <summary>What it keeps in memory.</summary>
    public long Bytes => 2L * sizeof(float) * _ends.Length;

    /// <summary>The same as <see cref="RiverNetwork.Reach"/>, ended where its water does (<see cref="RiverReach.End"/>).</summary>
    /// <param name="node">A node that isn't a mouth.</param>
    [HotPath]
    public RiverReach Reach(int node) => IsDone ? Ended(node) : throw new InvalidOperationException("The rivers' ends aren't all found: call Go until it returns true.");

    /// <summary>Finds more of the ends. Any number of threads may call it at once.</summary>
    /// <param name="most">About how many side rivers at most: ten take a millisecond. Fewer where the next ones wait for another thread.</param>
    /// <returns>Whether all are found.</returns>
    public bool Go(int most)
    {
        Finder? finder;
        lock (_lock)
        {
            if (_places is null)
            {
                Volatile.Write(ref _places, Order());
            }

            if (!_finders.TryPop(out finder))
            {
                finder = new Finder();
            }
        }

        for (var done = 0; done < most && TryTake(out var place);)
        {
            done += place.Count;
            Find(place, finder);
            Interlocked.Increment(ref _finished);
        }

        lock (_lock)
        {
            if (IsDone)
            {
                _known = null;
                _finders.Clear();
            }
            else
            {
                _finders.Push(finder);
            }
        }

        return IsDone;
    }

    private ReadOnlyMemory<(int Joined, int Last)> Wet(ReadOnlyMemory<(int Joined, int Last)> all) =>
        _least > 0 ? all.ToArray().Where(branch => HasWater(branch.Last)).ToArray() : all;

    private bool TryTake(out Place place)
    {
        lock (_lock)
        {
            place = _taken < _places!.Length ? _places[_taken] : default;
            if (place.Count == 0 || Volatile.Read(ref _finished) < place.After)
            {
                return false;
            }

            _taken++;
            return true;
        }
    }

    // First what meets in water, then what joins the other network, then side rivers by how many rivers lie between them and their mouth.
    private Place[] Order()
    {
        var rivers = Rivers.Rivers;
        var depths = new int[rivers.Length];
        for (var isOpen = true; isOpen;)
        {
            isOpen = false;
            for (var river = 0; river < depths.Length; river++)
            {
                var depth = rivers[river].Joins < 0 ? 0 : depths[Rivers.RiverOf(rivers[river].Joins)] + 1;
                isOpen |= depth != depths[river];
                depths[river] = depth;
            }
        }

        var places = new List<(int Round, Place Place)>();
        for (var list = 0; list < _lists.Length; list++)
        {
            var all = _lists[list].Span;
            for (var from = 0; from < all.Length;)
            {
                var end = from + 1;
                while (end < all.Length && all[end].Joined == all[from].Joined)
                {
                    end++;
                }

                if (list > 0 || end > from + 1)
                {
                    places.Add((list < 2 ? list : 2 + depths[Rivers.RiverOf(all[from].Joined)], new Place(list, from, end - from, 0)));
                }

                from = end;
            }
        }

        var ordered = places.OrderBy(place => place.Round).ToArray();
        var result = new Place[ordered.Length];
        var after = 0;
        for (var k = 0; k < result.Length; k++)
        {
            after = k > 0 && ordered[k].Round != ordered[k - 1].Round ? k : after;
            result[k] = ordered[k].Place with { After = after };
        }

        return result;
    }

    private void Find(in Place place, Finder finder)
    {
        var list = _lists[place.List].Span.Slice(place.From, place.Count);
        if (_known is not null && TakeOver(list, _known))
        {
            return;
        }

        var joined = list[0].Joined;
        var (courses, branches) = (finder.Courses, finder.Branches);
        courses.Clear();
        branches.Clear();
        foreach (var (_, last) in list)
        {
            branches.Add(last);
        }

        if (place.List == 1)
        {
            // The other network's own side rivers know nothing of this one's, so they come first.
            TakeBeside(_others!, joined, finder);
            TakeBranches(_others!, _others!._lists[2].Span, joined, before: -1, finder);
        }
        else if (place.List == 2)
        {
            TakeBeside(this, joined, finder);
        }

        Sort(branches);
        foreach (var branch in branches)
        {
            var reach = Rivers.Reach(branch);
            if (RiverContact.TryFind(new RiverContact(reach, _radius), courses, out var end, out var level))
            {
                var river = Rivers.RiverOf(branch);
                (_ends[river], _levels[river]) = ((float)end, (float)level);
            }

            courses.Add(Of(this, branch, finder));
        }

        if (finder.Laid.Count > MostLaid)
        {
            finder.Laid.Clear();
            finder.Arms.Clear();
        }
    }

    // Those that meet in one place are found together or not at all.
    private bool TakeOver(ReadOnlySpan<(int Joined, int Last)> list, Func<int, (float End, float Level)?> known)
    {
        foreach (var (_, last) in list)
        {
            if (known(last) is not { } found)
            {
                return false;
            }

            (_ends[Rivers.RiverOf(last)], _levels[Rivers.RiverOf(last)]) = found;
        }

        return true;
    }

    /// <summary>How far along and how high the reach from a river's last node ends, once all are found.</summary>
    public (float End, float Level) EndOf(int last) => (_ends[Rivers.RiverOf(last)], _levels[Rivers.RiverOf(last)]);

    private RiverReach Ended(int node)
    {
        var reach = Rivers.Reach(node);
        var river = Rivers.RiverOf(node);
        return _ends[river] < 1 && node == Rivers.LastOf(river) ? reach.EndedAt(_ends[river], _levels[river]) : reach;
    }

    // Of a network the river that is joined, a node up and down from there. Where it ends itself, what it touches there may be touched as
    // well.
    private void TakeBeside(RiverEnds of, int joined, Finder finder)
    {
        var index = of.Rivers.RiverOf(joined);
        var river = of.Rivers.Rivers[index];
        for (var near = Math.Max(river.First, joined - 1); near <= Math.Min(river.First + river.Count - 1, joined + 1); near++)
        {
            if (of.Rivers.DownOf(near) < 0)
            {
                continue;
            }

            finder.Courses.Add(Of(of, near, finder));
            for (var arm = 0; arm < of.Rivers.ArmsOf(near); arm++)
            {
                // Who comes from its side meets it first.
                finder.Courses.Add(finder.Arms.TryGetValue((of, near, arm), out var laid) ? laid : finder.Arms[(of, near, arm)] = new RiverContact(of.Rivers.Arm(near, arm), _radius));
            }

            if (near != of.Rivers.LastOf(index))
            {
                continue;
            }

            if (river.Joins >= 0)
            {
                TakeBeside(of, river.Joins, finder);
                TakeBranches(of, of._lists[2].Span, river.Joins, near, finder);
            }
            else if (of.Rivers.TryGetJoint(river.First, out var on))
            {
                TakeBeside(of._others!, on.Node, finder);
                TakeBranches(of._others!, of._others!._lists[2].Span, on.Node, before: -1, finder);
            }
            else if (river.End == RiverEnd.Water)
            {
                TakeBranches(of, of._lists[0].Span, of.Rivers.CellOf(river.First), near, finder);
            }
        }
    }

    // Side rivers that come together somewhere, the ones with more water first, up to one of them.
    private void TakeBranches(RiverEnds of, ReadOnlySpan<(int Joined, int Last)> all, int joined, int before, Finder finder)
    {
        var branches = new List<int>();
        for (var k = ~all.BinarySearch((joined, -1)); k < all.Length && all[k].Joined == joined; k++)
        {
            branches.Add(all[k].Last);
        }

        of.Sort(branches);
        foreach (var branch in branches)
        {
            if (branch == before)
            {
                return;
            }

            finder.Courses.Add(Of(of, branch, finder));
        }
    }

    private RiverContact Of(RiverEnds of, int node, Finder finder) =>
        finder.Laid.TryGetValue((of, node), out var laid) ? laid : finder.Laid[(of, node)] = new RiverContact(of.Ended(node), _radius);

    private void Sort(List<int> branches) =>
        branches.Sort((one, two) => (Rivers.WaterOf(two), Rivers.CellOf(one)).CompareTo((Rivers.WaterOf(one), Rivers.CellOf(two))));

    // Where some rivers come together: a part of a list, and how many places have to be finished before it.
    private readonly record struct Place(int List, int From, int Count, int After);

    // What one thread works with.
    private sealed class Finder
    {
        public List<RiverContact> Courses { get; } = [];

        public List<int> Branches { get; } = [];

        // What was laid out of late, as many side rivers in a row join one river.
        public Dictionary<(RiverEnds Of, int Node), RiverContact> Laid { get; } = [];

        public Dictionary<(RiverEnds Of, int Node, int Arm), RiverContact> Arms { get; } = [];
    }
}
