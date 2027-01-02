using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Creatures;

// Lays tack on a body's skin: where each strap runs, how a saddle sits, how reins and leathers hang, and what each hangs on. All of it is made for the left side and mirrored. It knows no animal, only its wearer.
[VisualOutput]
internal sealed class TackLay
{
    // How far a strap's underside is off the skin, and how much higher each later one lies where it crosses one before it, so that none shines through another.
    private const float Off = 0.0035f;
    private const float Layer = 0.0012f;

    // What lies over long hair keeps this far off the skin.
    private const float OverHair = 0.022f;

    // A line that swings keeps this far off bare skin. In a hand it lies some centimetres further along than where that was measured.
    private const float OverSkin = 0.013f;

    // By how much the capsules a line bumps against may lie inside the skin, as a share of the body's size: a flat neck isn't round.
    private const float Within = 0.018f;

    private static readonly Vector3 Iron = new(0.2f, 0.19f, 0.18f);

    private readonly TackPlan _tack;
    private readonly TackWearer _on;
    private readonly bool _hasHair;
    private readonly List<(Vector3[] Way, Vector3[] Ups)> _straps = [];
    private readonly List<Saddled> _saddles = [];
    private readonly List<Rope> _ropes = [];

    public TackLay(TackPlan tack, TackWearer wearer, bool hasHair, in GenContext context)
    {
        (_tack, _on, _hasHair) = (tack, wearer, hasHair);
        foreach (var strap in tack.Straps)
        {
            context.PausePoint();
            _straps.Add(Way(strap));
        }

        foreach (var plan in tack.Saddles)
        {
            var saddle = plan.Fitted();
            var down = Math.Max(Math.Max(saddle.Pad?.Down ?? 0, saddle.Flaps?.Down ?? 0), Math.Max((saddle.Boards?.Aside + saddle.Boards?.Width) ?? 0, (saddle.Seat?.Width / 2) ?? 0));
            var back = new Back(this, saddle, (saddle.Length / 2) + (saddle.Pad?.Over ?? 0) + 0.01f, down, context);
            var bone = Holder(back.Skin(0, back.Middle).At);
            _saddles.Add(new Saddled(saddle, back, bone, BoneWeights.On(bone), saddle.Seat is null ? -1 : _saddles.Count(static one => one.Plan.Seat is not null)));
        }
    }

    // The bones of all that hangs, after the body's.
    public ImmutableArray<TackHanging> Hang(ImmutableArray<Bone>.Builder bones, ImmutableArray<string>.Builder names, in GenContext context)
    {
        foreach (var line in _tack.Lines)
        {
            context.PausePoint();
            var isMiddle = IsOutline(line.From);
            var (from, out_) = isMiddle ? Middle(line.From) : Side(line.From);
            from += out_ * line.Off;
            var (on, gap) = (Holder(from), Math.Max(line.Off, _hasHair ? OverHair : OverSkin));
            Vector3? to = null;
            var heldOn = -1;
            if (line.To is { } place)
            {
                var (end, away) = IsOutline(place) ? Middle(place) : Side(place);

                // Two that are laid down in the middle lie side by side.
                to = end + (away * Math.Max(gap, line.ToOff)) + (isMiddle || !IsOutline(place) ? default : new Vector3(1.5f * line.Width, 0, 0));
                heldOn = Holder(end);
            }

            // From the edge of the ring it is buckled to.
            foreach (var strap in _tack.Straps)
            {
                if (strap.Ring is { } ring && strap.Way[^1] == line.From)
                {
                    var away = (to ?? (from - Vector3.UnitY)) - from;
                    away -= out_ * Vector3.Dot(away, out_);
                    from += Vector3.Normalize(away) * ring.Radius;
                }
            }

            var joints = Rest([.. Enumerable.Repeat(line.Length / line.Bones, line.Bones)], from, to, gap, gap);
            var seat = _saddles.Find(saddle => saddle.Plan.Name == line.HeldBy).Seat;
            _ropes.Add(new Rope(line.Name, joints, line.Bones, line.Width, line.Thickness, line.Material, line.Colour, gap, isMiddle, on, line.HeldBy is null ? -1 : seat) { HeldOn = heldOn, HeldAt = to ?? default });
        }

        foreach (var (saddle, back, bone, _, seat) in _saddles)
        {
            context.PausePoint();
            if (saddle.Stirrups is { } irons)
            {
                // Over pad and flap, and where the iron hangs turned out as far off as half of it is wide.
                var off = OnPad(saddle) + (saddle.Flaps?.Thickness ?? 0) + 0.01f;
                var (at, up) = back.Skin(irons.Down, back.Middle + irons.Ahead);
                var each = Enumerable.Repeat((irons.Length - irons.Height) / (irons.Bones - 1), irons.Bones - 1).Append(irons.Height);
                var joints = Rest([.. each], at + (up * off), null, off, Math.Max(off, (irons.Inside / 2 * MathF.Abs(MathF.Sin(irons.Turn))) + 0.02f));
                _ropes.Add(new Rope(_tack.Saddles.Length == 1 ? "stirrup" : $"{saddle.Name} stirrup", joints, irons.Bones - 1, irons.Width, irons.Thickness, TackGenerator.Leather, irons.Colour, off, false, bone, seat) { Stirrups = irons });
            }
        }

        var hanging = ImmutableArray.CreateBuilder<TackHanging>();
        foreach (var rope in _ropes)
        {
            rope.FirstBone = bones.Count;
            foreach (var side in rope.IsMiddle ? (ReadOnlySpan<int>)[1] : [1, -1])
            {
                var (own, whole, mirror) = (ImmutableArray.CreateBuilder<string>(), rope.IsMiddle ? rope.Name : $"{(side > 0 ? "left" : "right")} {rope.Name}", new Vector3(side, 1, 1));
                for (var b = 0; b + 1 < rope.Joints.Length; b++)
                {
                    bones.Add(new Bone(b > 0 ? bones.Count - 1 : side > 0 ? rope.On : _on.Other(rope.On), rope.Joints[b] * mirror));
                    own.Add(b == 0 ? whole : $"{whole} {b + 1}");
                }

                names.AddRange(own);
                var held = rope.HeldOn < 0 || side > 0 ? rope.HeldOn : _on.Other(rope.HeldOn);
                hanging.Add(new TackHanging(whole, own.ToImmutable(), (rope.Joints[^1] - rope.Joints[^2]) * mirror, [])
                {
                    Side = rope.IsMiddle ? 0 : side, Seat = rope.Seat, IsStirrup = rope.Stirrups is not null, HeldOn = held < 0 ? null : _on.Names[held], HeldAt = held < 0 ? default : (rope.HeldAt * mirror) - _on.Skeleton.Bones[held].Position,
                });
            }
        }

        context.PausePoint();
        var (body, at2) = (Body(bones), 0);
        foreach (var rope in _ropes)
        {
            for (var side = 0; side < (rope.IsMiddle ? 1 : 2); side++, at2++)
            {
                var joints = rope.Joints.Select(joint => joint * new Vector3(side == 0 ? 1 : -1, 1, 1)).ToArray();
                hanging[at2] = hanging[at2] with { Radii = AnimalCapsules.Radii(joints, rope.Gap + (Within * _on.Size), body, name => bones[names.IndexOf(name)].Position) };
            }
        }

        return hanging.ToImmutable();
    }

