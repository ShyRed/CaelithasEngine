using System.Numerics;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>How much of a place on a Shape's skin belongs to one of its parts, and where on that part it lies.</summary>
/// <param name="Part">The part, as <see cref="ShapeDraft.Add"/> numbered it.</param>
/// <param name="Share">Its share, above 0. The shares of one place add up to 1.</param>
/// <param name="Along">For a <see cref="Loft"/>, where along it, in Stations: 2.5 is halfway between the third and the fourth. Otherwise 0.</param>
/// <param name="Around">
/// For a <see cref="Loft"/>, the angle round it: 0 at the Station's up, positive towards its side, which is along × up. Otherwise 0.
/// </param>
public readonly record struct PartShare(int Part, float Share, float Along, float Around);

/// <summary>
/// A Shape: a solid put together from parts that flow into one another, with others cut away, before there is any triangle.
/// <see cref="ToMesh"/> makes a closed mesh of it, and <see cref="At"/> tells which parts made a place on its skin.
/// </summary>
/// <remarks>
/// <para>
/// Each call works on what the calls before it left: a handle added after the jug was hollowed is not hollowed. A part flows into the one
/// it is put onto and into nothing else, so two legs never grow a web between them, however close they stand.
/// </para>
/// <para>
/// It is for round, blended and weathered things. Flat faces and sharp edges cost thousands of triangles here and come out worn.
/// </para>
/// <para>
/// A plain object of a few kilobytes, filled by one thread. Once filled, any number of threads may read it. A draft added to another, or cut
/// from it, goes in as it is then: what is done to it later changes nothing there. Exact arithmetic only, so a
/// collider may be made from its mesh (ADR 0029).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var jug = new ShapeDraft();
/// var body = jug.Add(new Loft(bodyStations, LoftEnds.Flat, LoftLine.Flowing));
/// jug.Loft(handleStations, onto: body, blend: 0.012f);
/// jug.Cut(new Loft(hollowStations), blend: 0.004f);
/// MeshDraft level0 = jug.ToMesh(new ShapeMeshing { Cell = 0.004f, MaxTriangles = 6_000 }, context);
/// </code>
/// </example>
[Deterministic]
public sealed partial class ShapeDraft : IShapeField, IShapeClearance
{
    /// <summary>The most parts a Shape has.</summary>
    public const int MaxParts = 64;

    private readonly List<Step> _steps = [];
    private readonly List<Part> _parts = [];
    private double[] _swells = [];
    private (Vector3 Min, Vector3 Max) _bounds;

    private enum StepKind
    {
        Add, Cut, Keep, Displace,
    }

    /// <summary>How many parts it has.</summary>
    public int Parts => _parts.Count;

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">It has no part yet.</exception>
    public (Vector3 Min, Vector3 Max) Bounds => _parts.Count > 0 ? _bounds : throw new InvalidOperationException("The Shape is empty: add a part first.");

    /// <summary>Adds a <see cref="Loft"/> with round ends through these Stations.</summary>
    /// <param name="stations">The Stations, in order.</param>
    /// <param name="onto">The part it flows into, or -1 for a part of its own.</param>
    /// <param name="blend">How wide the two flow into one another, in metres. They gain up to a quarter of it in flesh there.</param>
    /// <param name="reach">See <see cref="Add"/>.</param>
    /// <returns>The part's number.</returns>
    public int Loft(ReadOnlySpan<Station> stations, int onto = -1, float blend = 0, float reach = 0) => Add(new Loft(stations), onto, blend, reach);

