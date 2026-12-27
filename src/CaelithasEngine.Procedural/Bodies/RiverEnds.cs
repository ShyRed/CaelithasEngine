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

    // By river: how far along its last reach, and how high.
    private readonly float[] _ends;
    private readonly float[] _levels;

    // The three lists of places where rivers come together, and how far each is done.
    private readonly ReadOnlyMemory<(int Joined, int Last)>[] _lists;
    private int _list;
    private int _at;

    // What was laid out of late, as many side rivers in a row join one river.
    private readonly Dictionary<(RiverEnds Of, int Node), RiverContact> _laid = [];

    /// <param name="rivers">The network.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    /// <param name="others">The ends of the network it joins (<see cref="RiverNetwork.Others"/>), all found.</param>
    public RiverEnds(RiverNetwork rivers, double radius, RiverEnds? others = null)
    {
        (Rivers, _radius, _others) = (rivers, radius, others);
        (_ends, _levels) = (new float[rivers.Rivers.Length], new float[rivers.Rivers.Length]);
        Array.Fill(_ends, 1);
        _lists = [rivers.Mouths, rivers.BranchesOnOthers, rivers.Branches];
    }

    /// <summary>The network.</summary>
    public RiverNetwork Rivers { get; }

    /// <summary>Whether all ends are found.</summary>
    public bool IsDone => _list == _lists.Length;

    /// <summary>What it keeps in memory.</summary>
    public long Bytes => 2L * sizeof(float) * _ends.Length;

    /// <summary>The same as <see cref="RiverNetwork.Reach"/>, ended where its water does (<see cref="RiverReach.End"/>).</summary>
    /// <param name="node">A node that isn't a mouth.</param>
    [HotPath]
    public RiverReach Reach(int node) => IsDone ? Ended(node) : throw new InvalidOperationException("The rivers' ends aren't all found: call Go until it returns true.");

    /// <summary>Finds more of the ends.</summary>
    /// <param name="most">About how many side rivers at most: ten take a millisecond.</param>
    /// <returns>Whether all are found.</returns>
    public bool Go(int most)
    {
        var courses = new List<RiverContact>();
        var branches = new List<int>();
        for (var done = 0; !IsDone && done < most;)
        {
            var list = _lists[_list].Span;
            if (_at == list.Length)
            {
                (_list, _at) = (_list + 1, 0);
                continue;
            }

            var joined = list[_at].Joined;
            courses.Clear();
            branches.Clear();
            for (; _at < list.Length && list[_at].Joined == joined; _at++)
            {
                branches.Add(list[_at].Last);
            }

            done += branches.Count;
            if (_list == 0 && branches.Count == 1)
            {
                continue;
            }

            if (_list == 1)
            {
                // The other network's own side rivers know nothing of this one's, so they come first.
                TakeBeside(_others!, joined, courses);
                TakeBranches(_others!, _others!.Rivers.Branches.Span, joined, before: -1, courses);
            }
            else if (_list == 2)
            {
                TakeBeside(this, joined, courses);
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

                courses.Add(Of(this, branch));
            }

            if (_laid.Count > MostLaid)
            {
                _laid.Clear();
            }
        }

        if (IsDone)
        {
            _laid.Clear();
        }

        return IsDone;
    }

    private RiverReach Ended(int node)
    {
        var reach = Rivers.Reach(node);
        var river = Rivers.RiverOf(node);
        return _ends[river] < 1 && node == Rivers.LastOf(river) ? reach.EndedAt(_ends[river], _levels[river]) : reach;
    }

    // Of a network the river that is joined, a node up and down from there. Where it ends itself, what it touches there may be touched as
    // well.
    private void TakeBeside(RiverEnds of, int joined, List<RiverContact> courses)
    {
        var index = of.Rivers.RiverOf(joined);
        var river = of.Rivers.Rivers[index];
        for (var near = Math.Max(river.First, joined - 1); near <= Math.Min(river.First + river.Count - 1, joined + 1); near++)
        {
            if (of.Rivers.DownOf(near) < 0)
            {
                continue;
            }

            courses.Add(Of(of, near));
            if (near != of.Rivers.LastOf(index))
            {
                continue;
            }

            if (river.Joins >= 0)
            {
                TakeBeside(of, river.Joins, courses);
                TakeBranches(of, of.Rivers.Branches.Span, river.Joins, near, courses);
            }
            else if (of.Rivers.TryGetJoint(river.First, out var on))
            {
                TakeBeside(of._others!, on.Node, courses);
                TakeBranches(of._others!, of._others!.Rivers.Branches.Span, on.Node, before: -1, courses);
            }
            else if (river.End == RiverEnd.Water)
            {
                TakeBranches(of, of.Rivers.Mouths.Span, of.Rivers.CellOf(river.First), near, courses);
            }
        }
    }

    // Side rivers that come together somewhere, the ones with more water first, up to one of them.
    private void TakeBranches(RiverEnds of, ReadOnlySpan<(int Joined, int Last)> all, int joined, int before, List<RiverContact> courses)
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

            courses.Add(Of(of, branch));
        }
    }

    private RiverContact Of(RiverEnds of, int node) => _laid.TryGetValue((of, node), out var laid) ? laid : _laid[(of, node)] = new RiverContact(of.Ended(node), _radius);

    private void Sort(List<int> branches) =>
        branches.Sort((one, two) => (Rivers.WaterOf(two), Rivers.CellOf(one)).CompareTo((Rivers.WaterOf(one), Rivers.CellOf(two))));
}