    public ImmutableArray<BodyCapsule> Body(ImmutableArray<Bone>.Builder bones) =>
        _on.Capsules(bones, (a, b, thick) => _ropes.Exists(rope => Math.Min(Near(rope.Joints[0], a, b), Near(rope.Joints[^1], a, b)) < LengthOf(rope.Joints) + thick));

    // nearest: all of it as made, to measure what stands in a rider's way.
    public ImmutableArray<TackRider> Riders(DetailLevel nearest)
    {
        var riders = ImmutableArray.CreateBuilder<TackRider>();
        foreach (var (saddle, back, bone, _, seat) in _saddles)
        {
            if (saddle.Seat is not { } sits)
            {
                continue;
            }

            var (joint, at, other) = (_on.Skeleton.Bones[bone].Position, SeatAt(saddle, back, sits, 0, Sits).Top, new Vector3(-1, 1, 1));
            var irons = _ropes.Find(rope => rope.Stirrups is not null && rope.Seat == seat);
            riders.Add(new TackRider(
                saddle.Name, _on.Names[bone], at - joint, saddle.Hands is { } hand ? [at + hand - joint, ((at + hand) * other) - joint] : [], irons is null ? [] : [irons.Joints[^1] - joint, (irons.Joints[^1] * other) - joint],
                WayOn(nearest, at, irons?.Joints[^1] ?? (at + new Vector3(HipsOf(saddle.Rider) * 0.4f, -0.7f * HipsOf(saddle.Rider), 0)), HipsOf(saddle.Rider), joint)));
        }

        return riders.ToImmutable();

        static float HipsOf(float height) => 0.52f * height;
    }

    // How one gets on at the left. hips: how high the hips of its rider are as they stand, which all lengths here go by.
    private TackWayOn WayOn(DetailLevel nearest, Vector3 at, Vector3 iron, float hips, Vector3 joint)
    {
        var (clear, wide, front) = (at.Y, 0f, at.Y);
        var ahead = new Vector3(0.05f, at.Y, at.Z + (0.26f * hips));
        for (var v = 0; v < nearest.Vertices.Length; v++)
        {
            // What hangs gives way.
            if (nearest.Weights[v][0].Bone < _on.Skeleton.Bones.Length)
            {
                Meet(nearest.Vertices[v].Position);
            }
        }

        // The skin over a leg's whole way behind the seat, and beside it.
        for (var z = at.Z - (1.05f * hips); z < at.Z + (0.35f * hips); z += 0.03f)
        {
            for (var x = 0f; x < 0.13f * hips; x += 0.03f)
            {
                if (Inside(x, z) is { } inside)
                {
                    Meet(Exit(inside, Vector3.UnitY));
                }
            }

            for (var y = at.Y - (0.65f * hips); y < at.Y; y += 0.04f)
            {
                if (Distance(new Vector3(0, y, z)) < 0)
                {
                    Meet(Exit(new Vector3(0, y, z), Vector3.UnitX));
                }
            }
        }

        // A palm's middle is a little over what it lies on.
        var palm = new Vector3(0, 0.02f, 0);
        return new TackWayOn(
            new Vector3(iron.X + (0.36f * hips), 0, iron.Z - (0.13f * hips)) - joint, clear - at.Y, wide, ahead + palm - joint, new Vector3(0.02f, front, at.Z + (0.14f * hips)) + palm - joint);

        void Meet(Vector3 place)
        {
            var off = place.Z - at.Z;
            if (MathF.Abs(place.X) < 0.13f * hips)
            {
                clear = off > -1.05f * hips && off < -0.1f * hips ? MathF.Max(clear, place.Y) : clear;
                front = off > 0.08f * hips && off < 0.2f * hips ? MathF.Max(front, place.Y) : front;
                ahead.Y = MathF.Abs(place.Z - ahead.Z) < 0.035f ? MathF.Max(ahead.Y, place.Y) : ahead.Y;
            }

            wide = MathF.Abs(off) < 0.33f * hips && place.Y > at.Y - (0.65f * hips) ? MathF.Max(wide, MathF.Abs(place.X)) : wide;
        }

        // A place in the body under its back.
        Vector3? Inside(float x, float z)
        {
            for (var y = at.Y; y > at.Y - (0.6f * hips); y -= 0.04f)
            {
                if (Distance(new Vector3(x, y, z)) < 0)
                {
                    return new Vector3(x, y, z);
                }
            }

            return null;
        }
    }