    /// <summary>Adds a part.</summary>
    /// <param name="field">Its form: a <see cref="Shapes.Loft"/>, a <see cref="RoundedBox"/> or one of the game's own.</param>
    /// <param name="onto">The part it flows into, or -1 for a part of its own.</param>
    /// <param name="blend">How wide the two flow into one another, in metres; 0 leaves a crease.</param>
    /// <param name="reach">
    /// How far into the other part <see cref="At"/> still counts this one, and the other way round, in metres: wide for a hip that bends,
    /// narrow for an ear. By default twice the Blend.
    /// </param>
    /// <returns>The part's number, from 0 in the order they are added.</returns>
    /// <exception cref="ArgumentException">There is a Blend, but no part to flow into.</exception>
    /// <exception cref="ArgumentOutOfRangeException">There is no such part to put it onto, or a width is negative.</exception>
    /// <exception cref="InvalidOperationException">It has <see cref="MaxParts"/> parts already.</exception>
    public int Add(IShapeField field, int onto = -1, float blend = 0, float reach = 0)
    {
        field = Frozen(field);
        if (onto < -1 || onto >= _parts.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(onto), onto, $"The Shape has {_parts.Count} parts so far; give the number of one of them, or -1.");
        }

        Width(blend, nameof(blend));
        Width(reach, nameof(reach));
        if (onto < 0 && blend > 0)
        {
            throw new ArgumentException("A Blend needs a part to flow into: say which with onto.", nameof(blend));
        }

        if (_parts.Count == MaxParts)
        {
            throw new InvalidOperationException($"A Shape has at most {MaxParts} parts. Join several into one field of your own.");
        }