    // All of a Detail Level.
    public TackPieces Lay(int level)
    {
        var pieces = new TackPieces();
        for (var s = 0; s < _tack.Straps.Length; s++)
        {
            Strap(pieces, _tack.Straps[s], _straps[s], level);
        }

        foreach (var saddle in _saddles)
        {
            Saddle(pieces, saddle, level);
        }

        foreach (var rope in _ropes)
        {
            Line(pieces, rope, level);
        }

        return pieces;
    }

    // ---- Straps

    private void Strap(TackPieces pieces, TackStrap strap, (Vector3[] Way, Vector3[] Ups) laid, int level)
    {
        // Farthest off a narrow one is thinner than a pixel. But something is always left, of a bridle alone too.
        if (level == 3 && strap.Width < 0.02f * _on.Size && _saddles.Count + _ropes.Count > 0)
        {
            return;
        }

        var mark = pieces.Mark();
        var (way, ups) = laid;
        var ring = strap.Ring;
        var (end, endUp) = (way[^1], ups[^1]);
        var length = LengthOf(way) - (ring?.Radius ?? 0);
        var rows = Math.Max((int)MathF.Ceiling(length / (0.026f * (1 << level))), 3);
        var (places, outs) = (new Vector3[rows + 1], new Vector3[rows + 1]);
        for (var r = 0; r <= rows; r++)
        {
            (places[r], outs[r]) = Along(way, ups, length * r / rows);
        }

        // What ends on an outline goes on there on the other side.
        pieces.Band(strap.Material, places, outs, strap.Width, strap.Thickness, strap.Colour, (_, at) => Skin(at), hasUnder: level < 2, IsOutline(strap.Way[0]), IsOutline(strap.Way[^1]), hasEdges: level < 2);
        if (ring is not null && level < 2)
        {
            var weights = BoneWeights.On(Holder(end));
            var centre = end + (endUp * strap.Thickness);
            pieces.Bar(TackGenerator.Iron, Circle(centre, endUp, ring.Radius, level == 0 ? 16 : 8), endUp, _ => (ring.Thickness / 2, ring.Thickness / 2), level == 0 ? 6 : 4, Iron, _ => weights, isClosed: true);
            if (ring.HasBar)
            {
                pieces.Bar(TackGenerator.Iron, [new Vector3(0, centre.Y, centre.Z), centre], Vector3.UnitY, _ => (0.8f * ring.Thickness, 0.8f * ring.Thickness), 6, Iron, _ => weights, isClosed: false);
            }
        }

        if (strap.Buckle is { } share && level < 2)
        {
            var (at, up) = Along(way, ups, length * share);
            var going = Vector3.Normalize(Along(way, ups, (length * share) + 0.01f).At - Along(way, ups, (length * share) - 0.01f).At);
            var weights = Skin(at);
            var (side, half, tall) = (Vector3.Cross(going, up), (strap.Width / 2) + 0.004f, 0.5f * strap.Width);
            at += up * (strap.Thickness + 0.001f);
            Vector3[] frame = [at + (side * half) + (going * tall), at - (side * half) + (going * tall), at - (side * half) - (going * tall), at + (side * half) - (going * tall)];
            pieces.Bar(TackGenerator.Iron, Rounded(frame, level == 0 ? 3 : 1, 0.005f), up, _ => (0.002f, 0.002f), 4, Iron, _ => weights, isClosed: true);
        }

        pieces.Mirror(mark, _on.Other);
    }

    // A strap's way over the left side: where its underside is, and which way off the skin.
    private (Vector3[] Way, Vector3[] Ups) Way(TackStrap strap)
    {
        const int Each = 40;
        var (raw, places) = (new List<Vector3>(), strap.Way);
        for (var i = 1; i < places.Length; i++)
        {
            var (from, to, isFrom, isTo) = (_on.At(places[i - 1]), _on.At(places[i]), IsOutline(places[i - 1]), IsOutline(places[i]));
            for (var k = i == 1 ? 0 : 1; k <= Each; k++)
            {
                var t = k / (float)Each;

                // Each stretch lies in the plane that holds it and runs straight across. Where it goes over an outline its places are found by turning about a place inside, else straight to the side.
                raw.Add((isFrom, isTo) switch
                {
                    (true, true) => Turned((from + to) / 2, from, t * MathF.PI),
                    (true, false) => Turned(to, from, t * MathF.PI / 2),
                    (false, true) => Turned(from, to, (1 - t) * MathF.PI / 2),
                    _ => Exit(Vector3.Lerp(from, to, t), Vector3.UnitX),
                });
            }
        }

        IsWhole(raw, $"The strap \"{strap.Name}\"");
        return Taut([.. raw], Off, strap.Width, strap.Loose, IsOutline(places[0]), IsOutline(places[^1]));

        Vector3 Turned(Vector3 centre, Vector3 top, float angle)
        {
            var (sin, cos) = MathF.SinCos(angle);
            return Exit(centre, (Vector3.Normalize(top - centre) * cos) + (Vector3.UnitX * sin));
        }
    }

    // Evenly spaced, straight over hollows, and so far off the skin all across its width.
    private (Vector3[] Way, Vector3[] Ups) Taut(Vector3[] raw, float off, float width, float loose, bool goesOnBefore, bool goesOnAfter, bool isStrap = true)
    {
        const int Count = 64;
        var (way, ups) = (new Vector3[Count + 1], new Vector3[Count + 1]);
        var length = LengthOf(raw);
        for (var i = 0; i <= Count; i++)
        {
            way[i] = Along(raw, raw, length * i / Count).At;
        }

        var acrossX = new Vector3(-1, 1, 1);
        for (var round = 0; round < 60; round++)
        {
            for (var i = 0; i <= Count; i++)
            {
                var (before, after) = (i > 0 ? way[i - 1] : goesOnBefore ? way[1] * acrossX : way[0], i < Count ? way[i + 1] : goesOnAfter ? way[Count - 1] * acrossX : way[Count]);
                if ((i == 0 && !goesOnBefore) || (i == Count && !goesOnAfter))
                {
                    continue;
                }

                // Pulled straight, and out again where it would go into the skin.
                var at = Vector3.Lerp(way[i], (before + after) / 2, 0.7f);
                way[i] = Clear(at, off, out _);
            }
        }

        var lifts = new float[Count + 1];
        for (var i = 0; i <= Count; i++)
        {
            ups[i] = Out(way[i]);
            ups[i] = (i == 0 && goesOnBefore) || (i == Count && goesOnAfter) ? Vector3.Normalize(ups[i] * new Vector3(0, 1, 1)) : ups[i];
            var going = Vector3.Normalize(way[Math.Min(i + 1, Count)] - way[Math.Max(i - 1, 0)]);
            var side = Vector3.Normalize(Vector3.Cross(going, ups[i])) * (width / 2);
            lifts[i] = Math.Max(0, off - Math.Min(Distance(way[i] + side), Distance(way[i] - side)));
            lifts[i] += loose * Smooth((i / (float)Count * 1.6f) - 0.6f);
            lifts[i] += isStrap ? Layer * Crosses(way[i], width) : 0;
        }

        for (var i = 0; i <= Count; i++)
        {
            var most = 0f;
            for (var k = -2; k <= 2; k++)
            {
                most = Math.Max(most, lifts[Math.Clamp(i + k, 0, Count)]);
            }

            way[i] += ups[i] * most;
        }

        return (way, ups);
    }

    // How many of the straps laid before lie beneath one there.
    private int Crosses(Vector3 at, float width)
    {
        var count = 0;
        for (var s = 0; s < _straps.Count; s++)
        {
            count += Array.Exists(_straps[s].Way, place => Vector3.Distance(place, at) < ((_tack.Straps[s].Width + width) / 2) + 0.01f) ? 1 : 0;
        }

        return count;
    }

    // ---- The saddle

    // Where along the seat one sits, from behind to the front.
    private const float Sits = 0.5f;

    private static float OnPad(TackSaddle saddle) => 0.004f + (saddle.Pad?.Thickness ?? 0);

    private void Saddle(TackPieces pieces, in Saddled saddled, int level)
    {
        var (saddle, back, _, onSaddle, _) = saddled;
        var mark = pieces.Mark();
        var fine = level switch { 0 => 1f, 1 => 0.6f, 2 => 0.36f, _ => 0.2f };
        int Of(int count) => Math.Max((int)MathF.Round(count * fine), 2);
        if (saddle.Pad is { } pad)
        {
            var (half, top) = ((saddle.Length / 2) + pad.Over, OnPad(saddle));
            pieces.Plate(TackGenerator.Wool, Of(10), Of(11), (u, v) =>
            {
                // Across first from the spine down, then along from behind to the front; its lower corners are round, so the columns are closer there.
                var down = Lower(u) * pad.Down;
                var z = back.Middle + (((2 * v) - 1) * (half - Corner(down, pad.Down, 0.09f)));
                var (at, up) = back.Skin(down, z);
                return (at + (up * top), at + (up * 0.002f));
            }, pad.Colour, Skin, hasFirstColumnEdge: false);
        }

        if (saddle.Boards is { } boards)
        {
            pieces.Plate(TackGenerator.Leather, Of(6), Of(4), (u, v) =>
            {
                var (at, up) = back.Skin(boards.Aside + (u * boards.Width), back.Middle + (((2 * v) - 1) * ((saddle.Length / 2) - Corner(u * boards.Width, boards.Width, 0.03f))));
                return (at + (up * (OnPad(saddle) + boards.Thickness)), at + (up * (OnPad(saddle) - 0.006f)));
            }, boards.Colour, _ => onSaddle, hasFirstColumnEdge: true);
            Arch(saddle.Front, 1);
            Arch(saddle.Rear, -1);

            void Arch(TackArch? arch, int end)
            {
                if (arch is null)
                {
                    return;
                }

                // From the middle of its top down to a board's lower part.
                var (rows, z, foot) = (Of(8), back.Middle + (end * ((saddle.Length / 2) - arch.Width)), boards.Aside + (0.75f * boards.Width));
                var (way, ups) = (new Vector3[rows + 1], new Vector3[rows + 1]);
                for (var r = 0; r <= rows; r++)
                {
                    var t = r / (float)rows;
                    var (at, up) = back.Skin(t * foot, z);
                    way[r] = at + (up * (OnPad(saddle) + boards.Thickness - 0.004f)) + (Vector3.UnitY * ((arch.Height - OnPad(saddle) - boards.Thickness) * (1 - MathF.Pow(t, 1.7f))));
                }

                for (var r = 0; r <= rows; r++)
                {
                    var going = way[Math.Min(r + 1, rows)] - way[Math.Max(r - 1, 0)];
                    ups[r] = r == 0 ? Vector3.UnitY : Vector3.Normalize(new Vector3(-going.Y, going.X, 0));
                }

                pieces.Band(TackGenerator.Leather, way, ups, arch.Width, arch.Thickness, boards.Colour, (_, _) => onSaddle, hasUnder: true, isMiddleFirst: true);
            }
        }

        if (saddle.Flaps is { } flaps)
        {
            pieces.Plate(TackGenerator.Leather, Of(9), Of(12), (u, v) =>
            {
                var top = saddle.Seat is { } seat ? 0.35f * seat.Waist : 0.05f;
                var down = float.Lerp(top, flaps.Down, Lower(u));

                // Narrower under the seat, and round below, more so behind than in front.
                var half = (flaps.Length / 2 * float.Lerp(0.8f, 1, Smooth(2 * u))) - Corner(down, flaps.Down, flaps.Length * 0.42f);
                var (at, up) = back.Skin(down, back.Middle + (flaps.Ahead * (0.4f + (0.9f * u))) + (((2 * v) - 1) * half));

                // Over the pad, and beyond its edge down to the skin.
                var on = saddle.Pad is { } below ? float.Lerp(OnPad(saddle) + 0.003f, 0.008f, Smooth((down - below.Down + 0.02f) / 0.08f)) : 0.006f;
                return (at + (up * (on + flaps.Thickness)), at + (up * on));
            }, flaps.Colour, Skin, hasFirstColumnEdge: false);
        }

        if (saddle.Seat is { } sits)
        {
            pieces.Plate(TackGenerator.Leather, Of(14), Of(7), (u, v) => SeatAt(saddle, back, sits, u, v + (0.09f * MathF.Sin(MathF.Tau * v) * -1)), sits.Colour, _ => onSaddle, hasFirstColumnEdge: false);
        }

        pieces.Mirror(mark, _on.Other);
    }