        var part = _parts.Count;
        var width = onto < 0 ? 0 : blend;
        _parts.Add(new Part(field, onto, width, reach > 0 ? reach : Math.Max(2 * width, 1e-3f), field.Bounds, _steps.Count));
        _steps.Add(new Step(StepKind.Add, field, part, width, field.Bounds, null));
        Enclose();
        return part;
    }

    /// <summary>Takes a form away from what is there so far.</summary>
    /// <param name="tool">The form, such as the hollow of a jug.</param>
    /// <param name="blend">How round the edge it leaves is, in metres.</param>
    /// <exception cref="InvalidOperationException">There is nothing to cut yet.</exception>
    public void Cut(IShapeField tool, float blend = 0) => Shear(StepKind.Cut, tool, blend);

    /// <summary>Keeps only what lies inside a form too.</summary>
    /// <param name="tool">The form.</param>
    /// <param name="blend">How round the edge it leaves is, in metres.</param>
    /// <exception cref="InvalidOperationException">There is nothing to cut yet.</exception>
    public void Keep(IShapeField tool, float blend = 0) => Shear(StepKind.Keep, tool, blend);

    /// <summary>Moves the skin of what is there so far in and out by noise: weather, bark, lumps.</summary>
    /// <remarks>Where the noise is above zero everything gets thicker, a thin wall on both its sides, and where it is below, thinner. So give a wall that much more, or displace first and cut then. It fades out from four to eight times its bound off the skin.</remarks>
    /// <param name="noise">The noise, in metres. Where it changes by more than half a metre a metre it folds the skin; keep it gentler.</param>
    /// <exception cref="InvalidOperationException">There is nothing to move yet.</exception>
    public void Displace(Fbm noise)
    {
        ArgumentNullException.ThrowIfNull(noise);
        NotEmpty();
        _steps.Add(new Step(StepKind.Displace, null, -1, 0, default, noise));
        Enclose();
    }

    /// <inheritdoc/>
    public double Distance(double x, double y, double z) => DistanceAfter(_steps.Count, x, y, z);

    // Where on a part a place lies, in metres, whether it has a share of it or not; null for a part that is no Loft.
    internal (float Metres, float Around, float Reach, Vector3 Ahead)? LiesOn(int part, Vector3 position) =>
        _parts[part].Field is Loft loft ? loft.Lies(position.X, position.Y, position.Z) : null;

    // The field once the first steps are made.
    private double DistanceAfter(int steps, double x, double y, double z)
    {
        Span<double> known = stackalloc double[MaxParts];
        known.Fill(double.NaN);
        var f = double.MaxValue;
        foreach (ref readonly var step in CollectionsMarshal.AsSpan(_steps)[..steps])
        {
            if (step.Kind == StepKind.Displace)
            {
                // Far off it can't matter, and noise is dear. It fades, as a later Blend may read the distance out there.
                var share = ShapeMaths.Smooth(2 - (Math.Abs(f) / (4 * step.Noise!.Bound)));
                f -= share > 0 ? share * step.Noise.Sample(new double3(x, y, z)) : 0;
                continue;
            }

            var away = ToBox(step.Bounds, x, y, z);
            switch (step.Kind)
            {
                case StepKind.Add when away < f + step.Blend:
                    var d = known[step.Part] = Outside(step.Field!, away, x, y, z);
                    var fillet = ShapeMaths.Fillet(f - d, step.Blend);
                    if (fillet > 0)
                    {
                        fillet *= OnlyOnto(step.Part, step.Blend, known, x, y, z);
                    }

                    f = Math.Min(f, d) - fillet;
                    break;
                case StepKind.Cut when away <= 0 || away < step.Blend - f:
                    f = Sheared(f, -Outside(step.Field!, away, x, y, z), step.Blend);
                    break;
                case StepKind.Keep:
                    f = Sheared(f, Outside(step.Field!, away, x, y, z), step.Blend);
                    break;
            }
        }

        return f;
    }

    /// <inheritdoc/>
    double IShapeClearance.Clear(double x, double y, double z)
    {
        // Cuts only take away. What the parts gain, each by itself, is counted in.
        var clear = double.MaxValue;
        for (var i = 0; i < _parts.Count; i++)
        {
            var part = _parts[i];
            var away = ToBox(part.Bounds, x, y, z) - _swells[i];
            clear = away < clear ? Math.Min(clear, Math.Max(away, ShapeMaths.Clear(part.Field, x, y, z) - _swells[i])) : clear;
        }

        return clear;
    }

    /// <summary>Which parts made a place on the skin or near it: how much of it each one did, and where on it the place lies.</summary>
    /// <remarks>
    /// <para>
    /// The shares change smoothly over the reach of each joint and never jump on the skin, so bones and colours can follow them. Two parts
    /// that are not joined share a place only near the part they both grow from. Every part listed has its own along and around.
    /// </para>
    /// <para>The nearest places along a bend are averaged, so along changes smoothly too; at a round end it stops a little short of the last Station.</para>
    /// </remarks>
    /// <param name="position">The place, in the Shape's own axes.</param>
    /// <param name="shares">Receives the parts, the largest share first; the smallest are left out when it is too short, and the rest still add up to 1.</param>
    /// <returns>How many it wrote.</returns>
    /// <exception cref="InvalidOperationException">It has no part yet.</exception>
    /// <example>
    /// <code>
    /// Span&lt;PartShare&gt; shares = stackalloc PartShare[8];
    /// var count = deer.At(vertex.Position, shares);
    /// foreach (var (part, share, along, around) in shares[..count]) { ... }
    /// </code>
    /// </example>
    public int At(Vector3 position, Span<PartShare> shares)
    {
        NotEmpty();
        var (x, y, z) = ((double)position.X, (double)position.Y, (double)position.Z);
        Span<double> d = stackalloc double[MaxParts];
        Span<double> weight = stackalloc double[MaxParts];
        for (var i = 0; i < _parts.Count; i++)
        {
            // Beside a steep taper a Loft's field reads far too small, and a trunk would have a say on a shank far below it.
            d[i] = Outside(_parts[i].Field, ToBox(_parts[i].Bounds, x, y, z), x, y, z);
            d[i] = d[i] > 0 && _parts[i].Field is IShapeClearance form ? Math.Max(d[i], form.Clear(x, y, z)) : d[i];
        }

        Span<int> way = stackalloc int[MaxParts];
        var sum = 0.0;
        for (var i = 0; i < _parts.Count; i++)
        {
            weight[i] = Weight(i, d, way);
            sum += weight[i];
        }

        // The largest first, the lower number on a tie; then to 1 again without those that found no room.
        var count = 0;
        var kept = 0.0;
        while (count < shares.Length)
        {
            var best = -1;
            for (var i = 0; i < _parts.Count; i++)
            {
                best = weight[i] > 1e-4 * sum && (best < 0 || weight[i] > weight[best]) ? i : best;
            }

            if (best < 0)
            {
                break;
            }

            var (along, around) = _parts[best].Field is Loft loft ? loft.Place(x, y, z) : (0, 0);
            shares[count++] = new PartShare(best, (float)weight[best], (float)along, (float)around);
            kept += weight[best];
            weight[best] = 0;
        }

        for (var i = 0; i < count; i++)
        {
            shares[i] = shares[i] with { Share = (float)(shares[i].Share / kept) };
        }

        return count;
    }

    // A part's say over a place before all are brought to a sum of 1. Beside a part it is joined to, it fades over that joint's reach.
    // Beside any other it fades over each joint on the way there, but for its own: by how much nearer the parts past the joint are than the
    // nearest before it. So a neck has no say on an eye, whose joint to the head is narrow. And it is shut out where the other one is nearer,
    // unless what lies between the two is near as well: so a left leg has no say on the right one, but both have on the hip.
    // The nearest part of all loses nothing to those it isn't joined to by the first, and at most half by the second, so some part always has a say.
    private double Weight(int i, ReadOnlySpan<double> d, Span<int> way)
    {
        const double Soft = 0.2; // of the last joint's reach: where both are near, the change from one to the other takes some room
        var weight = 1.0;
        for (var j = 0; j < _parts.Count && weight > 0; j++)
        {
            if (j == i)
            {
                continue;
            }

            if (_parts[i].Onto == j || _parts[j].Onto == i)
            {
                weight *= ShapeMaths.Smooth(1 - ((d[i] - d[j]) / _parts[Math.Max(i, j)].Reach));
                continue;
            }

            var (apart, last) = (1.0, 0.0);
            var count = Way(i, j, way);
            if (count > 0)
            {
                var (between, widest, nearest) = (0.0, 0.0, d[i]);
                for (var k = 1; k < count; k++)
                {
                    last = _parts[Math.Max(way[k - 1], way[k])].Reach;
                    widest = Math.Max(widest, last);
                    weight *= k > 1 ? ShapeMaths.Smooth(1 - ((nearest - d[way[k]]) / last)) : 1;
                    nearest = Math.Min(nearest, d[way[k]]);
                    between = k < count - 1 ? Math.Max(between, d[way[k]]) : between;
                }

                apart = 1 - ShapeMaths.Smooth(1 - (between / widest));
            }

            var (mine, theirs) = (Math.Max(d[i], 0) + 1e-7, Math.Max(d[j], 0) + 1e-7);
            var isTheirs = ShapeMaths.Smooth(0.5 + ((mine - theirs) / (mine + theirs + (Soft * last))));
            weight *= 1 - (apart * isTheirs);
        }

        return weight;
    }

    // The parts on the way from one to another over the joints, both included, and how many; 0 where there is no way.
    private int Way(int i, int j, Span<int> way)
    {
        // Up from both ends until they meet, the second half from the back.
        var (from, to) = (0, way.Length);
        while (i != j)
        {
            // A part's number is above that of the one it was put onto, so the higher of the two climbs.
            if (i > j)
            {
                way[from++] = i;
                i = _parts[i].Onto;
            }
            else
            {
                way[--to] = j;
                j = _parts[j].Onto;
            }

            if (Math.Min(i, j) < 0)
            {
                return 0;
            }
        }

        way[from++] = i;
        way[to..].CopyTo(way[from..]);
        return from + way.Length - to;
    }

    // How much of a Blend stays where a third part, joined to neither, is nearer than the one the new part goes onto.
    private double OnlyOnto(int part, double width, Span<double> known, double x, double y, double z)
    {
        var onto = _parts[part].Onto;
        var parent = Known(onto, known, x, y, z);
        var other = double.MaxValue;
        for (var i = 0; i < part; i++)
        {
            other = i == onto ? other : Math.Min(other, Known(i, known, x, y, z));
        }

        return ShapeMaths.Smooth(1 + ((other - parent) / width));
    }

    private double Known(int part, Span<double> known, double x, double y, double z)
    {
        if (double.IsNaN(known[part]))
        {
            known[part] = Outside(_parts[part].Field, ToBox(_parts[part].Bounds, x, y, z), x, y, z);
        }

        return known[part];
    }

    private void Shear(StepKind kind, IShapeField tool, float blend)
    {
        tool = Frozen(tool);
        Width(blend, nameof(blend));
        NotEmpty();
        _steps.Add(new Step(kind, tool, -1, blend, tool.Bounds, null));
    }

    // How much each part may gain past its own form, and the box around them all. A Blend adds up to a quarter of its width to both its parts,
    // and to a third one that lies where they meet; noise adds its bound to what was there before it.
    private void Enclose()
    {
        _swells = new double[_parts.Count];
        _bounds = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var i = 0; i < _parts.Count; i++)
        {
            for (var k = 0; k < _parts.Count; k++)
            {
                var (joined, near) = (_parts[k], new Vector3(2 * _parts[k].Blend));
                _swells[i] += joined.Blend > 0 && (k == i || joined.Onto == i || (Meet(_parts[i].Bounds, joined.Bounds, near) && Meet(_parts[i].Bounds, _parts[joined.Onto].Bounds, near))) ? joined.Blend / 4 : 0;
            }

            for (var k = _parts[i].Step + 1; k < _steps.Count; k++)
            {
                _swells[i] += _steps[k].Noise?.Bound ?? 0;
            }

            var swell = new Vector3((float)_swells[i]);
            _bounds = (Vector3.Min(_bounds.Min, _parts[i].Bounds.Min - swell), Vector3.Max(_bounds.Max, _parts[i].Bounds.Max + swell));
        }

        static bool Meet(in (Vector3 Min, Vector3 Max) a, in (Vector3 Min, Vector3 Max) b, Vector3 near)
        {
            var gap = Vector3.Max(a.Min - b.Max, b.Min - a.Max) - near;
            return gap.X <= 0 && gap.Y <= 0 && gap.Z <= 0;
        }
    }

    // A draft goes in as it is now. So it can't change behind the back of the boxes above, nor come to hold itself.
    private static IShapeField Frozen(IShapeField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field is not ShapeDraft draft)
        {
            return field;
        }

        draft.NotEmpty();
        var copy = new ShapeDraft();
        copy._steps.AddRange(draft._steps);
        copy._parts.AddRange(draft._parts);
        copy.Enclose();
        return copy;
    }

    private void NotEmpty() => _ = Bounds;

    private static void Width(float value, string name)
    {
        if (!(value >= 0 && float.IsFinite(value)))
        {
            throw new ArgumentOutOfRangeException(name, value, "A width is 0 or more, in metres.");
        }
    }

    private static double Sheared(double f, double tool, double blend) => Math.Max(f, tool) + ShapeMaths.Fillet(f - tool, blend);

    // A field's value, and never less than the way to its box: so leaving a part out by its box changes nothing.
    private static double Outside(IShapeField field, double away, double x, double y, double z)
    {
        var d = field.Distance(x, y, z);
        return away > 0 ? Math.Max(d, away) : d;
    }

    // How far a point lies outside a box; 0 inside.
    private static double ToBox(in (Vector3 Min, Vector3 Max) box, double x, double y, double z)
    {
        var dx = Math.Max(Math.Max(box.Min.X - x, x - box.Max.X), 0);
        var dy = Math.Max(Math.Max(box.Min.Y - y, y - box.Max.Y), 0);
        var dz = Math.Max(Math.Max(box.Min.Z - z, z - box.Max.Z), 0);
        return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
    }

    private readonly record struct Part(IShapeField Field, int Onto, float Blend, float Reach, (Vector3 Min, Vector3 Max) Bounds, int Step);

    private readonly record struct Step(StepKind Kind, IShapeField? Field, int Part, double Blend, (Vector3 Min, Vector3 Max) Bounds, Fbm? Noise);
}