    // The seat's upper side and what it stands on: across from its middle to its edge, and along from behind to the front.
    private static (Vector3 Top, Vector3 Under) SeatAt(TackSaddle saddle, Back back, TackSeat seat, float across, float along)
    {
        var z = back.Middle + ((along - 0.5f) * saddle.Length);
        var high = seat.Low + ((seat.Rear - seat.Low) * MathF.Pow(Math.Max(1 - (along / 0.42f), 0), 1.7f)) + ((seat.Front - seat.Low) * MathF.Pow(Math.Max((along - 0.6f) / 0.4f, 0), 1.6f));

        // Round behind, widest at a quarter of its length, a waist before the middle, and a little narrower at the pommel.
        var wide = float.Lerp(seat.Width, seat.Waist, Smooth((along - 0.22f) / 0.4f)) * (1 - (0.25f * Smooth((along - 0.7f) / 0.3f)));
        wide *= MathF.Sqrt(1 - (0.86f * Square(Math.Max(1 - (along / 0.26f), 0)))) * MathF.Sqrt(1 - (0.8f * Square(Math.Max((along - 0.84f) / 0.16f, 0))));
        var (at, up) = back.Skin(across * wide / 2, z);
        var edge = OnPad(saddle) + 0.012f;
        var over = edge + ((high - edge) * (1 - MathF.Pow(across, 2.6f)));

        // Pommel and cantle are rolled over at their very ends.
        over -= (over - edge) * 0.35f * Square(Math.Max(MathF.Abs(along - 0.5f) - 0.44f, 0) / 0.06f);
        return (at + (Vector3.Lerp(up, Vector3.UnitY, 1 - across) * over), at + (up * (OnPad(saddle) - 0.004f)));
    }

    // ---- Lines

    private void Line(TackPieces pieces, Rope rope, int level)
    {
        var mark = pieces.Mark();
        var bends = rope.Bends;
        var each = level switch { 0 => 3, 1 => 2, _ => 1 };
        var rows = bends * each;
        var (way, ups, held) = (new Vector3[rows + 1], new Vector3[rows + 1], new BoneWeights[rows + 1]);
        for (var r = 0; r <= rows; r++)
        {
            var along = r / (float)each;
            way[r] = Smoothly(rope.Joints, along, bends);

            // Each place hangs on the two bones it is between the middles of.
            var (first, part) = (Math.Clamp((int)MathF.Floor(along - 0.5f), 0, bends - 1), Math.Clamp(along - 0.5f - MathF.Floor(along - 0.5f), 0, 1));
            held[r] = along is < 0.5f ? BoneWeights.On(rope.FirstBone) : first + 1 >= bends ? BoneWeights.On(rope.FirstBone + bends - 1) : BoneWeights.Between(rope.FirstBone + first, rope.FirstBone + first + 1, part);
        }

        // It lies flat where it touches the skin, and elsewhere as it did before, without a twist. Both its sides are alike.
        for (var r = 0; r <= rows; r++)
        {
            var (going, out_) = (Vector3.Normalize(way[Math.Min(r + 1, rows)] - way[Math.Max(r - 1, 0)]), Out(way[r]));
            var before = r == 0 ? out_ : ups[r - 1];
            out_ *= Vector3.Dot(out_, before) < 0 ? -1 : 1;
            var up = Vector3.Lerp(before, out_, 0.5f * Smooth(2 - (Distance(way[r]) / (1.5f * rope.Gap))));
            up -= going * Vector3.Dot(up, going);
            ups[r] = up.LengthSquared() > 1e-6f ? Vector3.Normalize(up) : before;
        }

        if (rope.Thickness > 0.7f * rope.Width)
        {
            pieces.Bar(rope.Material, way, Vector3.UnitX, _ => (rope.Width / 2, rope.Thickness / 2), level == 0 ? 7 : level == 1 ? 5 : 3, rope.Colour, i => held[i], isClosed: false);
        }
        else
        {
            pieces.Band(rope.Material, way, ups, rope.Width, rope.Thickness, rope.Colour, (i, _) => held[i], hasUnder: true, hasEdges: level < 2);
        }

        if (rope.Stirrups is { } irons && level < 3)
        {
            Stirrup(pieces, irons, rope.Joints[^2], BoneWeights.On(rope.FirstBone + bends), level);
        }

        if (!rope.IsMiddle)
        {
            var (first, count) = (_on.Skeleton.Bones.Length, rope.Joints.Length - 1);
            pieces.Mirror(mark, bone => bone >= first ? bone + count : _on.Other(bone));
        }
    }

    private static void Stirrup(TackPieces pieces, TackStirrups irons, Vector3 top, BoneWeights held, int level)
    {
        var (half, thin, (sin, cos)) = ((irons.Inside / 2) + (irons.Iron / 2), irons.Iron / 2, MathF.SinCos(irons.Turn));

        // Across it, and from heel to toe of a foot in it.
        var (across, ahead) = (new Vector3(sin, 0, cos), new Vector3(-cos, 0, sin));

        // One side of its arch, from the eye at the top down to what the foot stands on, as shares of its half width and its height.
        ReadOnlySpan<Vector2> arch = level == 0 ? [new(0, 0), new(0.34f, 0.05f), new(0.66f, 0.2f), new(0.88f, 0.44f), new(0.99f, 0.72f), new(1, 1)] : level == 1 ? [new(0, 0), new(0.6f, 0.15f), new(0.95f, 0.55f), new(1, 1)] : [new(0, 0), new(0.9f, 0.4f), new(1, 1)];
        var way = new Vector3[(2 * arch.Length) - 1];
        for (var i = 0; i < arch.Length; i++)
        {
            way[arch.Length - 1 + i] = top + (across * (arch[i].X * half)) - (Vector3.UnitY * (arch[i].Y * irons.Height));
            way[arch.Length - 1 - i] = top - (across * (arch[i].X * half)) - (Vector3.UnitY * (arch[i].Y * irons.Height));
        }

        pieces.Bar(TackGenerator.Iron, way, ahead, i => (way[i].Y < top.Y - (0.7f * irons.Height) ? 1.6f * thin : thin, thin), level == 0 ? 6 : 4, Iron, _ => held, isClosed: false);

        // What the foot stands on: its upper side is where the sole goes.
        var under = top - new Vector3(0, irons.Height + (0.8f * thin), 0);
        pieces.Bar(TackGenerator.Iron, [under - (across * half), under + (across * half)], ahead, _ => (irons.Tread / 2, 0.8f * thin), level == 0 ? 8 : 4, Iron, _ => held, isClosed: false);
    }

    // How a line hangs at rest: its joints and its end. It falls, keeps the lengths of its bones and slides on the skin until it lies still. gap: how far it keeps off that; end: the same for its last bone.
    private Vector3[] Rest(float[] each, Vector3 from, Vector3? to, float gap, float end)
    {
        var (joints, last, length) = (new Vector3[each.Length + 1], each.Length, each.Sum());
        var away = Out(from);
        for (var j = 0; j <= last; j++)
        {
            var t = j / (float)last;
            joints[j] = to is { } there ? Vector3.Lerp(from, there, t) - new Vector3(0, length * 0.5f * t * (1 - t), 0) : j == 0 ? from : joints[j - 1] + (each[j - 1] * ((0.02f * away) - Vector3.UnitY));
        }

        for (var round = 0; round < 400; round++)
        {
            for (var j = 1; j <= last; j++)
            {
                joints[j] -= Vector3.UnitY * 0.002f;
            }

            for (var sweep = 0; sweep < 12; sweep++)
            {
                joints[0] = from;
                joints[^1] = to ?? joints[^1];
                for (var j = 1; j <= last; j++)
                {
                    var way = joints[j] - joints[j - 1];
                    var push = way * ((way.Length() - each[j - 1]) / Math.Max(way.Length(), 1e-6f));
                    var (first, second) = (j == 1 ? 0 : 1, j == last && to is not null ? 0 : 1);
                    joints[j - 1] += push * (first / (float)Math.Max(first + second, 1));
                    joints[j] -= push * (second / (float)Math.Max(first + second, 1));
                }
            }

            for (var j = 1; j <= last; j++)
            {
                joints[j] = j == last && to is not null ? joints[j] : Clear(joints[j], j >= last - 1 ? end : gap * Math.Min(1, 0.5f + (0.25f * j)), out _);
            }
        }

        // To the tenth of a millimetre from the top down; iron hangs straight.
        for (var j = 1; j <= last; j++)
        {
            joints[j] = joints[j - 1] + ((end > gap && j == last ? -Vector3.UnitY : Vector3.Normalize(joints[j] - joints[j - 1])) * each[j - 1]);
        }

        return joints;
    }

    // ---- Places and bones

    // A way that leaves the body for a while runs out along something that sticks out of it, such as a wing.
    private void IsWhole(List<Vector3> way, string what)
    {
        for (var i = 1; i < way.Count; i++)
        {
            if (Vector3.Distance(way[i], way[i - 1]) > 0.12f * _on.Size)
            {
                throw new ArgumentException($"{what} can't be laid: at {way[i - 1]} something sticks out of the body, such as a wing or a leg. Lay it before or behind that, or let it end above.");
            }
        }
    }

    private static bool IsOutline(TackPlace place) => place.Down is 0 or 1;

    // A place on the skin: on an outline, and on the left side. With the way out.
    private (Vector3 At, Vector3 Out) Middle(TackPlace place)
    {
        var (at, inside) = (_on.At(place), _on.At(place with { Down = 0.5f }));
        at = Exit(inside, Vector3.Normalize(at - inside));
        return (at, Vector3.Normalize(Out(at) * new Vector3(0, 1, 1)));
    }

    private (Vector3 At, Vector3 Out) Side(TackPlace place)
    {
        var at = Exit(_on.At(place), Vector3.UnitX);
        return (at, Out(at));
    }

    // From inside the body straight to where its skin is.
    private Vector3 Exit(Vector3 from, Vector3 way)
    {
        if (Distance(from) >= 0)
        {
            return Clear(from, 0, out _);
        }

        var (inside, outside) = (0f, 0f);
        while (outside < 2 * _on.Size)
        {
            var far = Distance(from + (way * outside));
            if (far >= 0)
            {
                break;
            }

            inside = outside;
            outside += Math.Clamp(-far / 2, 0.003f, 0.05f);
        }

        for (var i = 0; i < 12; i++)
        {
            var middle = (inside + outside) / 2;
            (inside, outside) = Distance(from + (way * middle)) < 0 ? (middle, outside) : (inside, middle);
        }

        return from + (way * outside);
    }

    private float Distance(Vector3 at) => _on.Distance(at);

    private Vector3 Out(Vector3 at)
    {
        const float Near = 0.004f;
        var (a, b, c, d) = (Distance(at + new Vector3(Near, -Near, -Near)), Distance(at + new Vector3(-Near, -Near, Near)), Distance(at + new Vector3(-Near, Near, -Near)), Distance(at + new Vector3(Near)));
        var slope = new Vector3(a - b - c + d, -a - b + c + d, -a + b - c + d);
        return slope.LengthSquared() > 1e-16f ? Vector3.Normalize(slope) : Vector3.UnitY;
    }

    // A place moved out of the body until it is so far off, and which way is out there.
    private Vector3 Clear(Vector3 at, float gap, out Vector3 outward)
    {
        outward = Vector3.UnitY;
        for (var i = 0; i < 4; i++)
        {
            outward = Out(at);
            var far = Distance(at);
            if (far >= gap - 1e-4f)
            {
                break;
            }

            at += (gap - far) * outward;
        }

        return at;
    }

    // What the skin at a place hangs on.
    private BoneWeights Skin(Vector3 at)
    {
        Span<double> weights = stackalloc double[Skeleton.MaxBones];
        _on.Weigh(at, weights);
        Span<(int Bone, float Weight)> held = stackalloc (int, float)[Skeleton.MaxBones];
        var count = 0;
        for (var bone = 0; bone < weights.Length; bone++)
        {
            if (weights[bone] > 0)
            {
                held[count++] = (bone, (float)weights[bone]);
            }
        }

        return BoneWeights.Of(held[..count]);
    }

    private int Holder(Vector3 at)
    {
        Span<double> weights = stackalloc double[Skeleton.MaxBones];
        _on.Weigh(at, weights);
        var best = 0;
        for (var bone = 1; bone < weights.Length; bone++)
        {
            best = weights[bone] > weights[best] ? bone : best;
        }

        return best;
    }

    // ---- Small helpers

    private static float LengthOf(Vector3[] way)
    {
        var length = 0f;
        for (var i = 1; i < way.Length; i++)
        {
            length += Vector3.Distance(way[i], way[i - 1]);
        }

        return length;
    }

    private static (Vector3 At, Vector3 Up) Along(Vector3[] way, Vector3[] ups, float metres)
    {
        for (var i = 1; i < way.Length; i++)
        {
            var far = Vector3.Distance(way[i], way[i - 1]);
            if (metres <= far || i == way.Length - 1)
            {
                var t = Math.Clamp(metres / Math.Max(far, 1e-6f), 0, 1);
                return (Vector3.Lerp(way[i - 1], way[i], t), Vector3.Normalize(Vector3.Lerp(ups[i - 1], ups[i], t)));
            }

            metres -= far;
        }

        return (way[0], ups[0]);
    }

    // A place on a smooth line through a line's joints (Catmull and Rom), as far as it bends.
    private static Vector3 Smoothly(Vector3[] joints, float along, int last)
    {
        var i = Math.Clamp((int)along, 0, last - 1);
        var (a, b, c, d) = (joints[Math.Max(i - 1, 0)], joints[i], joints[i + 1], joints[Math.Min(i + 2, last)]);
        var t = along - i;
        return 0.5f * ((2 * b) + ((c - a) * t) + (((2 * a) - (5 * b) + (4 * c) - d) * (t * t)) + (((3 * b) - a - (3 * c) + d) * (t * t * t)));
    }

    private static Vector3[] Circle(Vector3 centre, Vector3 normal, float radius, int count)
    {
        var up = Vector3.Normalize(Vector3.UnitY - (normal * normal.Y));
        var (side, points) = (Vector3.Cross(normal, up), new Vector3[count]);
        for (var i = 0; i < count; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * i / count);
            points[i] = centre + (((up * cos) + (side * sin)) * radius);
        }

        return points;
    }

    // A ring through four corners that are rounded off by so many steps.
    private static Vector3[] Rounded(ReadOnlySpan<Vector3> corners, int steps, float radius)
    {
        var points = new Vector3[corners.Length * steps];
        for (var c = 0; c < corners.Length; c++)
        {
            var (at, before, after) = (corners[c], corners[(c + corners.Length - 1) % corners.Length], corners[(c + 1) % corners.Length]);
            var (from, to) = (at + (Vector3.Normalize(before - at) * radius), at + (Vector3.Normalize(after - at) * radius));
            for (var s = 0; s < steps; s++)
            {
                var t = steps == 1 ? 0.5f : s / (float)(steps - 1);
                points[(c * steps) + s] = steps == 1 ? at : Vector3.Lerp(Vector3.Lerp(from, at, t), Vector3.Lerp(at, to, t), t);
            }
        }

        return points;
    }

    // How much shorter than half its length a plate is so far down, for a round lower corner.
    private static float Corner(float down, float whole, float radius)
    {
        var past = Math.Clamp(down - (whole - radius), 0, radius);
        return radius - MathF.Sqrt((radius * radius) - (past * past));
    }

    private static float Near(Vector3 at, Vector3 a, Vector3 b)
    {
        var way = b - a;
        return Vector3.Distance(at, a + (way * Math.Clamp(Vector3.Dot(at - a, way) / Math.Max(way.LengthSquared(), 1e-12f), 0, 1)));
    }

    // Places from 0 to 1, closer together towards the end.
    private static float Lower(float x) => 1 - MathF.Pow(1 - x, 1.8f);

    private static float Square(float x) => x * x;

    private static float Smooth(float x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }

    // A saddle as large as its rider wants it, the back beneath it, the bone its hard parts are on, and which seat it is, -1 for none.
    private readonly record struct Saddled(TackSaddle Plan, Back Back, int Bone, BoneWeights On, int Seat);

    // A line as it hangs at rest on the left or in the middle: its joints and its end, how many of its bones bend, and the body's bone it hangs on.
    private sealed record Rope(string Name, Vector3[] Joints, int Bends, float Width, float Thickness, uint Material, Vector3 Colour, float Gap, bool IsMiddle, int On, int Seat)
    {
        public TackStirrups? Stirrups { get; init; }

        public int HeldOn { get; init; } = -1;

        public Vector3 HeldAt { get; init; }

        public int FirstBone { get; set; }
    }

    // A back and its left side beneath a saddle, by how far down from the spine along the skin and how far ahead: cross-sections, each taut over hollows, such as beside the spine.
    private sealed class Back
    {
        private const int Slices = 28;
        private const int Rows = 48;
        private readonly (Vector3 At, Vector3 Up)[,] _skin = new (Vector3, Vector3)[Slices + 1, Rows + 1];
        private readonly float _from;
        private readonly float _each;
        private readonly float _step;

        public Back(TackLay lay, TackSaddle saddle, float half, float down, in GenContext context)
        {
            Middle = lay._on.At(saddle.Middle).Z;
            (_from, _each, _step) = (Middle - half, 2 * half / Slices, (down + 0.02f) / Rows);
            for (var s = 0; s <= Slices; s++)
            {
                context.PausePoint();
                var (inside, raw) = (lay.Inside(saddle.Middle.Part, _from + (s * _each)), new List<Vector3>());
                var length = 0f;
                for (var k = 0; k <= 90 && length < down + 0.05f; k++)
                {
                    var (sin, cos) = MathF.SinCos(MathF.PI * 0.95f * k / 90);
                    raw.Add(lay.Exit(inside, new Vector3(sin, cos, 0)));
                    length += k > 0 ? Vector3.Distance(raw[k], raw[k - 1]) : 0;
                }

                lay.IsWhole(raw, $"The saddle \"{saddle.Name}\"");
                if (length < down)
                {
                    throw new ArgumentException($"The saddle \"{saddle.Name}\" reaches {down:F2} m down the side, and the body is only {length:F2} m round there. Make pad and flaps shorter.");
                }

                var (way, ups) = lay.Taut([.. raw], 0, 0.01f, 0, goesOnBefore: true, goesOnAfter: false, isStrap: false);
                for (var k = 0; k <= Rows; k++)
                {
                    _skin[s, k] = Along(way, ups, k * _step);
                }
            }
        }

        public float Middle { get; }

        public (Vector3 At, Vector3 Up) Skin(float down, float ahead)
        {
            var (s, k) = (Math.Clamp((ahead - _from) / _each, 0, Slices - 1e-3f), Math.Clamp(down / _step, 0, Rows - 1e-3f));
            var (i, j) = ((int)s, (int)k);
            var (a, b) = (Between(_skin[i, j], _skin[i, j + 1], k - j), Between(_skin[i + 1, j], _skin[i + 1, j + 1], k - j));
            var (at, up) = Between(a, b, s - i);
            return (at with { Z = ahead }, Vector3.Normalize(up));

            static (Vector3 At, Vector3 Up) Between((Vector3 At, Vector3 Up) a, (Vector3 At, Vector3 Up) b, float t) => (Vector3.Lerp(a.At, b.At, t), Vector3.Lerp(a.Up, b.Up, t));
        }
    }

    // A place inside a part as far ahead as that, half-way between its outlines.
    private Vector3 Inside(string part, float ahead)
    {
        var best = _on.At(new TackPlace(part, 0, 0.5f));
        for (var i = 1; i <= 64; i++)
        {
            var at = _on.At(new TackPlace(part, i / 64f, 0.5f));
            best = MathF.Abs(at.Z - ahead) < MathF.Abs(best.Z - ahead) ? at : best;
        }

        return best with { Z = ahead };
    }
}
